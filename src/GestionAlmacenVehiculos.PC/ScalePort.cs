using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Text.RegularExpressions;

namespace GestionAlmacenVehiculos.PC;

/// <summary>
/// Puerto local de la báscula. Un número suelto aquí es kilos; en la pistola sigue siendo un código.
/// </summary>
public sealed class ScalePort : IDisposable
{
    private static readonly Regex ComName = new(@"^COM\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex Bare = new(@"^[+-]?\d+(?:[.,]\d+)?$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex Reject = new(@"^(O|U|US|OL)(?![A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex Sics = new(@"^S\s+([SDIL+\-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex Mass = new(@"([+-]?\d+(?:[.,]\d+)?)\s*(kg|g|lb|lbs|oz)(?![A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly Action<string> _publish;
    private readonly object _gate = new();
    private readonly StringBuilder _buffer = new();
    private SerialPort? _port;
    private CancellationTokenSource? _poll;
    private string _last = "";

    public ScalePort(Action<string> publish) => _publish = publish;

    public static bool IsComName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && ComName.IsMatch(name.Trim());

    public static bool TryCanonicalKilograms(string? line, out string canonical)
    {
        canonical = "";
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var text = line.Trim().Trim('\0');
        if (text.Contains('?', StringComparison.Ordinal)
            || text.Contains("unstable", StringComparison.OrdinalIgnoreCase)
            || text.Contains("motion", StringComparison.OrdinalIgnoreCase)
            || Reject.IsMatch(text))
        {
            return false;
        }

        var sics = Sics.Match(text);
        if (sics.Success && !sics.Groups[1].Value.Equals("S", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!TryMass(text, out var kilograms) && !TryBare(text, out kilograms))
        {
            return false;
        }

        canonical = kilograms.ToString("0.###", CultureInfo.InvariantCulture) + " kg";
        return true;
    }

    public void Open(string? portName, int baud)
    {
        Close();
        if (!IsComName(portName))
        {
            return;
        }

        var rate = baud is >= 300 and <= 115200 ? baud : 9600;
        var port = new SerialPort(portName.Trim().ToUpperInvariant(), rate, Parity.None, 8, StopBits.One)
        {
            Encoding = Encoding.ASCII,
            NewLine = "\r",
            ReadTimeout = 500,
            WriteTimeout = 500,
        };
        port.DataReceived += OnData;
        port.Open();
        _port = port;
        _poll = new CancellationTokenSource();
        _ = PollAsync(_poll.Token);
    }

    public void Close()
    {
        _poll?.Cancel();
        _poll?.Dispose();
        _poll = null;
        var port = _port;
        _port = null;
        if (port is null)
        {
            return;
        }

        try
        {
            port.DataReceived -= OnData;
            if (port.IsOpen)
            {
                port.Close();
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        finally
        {
            port.Dispose();
            lock (_gate)
            {
                _buffer.Clear();
                _last = "";
            }
        }
    }

    public void Dispose() => Close();

    private async Task PollAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(1500, cancellationToken);
                var port = _port;
                if (port?.IsOpen == true)
                {
                    port.Write("W\r");
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private void OnData(object sender, SerialDataReceivedEventArgs e)
    {
        try
        {
            var chunk = ((SerialPort)sender).ReadExisting();
            string? canonical = null;
            lock (_gate)
            {
                _buffer.Append(chunk);
                if (_buffer.Length > 512 && _buffer.ToString().IndexOfAny(['\r', '\n']) < 0)
                {
                    _buffer.Clear();
                    return;
                }

                canonical = Drain();
            }

            if (canonical is not null)
            {
                _publish(canonical);
            }
        }
        catch (IOException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private string? Drain()
    {
        string? last = null;
        while (true)
        {
            var raw = _buffer.ToString();
            var cut = raw.IndexOfAny(['\r', '\n']);
            if (cut < 0)
            {
                return last;
            }

            var line = raw[..cut];
            var rest = cut + 1;
            if (rest < raw.Length && raw[cut] == '\r' && raw[rest] == '\n')
            {
                rest++;
            }

            _buffer.Clear();
            _buffer.Append(raw[rest..]);
            if (!TryCanonicalKilograms(line, out var canonical) || canonical == _last)
            {
                continue;
            }

            _last = canonical;
            last = canonical;
        }
    }

    private static bool TryBare(string text, out decimal kilograms)
    {
        kilograms = 0;
        if (!Bare.IsMatch(text))
        {
            return false;
        }

        return decimal.TryParse(text.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out kilograms)
            && kilograms is > 0 and <= 100000;
    }

    private static bool TryMass(string text, out decimal kilograms)
    {
        kilograms = 0;
        var match = Mass.Match(text);
        if (!match.Success
            || !decimal.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        kilograms = match.Groups[2].Value.ToLowerInvariant() switch
        {
            "g" => value / 1000m,
            "lb" or "lbs" => value * 0.45359237m,
            "oz" => value * 0.028349523125m,
            _ => value,
        };
        return kilograms is > 0 and <= 100000;
    }
}
