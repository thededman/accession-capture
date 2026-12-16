using System.Collections.Concurrent;
using AccessionCapture.Core;

namespace AccessionCapture.Zebra;

/// <summary>
/// Talks to a Zebra desk scanner through the Zebra Scanner SDK (CoreScanner) so the scanner itself beeps and
/// lights on SAVED, warnings and NOT SAVED (#14). Everything is optional: no SDK, no scanner, or a scanner in
/// USB HID Keyboard mode only means no scanner beeps; the PC's own beeps and the banner never depend on it.
///
/// The SDK is reached by late binding (its ProgID), so the app builds without it and runs where it is missing.
/// All COM calls happen on one background thread, one at a time; the scan flow never waits for them.
/// </summary>
public sealed class ZebraLink : IDisposable
{
    public static ZebraLink Instance { get; } = new();

    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _thread;
    private dynamic? _api;
    private IReadOnlyList<ZebraScanner> _scanners = [];
    private DateTime _nextLook = DateTime.MinValue;
    private string _status = "Off";
    private string _lastLogged = "";

    /// <summary>Raised (on the background thread) when Status changes.</summary>
    public event Action<string>? StatusChanged;
    public string Status => _status;

    private ZebraLink()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Zebra scanner" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <summary>Starts or stops the link to match Settings. Safe to call at any time.</summary>
    public void Apply()
    {
        var on = App.Settings.ZebraFeedback;
        Post(() =>
        {
            if (on) Connect(force: true);
            else { Disconnect(); SetStatus("Off"); }
        });
    }

    /// <summary>Beeps and lights the scanner for one outcome, when the feature is on.</summary>
    public void Signal(ZebraSignal s)
    {
        if (!App.Settings.ZebraFeedback) return;
        Post(() => Send(s));
    }

    /// <summary>The Settings window's Test button: connects even while the feature is still unticked.</summary>
    public Task<string> TestAsync()
    {
        var done = new TaskCompletionSource<string>();
        Post(() =>
        {
            Connect(force: true);
            if (_scanners.Count > 0) Send(ZebraSignal.Saved);
            done.TrySetResult(_status);
            if (!App.Settings.ZebraFeedback) Disconnect(); // leave nothing open for a feature that is off
        });
        return done.Task;
    }

    private void Post(Action a)
    {
        if (!_work.IsAddingCompleted) _work.Add(a);
    }

    private void Run()
    {
        foreach (var a in _work.GetConsumingEnumerable())
        {
            try { a(); }
            catch (Exception ex)
            {
                // A COM error (SDK service stopped, scanner unplugged): drop the connection, try again later.
                Disconnect();
                SetStatus("Zebra scanner problem: " + ex.Message);
            }
        }
        Disconnect();
    }

    private void Connect(bool force)
    {
        if (_api != null && _scanners.Count > 0 && !force) return;
        if (_api != null && !force && DateTime.UtcNow < _nextLook) return; // no scanner yet: look again every 10 s, not on every tap
        if (_api == null)
        {
            var type = Type.GetTypeFromProgID(ZebraCommands.ProgId);
            if (type == null) { SetStatus("Zebra Scanner SDK is not installed on this PC"); _nextLook = DateTime.UtcNow.AddSeconds(10); return; }
            _api = Activator.CreateInstance(type);
            int status;
            _api!.Open(0, new short[] { ZebraCommands.AllScannerTypes }, (short)1, out status);
            if (status != 0) { Disconnect(); SetStatus($"Zebra Scanner SDK did not open (status {status})"); return; }
        }
        _nextLook = DateTime.UtcNow.AddSeconds(10);
        short count;
        string xml;
        int st;
        _api!.GetScanners(out count, new int[255], out xml, out st);
        _scanners = st == 0 ? ZebraCommands.ParseScanners(xml) : [];
        if (_scanners.Count == 0)
        {
            SetStatus("No Zebra scanner found. Is it plugged in and set to USB SNAPI mode?");
            return;
        }
        if (App.Settings.ZebraKeyboardEmulator)
        {
            var r = Exec(ZebraCommands.KeyboardEmulatorEnable, ZebraCommands.KeyboardEmulatorXml(true));
            if (r != 0) App.Log.Write("ZEBRA", "", 0, $"keyboard emulation not switched on (status {r}); scans may not type into the app");
        }
        SetStatus("Connected: " + string.Join(", ", _scanners.Select(s => s.Model.Length > 0 ? s.Model : "scanner " + s.Id)));
    }

    private void Send(ZebraSignal s)
    {
        Connect(force: false);
        if (_scanners.Count == 0) return;
        var (beep, ledOn, ledOff, ms) = App.Settings.ZebraCodes.For(s);
        var failed = false;
        foreach (var sc in _scanners)
        {
            failed |= Exec(ZebraCommands.SetAction, ZebraCommands.ActionXml(sc.Id, beep)) != 0;
            failed |= Exec(ZebraCommands.SetAction, ZebraCommands.ActionXml(sc.Id, ledOn)) != 0;
        }
        if (failed)
        {
            // Unplugged, or plugged back in under a new id: list the scanners again at the next signal.
            _scanners = [];
            _nextLook = DateTime.MinValue;
            SetStatus("The Zebra scanner did not answer; looking for it again at the next save");
            return;
        }
        // LED off later, without holding up the next signal's beep.
        var ids = _scanners.Select(x => x.Id).ToList();
        _ = Task.Delay(ms).ContinueWith(_ => Post(() =>
        {
            foreach (var id in ids) Exec(ZebraCommands.SetAction, ZebraCommands.ActionXml(id, ledOff));
        }));
    }

    private int Exec(int opcode, string inXml)
    {
        if (_api == null) return -1;
        string outXml;
        int status;
        _api.ExecCommand(opcode, ref inXml, out outXml, out status);
        if (status != 0) App.Log.Write("ZEBRA", "", 0, $"command {opcode} returned status {status}");
        return status;
    }

    private void Disconnect()
    {
        if (_api == null) return;
        try { int st; _api.Close(0, out st); } catch { /* the SDK service may already be gone */ }
        try { System.Runtime.InteropServices.Marshal.FinalReleaseComObject((object)_api); } catch { }
        _api = null;
        _scanners = [];
    }

    private void SetStatus(string s)
    {
        _status = s;
        if (s != _lastLogged) { App.Log.Write("ZEBRA", "", 0, s); _lastLogged = s; } // log changes only, never every tap
        StatusChanged?.Invoke(s);
    }

    public void Dispose() => _work.CompleteAdding();
}
