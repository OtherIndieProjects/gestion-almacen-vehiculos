using GestionAlmacenVehiculos.Mobile.Services;
using GestionAlmacenVehiculos.Shared.Catalog;

namespace GestionAlmacenVehiculos.Mobile.Pages;

/// <summary>Importa catalog.json exportado desde el PC (operarios sin almacenes vacíos).</summary>
public sealed class CatalogImportPage : ContentPage
{
    private readonly AppCatalogStore _catalog;
    private readonly LocService _loc;
    private bool _busy;
    private readonly Editor _json = new()
    {
        Placeholder = "{ \"warehouseIds\": [...], \"materialIds\": [...] }",
        AutoSize = EditorAutoSizeOption.TextChanges,
        HeightRequest = 220,
        FontFamily = "monospace",
    };
    private readonly Label _status = new() { FontSize = 13, TextColor = Color.FromArgb("#5C6B73") };
    private readonly Button _importBtn = new() { Text = "Importar JSON", BackgroundColor = Color.FromArgb("#0F766E") };
    private readonly Button _pickBtn = new() { Text = "Abrir archivo…", BackgroundColor = Color.FromArgb("#64748B") };

    public CatalogImportPage(AppCatalogStore catalog, LocService loc)
    {
        _catalog = catalog;
        _loc = loc;
        Title = "Catálogo";
        _importBtn.Clicked += async (_, _) => await ImportPastedAsync();
        _pickBtn.Clicked += async (_, _) => await ImportFileAsync();

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16,
                Spacing = 12,
                Children =
                {
                    new Label
                    {
                        Text = "Pega el JSON exportado desde el PC (Catálogo → Exportar) o abre el archivo catalog.json.",
                        LineBreakMode = LineBreakMode.WordWrap,
                    },
                    _json,
                    _pickBtn,
                    _importBtn,
                    _status,
                }
            }
        };

        Appearing += (_, _) =>
        {
            var snap = _catalog.Snapshot();
            _status.Text = _catalog.IsEmpty
                ? "Catálogo vacío: el operario no verá campas hasta importar."
                : $"Actual: {snap.WarehouseIds.Count} campas, {snap.MaterialIds.Count} materiales.";
        };
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _importBtn.IsEnabled = !busy;
        _pickBtn.IsEnabled = !busy;
        _json.IsEnabled = !busy;
    }

    private async Task<bool> ConfirmOverwriteAsync() =>
        await DisplayAlert(_loc["Confirm"], _loc["CatalogImportConfirm"], _loc["Yes"], _loc["No"]);

    private async Task ImportPastedAsync()
    {
        if (_busy) return;
        string? alert = null;
        SetBusy(true);
        try
        {
            if (!await ConfirmOverwriteAsync()) return;
            var snap = _catalog.ImportJson(_json.Text ?? "");
            _status.Text = $"Importado: {snap.WarehouseIds.Count} campas, {snap.MaterialIds.Count} materiales.";
            alert = _loc["CatalogImportOk"];
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
            alert = ex.Message;
        }
        finally
        {
            SetBusy(false);
        }

        if (alert is not null)
            await DisplayAlert("Catálogo", alert, "OK");
    }

    private async Task ImportFileAsync()
    {
        if (_busy) return;
        string? alert = null;
        SetBusy(true);
        try
        {
            var result = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "catalog.json",
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    { DevicePlatform.Android, new[] { "application/json", "text/plain", "*/*" } },
                    { DevicePlatform.WinUI, new[] { ".json" } },
                }),
            });
            if (result is null) return;
            await using var stream = await result.OpenReadAsync();
            using var reader = new StreamReader(stream);
            var json = await reader.ReadToEndAsync();
            _json.Text = json;
            if (!await ConfirmOverwriteAsync()) return;
            var snap = _catalog.ImportJson(json);
            _status.Text = $"Importado: {snap.WarehouseIds.Count} campas, {snap.MaterialIds.Count} materiales.";
            alert = _loc["CatalogImportOk"];
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
            alert = ex.Message;
        }
        finally
        {
            SetBusy(false);
        }

        if (alert is not null)
            await DisplayAlert("Catálogo", alert, "OK");
    }
}
