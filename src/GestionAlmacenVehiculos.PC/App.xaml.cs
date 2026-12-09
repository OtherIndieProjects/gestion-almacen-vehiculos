using System.Windows;
using System.Windows.Threading;
using GestionAlmacenVehiculos.PC.Localization;

namespace GestionAlmacenVehiculos.PC;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        base.OnStartup(e);
        Loc.Instance.Language = PcSettings.Load().Language;
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ShowFatal(e.Exception);
        e.Handled = true;
        Current?.Shutdown(1);
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
            ShowFatal(ex);
    }

    private static void ShowFatal(Exception ex)
    {
        try
        {
            MessageBox.Show(
                ex.GetBaseException().Message,
                "Gestion almacén vehículos",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch
        {
            // last resort: nothing else we can show
        }
    }
}
