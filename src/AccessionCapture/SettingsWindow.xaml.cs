using System.Diagnostics;
using System.IO;
using System.Windows;
using AccessionCapture.Camera;
using AccessionCapture.Core;
using Microsoft.Win32;

namespace AccessionCapture;

public partial class SettingsWindow : Window
{
    private readonly Spool _spool;

    public SettingsWindow(Spool spool)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height; // never taller than the screen: the middle scrolls instead
        _spool = spool;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var s = App.Settings;
        SharePath.Text = s.SharePath;
        Endings.Text = string.Join(Environment.NewLine, AppSettings.CleanEndings(s.Endings));
        ReadQr.IsChecked = s.ReadQrFromCamera;
        ZebraOn.IsChecked = s.ZebraFeedback;
        if (s.ZebraFeedback) ZebraNote.Text = "Zebra scanner: " + Zebra.ZebraLink.Instance.Status;
        ModeSystem.IsChecked = s.Appearance == "system";
        ModeLight.IsChecked = s.Appearance == "light";
        ModeDark.IsChecked = s.Appearance == "dark";
        AboutText.Text = $"Version {typeof(App).Assembly.GetName().Version?.ToString(3)} · {_spool.PendingCount} waiting in the spool · data in {App.Paths.Root}";

        try
        {
            var cams = await CameraService.ListAsync();
            Cameras.ItemsSource = cams;
            var current = CameraService.Choose(cams, s.CameraId, s.CameraName);
            Cameras.SelectedItem = current;
            CameraNote.Text = cams.Count == 0 ? "No camera found."
                : current == null ? $"{s.CameraName} is not connected. Choose it again when it is back, or choose another."
                : "The largest resolution the camera offers is used.";
        }
        catch (Exception ex)
        {
            CameraNote.Text = "Could not list cameras: " + ex.Message;
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Where to save pictures", InitialDirectory = SharePath.Text };
        if (dlg.ShowDialog(this) == true) SharePath.Text = dlg.FolderName;
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        var dir = SharePath.Text.Trim();
        ShareNote.Text = "Testing…";
        try
        {
            await Task.Run(() =>
            {
                if (!Directory.Exists(dir)) throw new IOException($"Cannot reach {dir}.");
                var probe = Path.Combine(dir, $"~ac_writetest_{Guid.NewGuid():N}.tmp");
                var bytes = new byte[4096];
                File.WriteAllBytes(probe, bytes);
                var len = new FileInfo(probe).Length;
                File.Delete(probe);
                if (len != bytes.Length) throw new IOException("The test file did not read back at the right size.");
            }).WaitAsync(TimeSpan.FromSeconds(20));
            ShareNote.Text = "OK: this PC can write to that folder and read the size back.";
            ShareNote.Foreground = (System.Windows.Media.Brush)FindResource("OkText");
        }
        catch (Exception ex)
        {
            ShareNote.Text = ex is TimeoutException ? "No answer from the share in 20 seconds." : "Not OK: " + ex.Message;
            ShareNote.Foreground = (System.Windows.Media.Brush)FindResource("BadText");
        }
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e) => Open(App.Paths.Logs);
    private void OpenSpool_Click(object sender, RoutedEventArgs e) => Open(App.Paths.Spool);

    private static void Open(string folder)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true }); }
        catch (Exception) { /* nothing to do */ }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var s = App.Settings;
        var path = SharePath.Text.Trim();
        if (path.Length == 0)
        {
            ShareNote.Text = "Enter the folder to save to.";
            ShareNote.Foreground = (System.Windows.Media.Brush)FindResource("BadText");
            return;
        }
        s.SharePath = path;
        if (Cameras.SelectedItem is CameraInfo cam) { s.CameraId = cam.Id; s.CameraName = cam.Name; } // nothing chosen: keep waiting for the saved camera
        s.Endings = [.. AppSettings.CleanEndings(Endings.Text.Split('\n'))];
        s.ReadQrFromCamera = ReadQr.IsChecked == true;
        var zebraWas = s.ZebraFeedback;
        s.ZebraFeedback = ZebraOn.IsChecked == true;
        s.Appearance = ModeDark.IsChecked == true ? "dark" : ModeLight.IsChecked == true ? "light" : "system";
        App.SaveSettings();
        Appearance.Apply(s.Appearance);
        if (s.ZebraFeedback != zebraWas) Zebra.ZebraLink.Instance.Apply();
        DialogResult = true;
    }

    private async void ZebraTest_Click(object sender, RoutedEventArgs e)
    {
        ZebraNote.Text = "Looking for the Zebra scanner…";
        var status = await Zebra.ZebraLink.Instance.TestAsync();
        ZebraNote.Text = "Zebra scanner: " + status
            + (status.StartsWith("Connected", StringComparison.Ordinal) ? ". It should beep twice and light green now." : ".");
    }
}
