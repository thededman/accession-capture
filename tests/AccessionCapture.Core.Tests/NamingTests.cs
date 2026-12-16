using AccessionCapture.Core;

namespace AccessionCapture.Core.Tests;

public class NamingTests
{
    [Theory]
    [InlineData("S26-1234", "_Materials", "S26-1234_Materials")]
    [InlineData(" S26-1234\r\n", "_Materials\t", "S26-1234_Materials")] // scanner suffixes
    [InlineData("S26/12:34*?", "_A<B>|\"", "S261234_AB")]           // characters Windows forbids
    [InlineData("S26-1234", "", "S26-1234")]
    [InlineData("S26-1234.", "", "S26-1234")]                       // Windows drops trailing dots
    [InlineData("", "_Materials", "")]                              // no case number, no name
    [InlineData("  \r\n", "_Materials", "")]
    public void BaseName(string caseNo, string ending, string expected) =>
        Assert.Equal(expected, Naming.BaseName(caseNo, ending));

    [Fact]
    public void Candidates()
    {
        Assert.Equal("A.jpg", Naming.Candidate("A", 1));
        Assert.Equal("A_2.jpg", Naming.Candidate("A", 2));
        Assert.Equal("A_10.jpg", Naming.Candidate("A", 10));
    }
}

public class SettingsTests
{
    [Fact]
    public void RoundTripsAndSurvivesDamage()
    {
        using var sb = new Sandbox();
        var f = sb.Paths.SettingsFile;
        Assert.Equal(AppSettings.DefaultSharePath, SettingsStore.Load(f).SharePath);

        Assert.Equal(["_MATERIALS"], SettingsStore.Load(f).Endings); // the default: specimens only
        Assert.False(SettingsStore.Load(f).ReadQrFromCamera); // the scan gun first; the camera reading is opt-in

        SettingsStore.Save(f, new AppSettings { SharePath = @"\\x\y", CameraName = "Doc cam", Endings = ["_SLIDES"] });
        var s = SettingsStore.Load(f);
        Assert.Equal(@"\\x\y", s.SharePath);
        Assert.Equal(["_SLIDES"], s.Endings);

        // A station that turned the camera reading on keeps it on.
        File.WriteAllText(f, """{ "ReadQrFromCamera": true }""");
        Assert.True(SettingsStore.Load(f).ReadQrFromCamera);

        // Settings files from earlier builds (FileEnding, or KeepEnding/KeptEnding) load with the default endings.
        File.WriteAllText(f, """{ "SharePath": "\\\\x\\y", "FileEnding": "_Materials", "KeepEnding": true }""");
        Assert.Equal(["_MATERIALS"], SettingsStore.Load(f).Endings);

        // 1.2.x saved the old two defaults: they become the one MATERIALS button, once.
        File.WriteAllText(f, """{ "Endings": ["_MATERIALS", "_DOCS"] }""");
        var up = SettingsStore.Load(f);
        Assert.Equal(["_MATERIALS"], up.Endings);
        Assert.Equal(AppSettings.CurrentVersion, up.SettingsVersion);

        // Endings changed by hand are kept, and so is DOCS put back after the upgrade.
        File.WriteAllText(f, """{ "Endings": ["_MATERIALS", "_SLIDES"] }""");
        Assert.Equal(["_MATERIALS", "_SLIDES"], SettingsStore.Load(f).Endings);
        File.WriteAllText(f, """{ "Endings": ["_MATERIALS", "_DOCS"], "SettingsVersion": 2 }""");
        Assert.Equal(["_MATERIALS", "_DOCS"], SettingsStore.Load(f).Endings);

        File.WriteAllText(f, "{ not json");
        Assert.Equal(AppSettings.DefaultSharePath, SettingsStore.Load(f).SharePath);
        Assert.True(File.Exists(f + ".bad"));
    }
}
