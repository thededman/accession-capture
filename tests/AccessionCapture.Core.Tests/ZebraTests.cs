using AccessionCapture.Core;

namespace AccessionCapture.Core.Tests;

public class ZebraTests
{
    [Fact]
    public void ActionCommandText() =>
        Assert.Equal("<inArgs><scannerID>3</scannerID><cmdArgs><arg-int>43</arg-int></cmdArgs></inArgs>", ZebraCommands.ActionXml(3, 43));

    [Fact]
    public void KeyboardEmulatorCommandText()
    {
        Assert.Equal("<inArgs><cmdArgs><arg-bool>TRUE</arg-bool></cmdArgs></inArgs>", ZebraCommands.KeyboardEmulatorXml(true));
        Assert.Equal("<inArgs><cmdArgs><arg-bool>FALSE</arg-bool></cmdArgs></inArgs>", ZebraCommands.KeyboardEmulatorXml(false));
    }

    [Fact]
    public void ReadsTheScannerList()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <scanners>
              <scanner type="SNAPI">
                <scannerID>1</scannerID>
                <serialnumber>  21123456789  </serialnumber>
                <modelnumber>DS9308-SR4U2100AZN </modelnumber>
              </scanner>
              <scanner type="SNAPI"><scannerID>2</scannerID></scanner>
              <scanner type="SNAPI"><scannerID>not a number</scannerID></scanner>
            </scanners>
            """;
        var list = ZebraCommands.ParseScanners(xml);
        Assert.Equal(2, list.Count);
        Assert.Equal(new ZebraScanner(1, "DS9308-SR4U2100AZN", "21123456789"), list[0]);
        Assert.Equal(new ZebraScanner(2, "", ""), list[1]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<scanners/>")]
    [InlineData("<scanners><scanner>")] // damaged: none, never an error
    public void NoScannersFromEmptyOrDamagedXml(string? xml) => Assert.Empty(ZebraCommands.ParseScanners(xml));

    [Fact]
    public void EachOutcomeHasItsBeepAndLight()
    {
        var c = new ZebraCodes();
        Assert.Equal((1, 43, 42, 1500), c.For(ZebraSignal.Saved));
        Assert.Equal((2, 45, 46, 1500), c.For(ZebraSignal.Warn));
        Assert.Equal((15, 47, 48, 3000), c.For(ZebraSignal.Bad));
    }

    [Fact]
    public void OffByDefaultAndCodesCanBeTunedInTheSettingsFile()
    {
        using var sb = new Sandbox();
        var f = sb.Paths.SettingsFile;
        var s = SettingsStore.Load(f);
        Assert.False(s.ZebraFeedback);
        Assert.True(s.ZebraKeyboardEmulator);

        File.WriteAllText(f, """{ "ZebraFeedback": true, "ZebraCodes": { "SavedBeep": 0, "GreenOn": 44 } }""");
        s = SettingsStore.Load(f);
        Assert.True(s.ZebraFeedback);
        Assert.Equal((0, 44, 42, 1500), s.ZebraCodes.For(ZebraSignal.Saved)); // the rest keep their defaults
    }
}
