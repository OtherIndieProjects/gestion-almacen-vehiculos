using GestionAlmacenVehiculos.Mobile.Services;
using GestionAlmacenVehiculos.Shared.Branding;
using GestionAlmacenVehiculos.Shared.Dtos;
using GestionAlmacenVehiculos.Shared.Logi;

namespace GestionAlmacenVehiculos.Mobile.Pages;

public class MainPage : ContentPage
{
    private readonly AppSettings _settings;
    private readonly LocService _loc;
    private readonly ApiClient _api;
    private readonly BrandService _brand;
    private readonly IServiceProvider _services;
    private readonly Image _logo = new() { HeightRequest = 48, Aspect = Aspect.AspectFit, IsVisible = false };
    private readonly Picker _warehousePicker = new();
    private readonly Label _limits = new() { TextColor = Color.FromArgb("#5C6B73"), FontSize = 13 };
    private readonly Label _block = new() { TextColor = Color.FromArgb("#B45309"), FontAttributes = FontAttributes.Bold };
    private readonly Label _whLabel = new();
    private readonly Label _modelLabel = new();
    private readonly Label _binLabel = new();
    private readonly Label _colorLabel = new();
    private readonly Label _rowLabel = new();
    private readonly Label _posLabel = new();
    private readonly Label _gpsLabel = new() { VerticalOptions = LayoutOptions.Center };
    private readonly Label _onlineHint = new() { TextColor = Color.FromArgb("#5C6B73"), FontSize = 12 };
    private readonly Label _titleLabel = new() { FontSize = 28, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F766E") };
    private readonly Label _tagLabel = new() { TextColor = Color.FromArgb("#5C6B73") };
    private readonly Label _brandSection = new() { FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F766E"), IsVisible = false };
    private readonly Entry _brandName = new() { Placeholder = "Vehicle", IsVisible = false };
    private readonly Button _pickLogoBtn = new() { BackgroundColor = Color.FromArgb("#334155"), IsVisible = false };
    private readonly Button _saveBrandBtn = new() { IsVisible = false };
    private readonly Button _resetBrandBtn = new() { BackgroundColor = Color.FromArgb("#64748B"), IsVisible = false };
    private readonly Entry _model = new() { Keyboard = Keyboard.Text, Placeholder = "Joy07", ReturnType = ReturnType.Next };
    private readonly Entry _bin = new() { Keyboard = Keyboard.Text, ReturnType = ReturnType.Next };
    private readonly Entry _color = new() { Keyboard = Keyboard.Text, ReturnType = ReturnType.Next };
    private readonly Entry _row = new() { Keyboard = Keyboard.Numeric, ReturnType = ReturnType.Next };
    private readonly Entry _pos = new() { Keyboard = Keyboard.Numeric, ReturnType = ReturnType.Go };
    private readonly Switch _gps = new() { IsToggled = true };
    private readonly Label _status = new();
    private readonly Label _historyTitle = new() { FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F766E") };
    private readonly Label _historyBox = new() { FontSize = 12, TextColor = Color.FromArgb("#334155") };
    private readonly Button _sendBtn = new();
    private readonly Button _unparkBtn = new() { BackgroundColor = Color.FromArgb("#B45309") };
    private readonly Button _moveBtn = new() { BackgroundColor = Color.FromArgb("#1D4ED8") };
    private readonly Button _scanBtn = new() { BackgroundColor = Color.FromArgb("#334155") };
    private readonly Button _catalogBtn = new() { Text = "Catálogo", BackgroundColor = Color.FromArgb("#0369A1") };
    private readonly Button _chatBtn = new() { Text = "Chat", BackgroundColor = Color.FromArgb("#0F766E") };
    private readonly Button _logoutBtn = new() { BackgroundColor = Color.FromArgb("#64748B") };
    private readonly Button _langBtn = new() { BackgroundColor = Colors.Transparent, TextColor = Color.FromArgb("#0F766E") };
    private List<WarehouseDto> _warehouses = [];
    private string? _pendingLogoPath;
    private bool _busy;

    public MainPage(AppSettings settings, LocService loc, ApiClient api, BrandService brand, IServiceProvider services)
    {
        _settings = settings;
        _loc = loc;
        _api = api;
        _brand = brand;
        _services = services;

        _warehousePicker.SelectedIndexChanged += (_, _) =>
        {
            UpdateLimits();
            if (_warehousePicker.SelectedIndex >= 0 && _warehousePicker.SelectedIndex < _warehouses.Count)
                _settings.LastWarehouseId = _warehouses[_warehousePicker.SelectedIndex].Id.ToString("D");
        };

        _model.Completed += (_, _) => _bin.Focus();
        _bin.Completed += (_, _) => _color.Focus();
        _color.Completed += (_, _) => _row.Focus();
        _row.Completed += (_, _) => _pos.Focus();
        _pos.Completed += async (_, _) => await SendAsync();

        _sendBtn.Clicked += async (_, _) => await SendAsync();
        _unparkBtn.Clicked += async (_, _) => await UnparkAsync();
        _moveBtn.Clicked += async (_, _) => await MoveAsync();
        _scanBtn.Clicked += async (_, _) => await ScanBinAsync();
        _catalogBtn.Clicked += async (_, _) =>
            await Navigation.PushAsync(_services.GetRequiredService<CatalogImportPage>());
        _chatBtn.Clicked += async (_, _) =>
        {
            if (!_api.CanChatRead) return;
            await Navigation.PushAsync(_services.GetRequiredService<ChatPage>());
        };
        _logoutBtn.Clicked += async (_, _) => await LogoutAsync();
        _langBtn.Clicked += async (_, _) =>
        {
            _loc.Toggle();
            ApplyLang();
            await ReloadWarehousesAsync();
            await ReloadHistoryAsync();
        };
        _pickLogoBtn.Clicked += async (_, _) => await PickLogoAsync();
        _saveBrandBtn.Clicked += (_, _) => SaveBrand();
        _resetBrandBtn.Clicked += async (_, _) => await ResetBrandAsync();

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 24,
                Spacing = 12,
                Children =
                {
                    _logo,
                    _titleLabel,
                    _tagLabel,
                    _langBtn,
                    _brandSection,
                    _brandName,
                    _pickLogoBtn,
                    _saveBrandBtn,
                    _resetBrandBtn,
                    _block,
                    _whLabel,
                    _warehousePicker,
                    _limits,
                    _modelLabel,
                    _model,
                    _binLabel,
                    _bin,
                    _colorLabel,
                    _color,
                    _rowLabel,
                    _row,
                    _posLabel,
                    _pos,
                    new HorizontalStackLayout
                    {
                        Spacing = 10,
                        Children = { _gps, _gpsLabel }
                    },
                    new HorizontalStackLayout
                    {
                        Spacing = 8,
                        Children = { _sendBtn, _unparkBtn },
                    },
                    new HorizontalStackLayout
                    {
                        Spacing = 8,
                        Children = { _moveBtn, _scanBtn },
                    },
                    _catalogBtn,
                    _chatBtn,
                    _logoutBtn,
                    _status,
                    _onlineHint,
                    _historyTitle,
                    _historyBox,
                }
            }
        };
        ApplyLang();
    }

    private void ApplyLang()
    {
        _brand.Reload();
        var p = _brand.Profile;
        var accent = Color.FromArgb("#0F766E");
        try { if (!string.IsNullOrWhiteSpace(p.Accent)) accent = Color.FromArgb(p.Accent); } catch { /* keep */ }

        _titleLabel.Text = string.IsNullOrWhiteSpace(p.BrandDisplay) ? p.ProductName : p.BrandDisplay;
        _titleLabel.TextColor = accent;
        _tagLabel.Text = p.Tagline;
        _sendBtn.Text = _loc["Send"];
        _sendBtn.IsEnabled = !_busy && _api.CanPark;
        _sendBtn.BackgroundColor = accent;
        _unparkBtn.Text = _loc["Unpark"];
        _unparkBtn.IsEnabled = !_busy && _api.CanPark;
        _moveBtn.Text = _loc["Move"];
        _moveBtn.IsEnabled = !_busy && _api.CanPark;
        _scanBtn.Text = _loc["Scan"];
        _scanBtn.IsEnabled = !_busy;
        _chatBtn.Text = "Chat";
        _chatBtn.BackgroundColor = accent;
        _chatBtn.IsVisible = _api.CanChatRead;
        _chatBtn.IsEnabled = _api.CanChatRead && !_busy;
        _logoutBtn.Text = _loc["Logout"];
        _langBtn.Text = _loc["Language"];
        _langBtn.TextColor = accent;
        _historyTitle.TextColor = accent;
        _whLabel.Text = _loc["Warehouse"];
        _modelLabel.Text = _loc["Model"];
        _binLabel.Text = _loc["Bin"];
        _colorLabel.Text = _loc["Color"];
        _rowLabel.Text = _loc["Row"];
        _posLabel.Text = _loc["Position"];
        _gpsLabel.Text = _loc["GpsOn"];
        _onlineHint.Text = _loc["OnlineHint"];
        _historyTitle.Text = _loc["History"];
        _brandSection.Text = _loc["BrandSection"];
        _brandSection.TextColor = accent;
        _brandName.Placeholder = _loc["BrandProduct"];
        _brandName.Text = p.ProductName;
        _pickLogoBtn.Text = _loc["BrandPickLogo"];
        _saveBrandBtn.Text = _loc["BrandSave"];
        _saveBrandBtn.BackgroundColor = accent;
        _resetBrandBtn.Text = _loc["BrandReset"];
        _block.Text = _loc["FieldPcOnly"];
        if (_warehouses.Count == 0)
            _block.Text = _loc["NoWarehouses"];
        Title = $"{p.ProductName} · {_settings.DisplayName}";

        var logo = _pendingLogoPath ?? _brand.LogoPath;
        if (!string.IsNullOrWhiteSpace(logo) && File.Exists(logo))
        {
            _logo.Source = ImageSource.FromFile(logo);
            _logo.IsVisible = true;
        }
        else
        {
            _logo.Source = null;
            _logo.IsVisible = false;
        }

        ApplyBrandVisibility();
        UpdateLimits();
    }

    private void ApplyBrandVisibility()
    {
        var allow = _api.CanManageBrand;
        _brandSection.IsVisible = allow;
        _brandName.IsVisible = allow;
        _pickLogoBtn.IsVisible = allow;
        _saveBrandBtn.IsVisible = allow;
        _resetBrandBtn.IsVisible = allow;
    }

    private async Task PickLogoAsync()
    {
        if (!_api.CanManageBrand) return;
        try
        {
            var result = await MediaPicker.Default.PickPhotoAsync();
            if (result is null) return;
            _pendingLogoPath = result.FullPath;
            ApplyLang();
        }
        catch (Exception ex)
        {
            _status.TextColor = Color.FromArgb("#B91C1C");
            _status.Text = _loc.FormatError(ex);
        }
    }

    private void SaveBrand()
    {
        if (!_api.CanManageBrand) return;
        var name = (_brandName.Text ?? "").Trim();
        if (name.Length < 1) name = BrandDefaults.ProductName;
        var profile = _brand.Profile.Clone();
        profile.ProductName = name;
        profile.BrandDisplay = name.ToUpperInvariant();
        profile.AppTitle = name;
        profile.Tagline = string.IsNullOrWhiteSpace(profile.Tagline)
            ? BrandDefaults.TaglineMobile
            : profile.Tagline;
        try
        {
            _brand.Save(profile, _pendingLogoPath);
            _pendingLogoPath = null;
            ApplyLang();
            _status.TextColor = Color.FromArgb("#15803D");
            _status.Text = _loc["BrandSaved"];
        }
        catch (Exception ex)
        {
            _status.TextColor = Color.FromArgb("#B91C1C");
            _status.Text = _loc.FormatError(ex);
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _chatBtn.IsVisible = _api.CanChatRead;
        _chatBtn.IsEnabled = _api.CanChatRead && !_busy;
        if (_api.IsAuthenticated && _api.CanChatRead)
            await _api.StartChatSessionAsync();
        await ReloadWarehousesAsync();
        await ReloadHistoryAsync();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _sendBtn.IsEnabled = !busy && _api.CanPark;
        _unparkBtn.IsEnabled = !busy && _api.CanPark;
        _moveBtn.IsEnabled = !busy && _api.CanPark;
        _scanBtn.IsEnabled = !busy;
        _model.IsEnabled = !busy;
        _bin.IsEnabled = !busy;
        _color.IsEnabled = !busy;
        _row.IsEnabled = !busy;
        _pos.IsEnabled = !busy;
        _gps.IsEnabled = !busy;
        _catalogBtn.IsEnabled = !busy;
        _chatBtn.IsEnabled = !busy && _api.CanChatRead;
        _logoutBtn.IsEnabled = !busy;
        _langBtn.IsEnabled = !busy;
        _warehousePicker.IsEnabled = !busy && _warehouses.Count > 0 && _api.CanReadStock;
        var brand = !busy && _api.CanManageBrand;
        _pickLogoBtn.IsEnabled = brand;
        _saveBrandBtn.IsEnabled = brand;
        _resetBrandBtn.IsEnabled = brand;
        _brandName.IsEnabled = brand;
    }

    private async Task LogoutAsync()
    {
        if (_busy) return;
        SetBusy(true);
        try
        {
            var yes = await DisplayAlert(_loc["Confirm"], _loc["LogoutConfirm"], _loc["Yes"], _loc["No"]);
            if (!yes) return;
            await _api.LogoutAsync();
            Application.Current!.MainPage = new NavigationPage(_services.GetRequiredService<LoginPage>());
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ResetBrandAsync()
    {
        if (_busy || !_api.CanManageBrand) return;
        SetBusy(true);
        try
        {
            var yes = await DisplayAlert(_loc["Confirm"], _loc["BrandResetConfirm"], _loc["Yes"], _loc["No"]);
            if (!yes) return;
            _pendingLogoPath = null;
            _brand.ResetToVehicle();
            ApplyLang();
            _status.TextColor = Color.FromArgb("#15803D");
            _status.Text = _loc["BrandSaved"];
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ReloadWarehousesAsync()
    {
        try
        {
            if (!_api.ClaimsKnown || !_api.CanReadStock)
            {
                _warehouses = [];
                _warehousePicker.Items.Clear();
                _warehousePicker.IsEnabled = false;
                _block.Text = _loc["NeedStockRead"];
                _block.IsVisible = true;
                UpdateLimits();
                return;
            }

            _warehouses = await _api.GetWarehousesAsync();
            _warehousePicker.Items.Clear();
            foreach (var w in _warehouses)
                _warehousePicker.Items.Add($"{w.Name} ({w.Rows}×{w.Columns})");

            if (_warehouses.Count == 0)
            {
                _block.Text = _loc["NoWarehouses"];
                _block.IsVisible = true;
                _warehousePicker.IsEnabled = false;
            }
            else
            {
                _block.Text = _loc["FieldPcOnly"];
                _block.IsVisible = true;
                _warehousePicker.IsEnabled = !_busy;
                var idx = _warehouses.FindIndex(w => w.Id.ToString("D") == _settings.LastWarehouseId);
                _warehousePicker.SelectedIndex = idx >= 0 ? idx : 0;
            }
            UpdateLimits();
        }
        catch (Exception ex)
        {
            _status.Text = _loc.FormatError(ex);
        }
    }

    private async Task ReloadHistoryAsync()
    {
        try
        {
            if (!_api.ClaimsKnown || !_api.CanReadStock)
            {
                _historyBox.Text = _loc["NeedStockRead"];
                return;
            }

            var rows = await _api.GetHistoryAsync(null, 8);
            if (rows.Count == 0)
            {
                _historyBox.Text = "—";
                return;
            }

            _historyBox.Text = string.Join("\n", rows.Select(r =>
            {
                var color = string.IsNullOrWhiteSpace(r.Color) ? "" : $" · {r.Color}";
                var when = TimestampText.FormatLocal(r.CreatedAtUtc);
                var head = string.IsNullOrEmpty(when) ? "" : when + "  ";
                return $"{head}{r.Model}  BIN {r.Bin}{color}  {r.Row}/{r.Position}";
            }));
        }
        catch
        {
            _historyBox.Text = "—";
        }
    }

    private void UpdateLimits()
    {
        if (_warehousePicker.SelectedIndex < 0 || _warehousePicker.SelectedIndex >= _warehouses.Count)
        {
            _limits.Text = "";
            return;
        }
        var w = _warehouses[_warehousePicker.SelectedIndex];
        _limits.Text = $"{_loc["Limits"]}: {_loc["Row"]} 1–{w.Rows} · {_loc["Position"]} 1–{w.Columns}";
    }

    private async Task SendAsync()
    {
        if (_busy) return;
        try
        {
            if (!_api.ClaimsKnown || !_api.CanPark)
            {
                _status.TextColor = Color.FromArgb("#B45309");
                _status.Text = _loc["NeedPermission"];
                return;
            }

            if (_warehouses.Count == 0)
            {
                _status.Text = _loc["NoWarehouses"];
                return;
            }
            if (_warehousePicker.SelectedIndex < 0)
            {
                _status.Text = _loc["Warehouse"];
                return;
            }

            var wh = _warehouses[_warehousePicker.SelectedIndex];
            var model = _model.Text?.Trim() ?? "";
            if (model.Length < 1)
            {
                _status.Text = _loc["NeedModel"];
                return;
            }

            var bin = _bin.Text?.Trim() ?? "";
            if (bin.Length < 4)
            {
                _status.Text = _loc["BinMin4"];
                return;
            }
            if (!int.TryParse(_row.Text, out var row) || !int.TryParse(_pos.Text, out var pos) || row < 1 || pos < 1)
            {
                _status.Text = _loc["SlotInvalid"];
                return;
            }
            if (wh.Rows > 0 && (row > wh.Rows || pos > wh.Columns))
            {
                _status.Text = _limits.Text;
                return;
            }

            SetBusy(true);
            var yes = await DisplayAlert(
                _loc["Confirm"],
                string.Format(_loc["ParkConfirm"], model, bin, row, pos, wh.Name),
                _loc["Yes"],
                _loc["No"]);
            if (!yes) return;
            _status.Text = _loc["Busy"];

            double? lat = null, lng = null;
            if (_gps.IsToggled)
            {
                try
                {
                    var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
                    if (status != PermissionStatus.Granted)
                        status = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
                    if (status == PermissionStatus.Granted)
                    {
                        var loc = await Geolocation.Default.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(8)));
                        if (loc is not null) { lat = loc.Latitude; lng = loc.Longitude; }
                    }
                }
                catch { /* send without GPS */ }
            }

            await _api.SendVehicleAsync(new VehicleUpdateRequest
            {
                WarehouseId = wh.Id,
                Model = model,
                Bin = bin,
                Color = string.IsNullOrWhiteSpace(_color.Text) ? null : _color.Text.Trim(),
                Row = row,
                Position = pos,
                Latitude = lat,
                Longitude = lng
            });
            _settings.LastWarehouseId = wh.Id.ToString("D");
            _status.TextColor = Color.FromArgb("#15803D");
            _status.Text = _loc["Success"];
            _bin.Text = "";
            _row.Text = "";
            _pos.Text = "";
            await ReloadHistoryAsync();
            _bin.Focus();
            try { Vibration.Default.Vibrate(TimeSpan.FromMilliseconds(40)); } catch { /* optional */ }
        }
        catch (Exception ex)
        {
            _status.TextColor = Color.FromArgb("#B91C1C");
            _status.Text = _loc.FormatError(ex);
            if (string.Equals(ex.Message, "permission_denied", StringComparison.OrdinalIgnoreCase))
            {
                _block.Text = _loc["FieldPcOnly"];
                _block.IsVisible = true;
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task UnparkAsync()
    {
        if (_busy) return;
        try
        {
            if (!_api.ClaimsKnown || !_api.CanPark)
            {
                _status.TextColor = Color.FromArgb("#B45309");
                _status.Text = _loc["NeedPermission"];
                return;
            }
            if (!TryReadSlot(out var wh, out var row, out var pos))
                return;

            SetBusy(true);
            var bin = _bin.Text?.Trim() ?? "";
            var binPart = bin.Length > 0 ? $" ({bin})" : "";
            var yes = await DisplayAlert(
                _loc["Confirm"],
                string.Format(_loc["UnparkConfirm"], row, pos, binPart),
                _loc["Yes"],
                _loc["No"]);
            if (!yes) return;
            _status.Text = _loc["Busy"];
            await _api.UnparkAsync(wh.Id, row, pos);
            _status.TextColor = Color.FromArgb("#15803D");
            _status.Text = _loc["UnparkOk"];
            await ReloadHistoryAsync();
        }
        catch (Exception ex)
        {
            _status.TextColor = Color.FromArgb("#B91C1C");
            _status.Text = _loc.FormatError(ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task MoveAsync()
    {
        if (_busy) return;
        try
        {
            if (!_api.ClaimsKnown || !_api.CanPark)
            {
                _status.TextColor = Color.FromArgb("#B45309");
                _status.Text = _loc["NeedPermission"];
                return;
            }
            if (!TryReadSlot(out var wh, out var row, out var pos))
                return;

            var rowText = await DisplayPromptAsync(_loc["Move"], _loc["MovePromptRow"], _loc["Yes"], _loc["No"], keyboard: Keyboard.Numeric);
            if (string.IsNullOrWhiteSpace(rowText)) return;
            var posText = await DisplayPromptAsync(_loc["Move"], _loc["MovePromptPos"], _loc["Yes"], _loc["No"], keyboard: Keyboard.Numeric);
            if (string.IsNullOrWhiteSpace(posText)) return;
            if (!int.TryParse(rowText, out var toRow) || !int.TryParse(posText, out var toPos) || toRow < 1 || toPos < 1)
            {
                _status.Text = _loc["SlotInvalid"];
                return;
            }
            if (wh.Rows > 0 && (toRow > wh.Rows || toPos > wh.Columns))
            {
                _status.Text = _limits.Text;
                return;
            }

            SetBusy(true);
            _status.Text = _loc["Busy"];
            await _api.MoveAsync(wh.Id, row, pos, toRow, toPos);
            _status.TextColor = Color.FromArgb("#15803D");
            _status.Text = _loc["MoveOk"];
            _row.Text = toRow.ToString();
            _pos.Text = toPos.ToString();
            await ReloadHistoryAsync();
        }
        catch (Exception ex)
        {
            _status.TextColor = Color.FromArgb("#B91C1C");
            _status.Text = _loc.FormatError(ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ScanBinAsync()
    {
        if (_busy) return;
        try
        {
            var cam = await Permissions.RequestAsync<Permissions.Camera>();
            if (cam != PermissionStatus.Granted)
            {
                _status.Text = _loc["ScanNoCamera"];
                return;
            }

            var page = new BinScanPage(_loc["Scan"], _loc["ScanHint"], _loc["ScanCancel"]);
            await Navigation.PushAsync(page);
            var code = await page.WaitResultAsync();
            if (string.IsNullOrWhiteSpace(code)) return;
            var bin = ParkingMapper.BinFromScan(code);
            if (string.IsNullOrWhiteSpace(bin))
            {
                _status.Text = _loc["BinMin4"];
                return;
            }

            _bin.Text = bin;
            _status.TextColor = Color.FromArgb("#15803D");
            _status.Text = _loc["ScanOk"];
        }
        catch (Exception ex)
        {
            _status.TextColor = Color.FromArgb("#B91C1C");
            _status.Text = _loc.FormatError(ex);
        }
    }

    private bool TryReadSlot(out WarehouseDto wh, out int row, out int pos)
    {
        wh = null!;
        row = 0;
        pos = 0;
        if (_warehouses.Count == 0 || _warehousePicker.SelectedIndex < 0 || _warehousePicker.SelectedIndex >= _warehouses.Count)
        {
            _status.Text = _loc["Warehouse"];
            return false;
        }

        wh = _warehouses[_warehousePicker.SelectedIndex];
        if (!int.TryParse(_row.Text, out row) || !int.TryParse(_pos.Text, out pos) || row < 1 || pos < 1)
        {
            _status.Text = _loc["SlotInvalid"];
            return false;
        }

        return true;
    }
}
