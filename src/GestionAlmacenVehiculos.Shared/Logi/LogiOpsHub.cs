using GestionAlmacenVehiculos.Shared.Dtos;
using Microsoft.AspNetCore.SignalR.Client;

namespace GestionAlmacenVehiculos.Shared.Logi;

public sealed class LogiOpsHub : IAsyncDisposable
{
    private readonly LogiClient _logi;
    private HubConnection? _connection;
    private readonly HashSet<Guid> _subscribed = [];

    public LogiOpsHub(LogiClient logi) => _logi = logi;

    public event Action? StockChanged;

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        if (!_logi.IsAuthenticated)
            return;
        if (_connection?.State == HubConnectionState.Connected)
            return;

        await DisconnectAsync();
        _connection = new HubConnectionBuilder()
            .WithUrl(_logi.BaseUrl.TrimEnd('/') + LogiApiPaths.OperationsHub, options =>
            {
                options.AccessTokenProvider = () => Task.FromResult(_logi.AccessToken);
            })
            .WithAutomaticReconnect()
            .Build();
        _connection.On<string>("stockChanged", _ => StockChanged?.Invoke());
        _connection.Reconnected += async _ =>
        {
            foreach (var id in _subscribed.ToArray())
            {
                try
                {
                    await _connection.InvokeAsync("SubscribeWarehouse", id.ToString("D"));
                }
                catch
                {
                    /* el siguiente refresco reintenta */
                }
            }
        };
        await _connection.StartAsync(ct);
    }

    public async Task SubscribeAsync(IEnumerable<Guid> warehouseIds, CancellationToken ct = default)
    {
        await ConnectAsync(ct);
        if (_connection?.State != HubConnectionState.Connected)
            return;
        foreach (var id in warehouseIds.Distinct())
        {
            if (!_subscribed.Add(id))
                continue;
            await _connection.InvokeAsync("SubscribeWarehouse", id.ToString("D"), ct);
        }
    }

    public async Task DisconnectAsync()
    {
        _subscribed.Clear();
        if (_connection is null)
            return;
        try
        {
            await _connection.DisposeAsync();
        }
        catch
        {
            /* cierre */
        }

        _connection = null;
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());
}
