using ZXing.Net.Maui;
using ZXing.Net.Maui.Controls;

namespace GestionAlmacenVehiculos.Mobile.Pages;

/// <summary>Cámara para leer BIN o QR y devolverlo al formulario de aparcamiento.</summary>
public sealed class BinScanPage : ContentPage
{
    private readonly TaskCompletionSource<string?> _tcs = new();
    private bool _done;

    public BinScanPage(string title, string hint, string cancelText)
    {
        Title = title;
        var reader = new CameraBarcodeReaderView
        {
            Options = new BarcodeReaderOptions
            {
                Formats = BarcodeFormat.QrCode | BarcodeFormat.Code128 | BarcodeFormat.Code39
                    | BarcodeFormat.DataMatrix | BarcodeFormat.Ean13 | BarcodeFormat.Ean8,
                AutoRotate = true,
                Multiple = false,
            },
            HeightRequest = 360,
        };
        reader.BarcodesDetected += OnDetected;

        var cancel = new Button { Text = cancelText, BackgroundColor = Color.FromArgb("#64748B") };
        cancel.Clicked += async (_, _) =>
        {
            if (_done) return;
            _done = true;
            _tcs.TrySetResult(null);
            await Navigation.PopAsync();
        };

        Content = new VerticalStackLayout
        {
            Padding = 12,
            Spacing = 12,
            Children =
            {
                new Label { Text = hint },
                reader,
                cancel,
            }
        };
    }

    public Task<string?> WaitResultAsync() => _tcs.Task;

    private async void OnDetected(object? sender, BarcodeDetectionEventArgs e)
    {
        if (_done) return;
        var value = e.Results?.FirstOrDefault()?.Value;
        if (string.IsNullOrWhiteSpace(value)) return;
        _done = true;
        _tcs.TrySetResult(value.Trim());
        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            if (Navigation.NavigationStack.Contains(this))
                await Navigation.PopAsync();
        });
    }
}
