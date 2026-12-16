using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using AccessionCapture.Core;

namespace AccessionCapture;

public partial class App : Application
{
    private Mutex? _single;

    public static AppPaths Paths { get; private set; } = null!;
    public static CaptureLog Log { get; private set; } = null!;
    public static AppSettings Settings { get; private set; } = null!;

    public static void SaveSettings() => SettingsStore.Save(Paths.SettingsFile, Settings);

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Paths = AppPaths.Default();
        Log = new CaptureLog(Paths.Logs);
        Settings = SettingsStore.Load(Paths.SettingsFile);

        if (e.Args.Contains("--selftest", StringComparer.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            var code = await SelfTest.RunAsync(e.Args);
            Shutdown(code);
            return;
        }

        // One copy only: two would fight over the camera and the spool.
        _single = new Mutex(true, @"Local\AccessionCapture.SingleInstance", out var first);
        if (!first)
        {
            MessageBox.Show("Accession Capture is already open.", "Accession Capture", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnUiError;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Write("CRASH", "", 0, a.ExceptionObject?.ToString() ?? "");
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Write("ERROR", "", 0, a.Exception.ToString()); a.SetObserved(); };

        Appearance.Apply(Settings.Appearance);
        Log.Write(LogEvents.Started, "", 0, $"version {typeof(App).Assembly.GetName().Version}; share {Settings.SharePath}");
        var w = new MainWindow();
        MainWindow = w;
        w.Closed += (_, _) => Shutdown(0);
        w.Show();
        if (Settings.ZebraFeedback) Zebra.ZebraLink.Instance.Apply();
    }

    private void OnUiError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Keep the station running; the spool holds every saved picture whatever happens here.
        Log.Write("ERROR", "", 0, e.Exception.ToString());
        (MainWindow as MainWindow)?.ShowUnexpected(e.Exception);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (Settings?.ZebraFeedback == true) Zebra.ZebraLink.Instance.Dispose();
        _single?.Dispose();
        base.OnExit(e);
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int pid);
}
