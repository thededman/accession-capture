using System.Security.Cryptography;

namespace AccessionCapture.Core;

public sealed record UploadResult(SpoolItem Item, string FinalName, bool Renamed);

public enum ShareState { Unknown, Reachable, Unreachable }

/// <summary>
/// Background copier: moves pictures from the local spool to the share, oldest first, with retries.
///
/// For each picture: copy to a temp name on the share, read it back (size and SHA-256), rename it
/// into place without replacing anything, check the size again, and only then delete it from the
/// spool. A name already on the share gets _2, _3... and is reported as renamed. If the app stops
/// between the rename and the spool delete, the next attempt finds the identical file and does not
/// copy it again.
/// </summary>
public sealed class Uploader : IDisposable
{
    private readonly Spool _spool;
    private readonly CaptureLog _log;
    private readonly IShareFileSystem _fs;
    private readonly Func<string> _sharePath;
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    public Uploader(Spool spool, CaptureLog log, IShareFileSystem fs, Func<string> sharePath)
    {
        _spool = spool;
        _log = log;
        _fs = fs;
        _sharePath = sharePath;
    }

    /// <summary>Backoff between failed attempts: 2 s doubling to this cap.</summary>
    public TimeSpan MaxBackoff { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan FirstBackoff { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>Re-scan of the spool even with nothing new, so nothing sits there unnoticed.</summary>
    public TimeSpan IdleRescan { get; init; } = TimeSpan.FromSeconds(30);

    public ShareState State { get; private set; } = ShareState.Unknown;
    public string? LastError { get; private set; }

    public event Action<UploadResult>? Uploaded;
    public event Action<SpoolItem, string>? AttemptFailed;
    public event Action? StateChanged;

    public void Start() => _loop ??= Task.Factory.StartNew(() => Run(_stop.Token), TaskCreationOptions.LongRunning).Unwrap();

    /// <summary>Something new is in the spool, or the share path changed: try now.</summary>
    public void Wake() => _wake.Release();

    private async Task Run(CancellationToken ct)
    {
        var backoff = FirstBackoff;
        while (!ct.IsCancellationRequested)
        {
            var failed = false;
            foreach (var item in _spool.Pending())
            {
                if (ct.IsCancellationRequested) return;
                if (!TryUpload(item)) { failed = true; break; } // keep order: retry the oldest first
                backoff = FirstBackoff;
            }

            try
            {
                if (failed)
                {
                    await _wake.WaitAsync(backoff, ct);
                    backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxBackoff.Ticks));
                }
                else
                {
                    await _wake.WaitAsync(IdleRescan, ct);
                }
            }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One attempt for one picture. The background loop calls it; so do the self-test and the tests.</summary>
    public bool TryUpload(SpoolItem item)
    {
        try
        {
            var result = UploadOne(item);
            _spool.Complete(item);
            _log.Write(result.Renamed ? LogEvents.Renamed : LogEvents.Uploaded, result.FinalName, item.Size,
                result.Renamed ? $"verified on share; {item.WantedName} already existed" : "verified on share");
            SetState(ShareState.Reachable, null);
            Uploaded?.Invoke(result);
            return true;
        }
        catch (Exception e)
        {
            item.Attempts++;
            item.LastError = e.Message;
            try { _spool.WriteManifest(item); } catch { /* the picture is still in the spool either way */ }
            _log.Write(LogEvents.Retry, item.WantedName, item.Size, $"attempt {item.Attempts}: {e.Message}");
            SetState(ShareState.Unreachable, e.Message);
            AttemptFailed?.Invoke(item, e.Message);
            return false;
        }
    }

    private UploadResult UploadOne(SpoolItem item)
    {
        var dir = _sharePath();
        if (string.IsNullOrWhiteSpace(dir)) throw new IOException("No save folder is set.");
        if (!_fs.DirectoryExists(dir)) throw new IOException($"Cannot reach {dir}.");
        var local = _spool.PicturePath(item);

        // A previous attempt moved it into place but stopped before clearing the spool.
        if (item.FinalName != null)
        {
            var done = Path.Combine(dir, item.FinalName);
            if (_fs.FileExists(done) && SameContent(done, item)) return Finish(dir, item, item.FinalName);
            item.FinalName = null;
        }

        // First free name. A taken name holding this very picture means an earlier attempt finished.
        var n = 1;
        string name;
        while (true)
        {
            if (n > Naming.MaxCandidates) throw new IOException($"Over {Naming.MaxCandidates} files already named {item.BaseName}.");
            name = Naming.Candidate(item.BaseName, n);
            var p = Path.Combine(dir, name);
            if (!_fs.FileExists(p)) break;
            if (SameContent(p, item)) return Finish(dir, item, name);
            n++;
        }

        // Copy under a temp name (ignored by anyone browsing for case files) and check it.
        var temp = Path.Combine(dir, $"~ac_{item.Id}.partial");
        _fs.CopyTo(local, temp);
        if (!SameContent(temp, item)) throw new IOException("The copy on the share does not match the picture.");

        // Rename into place without replacing; someone else may have taken the name meanwhile.
        while (true)
        {
            try
            {
                _fs.MoveNoOverwrite(temp, Path.Combine(dir, name));
                break;
            }
            catch (IOException) when (_fs.FileExists(Path.Combine(dir, name)))
            {
                n++;
                if (n > Naming.MaxCandidates) throw new IOException($"Over {Naming.MaxCandidates} files already named {item.BaseName}.");
                name = Naming.Candidate(item.BaseName, n);
            }
        }

        item.FinalName = name;
        try { _spool.WriteManifest(item); } catch { /* the content check above covers a lost record */ }

        // Read the size back from the share, as it now stands under its final name.
        var final = Path.Combine(dir, name);
        var size = _fs.Length(final);
        if (size != item.Size) throw new IOException($"Size on the share ({size:N0}) does not match the picture ({item.Size:N0}).");
        return Finish(dir, item, name);
    }

    private UploadResult Finish(string dir, SpoolItem item, string name)
    {
        // Tidy a temp copy left by an earlier attempt that failed after copying.
        var temp = Path.Combine(dir, $"~ac_{item.Id}.partial");
        try { if (_fs.FileExists(temp)) _fs.Delete(temp); } catch { /* harmless leftover */ }
        return new(item, name, !string.Equals(name, item.WantedName, StringComparison.OrdinalIgnoreCase));
    }

    private bool SameContent(string path, SpoolItem item)
    {
        if (_fs.Length(path) != item.Size) return false;
        using var s = _fs.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)) == item.Sha256;
    }

    private void SetState(ShareState s, string? error)
    {
        var changed = s != State || error != LastError;
        State = s;
        LastError = error;
        if (changed) StateChanged?.Invoke();
    }

    /// <summary>
    /// Quick look, for a warning at scan time only: is this name already on the share? Returns null
    /// when the share does not answer within the timeout. The uploader makes the real decision.
    /// </summary>
    public async Task<bool?> NameExistsOnShareAsync(string fileName, TimeSpan timeout)
    {
        var dir = _sharePath();
        try
        {
            return await Task.Run(() => _fs.FileExists(Path.Combine(dir, fileName))).WaitAsync(timeout);
        }
        catch (Exception) { return null; }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _loop?.Wait(TimeSpan.FromSeconds(5)); } catch { /* shutting down */ }
        _stop.Dispose();
    }
}
