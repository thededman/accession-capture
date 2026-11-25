using System.Security.Cryptography;
using System.Text.Json;

namespace AccessionCapture.Core;

/// <summary>One picture waiting in the local spool. Saved next to its picture as &lt;Id&gt;.json.</summary>
public sealed class SpoolItem
{
    public string Id { get; set; } = "";
    /// <summary>The wanted name without ".jpg" (case number + ending).</summary>
    public string BaseName { get; set; } = "";
    public DateTimeOffset CapturedAt { get; set; }
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    /// <summary>Set once the picture has been moved into place on the share, so a retry after a crash does not copy it twice.</summary>
    public string? FinalName { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }

    public string WantedName => Naming.Candidate(BaseName, 1);
}

/// <summary>
/// The local spool: every picture is written here first, flushed to disk and checked, before the
/// tech sees SAVED. A picture leaves the spool only after the uploader has verified it on the share.
/// </summary>
public sealed class Spool
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly AppPaths _paths;
    private readonly CaptureLog _log;
    private readonly object _gate = new();

    public Spool(AppPaths paths, CaptureLog log)
    {
        _paths = paths;
        _log = log;
    }

    public string Folder => _paths.Spool;
    public string OrphanedFolder => _paths.Orphaned;

    public event Action? Changed;

    public string PicturePath(SpoolItem item) => Path.Combine(_paths.Spool, item.Id + ".jpg");
    private string ManifestPath(string id) => Path.Combine(_paths.Spool, id + ".json");

    /// <summary>Writes the picture and its manifest to local disk and reads it back. Throws if anything is off.</summary>
    public SpoolItem Add(byte[] jpeg, string baseName, DateTimeOffset capturedAt)
    {
        if (jpeg.Length == 0) throw new ArgumentException("The picture is empty.");
        if (string.IsNullOrEmpty(baseName)) throw new ArgumentException("No file name.");

        var item = new SpoolItem
        {
            Id = $"{capturedAt:yyyyMMdd-HHmmss-fff}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(4))}",
            BaseName = baseName,
            CapturedAt = capturedAt,
            Size = jpeg.Length,
            Sha256 = Convert.ToHexString(SHA256.HashData(jpeg)),
        };

        var pic = PicturePath(item);
        using (var fs = new FileStream(pic, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.WriteThrough))
        {
            fs.Write(jpeg);
            fs.Flush(flushToDisk: true);
        }

        // Read the picture back before calling it saved.
        var back = File.ReadAllBytes(pic);
        if (back.Length != jpeg.Length || Convert.ToHexString(SHA256.HashData(back)) != item.Sha256)
            throw new IOException($"The picture read back from this PC's disk does not match ({back.Length} of {jpeg.Length} bytes).");

        // The manifest is written last: a picture without one is never uploaded (see Recover).
        WriteManifest(item);
        Changed?.Invoke();
        return item;
    }

    public void WriteManifest(SpoolItem item)
    {
        lock (_gate) AtomicFile.WriteAllText(ManifestPath(item.Id), JsonSerializer.Serialize(item, Json));
    }

    /// <summary>Called only after the uploader verified the picture on the share.</summary>
    public void Complete(SpoolItem item)
    {
        lock (_gate)
        {
            File.Delete(ManifestPath(item.Id)); // manifest first: an unnamed leftover picture becomes an orphan, never a second upload
            File.Delete(PicturePath(item));
        }
        Changed?.Invoke();
    }

    /// <summary>Pictures waiting for the share, oldest first.</summary>
    public IReadOnlyList<SpoolItem> Pending()
    {
        var list = new List<SpoolItem>();
        lock (_gate)
        {
            foreach (var m in Directory.EnumerateFiles(_paths.Spool, "*.json"))
            {
                try
                {
                    var item = JsonSerializer.Deserialize<SpoolItem>(File.ReadAllText(m));
                    if (item != null && File.Exists(PicturePath(item))) list.Add(item);
                }
                catch (Exception) { /* a damaged manifest is dealt with by Recover at start-up */ }
            }
        }
        return list.OrderBy(i => i.Id, StringComparer.Ordinal).ToList();
    }

    public int PendingCount => Pending().Count;

    /// <summary>
    /// At start-up: anything in the spool that is not a complete picture + manifest pair is moved to
    /// spool\orphaned (never deleted, never uploaded) and logged. Returns how many were moved.
    /// </summary>
    public int Recover()
    {
        var moved = 0;
        lock (_gate)
        {
            foreach (var f in Directory.EnumerateFiles(_paths.Spool))
            {
                var name = Path.GetFileName(f);
                var ext = Path.GetExtension(f).ToLowerInvariant();
                var id = Path.GetFileNameWithoutExtension(f);
                bool orphan;
                if (ext == ".jpg") orphan = !File.Exists(ManifestPath(id));
                else if (ext == ".json") orphan = !File.Exists(Path.Combine(_paths.Spool, id + ".jpg")) || !IsReadableManifest(f);
                else orphan = true; // .tmp leftovers from a crash mid-write

                if (!orphan) continue;
                var dest = Path.Combine(_paths.Orphaned, name);
                if (File.Exists(dest)) dest = Path.Combine(_paths.Orphaned, $"{id}-{Guid.NewGuid():N}{ext}");
                File.Move(f, dest);
                _log.Write(LogEvents.Orphan, name, new FileInfo(dest).Length, "moved to " + dest);
                moved++;
            }
        }
        if (moved > 0) Changed?.Invoke();
        return moved;
    }

    private static bool IsReadableManifest(string f)
    {
        try { return JsonSerializer.Deserialize<SpoolItem>(File.ReadAllText(f)) is { BaseName.Length: > 0 }; }
        catch (Exception) { return false; }
    }

    public int OrphanCount => Directory.Exists(_paths.Orphaned) ? Directory.GetFiles(_paths.Orphaned, "*.jpg").Length : 0;
}
