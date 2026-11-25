namespace AccessionCapture.Core;

/// <summary>Where the app keeps its own files. Everything stays on this PC.</summary>
public sealed class AppPaths
{
    public AppPaths(string root)
    {
        Root = root;
        Directory.CreateDirectory(Spool);
        Directory.CreateDirectory(Orphaned);
        Directory.CreateDirectory(Logs);
    }

    /// <summary>%LocalAppData%\AccessionCapture</summary>
    public static AppPaths Default() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AccessionCapture"));

    public string Root { get; }
    public string Spool => Path.Combine(Root, "spool");
    /// <summary>Spool files that could not be matched to a name: kept, never deleted, never uploaded.</summary>
    public string Orphaned => Path.Combine(Root, "spool", "orphaned");
    public string Logs => Path.Combine(Root, "logs");
    public string SettingsFile => Path.Combine(Root, "settings.json");
}
