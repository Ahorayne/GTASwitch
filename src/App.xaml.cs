using System;
using System.Linq;
using System.Threading;
using System.Windows;

namespace GTASwitch;

public partial class App : Application
{
    static Mutex mutex;
    public static bool StartInTray { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        StartInTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        mutex = new Mutex(true, "GTASwitch_single_instance", out bool first);
        if (!first)
        {
            MessageBox.Show("GTA Switcher уже запущен (проверь значок в трее возле часов).", "GTA Switcher", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show(ex.Exception.Message, "GTA Switcher — ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };
        base.OnStartup(e);
    }
}
