using GestionAlmacenVehiculos.Shared.Dtos;
using Microsoft.AspNetCore.SignalR.Client;

namespace GestionAlmacenVehiculos.Shared.Logi;

/// <summary>Señal en vivo del chat mediado por Logi Compass (/hubs/chat).</summary>
public sealed class LogiChatHub : IAsyncDisposable
{
    private readonly LogiClient _logi;
    private HubConnection? _connection;
    private readonly HashSet<Guid> _subscribed = [];
    private readonly object _gate = new();
    private string? _lastError;

    public LogiChatHub(LogiClient logi) =>
        _logi = logi ?? throw new ArgumentNullException(nameof(logi));

    public event Action<ChatMessageDto>? MessageReceived;

    public bool IsConnected =>
        _connection?.State == HubConnectionState.Connected;

    /// <summary>Último error de hub (reconnect/start); null si OK.</summary>
    public string? LastError => _lastError;

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        if (!_logi.IsAuthenticated || string.IsNullOrWhiteSpace(_logi.BaseUrl))
            throw new InvalidOperationException("chat_not_authenticated");

        if (_connection?.State == HubConnectionState.Connected)
            return;

        await DisconnectAsync();
        var hubUrl = _logi.BaseUrl.TrimEnd('/') + LogiApiPaths.ChatHub;
        _connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.AccessTokenProvider = () => Task.FromResult(_logi.AccessToken);
            })
            .WithAutomaticReconnect()
            .Build();

        _connection.On<ChatMessageDto>("chatMessage", msg =>
        {
            if (msg is not null)
                MessageReceived?.Invoke(msg);
        });

        _connection.Reconnected += async _ =>
        {
            _lastError = null;
            await ResubscribeAllAsync(CancellationToken.None);
        };

        _connection.Closed += error =>
        {
            if (error is not null)
                _lastError = error.Message;
            return Task.CompletedTask;
        };

        await _connection.StartAsync(ct);
        _lastError = null;
    }

    /// <summary>Conecta y se suscribe a todos los canales visibles del usuario.</summary>
    public async Task StartSessionAsync(CancellationToken ct = default)
    {
        if (!_logi.CanChatRead) return;
        await ConnectAsync(ct);
        var channels = await _logi.GetChatChannelsAsync(ct);
        foreach (var channel in channels)
            await SubscribeAsync(channel.Id, ct);
    }

    /// <summary>Tras refresh JWT: corta y vuelve a abrir la sesión hub con el token nuevo.</summary>
    public async Task ReconnectAfterTokenRefreshAsync(CancellationToken ct = default)
    {
        if (!_logi.CanChatRead || !_logi.IsAuthenticated)
        {
            await DisconnectAsync();
            return;
        }

        try
        {
            await DisconnectAsync();
            await StartSessionAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _lastError = ex.Message;
            try
            {
                await StartSessionAsync(ct);
                _lastError = null;
            }
            catch (Exception retryEx)
            {
                _lastError = retryEx.Message;
            }
        }
    }

    public async Task SubscribeAsync(Guid channelId, CancellationToken ct = default)
    {
        if (_connection is null || _connection.State != HubConnectionState.Connected)
            await ConnectAsync(ct);

        lock (_gate)
        {
            if (_subscribed.Contains(channelId))
                return;
        }

        await _connection!.InvokeAsync("SubscribeChannel", channelId.ToString("D"), ct);
        lock (_gate)
            _subscribed.Add(channelId);
    }

    public async Task UnsubscribeAsync(Guid channelId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_subscribed.Remove(channelId))
                return;
        }

        if (_connection?.State != HubConnectionState.Connected)
            return;

        try
        {
            await _connection.InvokeAsync("UnsubscribeChannel", channelId.ToString("D"), ct);
        }
        catch
        {
            /* ignore: canal puede haber caducado en el servidor */
        }
    }

    public async Task DisconnectAsync()
    {
        Guid[] ids;
        lock (_gate)
        {
            ids = _subscribed.ToArray();
            _subscribed.Clear();
        }

        if (_connection is not null && _connection.State == HubConnectionState.Connected)
        {
            foreach (var id in ids)
            {
                try
                {
                    await _connection.InvokeAsync("UnsubscribeChannel", id.ToString("D"));
                }
                catch
                {
                    /* ignore */
                }
            }
        }

        if (_connection is null) return;
        try
        {
            await _connection.StopAsync();
        }
        catch
        {
            /* ignore */
        }

        await _connection.DisposeAsync();
        _connection = null;
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();

    private async Task ResubscribeAllAsync(CancellationToken ct)
    {
        if (_connection?.State != HubConnectionState.Connected)
            return;

        Guid[] ids;
        lock (_gate)
            ids = _subscribed.ToArray();

        foreach (var id in ids)
        {
            try
            {
                await _connection.InvokeAsync("SubscribeChannel", id.ToString("D"), ct);
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
            }
        }
    }
}
