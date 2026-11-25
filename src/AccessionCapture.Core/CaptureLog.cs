using System.Globalization;

namespace AccessionCapture.Core;

/// <summary>
/// Local, append-only log of every save: one tab-separated line per event, one file per day.
/// Columns: time, event, file name, size in bytes, result/detail.
/// </summary>
public sealed class CaptureLog(string folder)
{
    private readonly object _gate = new();

    public string Folder { get; } = folder;

    public string FileFor(DateTimeOffset t) => Path.Combine(Folder, $"capture-{t:yyyy-MM-dd}.log");

    public void Write(string evt, string fileName, long size, string detail)
    {
        var now = DateTimeOffset.Now;
        var line = string.Join('\t',
            now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture),
            evt,
            fileName,
            size.ToString(CultureInfo.InvariantCulture),
            detail.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '));
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(FileFor(now), line + Environment.NewLine);
            }
            catch (Exception)
            {
                // Logging must never stop a save. The spool still holds the picture.
            }
        }
    }
}

public static class LogEvents
{
    public const string Spooled = "SAVED-LOCAL";      // on this PC's disk, verified, waiting for the share
    public const string NotSaved = "NOT-SAVED";       // could not be written even locally
    public const string Uploaded = "ON-SHARE";        // copied to the share and verified
    public const string Renamed = "ON-SHARE-RENAMED"; // name already existed: saved as _n
    public const string Retry = "SHARE-RETRY";        // share write failed, will retry
    public const string Orphan = "ORPHAN";            // spool file with no name, kept aside
    public const string Started = "STARTED";
}
