using System.Windows;
using System.Windows.Controls;
using GestionAlmacenVehiculos.PC.Localization;
using GestionAlmacenVehiculos.Shared.Dtos;
using GestionAlmacenVehiculos.Shared.Logi;

namespace GestionAlmacenVehiculos.PC;

internal sealed class OrphansDialog : Window
{
    private OrphansDialog(IReadOnlyList<CampaOrphanDto> orphans, string reconcileText)
    {
        var L = Loc.Instance;
        Title = L["OrphansTitle"];
        Width = 560;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;

        var root = new DockPanel { Margin = new Thickness(16) };
        Content = root;

        var close = new Button { Content = L["Cancel"], MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);

        var head = new TextBlock
        {
            Text = reconcileText,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
        };
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        if (orphans.Count == 0)
        {
            root.Children.Add(new TextBlock
            {
                Text = L["OrphanEmpty"],
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        var list = new ListBox();
        foreach (var row in orphans)
        {
            var kind = row.Kind switch
            {
                "root" => L["OrphanRoot"],
                "qty" => L["OrphanQty"],
                "inactive" => L["OrphanInactive"],
                _ => row.Kind,
            };
            var slot = string.IsNullOrWhiteSpace(row.Slot) ? "" : $" · {row.Slot}";
            list.Items.Add($"{kind} · {row.WarehouseName}{slot} · {row.Detail}");
        }

        root.Children.Add(list);
    }

    public static async Task ShowAsync(Window owner, ParkingMapper mapper, LogiClient client, CancellationToken ct = default)
    {
        var L = Loc.Instance;
        var orphans = await mapper.FindOrphansAsync(ct);
        string reconcile;
        if (client.HasPermission(LogiPermissions.StockAdjust))
        {
            try
            {
                var rec = await client.ReconcileStockAsync(ct);
                reconcile = rec.IsConsistent
                    ? L["OrphanReconcileOk"]
                    : string.Format(L["OrphanReconcileDiff"], rec.Differences.Count);
            }
            catch (Exception ex)
            {
                reconcile = L.FormatError(ex);
            }
        }
        else
        {
            reconcile = L["OrphanReconcileSkipped"];
        }

        var dlg = new OrphansDialog(orphans, reconcile) { Owner = owner };
        dlg.ShowDialog();
    }
}
