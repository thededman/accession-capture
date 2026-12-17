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
    /// <summary>After a save, the saved picture stays on screen this long (or until the next scan).</summary>
    private readonly DispatcherTimer _savedHold = new() { Interval = TimeSpan.FromSeconds(2) };

    // QR codes in view (the folder's case number), read on a background thread about three times a second.
    private readonly DispatcherTimer _qrTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly CaseQrTracker _qr = new();
    private bool _qrReading, _mismatchShown;
    /// <summary>The box holds a finished number (Enter from the scanner, or filled from the QR code), not one still being typed.</summary>
    private bool _caseFinished, _filling;
    /// <summary>The number in the box came from a label (or has been saved from): the next case's label may replace it.</summary>
    private bool _caseFromCamera;
    /// <summary>The last finished case number (cleaned): a desk scanner reading the same label again changes nothing.</summary>
    private string _finishedCase = "";
    /// <summary>The case saved last (cleaned): after a save the box empties, and this case coming back is flagged.</summary>
    private string _lastSaved = "";
    private int _qrRound;

    private Frame? _held;
    private Task<byte[]>? _heldJpeg;
    private WriteableBitmap? _wb;
    private long _seenFrame;
    private bool _starting, _restartCamera, _closingConfirmed;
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
        BuildEndingButtons();
        UpdateHints();
        UpdateFileName();
        _savedHold.Tick += (_, _) => { _savedHold.Stop(); if (!_busy) GoLive(); };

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
        _qrTimer.Tick += OnQrTick;
        _qrTimer.Start();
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
            SetBanner(Kind.Bad, "NOT SAVED", "No picture from the camera. Check it is on and connected, then press F2 again.");
            Beeper.Bad();
            return false;
        }

        _held = f;
        _heldJpeg = Task.Run(() => CameraService.EncodeJpegAsync(f));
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
        _savedHold.Stop();
        _mismatchShown = false;
        CaseNo.Text = "";
        _caseFromCamera = false;
        _finishedCase = "";
        GoLive();
        if (!keepBanner) SetBanner(Kind.Info, "Cleared", "Ready: scan the case number.");
        CaseNo.Focus();
    }

    // ------------------------------------------------------------------ scanner / keyboard flow

    private static bool IsAdvance(KeyEventArgs e) =>
        e.Key == Key.Enter || e.Key == Key.Return || (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None);

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ending = EndingForKey(e.Key);
        if (_busy)
        {
            if (IsAdvance(e)) _typeaheadEnter = true;
            if (IsAdvance(e) || e.Key == Key.Escape || ending != null) e.Handled = true;
            return;
        }
        if (ending != null)
        {
            e.Handled = true;
            await CaptureAndSave(ending);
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

    /// <summary>F2 is the first ending's button, F3 the second, and so on.</summary>
    private static string? EndingForKey(Key key)
    {
        var endings = AppSettings.CleanEndings(App.Settings.Endings);
        var i = key - Key.F2;
        return i >= 0 && i < endings.Count ? endings[i] : null;
    }

    private static string KeyFor(int i) => "F" + (i + 2);

    /// <summary>"MATERIALS (F2)", or "MATERIALS (F2) or SLIDES (F3)" with more endings, for the banner's hints.</summary>
    private static string ButtonsHint()
    {
        var e = AppSettings.CleanEndings(App.Settings.Endings);
        var parts = e.Select((x, i) => $"{Label(x)} ({KeyFor(i)})").ToList();
        return parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " or " + parts[^1];
    }

    private static string Label(string ending) => ending.TrimStart('_', '-').ToUpperInvariant() is { Length: > 0 } l ? l : ending;

    private void CaseNo_KeyDown(object sender, KeyEventArgs e)
    {
        if (!IsAdvance(e) || _busy) return;
        e.Handled = true;
        CaseScanned();
    }

    /// <summary>The scanner's Enter after a case number: nothing is taken yet, so the slides can be placed first.</summary>
    private void CaseScanned()
    {
        var scanned = Naming.Clean(CaseNo.Text);
        if (scanned.Length == 0) return;
        var again = string.Equals(scanned, _finishedCase, StringComparison.OrdinalIgnoreCase);
        _caseFinished = true;
        _finishedCase = scanned;
        CaseNo.SelectAll(); // a new scan replaces this number instead of adding to it
        if (App.Settings.ReadQrFromCamera && _qr.BlockFor(CaseNo.Text) is var block and not QrBlock.None)
        {
            ShowBlock(block, beep: true);
            return;
        }
        // A desk scanner that reads all the time sends the same label again while it is in view:
        // keep the banner (SAVED, or what it said), so the tech still sees the result of the last tap.
        if (again) return;
        _mismatchShown = false;
        if (string.Equals(scanned, _lastSaved, StringComparison.OrdinalIgnoreCase))
        {
            // One picture per case: the same label again is most likely a duplicate scan, but a second picture is allowed.
            SetBanner(Kind.Warn, "ALREADY SAVED", $"{scanned} was just saved. Scan the next case, or tap {ButtonsHint()} only for another picture of this one.");
            return;
        }
        SetBanner(Kind.Info, "Case number scanned", $"Place the specimens, then tap {ButtonsHint()}.");
    }

    /// <summary>An ending's button (or its F key): takes the picture now and saves it as case number + ending.</summary>
    private async Task CaptureAndSave(string ending)
    {
        if (_busy) return;
        var baseName = Naming.BaseName(CaseNo.Text, ending);
        if (baseName.Length == 0)
        {
            SetBanner(Kind.Warn, "Scan the case number first", "There is no case number, so there is no file name yet.");
            Beeper.Warn();
            CaseNo.Focus();
            return;
        }
        if (App.Settings.ReadQrFromCamera && _qr.BlockFor(CaseNo.Text) is var block and not QrBlock.None)
        {
            ShowBlock(block, beep: true);
            return;
        }
        _savedHold.Stop();
        if (!TakePicture()) { CaseNo.Focus(); CaseNo.SelectAll(); return; }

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
            _uploader.Wake();
            _mismatchShown = false;

            // One picture per case: the box empties for the next case. The SAVED banner names the file, and
            // the saved picture stays up briefly so the tech sees what was saved.
            _lastSaved = Naming.Clean(CaseNo.Text);
            _filling = true;
            CaseNo.Text = "";
            _filling = false;
            _caseFromCamera = false;
            _caseFinished = false;
            _finishedCase = "";
            TagText.Text = "SAVED";
            TagText.Foreground = Brushes.White;
            LiveTag.Background = (Brush)FindResource("SavedFill");
            _savedHold.Start();
            CaseNo.Focus();
            ok = true;
        }
        catch (Exception ex)
        {
            App.Log.Write(LogEvents.NotSaved, baseName + ".jpg", jpeg?.Length ?? 0, ex.Message);
            GoLive();
            SetBanner(Kind.Bad, "NOT SAVED", ex.Message + " Tap the button again to retry.");
            Beeper.Bad();
            CaseNo.Focus();
            CaseNo.SelectAll();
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
        if (enter) CaseScanned();
    }

    // ------------------------------------------------------------------ QR code in view

    private async void OnQrTick(object? sender, EventArgs e)
    {
        if (!App.Settings.ReadQrFromCamera)
        {
            QrTag.Visibility = Visibility.Collapsed;
            return;
        }
        if (_qrReading || _busy || !_camera.Running) return;
        _qrReading = true;
        try
        {
            // Every other read at full size: catches a small or far code, and a second code a half-size
            // read misses (which must stop the fill).
            var factor = ++_qrRound % 2 == 0 ? 1 : 2;
            var codes = await Task.Run(() =>
            {
                var gray = _camera.GrayLatest(factor, out var w, out var h);
                return gray == null ? (IReadOnlyList<string>)[] : QrReader.Read(gray, w, h);
            });
            if (!App.Settings.ReadQrFromCamera) return;
            _qr.Observe(codes, DateTimeOffset.Now);
            ApplyQr();
        }
        catch (Exception ex)
        {
            App.Log.Write("QR", "", 0, "read failed: " + ex.Message); // the hand scanner still works
        }
        finally
        {
            _qrReading = false;
        }
    }

    private void ApplyQr()
    {
        // The tag on the camera view says what the reader sees.
        switch (_qr.View)
        {
            case QrView.One when _qr.Current != null:
                QrTag.Visibility = Visibility.Visible;
                QrIcon.Data = (Geometry)FindResource("IconCheck");
                QrIcon.Stroke = new SolidColorBrush(Color.FromRgb(0x6f, 0xd3, 0x8c));
                QrText.Text = "QR " + _qr.Current;
                break;
            case QrView.Several:
                QrTag.Visibility = Visibility.Visible;
                QrIcon.Data = (Geometry)FindResource("IconAlert");
                QrIcon.Stroke = (Brush)FindResource("WarnFill");
                QrText.Text = $"{_qr.Visible.Count} QR codes in view: move one away";
                break;
            default:
                QrTag.Visibility = Visibility.Collapsed;
                break;
        }

        if (_busy) return;

        // Fill an empty box from the label, or move a camera-filled box on to the next case's label.
        // The label of the case just saved is usually still under the camera: it must not fill the emptied box again.
        if (_qr.FillFor(CaseNo.Text, _caseFromCamera) is { } fill
            && !string.Equals(Naming.Clean(fill), _lastSaved, StringComparison.OrdinalIgnoreCase))
        {
            var replaced = Naming.Clean(CaseNo.Text).Length > 0;
            _filling = true;
            CaseNo.Text = fill;
            _filling = false;
            _caseFinished = true;
            _caseFromCamera = true;
            _finishedCase = Naming.Clean(fill);
            CaseNo.Focus();
            CaseNo.SelectAll(); // a hand scan still replaces it
            SetBanner(Kind.Info, replaced ? "Next case read from the label" : "Case number read from the label",
                $"Check the specimens, then tap {ButtonsHint()}.");
            App.Log.Write("QR", fill, 0, replaced ? "case number replaced by the next label in view" : "case number filled from the QR code in view");
            _mismatchShown = false;
            return;
        }

        // Saving is refused while the box and the labels in view disagree; say so once, clear it when fixed.
        var block = _caseFinished ? _qr.BlockFor(CaseNo.Text) : QrBlock.None;
        if (block != QrBlock.None)
        {
            if (!_mismatchShown) ShowBlock(block, beep: block == QrBlock.Mismatch);
        }
        else if (_mismatchShown)
        {
            _mismatchShown = false;
            if (Naming.Clean(CaseNo.Text).Length > 0)
                SetBanner(Kind.Info, _qr.View == QrView.None ? "Case number ready" : "Case numbers match",
                    $"Check the specimens, then tap {ButtonsHint()}.");
        }
    }

    private void ShowBlock(QrBlock block, bool beep)
    {
        _mismatchShown = true;
        var box = Naming.Clean(CaseNo.Text);
        var camera = string.Join(" and ", _qr.Visible);
        if (block == QrBlock.Several)
            SetBanner(Kind.Warn, "MORE THAN ONE LABEL IN VIEW",
                $"The camera sees {camera}. Move the other case's things away; nothing saves until one label is in view.");
        else
            SetBanner(Kind.Bad, "CASE NUMBERS DON'T MATCH",
                $"The box says {box} but the label under the camera says {camera}. Nothing is saved until they match: fix the box or the label, or press Esc.");
        if (beep) Beeper.Bad();
        App.Log.Write("QR", box, 0, $"{(block == QrBlock.Several ? "several labels" : "mismatch")}: camera sees {camera}");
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

    /// <summary>One big button per ending, in order, with its F key.</summary>
    /// <summary>The panel's hints follow the QR setting: scan first when the camera doesn't read labels.</summary>
    private void UpdateHints()
    {
        var qr = App.Settings.ReadQrFromCamera;
        CaseCaption.Text = qr ? "Case number (read from the label, or scan it)" : "Case number (scan the label)";
        HowTo.Text = qr
            ? $"Lay the specimens under the camera, label up (or scan the label). Tap {ButtonsHint()}: the picture is taken and saved. The box then empties for the next case. Esc clears."
            : $"Scan the label, then lay the specimens under the camera. Tap {ButtonsHint()}: the picture is taken and saved. The box then empties for the next case. Esc clears.";
    }

    private void BuildEndingButtons()
    {
        EndingButtons.Children.Clear();
        var endings = AppSettings.CleanEndings(App.Settings.Endings);
        for (var i = 0; i < endings.Count; i++)
        {
            var ending = endings[i];
            var label = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            label.Children.Add(new TextBlock { Text = Label(ending), FontSize = 28, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brushes.White });
            label.Children.Add(new TextBlock { Text = $"{KeyFor(i)} · saves …{ending}.jpg", FontSize = 13.5, HorizontalAlignment = HorizontalAlignment.Center, Foreground = new SolidColorBrush(Color.FromArgb(0xdd, 0xff, 0xff, 0xff)) });
            var b = new Button { Content = label, Style = (Style)FindResource("BtnHuge"), Margin = new Thickness(0, i == 0 ? 0 : 10, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(b, "Save as " + Label(ending));
            b.Click += async (_, _) => await CaptureAndSave(ending);
            EndingButtons.Children.Add(b);
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e) { if (!_busy) ResetForNext(keepBanner: false); }

    private void Fields_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_filling) { _caseFinished = false; _caseFromCamera = false; } // typing (a scan in progress): not finished until Enter
        UpdateFileName();
        // A new scan ends the look at the last saved picture.
        if (CaseNo.Text.Length > 0 && _savedHold.IsEnabled) { _savedHold.Stop(); GoLive(); }
    }

    private void UpdateFileName()
    {
        var c = Naming.Clean(CaseNo.Text);
        FileName.Text = c.Length == 0 ? "" : string.Join("\n", AppSettings.CleanEndings(App.Settings.Endings).Select(e => Naming.BaseName(c, e) + ".jpg"));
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
        BuildEndingButtons();
        UpdateHints();
        UpdateFileName();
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
        _qrTimer.Stop();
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
