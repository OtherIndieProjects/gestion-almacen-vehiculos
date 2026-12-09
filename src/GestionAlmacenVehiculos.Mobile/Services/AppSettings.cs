namespace GestionAlmacenVehiculos.Mobile.Services;

public sealed class AppSettings
{
    private readonly object _secureGate = new();
    private string? _token;
    private string? _refreshToken;
    private bool _tokenWritten;
    private bool _refreshWritten;
    private readonly Task _secureReady;

    private const string KeyHostIp = "host_ip";
    private const string KeyHostPort = "host_port";
    private const string KeyToken = "token";
    private const string KeyRefresh = "refresh_token";
    private const string KeyUserId = "user_id";
    private const string KeyDisplayName = "display_name";
    private const string KeyUsername = "username";
    private const string KeyLang = "lang";
    private const string KeyWarehouseId = "warehouse_id";
    private const string SecurePasswordKey = "host_password";
    private const string SecureTokenKey = "access_token";
    private const string SecureRefreshKey = "refresh_token_secure";

    public AppSettings()
    {
        _secureReady = LoadSecureAsync();
    }

    /// <summary>Espera la lectura de SecureStorage sin bloquear el hilo de UI.</summary>
    public Task EnsureSecureLoadedAsync() => _secureReady;

    public string HostIp
    {
        get => Preferences.Default.Get(KeyHostIp, "");
        set => Preferences.Default.Set(KeyHostIp, (value ?? "").Trim());
    }

    public int HostPort
    {
        get => Preferences.Default.Get(KeyHostPort, 5088);
        set => Preferences.Default.Set(KeyHostPort, value is > 0 and < 65536 ? value : 5088);
    }

    public string BaseUrl
    {
        get
        {
            var ip = HostIp;
            if (string.IsNullOrWhiteSpace(ip))
                return "";
            if (ip.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || ip.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                var trimmed = ip.Trim().TrimEnd('/');
                if (trimmed.Contains(':', StringComparison.Ordinal) && !trimmed.EndsWith($":{HostPort}", StringComparison.Ordinal))
                {
                    try
                    {
                        var uri = new Uri(trimmed);
                        if (uri.IsDefaultPort)
                            return $"{uri.Scheme}://{uri.Host}:{HostPort}";
                        return trimmed;
                    }
                    catch
                    {
                        return trimmed;
                    }
                }
                return trimmed;
            }
            return $"http://{ip.Trim().TrimEnd('/')}:{HostPort}";
        }
    }

    public string? Token
    {
        get
        {
            lock (_secureGate)
                return _token;
        }
        set
        {
            lock (_secureGate)
            {
                _token = value;
                _tokenWritten = true;
            }

            _ = PersistSecureAsync(SecureTokenKey, KeyToken, value);
        }
    }

    public string? RefreshToken
    {
        get
        {
            lock (_secureGate)
                return _refreshToken;
        }
        set
        {
            lock (_secureGate)
            {
                _refreshToken = value;
                _refreshWritten = true;
            }

            _ = PersistSecureAsync(SecureRefreshKey, KeyRefresh, value);
        }
    }

    public string UserId
    {
        get => Preferences.Default.Get(KeyUserId, "");
        set => Preferences.Default.Set(KeyUserId, value ?? "");
    }

    public string DisplayName
    {
        get => Preferences.Default.Get(KeyDisplayName, "");
        set => Preferences.Default.Set(KeyDisplayName, value);
    }

    public string Username
    {
        get => Preferences.Default.Get(KeyUsername, "");
        set => Preferences.Default.Set(KeyUsername, value ?? "");
    }

    public string Language
    {
        get => Preferences.Default.Get(KeyLang, "es");
        set => Preferences.Default.Set(KeyLang, value);
    }

    public string LastWarehouseId
    {
        get => Preferences.Default.Get(KeyWarehouseId, "");
        set => Preferences.Default.Set(KeyWarehouseId, value ?? "");
    }

    public bool HasHostConfigured =>
        !string.IsNullOrWhiteSpace(HostIp) && HostPort is > 0 and < 65536;

    /// <summary>Tras Salir, el siguiente login no entra solo (terminal compartido).</summary>
    public bool SkipAutoLoginOnce { get; set; }

    public async Task SetPasswordAsync(string? password)
    {
        if (string.IsNullOrEmpty(password))
            SecureStorage.Default.Remove(SecurePasswordKey);
        else
            await SecureStorage.Default.SetAsync(SecurePasswordKey, password);
    }

    public async Task<string?> GetPasswordAsync()
    {
        try { return await SecureStorage.Default.GetAsync(SecurePasswordKey); }
        catch { return null; }
    }

    public void ClearSession()
    {
        Token = null;
        RefreshToken = null;
        UserId = "";
        DisplayName = "";
        // Shared handhelds: Salir must drop the stored password so OnAppearing cannot auto-login.
        try { SecureStorage.Default.Remove(SecurePasswordKey); }
        catch { /* best-effort */ }
    }

    public void ApplyHost(string ip, int port)
    {
        HostIp = ip;
        HostPort = port;
    }

    private async Task LoadSecureAsync()
    {
        var token = await ReadSecureOrMigrateAsync(SecureTokenKey, KeyToken).ConfigureAwait(false);
        var refresh = await ReadSecureOrMigrateAsync(SecureRefreshKey, KeyRefresh).ConfigureAwait(false);
        lock (_secureGate)
        {
            if (!_tokenWritten)
                _token = token;
            if (!_refreshWritten)
                _refreshToken = refresh;
        }
    }

    private static async Task<string?> ReadSecureOrMigrateAsync(string secureKey, string legacyPrefKey)
    {
        try
        {
            var secure = await SecureStorage.Default.GetAsync(secureKey).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(secure))
                return secure;
        }
        catch { /* fall through */ }

        var legacy = Preferences.Default.Get<string?>(legacyPrefKey, null);
        if (!string.IsNullOrEmpty(legacy))
        {
            try
            {
                await SecureStorage.Default.SetAsync(secureKey, legacy).ConfigureAwait(false);
                Preferences.Default.Remove(legacyPrefKey);
            }
            catch { /* keep legacy readable once */ }
            return legacy;
        }

        return null;
    }

    private static async Task PersistSecureAsync(string secureKey, string legacyPrefKey, string? value)
    {
        try
        {
            Preferences.Default.Remove(legacyPrefKey);
            if (string.IsNullOrEmpty(value))
                SecureStorage.Default.Remove(secureKey);
            else
                await SecureStorage.Default.SetAsync(secureKey, value).ConfigureAwait(false);
        }
        catch
        {
            // Fire-and-forget: no GetResult en el hilo de UI. La sesión sigue en memoria.
        }
    }
}
