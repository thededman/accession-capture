using System.Globalization;
using System.Xml.Linq;

namespace AccessionCapture.Core;

/// <summary>What the app tells the Zebra scanner after a tap: the same three outcomes the PC beeps for.</summary>
public enum ZebraSignal { Saved, Warn, Bad }

/// <summary>One scanner the Zebra Scanner SDK (CoreScanner) reports.</summary>
public sealed record ZebraScanner(int Id, string Model, string Serial);

/// <summary>
/// The Zebra Scanner SDK's command text, kept apart from the COM calls so it can be tested anywhere.
/// The SDK talks to the scanner only in USB SNAPI (or IBM) mode: in USB HID Keyboard mode it cannot send commands.
/// </summary>
public static class ZebraCommands
{
    /// <summary>The SDK's ProgID; present only where the Zebra Scanner SDK is installed.</summary>
    public const string ProgId = "CoreScanner.CoreScanner";
    /// <summary>SCANNER_TYPES_ALL, for Open().</summary>
    public const short AllScannerTypes = 1;
    /// <summary>SET_ACTION: sound the beeper or switch an LED (the value is the action code).</summary>
    public const int SetAction = 6000;
    /// <summary>KEYBOARD_EMULATOR_ENABLE: the SDK types each scan as keystrokes, as the scanner did in HID Keyboard mode.</summary>
    public const int KeyboardEmulatorEnable = 6300;

    public static string ActionXml(int scannerId, int action) =>
        $"<inArgs><scannerID>{scannerId.ToString(CultureInfo.InvariantCulture)}</scannerID><cmdArgs><arg-int>{action.ToString(CultureInfo.InvariantCulture)}</arg-int></cmdArgs></inArgs>";

    public static string KeyboardEmulatorXml(bool on) =>
        $"<inArgs><cmdArgs><arg-bool>{(on ? "TRUE" : "FALSE")}</arg-bool></cmdArgs></inArgs>";

    /// <summary>The scanners in GetScanners' XML. Damaged or empty XML gives none, never an error.</summary>
    public static IReadOnlyList<ZebraScanner> ParseScanners(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return [];
        try
        {
            return XDocument.Parse(xml).Descendants("scanner")
                .Select(s => (id: (string?)s.Element("scannerID"), model: (string?)s.Element("modelnumber"), serial: (string?)s.Element("serialnumber")))
                .Where(s => int.TryParse(s.id?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                .Select(s => new ZebraScanner(int.Parse(s.id!.Trim(), CultureInfo.InvariantCulture), (s.model ?? "").Trim(), (s.serial ?? "").Trim()))
                .ToList();
        }
        catch (System.Xml.XmlException)
        {
            return [];
        }
    }
}

/// <summary>
/// The beep and LED codes for each outcome (Zebra's SET_ACTION values). Kept in settings.json so IT can
/// change them on the station without a new build if a scanner model reads a code differently.
/// </summary>
public sealed class ZebraCodes
{
    // Zebra's table: 0-4 one to five high short beeps, 5-9 low short, 10-14 high long, 15-19 low long;
    // LEDs: 43 green on / 42 off, 45 amber on / 46 off, 47 red on / 48 off.
    public int SavedBeep { get; set; } = 1;   // two high short beeps (the scanner's own read beep is one)
    public int WarnBeep { get; set; } = 2;    // three high short beeps, like the PC's three rising beeps
    public int BadBeep { get; set; } = 15;    // one low long beep, like the PC's long low buzz
    public int GreenOn { get; set; } = 43;
    public int GreenOff { get; set; } = 42;
    public int AmberOn { get; set; } = 45;
    public int AmberOff { get; set; } = 46;
    public int RedOn { get; set; } = 47;
    public int RedOff { get; set; } = 48;
    /// <summary>How long the LED stays lit, in milliseconds (NOT SAVED stays twice as long).</summary>
    public int LedMs { get; set; } = 1500;

    /// <summary>The actions for one outcome, in order: the beep, the LED on, then (after LedMs) the LED off.</summary>
    public (int beep, int ledOn, int ledOff, int ms) For(ZebraSignal s) => s switch
    {
        ZebraSignal.Saved => (SavedBeep, GreenOn, GreenOff, LedMs),
        ZebraSignal.Warn => (WarnBeep, AmberOn, AmberOff, LedMs),
        _ => (BadBeep, RedOn, RedOff, LedMs * 2),
    };
}
