using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AccessionCapture.Camera;
using AccessionCapture.Core;
using Frame = AccessionCapture.Camera.Frame;

namespace AccessionCapture;

public partial class MainWindow : Window
{
    private enum Kind { Info, Ok, Warn, Bad }

    private readonly Spool _spool;
    private readonly Uploader _uploader;
    private readonly CameraService _camera = new();
    private readonly ObservableCollection<SessionEntry> _recent = [];
    private readonly Dictionary<string, SessionEntry> _byId = [];
    private readonly DispatcherTimer _watchdog = new() { Interval = TimeSpan.FromSeconds(1) };

    private Frame? _held;
    private Task<byte[]>? _heldJpeg;
    private WriteableBitmap? _wb;
    private long _seenFrame;
    private bool _starting, _restartCamera, _closingConfirmed, _restoring;
    private DateTimeOffset _nextCameraTry = DateTimeOffset.MinValue, _nextShareProbe = DateTimeOffset.MinValue;
    private bool? _shareOk;

    // Scans that arrive while a save is being written are kept and replayed, never lost.
    private bool _busy;
    private readonly StringBuilder _typeahead = new();
    private bool _typeaheadEnter;

    public MainWindow()
    {
        InitializeComponent();
        _spool = new Spool(App.Paths, App.Log);
        _uploader = new Uploader(_spool, App.Log, new RealShareFileSystem(), () => App.Settings.SharePath);
        Recent.ItemsSource = _recent;

        Loaded += OnLoaded;
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewTextInput += OnPreviewTextInput;
        CompositionTarget.Rendering += OnRender;
        _watchdog.Tick += OnWatchdog;
    }

    // ------------------------------------------------------------------ start-up

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        UpdateModeMenu();
        // Fill the ending before ticking the box: ticking it saves the box's text as the kept ending.
        _restoring = true;
        if (App.Settings.KeepEnding) Ending.Text = App.Settings.KeptEnding;
        KeepEnding.IsChecked = App.Settings.KeepEnding;
        _restoring = false;

        var orphans = _spool.Recover();
        foreach (var item in _spool.Pending()) AddEntry(item, fromEarlier: true);

        _spool.Changed += () => Dispatcher.BeginInvoke(UpdateSpoolUi);
        _uploader.Uploaded += r => Dispatcher.BeginInvoke(() => OnUploaded(r));
        _uploader.AttemptFailed += (_, _) => Dispatcher.BeginInvoke(UpdateSpoolUi);
        _uploader.StateChanged += () => Dispatcher.BeginInvoke(() =>
        {
            _shareOk = _uploader.State == ShareState.Reachable;
            UpdateSpoolUi();
        });
        _camera.Failed += msg => Dispatcher.BeginInvoke(() =>
        {
            App.Log.Write("CAMERA", "", 0, "failed: " + msg);
            _restartCamera = true;
        });
        _uploader.Start();
        UpdateSpoolUi();

        await StartCameraAsync();
        _watchdog.Start();
        CaseNo.Focus();

        if (orphans > 0 || _spool.OrphanCount > 0)
            SetBanner(Kind.Warn, "Check the spool",
                $"{_spool.OrphanCount} picture(s) from an interrupted save have no file name and were set aside in {_spool.OrphanedFolder}. Nothing was deleted.");
    }

    private async Task StartCameraAsync()
    {
        if (_starting) return;
        _starting = true;
        try
        {
            NoCamera.Text = "Starting the camera…";
            NoCamera.Visibility = Visibility.Visible;
            await _camera.StopAsync(); // let go of a camera that failed, even if no other one is found
            ShowNoCamera();
            var cams = await CameraService.ListAsync();
            var cam = CameraService.Choose(cams, App.Settings.CameraId, App.Settings.CameraName);
            if (cam == null)
                throw new CameraException(App.Settings.CameraName is { Length: > 0 } want
                    ? $"{want} is not connected. Plug it in: it will start on its own. (To use a different camera, choose it in Settings.)"
                    : "No camera found. Plug in the document camera: it will start on its own.");

            await _camera.StartAsync(cam);
            App.Settings.CameraId = cam.Id;
            App.Settings.CameraName = cam.Name;
            App.SaveSettings();
            ResText.Text = $"{cam.Name} · {_camera.FormatText}";
            NoCamera.Visibility = Visibility.Collapsed;
            if (_held == null) GoLive();
            App.Log.Write("CAMERA", "", 0, $"started {cam.Name}: {_camera.FormatText.Replace(" · ", ", ")}");
            if (_camera.Shared)
                SetBanner(Kind.Warn, "Camera is shared", "Another program is using the camera, so the resolution is not ours to choose. Close it (for example the Visualizer app) and press Esc.");
            else if (BannerTitle.Text is "Starting" or "Camera problem")
                SetBanner(Kind.Info, "Ready", "Scan the case number.");
        }
        catch (Exception ex)
        {
            var msg = ex is CameraException ? ex.Message : $"The camera would not start: {ex.Message}";
            NoCamera.Text = msg + "\n\nTrying again every few seconds.";
            NoCamera.Visibility = Visibility.Visible;
            ResText.Text = "";
            SetBanner(Kind.Bad, "Camera problem", msg);
            App.Log.Write("CAMERA", "", 0, "start failed: " + ex.Message);
            _nextCameraTry = DateTimeOffset.Now.AddSeconds(5);
        }
        finally
        {
            _starting = false;
        }
    }

    private async void OnWatchdog(object? sender, EventArgs e)
    {
        var now = DateTimeOffset.Now;

        // Camera: restart if it failed, stopped sending frames, or never started.
        if (!_starting && !_busy)
        {
            var stalled = _camera.Running && now - _camera.LastFrameAt > TimeSpan.FromSeconds(5);
            if (_restartCamera || stalled || (!_camera.Running && now >= _nextCameraTry))
            {
                if (stalled) App.Log.Write("CAMERA", "", 0, "no frames for 5 s: restarting");
                _restartCamera = false;
                await StartCameraAsync();
            }
        }

        // Share: a light check so the top bar is right even with nothing to copy.
        if (now >= _nextShareProbe)
        {
            _nextShareProbe = now.AddSeconds(20);
            var dir = App.Settings.SharePath;
            bool? ok;
            try { ok = await Task.Run(() => Directory.Exists(dir)).WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception) { ok = false; }
            _shareOk = ok;
            UpdateSpoolUi();
        }
    }

    // ------------------------------------------------------------------ preview

    private void OnRender(object? sender, EventArgs e)
    {
        if (_held != null) return;
        _camera.TryCopyLatest(ref _seenFrame, (buf, w, h, stride) =>
        {
            if (_wb == null || _wb.PixelWidth != w || _wb.PixelHeight != h)
            {
                _wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                Preview.Source = _wb;
            }
            _wb.WritePixels(new Int32Rect(0, 0, w, h), buf, stride, 0);
        });
    }

    private bool TakePicture()
    {
        var f = _camera.Snapshot();
        if (f == null || DateTimeOffset.Now - f.TakenAt > TimeSpan.FromSeconds(2))
        {
            // Never save an old frame left over from before the camera stopped.
            SetBanner(Kind.Bad, "NOT SAVED", "No picture from the camera. Check it is on and connected, then scan again.");
            Beeper.Bad();
            return false;
        }

        _held = f;
        _heldJpeg = Task.Run(() => CameraService.EncodeJpegAsync(f)); // ready long before the ending is scanned
        var still = BitmapSource.Create(f.Width, f.Height, 96, 96, PixelFormats.Bgr32, null, f.Pixels, f.Stride);
        still.Freeze();
        Still.Source = still;
        Still.Visibility = Visibility.Visible;
        Preview.Visibility = Visibility.Collapsed;
        TagText.Text = "PICTURE TAKEN";
        TagText.Foreground = (Brush)FindResource("OnWarn");
        LiveTag.Background = (Brush)FindResource("WarnFill");
        return true;
    }

    private void GoLive()
    {
        _held = null;
        _heldJpeg = null;
        Still.Source = null;
        Still.Visibility = Visibility.Collapsed;
        Preview.Visibility = Visibility.Visible;
        if (!_camera.Running) { ShowNoCamera(); return; }
        TagText.Text = "LIVE";
        TagText.Foreground = Brushes.White;
        LiveTag.Background = (Brush)FindResource("SavedFill");
    }

    /// <summary>No camera: a black stage, never the last frame dressed up as live. A picture already taken stays.</summary>
    private void ShowNoCamera()
    {
        Preview.Source = null;
        _wb = null;
        if (_held != null) return;
        TagText.Text = "NO CAMERA";
        TagText.Foreground = Brushes.White;
        LiveTag.Background = (Brush)FindResource("BadFill");
    }

    private void ResetForNext(bool keepBanner)
    {
        CaseNo.Text = "";
        if (KeepEnding.IsChecked != true) Ending.Text = "";
        GoLive();
        if (!keepBanner) SetBanner(Kind.Info, "Cleared", "Ready: scan the case number.");
        CaseNo.Focus();
    }

    // ------------------------------------------------------------------ scanner / keyboard flow

    private static bool IsAdvance(KeyEventArgs e) =>
        e.Key == Key.Enter || e.Key == Key.Return || (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None);

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_busy)
        {
            if (IsAdvance(e)) _typeaheadEnter = true;
            if (IsAdvance(e) || e.Key == Key.Escape || e.Key == Key.F2) e.Handled = true;
            return;
        }
        if (e.Key == Key.F2)
        {
            e.Handled = true;
            Snap();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            ResetForNext(keepBanner: false);
        }
    }

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!_busy) return;
        _typeahead.Append(e.Text);
        e.Handled = true;
    }

    private async void CaseNo_KeyDown(object sender, KeyEventArgs e)
    {
        if (!IsAdvance(e) || _busy) return;
        e.Handled = true;
        await CaseScanned();
    }

    private async Task CaseScanned()
    {
        if (Naming.Clean(CaseNo.Text).Length == 0) return;
        if (_held == null && !TakePicture()) return;
        if (KeepEnding.IsChecked == true && Naming.Clean(Ending.Text).Length > 0)
        {
            await Save();
            return;
        }
        SetBanner(Kind.Info, "Picture taken", "Now scan the ending.");
        Ending.Focus();
        Ending.SelectAll();
    }

    private async void Ending_KeyDown(object sender, KeyEventArgs e)
    {
        if (!IsAdvance(e) || _busy) return;
        e.Handled = true;
        await Save();
    }

    private void Snap()
    {
        if (TakePicture())
        {
            SetBanner(Kind.Info, "Picture taken", "Scan the case number.");
            CaseNo.Focus();
        }
    }

    private async Task Save()
    {
        if (_busy) return;
        var baseName = Naming.BaseName(CaseNo.Text, Ending.Text);
        if (baseName.Length == 0)
        {
            SetBanner(Kind.Warn, "Scan the case number first", "There is no case number, so there is no file name yet.");
            Beeper.Warn();
            CaseNo.Focus();
            return;
        }
        if (_held == null && !TakePicture()) return;

        _busy = true;
        byte[]? jpeg = null;
        var ok = false;
        try
        {
            var takenAt = _held!.TakenAt;
            jpeg = await _heldJpeg!;
            var dupe = _recent.Any(r => string.Equals(r.BaseName, baseName, StringComparison.OrdinalIgnoreCase));
            var item = await Task.Run(() => _spool.Add(jpeg, baseName, takenAt));
            App.Log.Write(LogEvents.Spooled, item.WantedName, item.Size, "saved on this PC and checked; copying to the share");

            var entry = AddEntry(item, fromEarlier: false);
            entry.ExpectRename = dupe;
            if (dupe)
            {
                SetBanner(Kind.Warn, "SAVED · same name again", $"Already scanned this session, so this one gets _2. Check for a duplicate scan.");
                _dupeBannerFor = item.Id;
                Beeper.Warn();
            }
            else
            {
                SetBanner(Kind.Ok, "SAVED", $"{item.WantedName} · {Kb(item.Size)}");
                Beeper.Saved();
            }
            if (KeepEnding.IsChecked == true) { App.Settings.KeptEnding = Ending.Text; App.SaveSettings(); }
            _uploader.Wake();
            ResetForNext(keepBanner: true);
            ok = true;
        }
        catch (Exception ex)
        {
            App.Log.Write(LogEvents.NotSaved, baseName + ".jpg", jpeg?.Length ?? 0, ex.Message);
            SetBanner(Kind.Bad, "NOT SAVED", ex.Message + " The picture is still on screen: press Enter to try again, or Esc to retake.");
            Beeper.Bad();
            Ending.Focus();
        }
        finally
        {
            _busy = false;
        }

        // Replay anything scanned while the file was being written.
        var typed = _typeahead.ToString();
        var enter = _typeaheadEnter;
        _typeahead.Clear();
        _typeaheadEnter = false;
        if (!ok)
        {
            if (typed.Length > 0) App.Log.Write("SCAN-IGNORED", "", 0, "a scan arrived during a failed save and was not used");
            return;
        }
        if (typed.Length > 0)
        {
            CaseNo.Text = typed;
            CaseNo.CaretIndex = typed.Length;
        }
        if (enter) await CaseScanned();
    }

    // ------------------------------------------------------------------ results

    private SessionEntry AddEntry(SpoolItem item, bool fromEarlier)
    {
        var entry = new SessionEntry(this, item, fromEarlier);
        _byId[item.Id] = entry;
        _recent.Insert(0, entry);
        while (_recent.Count > 100) { _byId.Remove(_recent[^1].Id); _recent.RemoveAt(_recent.Count - 1); }
        return entry;
    }

    private void OnUploaded(UploadResult r)
    {
        if (_byId.TryGetValue(r.Item.Id, out var entry)) entry.MarkOnShare(r.FinalName, r.Renamed);
        if (r.Renamed && entry?.ExpectRename == true && _dupeBannerFor == r.Item.Id && _bannerKind == Kind.Warn)
            BannerDetail.Text = $"Already scanned this session: saved as {r.FinalName}. Check for a duplicate scan.";
        if (r.Renamed && entry?.ExpectRename != true)
        {
            SetBanner(Kind.Warn, "ALREADY ON THE SHARE",
                $"Saved as {r.FinalName}; nothing was overwritten. Check for a duplicate scan.");
            Beeper.Warn();
        }
        UpdateSpoolUi();
    }

    private void UpdateSpoolUi()
    {
        var pending = _spool.PendingCount;
        SpoolText.Text = pending == 1 ? "1 waiting" : $"{pending} waiting";
        var shareDown = _shareOk == false || _uploader.State == ShareState.Unreachable && pending > 0;
        SpoolChip.Background = pending > 0 && shareDown ? (Brush)FindResource("WarnFill") : new SolidColorBrush(Color.FromRgb(0x1d, 0x3a, 0x66));
        SpoolText.Foreground = pending > 0 && shareDown ? (Brush)FindResource("OnWarn") : Brushes.White;

        ShareText.Text = _shareOk switch
        {
            true => "Share connected",
            false => "Share not reachable",
            null => "Share: checking…",
        };
        ShareIcon.Data = (Geometry)FindResource(_shareOk == false ? "IconAlert" : _shareOk == true ? "IconCheck" : "IconServer");
        ShareIcon.Stroke = _shareOk == false ? (Brush)FindResource("WarnFill") : _shareOk == true ? new SolidColorBrush(Color.FromRgb(0x6f, 0xd3, 0x8c)) : new SolidColorBrush(Color.FromRgb(0xc3, 0xce, 0xe0));
        ShareChip.ToolTip = App.Settings.SharePath;

        if (pending > 0 && shareDown)
        {
            SpoolNotice.Visibility = Visibility.Visible;
            SpoolNoticeText.Text = $"{pending} saved on this PC, waiting for the share. They copy on their own: keep scanning.";
            SpoolNotice.ToolTip = $"Waiting for {App.Settings.SharePath}" + (_uploader.LastError is { } err ? $"\nLast error: {err}" : "");
        }
        else
        {
            SpoolNotice.Visibility = Visibility.Collapsed;
        }

        foreach (var e in _recent) e.RefreshWaiting(shareDown);
    }

    private Kind _bannerKind = Kind.Info;
    private string? _dupeBannerFor;

    /// <summary>Re-colours everything that took its colours in code, after light/dark changes.</summary>
    private void RefreshTheme()
    {
        SetBanner(_bannerKind, BannerTitle.Text, BannerDetail.Text);
        if (_held == null) GoLive();
        foreach (var e in _recent) e.RefreshTheme();
        UpdateSpoolUi();
    }

    private void SetBanner(Kind kind, string title, string detail)
    {
        if (title != BannerTitle.Text || detail != BannerDetail.Text) _dupeBannerFor = null;
        _bannerKind = kind;
        var (bg, fg, icon) = kind switch
        {
            Kind.Ok => ((Brush)FindResource("SavedFill"), (Brush)Brushes.White, "IconCheck"),
            Kind.Warn => ((Brush)FindResource("WarnFill"), (Brush)FindResource("OnWarn"), "IconAlert"),
            Kind.Bad => ((Brush)FindResource("BadFill"), (Brush)Brushes.White, "IconX"),
            _ => ((Brush)FindResource("Surface2"), (Brush)FindResource("Text"), "IconInfo"),
        };
        Banner.Background = bg;
        Banner.BorderBrush = kind == Kind.Info ? (Brush)FindResource("Line") : bg;
        BannerTitle.Foreground = fg;
        BannerDetail.Foreground = fg;
        BannerIcon.Stroke = kind == Kind.Info ? (Brush)FindResource("Muted") : fg;
        BannerIcon.Data = (Geometry)FindResource(icon);
        BannerTitle.Text = title;
        BannerDetail.Text = detail;
    }

    public void ShowUnexpected(Exception ex)
    {
        _busy = false;
        SetBanner(Kind.Bad, "Something went wrong", ex.Message + " Pictures already saved are safe. Press Esc and scan again.");
        Beeper.Bad();
    }

    internal static string Kb(long bytes) => $"{Math.Round(bytes / 1024.0):N0} KB";

    // ------------------------------------------------------------------ buttons and settings

    private void Snap_Click(object sender, RoutedEventArgs e) { if (!_busy) Snap(); }
    private async void Save_Click(object sender, RoutedEventArgs e) => await Save();
    private void Clear_Click(object sender, RoutedEventArgs e) { if (!_busy) ResetForNext(keepBanner: false); }

    private void Fields_Changed(object sender, TextChangedEventArgs e)
    {
        var b = Naming.BaseName(CaseNo.Text, Ending.Text);
        FileName.Text = b.Length > 0 ? b + ".jpg" : "";
    }

    private void KeepEnding_Changed(object sender, RoutedEventArgs e)
    {
        if (_restoring) return;
        App.Settings.KeepEnding = KeepEnding.IsChecked == true;
        App.Settings.KeptEnding = App.Settings.KeepEnding ? Ending.Text : "";
        App.SaveSettings();
        CaseNo.Focus();
    }

    private void Appearance_Click(object sender, RoutedEventArgs e)
    {
        AppearanceBtn.ContextMenu.PlacementTarget = AppearanceBtn;
        AppearanceBtn.ContextMenu.IsOpen = true;
    }

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Appearance = (string)((MenuItem)sender).Tag;
        App.SaveSettings();
        Appearance.Apply(App.Settings.Appearance);
        UpdateModeMenu();
        RefreshTheme();
        CaseNo.Focus();
    }

    private void UpdateModeMenu()
    {
        ModeSystem.IsChecked = App.Settings.Appearance == "system";
        ModeLight.IsChecked = App.Settings.Appearance == "light";
        ModeDark.IsChecked = App.Settings.Appearance == "dark";
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var oldCam = App.Settings.CameraId;
        var oldShare = App.Settings.SharePath;
        var dlg = new SettingsWindow(_spool) { Owner = this };
        dlg.ShowDialog();
        UpdateModeMenu();
        RefreshTheme();
        _restoring = true;
        if (App.Settings.KeepEnding && Ending.Text.Length == 0) Ending.Text = App.Settings.KeptEnding;
        KeepEnding.IsChecked = App.Settings.KeepEnding;
        _restoring = false;
        if (App.Settings.SharePath != oldShare)
        {
            App.Log.Write("SETTINGS", "", 0, $"share changed from {oldShare} to {App.Settings.SharePath}");
            _shareOk = null;
            _nextShareProbe = DateTimeOffset.MinValue;
            _uploader.Wake();
            UpdateSpoolUi();
        }
        if (App.Settings.CameraId != oldCam) await StartCameraAsync();
        CaseNo.Focus();
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closingConfirmed) return;
        var pending = _spool.PendingCount;
        if (pending > 0)
        {
            var answer = MessageBox.Show(this,
                $"{pending} picture{(pending == 1 ? " has" : "s have")} not reached the share yet. They are safe on this PC and will copy the next time Accession Capture opens.\n\nClose anyway?",
                "Accession Capture", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) { e.Cancel = true; return; }
        }
        e.Cancel = true; // finish shutting the camera down first
        _closingConfirmed = true;
        _watchdog.Stop();
        CompositionTarget.Rendering -= OnRender;
        _uploader.Dispose();
        await _camera.DisposeAsync();
        App.Log.Write("STOPPED", "", 0, $"{pending} waiting in the spool");
        Close();
    }
}

/// <summary>One row of "Saved this session".</summary>
public sealed class SessionEntry : INotifyPropertyChanged
{
    private readonly FrameworkElement _owner;
    private bool _onShare, _renamed, _shareDown;

    public SessionEntry(FrameworkElement owner, SpoolItem item, bool fromEarlier)
    {
        _owner = owner;
        Id = item.Id;
        BaseName = item.BaseName;
        Name = item.WantedName;
        FromEarlier = fromEarlier;
        Meta = (fromEarlier ? $"From earlier · {item.CapturedAt:MMM d HH:mm:ss}" : $"{item.CapturedAt:HH:mm:ss}") + " · " + MainWindow.Kb(item.Size);
    }

    public string Id { get; }
    public string BaseName { get; }
    public bool FromEarlier { get; }
    public bool ExpectRename { get; set; }
    public string Name { get; private set; }
    public string Meta { get; }

    public string StateText => _renamed ? "Renamed" : _onShare ? "On share" : _shareDown ? "Waiting" : "Copying";
    public Geometry StateIcon => (Geometry)_owner.FindResource(_renamed || (!_onShare && _shareDown) ? "IconAlert" : _onShare ? "IconCheck" : "IconRotate");
    public Brush StateBrush => (Brush)_owner.FindResource(_renamed || (!_onShare && _shareDown) ? "WarnText" : _onShare ? "OkText" : "Muted");

    public void MarkOnShare(string finalName, bool renamed)
    {
        _onShare = true;
        _renamed = renamed;
        Name = finalName;
        Raise(nameof(Name));
        RaiseState();
    }

    public void RefreshWaiting(bool shareDown)
    {
        if (_shareDown == shareDown) return;
        _shareDown = shareDown;
        RaiseState();
    }

    public void RefreshTheme() => RaiseState();

    private void RaiseState()
    {
        Raise(nameof(StateText));
        Raise(nameof(StateIcon));
        Raise(nameof(StateBrush));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}
