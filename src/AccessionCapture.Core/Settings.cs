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
    /// <summary>Added after the case number in every file name, for example "_Materials". May be empty.</summary>
    public string FileEnding { get; set; } = "_Materials";
    /// <summary>Fill the case number from a QR code the camera sees (the folder's code).</summary>
    public bool ReadQrFromCamera { get; set; } = true;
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
