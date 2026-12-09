using System.IO;
using System.Windows;
using System.Windows.Controls;
using GestionAlmacenVehiculos.PC.Localization;
using GestionAlmacenVehiculos.Shared.Catalog;
using GestionAlmacenVehiculos.Shared.Logi;

namespace GestionAlmacenVehiculos.PC;

internal sealed class AppCatalogDialog : Window
{
    private readonly List<CheckBox> _warehouseChecks = [];
    private readonly List<CheckBox> _materialChecks = [];
    private readonly AppCatalogStore _catalog;

    private AppCatalogDialog(
        AppCatalogStore catalog,
        IReadOnlyList<LogiWarehouseRow> warehouses,
        IReadOnlyList<LogiMaterialRow> materials)
    {
        _catalog = catalog;
        var L = Loc.Instance;
        Title = L["AppCatalog"];
        Width = 520;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;

        var root = new DockPanel { Margin = new Thickness(16) };
        Content = root;

        var hint = new TextBlock
        {
            Text = L["AppCatalogHint"],
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
        };
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var export = new Button { Content = "Exportar…", Margin = new Thickness(0, 0, 8, 0), MinWidth = 90 };
        export.Click += (_, _) => ExportCatalog();
        var import = new Button { Content = "Importar JSON", Margin = new Thickness(0, 0, 8, 0), MinWidth = 110 };
        import.Click += (_, _) => ImportCatalog();
        var cancel = new Button { Content = L["Cancel"], Margin = new Thickness(0, 0, 8, 0), MinWidth = 90 };
        cancel.Click += (_, _) => { DialogResult = false; Close(); };
        var save = new Button { Content = L["SaveSettings"], MinWidth = 90, IsDefault = true };
        save.Click += (_, _) =>
        {
            _catalog.SetWarehouses(_warehouseChecks.Where(c => c.IsChecked == true).Select(c => (Guid)c.Tag!));
            _catalog.SetMaterials(_materialChecks.Where(c => c.IsChecked == true).Select(c => (Guid)c.Tag!));
            DialogResult = true;
            Close();
        };
        buttons.Children.Add(export);
        buttons.Children.Add(import);
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = L["AppCatalogWarehouses"],
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6),
        });

        var snap = catalog.Snapshot();
        var whSelected = snap.WarehouseIds.ToHashSet();
        foreach (var wh in warehouses)
        {
            var box = new CheckBox
            {
                Content = $"{wh.Code} — {wh.Name}",
                IsChecked = whSelected.Contains(wh.Id),
                Margin = new Thickness(0, 2, 0, 2),
                Tag = wh.Id,
            };
            _warehouseChecks.Add(box);
            stack.Children.Add(box);
        }

        stack.Children.Add(new TextBlock
        {
            Text = L["AppCatalogMaterials"],
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 16, 0, 6),
        });

        var matSelected = snap.MaterialIds.ToHashSet();
        foreach (var m in materials)
        {
            var label = string.IsNullOrWhiteSpace(m.DisplayName) ? m.Code : $"{m.Code} — {m.DisplayName}";
            var box = new CheckBox
            {
                Content = label,
                IsChecked = matSelected.Contains(m.Id),
                Margin = new Thickness(0, 2, 0, 2),
                Tag = m.Id,
            };
            _materialChecks.Add(box);
            stack.Children.Add(box);
        }

        scroll.Content = stack;
        root.Children.Add(scroll);
    }

    private void ExportCatalog()
    {
        _catalog.SetWarehouses(_warehouseChecks.Where(c => c.IsChecked == true).Select(c => (Guid)c.Tag!));
        _catalog.SetMaterials(_materialChecks.Where(c => c.IsChecked == true).Select(c => (Guid)c.Tag!));

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar catálogo de app",
            Filter = "JSON (*.json)|*.json|Todos (*.*)|*.*",
            FileName = "catalog.json",
            AddExtension = true,
            DefaultExt = ".json",
        };
        if (dlg.ShowDialog(this) != true) return;
        File.WriteAllText(dlg.FileName, _catalog.ExportJson());
        Clipboard.SetText(_catalog.ExportJson());
        MessageBox.Show(
            this,
            $"Exportado a:\n{dlg.FileName}\n\nTambién copiado al portapapeles para pegarlo en el móvil.",
            Title,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void ImportCatalog()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importar catálogo de app",
            Filter = "JSON (*.json)|*.json|Todos (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var json = File.ReadAllText(dlg.FileName);
            var snap = _catalog.ImportJson(json);
            var wh = snap.WarehouseIds.ToHashSet();
            var mat = snap.MaterialIds.ToHashSet();
            foreach (var box in _warehouseChecks)
                box.IsChecked = wh.Contains((Guid)box.Tag!);
            foreach (var box in _materialChecks)
                box.IsChecked = mat.Contains((Guid)box.Tag!);
            MessageBox.Show(
                this,
                $"Importado: {snap.WarehouseIds.Count} campas, {snap.MaterialIds.Count} materiales.",
                Title,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.Instance.FormatError(ex), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public static async Task<bool?> ShowAsync(
        Window owner,
        LogiClient client,
        AppCatalogStore catalog,
        string warehouseSiteKind,
        CancellationToken ct = default)
    {
        var warehouses = (await client.ListWarehousesAsync(warehouseSiteKind, ct))
            .Where(w =>
                string.Equals(warehouseSiteKind, "Campa", StringComparison.OrdinalIgnoreCase)
                    ? ParkingMapper.IsOperationalCampa(w)
                    : w.IsActive
                      && string.Equals(w.SiteKind, warehouseSiteKind, StringComparison.OrdinalIgnoreCase)
                      && (string.IsNullOrWhiteSpace(w.LifecycleStatus)
                          || string.Equals(w.LifecycleStatus, "Active", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(w => w.Code)
            .ToList();
        var materials = (await client.ListMaterialsAsync(ct))
            .Where(m => m.IsActive)
            .OrderBy(m => m.Code)
            .ToList();
        var dlg = new AppCatalogDialog(catalog, warehouses, materials) { Owner = owner };
        return dlg.ShowDialog();
    }
}
