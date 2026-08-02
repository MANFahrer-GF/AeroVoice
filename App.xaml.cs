using System.Threading;
using System.Windows;
using System.Windows.Threading;
using GsxVoice.Diagnostics;

namespace GsxVoice;

public partial class App : Application
{
    // Ein-Instanz-Sperre. Lief AeroVoice zweimal, las jede Instanz dasselbe
    // GSX-Menue vor -- die Stimme kam doppelt. Der Mutex bleibt fuer die
    // gesamte Laufzeit des Prozesses gehalten; die zweite Instanz findet ihn
    // besetzt vor und beendet sich sofort wieder.
    private Mutex? _instanceLock;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Global\ heisst: ueber alle Windows-Sitzungen hinweg eindeutig, nicht
        // nur in der eigenen. So faengt die Sperre auch den Fall, dass das
        // Programm versehentlich ein zweites Mal gestartet wird.
        _instanceLock = new Mutex(initiallyOwned: true,
            @"Global\AeroVoice.SingleInstance", out bool isFirst);

        if (!isFirst)
        {
            // Sprache noch schnell setzen, damit die Meldung passt.
            Ui.Texts.Use(Settings.AppSettings.Load().Language);

            MessageBox.Show(Ui.Texts.Get("alreadyRunning"),
                AppInfo.Product, MessageBoxButton.OK, MessageBoxImage.Information);

            _instanceLock = null;   // gehoert der ersten Instanz, hier nicht freigeben
            Shutdown();
            return;
        }

        AppLog.Start(AppInfo.Version);
        AppLog.Info("APP", $"{AppInfo.Product} {AppInfo.Version} starting.");

        // Sprache frueh setzen, damit die ganze Oberflaeche in der gewaehlten
        // Sprache erscheint (in Englisch kein Deutsch).
        var settings = Settings.AppSettings.Load();
        Ui.Texts.Use(settings.Language);

        // Ein unerwarteter Fehler soll das Programm nicht wortlos beenden.
        // Beim Fliegen ist ein verschwundenes Fenster das Schlimmste: man
        // merkt es erst, wenn man es braucht.
        DispatcherUnhandledException += OnUnhandled;

        var main = new MainWindow();
        MainWindow = main;
        main.Show();
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("APP", "Unhandled exception", e.Exception);

        MessageBox.Show(
            $"{e.Exception.Message}\n\n{Ui.Texts.Get("errorInLog")}\n{AppLog.CurrentFile}",
            AppInfo.Product, MessageBoxButton.OK, MessageBoxImage.Warning);

        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instanceLock?.ReleaseMutex();
        _instanceLock?.Dispose();
        base.OnExit(e);
    }
}
