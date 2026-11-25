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

        Assert.Equal("_Materials", SettingsStore.Load(f).FileEnding); // the default ending

        SettingsStore.Save(f, new AppSettings { SharePath = @"\\x\y", CameraName = "Doc cam", FileEnding = "" });
        var s = SettingsStore.Load(f);
        Assert.Equal(@"\\x\y", s.SharePath);
        Assert.Equal("", s.FileEnding);

        // A settings file from 1.0 builds (KeepEnding/KeptEnding, no FileEnding) still loads, with the default ending.
        File.WriteAllText(f, """{ "SharePath": "\\\\x\\y", "KeepEnding": true, "KeptEnding": "_Materials" }""");
        Assert.Equal("_Materials", SettingsStore.Load(f).FileEnding);

        File.WriteAllText(f, "{ not json");
        Assert.Equal(AppSettings.DefaultSharePath, SettingsStore.Load(f).SharePath);
        Assert.True(File.Exists(f + ".bad"));
    }
}
