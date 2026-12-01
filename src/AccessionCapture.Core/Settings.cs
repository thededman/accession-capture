using System.Text.Json;

namespace AccessionCapture.Core;

public sealed class AppSettings
{
    public const string DefaultSharePath = @"\\nhv-fileserver\Cases";

    public string SharePath { get; set; } = DefaultSharePath;
    /// <summary>The camera's symbolic link / device id, as Windows reports it.</summary>
    public string? CameraId { get; set; }
    /// <summary>The camera's display name, used to find it again if its id changes (moved to another USB port).</summary>
    public string? CameraName { get; set; }
    /// <summary>One button per ending, in order (F2, F3, ...): a tap takes the picture and saves &lt;case&gt;&lt;ending&gt;.jpg.</summary>
    public List<string> Endings { get; set; } = [.. DefaultEndings];

    public static readonly IReadOnlyList<string> DefaultEndings = ["_MATERIALS", "_DOCS"];
    public const int MaxEndings = 4;

    /// <summary>Endings fit for file names: cleaned, no blanks or repeats, at most four; the defaults if none are left.</summary>
    public static IReadOnlyList<string> CleanEndings(IEnumerable<string>? endings)
    {
        var list = (endings ?? [])
            .Select(Naming.Clean)
            .Where(e => e.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxEndings)
            .ToList();
        return list.Count > 0 ? list : DefaultEndings;
    }
    /// <summary>Fill the case number from a QR code the camera sees (the folder's code). Off by default:
    /// with the camera about 20 in above the table the 0.87 in labels read poorly, so the scan gun comes first.</summary>
    public bool ReadQrFromCamera { get; set; }
    /// <summary>"system", "light" or "dark".</summary>
    public string Appearance { get; set; } = "system";
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load(string file)
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file)) ?? new AppSettings();
        }
        catch (Exception)
        {
            // A damaged settings file must never stop the station: start from defaults, keep the bad copy.
            try { File.Copy(file, file + ".bad", overwrite: true); } catch { /* best effort */ }
        }
        return new AppSettings();
    }

    public static void Save(string file, AppSettings s) =>
        AtomicFile.WriteAllText(file, JsonSerializer.Serialize(s, Json));
}

internal static class AtomicFile
{
    /// <summary>Write to a temp file, flush to disk, then replace: a crash leaves the old or the new file, never half of one.</summary>
    public static void WriteAllText(string path, string text)
    {
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        using (var w = new StreamWriter(fs))
        {
            w.Write(text);
            w.Flush();
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, path, overwrite: true);
    }
}
