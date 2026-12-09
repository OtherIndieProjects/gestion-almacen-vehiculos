using GestionAlmacenVehiculos.Shared.Dtos;
using GestionAlmacenVehiculos.Shared.Logi;

namespace GestionAlmacenVehiculos.Mobile.Services;

/// <summary>Cliente móvil sobre Logi Compass.</summary>
public sealed class ApiClient
{
    private readonly AppSettings _settings;
    private readonly LogiClient _logi;
    private readonly LogiChatHub _chatHub;
    private readonly ParkingMapper _mapper;
    private bool _chatListenerWired;

    public ApiClient(
        AppSettings settings,
        LogiClient logi,
        LogiChatHub chatHub,
        ParkingMapper mapper)
    {
        _settings = settings;
        _logi = logi;
        _chatHub = chatHub;
        _mapper = mapper;
        _logi.AccessTokenRefreshed += () =>
        {
            try
            {
                _settings.Token = _logi.AccessToken;
                _settings.RefreshToken = _logi.RefreshToken;
                if (_logi.UserId != Guid.Empty)
                    _settings.UserId = _logi.UserId.ToString("D");
                _settings.DisplayName = _logi.DisplayName;
                _settings.Username = _logi.UserName;
            }
            catch
            {
                // El siguiente ValidateSession vuelve a guardar la sesión.
            }

            _ = _chatHub.ReconnectAfterTokenRefreshAsync();
        };
    }

    public bool CanAdjustStock => _logi.CanAdjustStock;
    public bool CanPark => _logi.CanPark;
    public bool CanReadStock => _logi.CanReadStock;
    public bool CanChat => _logi.CanChat;
    public bool CanChatRead => _logi.CanChatRead;
    public bool CanChatPost => _logi.CanChatPost;
    public bool CanManageBrand => _logi.CanManageBrand;
    public bool ClaimsKnown => _logi.ClaimsKnown;
    public bool IsAuthenticated => _logi.IsAuthenticated;
    /// <summary>Si true, no se muestran notificaciones locales (ChatPage en primer plano).</summary>
    public bool ChatPageVisible { get; set; }
    public LogiClient Logi => _logi;
    public LogiChatHub ChatHub => _chatHub;

    private async Task<ParkingMapper> EnsureConfiguredAsync()
    {
        await _settings.EnsureSecureLoadedAsync().ConfigureAwait(false);
        if (!_settings.HasHostConfigured)
            throw new InvalidOperationException("host_not_configured");
        _logi.Configure(_settings.BaseUrl);
        if (!string.IsNullOrWhiteSpace(_settings.Token)
            && Guid.TryParse(_settings.UserId, out var userId))
        {
            _logi.RestoreSession(
                _settings.BaseUrl,
                _settings.Token,
                _settings.RefreshToken,
                _settings.Username,
                userId,
                _settings.DisplayName);
        }

        return _mapper;
    }

    public async Task<bool> HealthAsync(CancellationToken ct = default)
    {
        await EnsureConfiguredAsync().ConfigureAwait(false);
        return await _logi.PingAsync(ct);
    }

    public async Task<bool> ValidateSessionAsync(CancellationToken ct = default)
    {
        await EnsureConfiguredAsync().ConfigureAwait(false);
        var ok = await _logi.ValidateSessionAsync(ct);
        if (ok)
        {
            _settings.Token = _logi.AccessToken;
            _settings.RefreshToken = _logi.RefreshToken;
            _settings.UserId = _logi.UserId.ToString("D");
            _settings.DisplayName = _logi.DisplayName;
            _settings.Username = _logi.UserName;
            await StartChatSessionAsync(ct);
        }
        return ok;
    }

    public async Task<LoginResponse> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        await EnsureConfiguredAsync().ConfigureAwait(false);
        var res = await _logi.LoginAsync(username, password, ct);
        _settings.Token = res.Token;
        _settings.RefreshToken = res.RefreshToken;
        _settings.UserId = res.UserId.ToString("D");
        _settings.DisplayName = res.DisplayName;
        _settings.Username = res.Username;
        await StartChatSessionAsync(ct);
        return res;
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        try
        {
            await EnsureConfiguredAsync().ConfigureAwait(false);
            await _logi.LogoutServerAsync(ct);
        }
        catch { /* ignore */ }
        await StopChatSessionAsync();
        _logi.ClearSession();
        _settings.ClearSession();
        _settings.SkipAutoLoginOnce = true;
    }

    public async Task StartChatSessionAsync(CancellationToken ct = default)
    {
        await EnsureConfiguredAsync().ConfigureAwait(false);
        if (!_logi.CanChatRead) return;
        WireChatNotifications();
        try
        {
            await _chatHub.StartSessionAsync(ct);
        }
        catch
        {
            /* hub opcional */
        }
    }

    public async Task StopChatSessionAsync()
    {
        if (_chatListenerWired)
        {
            _chatHub.MessageReceived -= OnChatMessage;
            _chatListenerWired = false;
        }

        try { await _chatHub.DisconnectAsync(); } catch { /* ignore */ }
    }

    private void WireChatNotifications()
    {
        if (_chatListenerWired) return;
        _chatHub.MessageReceived += OnChatMessage;
        _chatListenerWired = true;
        ChatLocalNotifier.EnsureChannel();
    }

    private void OnChatMessage(ChatMessageDto message)
    {
        if (message.AuthorUserId == _logi.UserId) return;
        if (ChatPageVisible) return;
        MainThread.BeginInvokeOnMainThread(() =>
            ChatLocalNotifier.Show($"Chat: {message.AuthorUserName}", message.Body));
    }

    public async Task<List<WarehouseDto>> GetWarehousesAsync(CancellationToken ct = default)
    {
        var mapper = await EnsureConfiguredAsync().ConfigureAwait(false);
        return await mapper.GetWarehousesAsync(ct);
    }

    public async Task<VehicleUpdateDto> SendVehicleAsync(VehicleUpdateRequest req, CancellationToken ct = default)
    {
        var mapper = await EnsureConfiguredAsync().ConfigureAwait(false);
        return await mapper.ParkAsync(req, ct);
    }

    public async Task<VehicleUpdateDto> UnparkAsync(Guid warehouseId, int row, int position, CancellationToken ct = default)
    {
        var mapper = await EnsureConfiguredAsync().ConfigureAwait(false);
        return await mapper.UnparkAsync(warehouseId, row, position, ct);
    }

    public async Task<VehicleUpdateDto> MoveAsync(
        Guid warehouseId,
        int fromRow,
        int fromPosition,
        int toRow,
        int toPosition,
        CancellationToken ct = default)
    {
        var mapper = await EnsureConfiguredAsync().ConfigureAwait(false);
        return await mapper.MoveAsync(warehouseId, fromRow, fromPosition, toRow, toPosition, ct);
    }

    public async Task<List<VehicleUpdateDto>> GetCurrentAsync(CancellationToken ct = default)
    {
        var mapper = await EnsureConfiguredAsync().ConfigureAwait(false);
        return await mapper.GetCurrentAsync(ct);
    }

    public async Task<List<VehicleUpdateDto>> GetHistoryAsync(string? binFilter = null, int take = 50, CancellationToken ct = default)
    {
        var mapper = await EnsureConfiguredAsync().ConfigureAwait(false);
        return await mapper.GetHistoryAsync(binFilter, take, ct);
    }
}
