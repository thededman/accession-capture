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

    /// <summary>Specimens only, one picture per case (#13): one MATERIALS button.</summary>
    public static readonly IReadOnlyList<string> DefaultEndings = ["_MATERIALS"];
    /// <summary>The defaults of 1.2.x, when the paperwork was photographed too.</summary>
    public static readonly IReadOnlyList<string> OldDefaultEndings = ["_MATERIALS", "_DOCS"];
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
    /// <summary>Beep and light the Zebra desk scanner on SAVED, warnings and NOT SAVED (#14). Needs the Zebra
    /// Scanner SDK on the PC and the scanner in USB SNAPI mode; without them the app works as before.</summary>
    public bool ZebraFeedback { get; set; }
    /// <summary>While ZebraFeedback is on, have the SDK type each scan as keystrokes (SNAPI mode sends none itself).</summary>
    public bool ZebraKeyboardEmulator { get; set; } = true;
    public ZebraCodes ZebraCodes { get; set; } = new();
    /// <summary>Which defaults this file has been brought up to (0: before 1.3.0).</summary>
    public int SettingsVersion { get; set; }
    public const int CurrentVersion = 2;

    /// <summary>Brings settings saved by an earlier version up to date. A station still on the old two
    /// default endings moves to the one MATERIALS button; endings changed by hand are kept.</summary>
    public void Upgrade()
    {
        if (SettingsVersion < 2 && Endings.SequenceEqual(OldDefaultEndings, StringComparer.OrdinalIgnoreCase))
            Endings = [.. DefaultEndings];
        SettingsVersion = Math.Max(SettingsVersion, CurrentVersion);
    }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file)) ?? new AppSettings();
                s.Upgrade();
                return s;
            }
        }
        catch (Exception)
        {
            // A damaged settings file must never stop the station: start from defaults, keep the bad copy.
            try { File.Copy(file, file + ".bad", overwrite: true); } catch { /* best effort */ }
        }
        return new AppSettings { SettingsVersion = AppSettings.CurrentVersion };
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
