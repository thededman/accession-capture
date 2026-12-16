using System.IO;
using System.Media;

namespace AccessionCapture;

/// <summary>
/// Distinct sounds, made in memory (no dependency on Windows' sound scheme, which may be muted):
/// saved = one short high beep; warning = three rising beeps; not saved = a long low buzz.
/// </summary>
public static class Beeper
{
    private static readonly byte[] SavedWav = Tones((1320, 110, 0));
    private static readonly byte[] WarnWav = Tones((660, 140, 70), (880, 140, 70), (1100, 220, 0));
    private static readonly byte[] BadWav = Tones((220, 260, 60), (220, 700, 0));

    // The Zebra desk scanner (when set up, #14) beeps and lights for the same three outcomes.
    public static void Saved() { Play(SavedWav); Zebra.ZebraLink.Instance.Signal(Core.ZebraSignal.Saved); }
    public static void Warn() { Play(WarnWav); Zebra.ZebraLink.Instance.Signal(Core.ZebraSignal.Warn); }
    public static void Bad() { Play(BadWav); Zebra.ZebraLink.Instance.Signal(Core.ZebraSignal.Bad); }

    private static void Play(byte[] wav)
    {
        try
        {
            var p = new SoundPlayer(new MemoryStream(wav));
            p.Play(); // asynchronous; never blocks the scan flow
        }
        catch (Exception) { /* no audio device: the banner still shows */ }
    }

    /// <summary>16-bit mono PCM WAV from (Hz, ms, gap ms) steps, with short fades so there are no clicks.</summary>
    private static byte[] Tones(params (int hz, int ms, int gapMs)[] steps)
    {
        const int rate = 22050;
        var samples = new List<short>();
        foreach (var (hz, ms, gap) in steps)
        {
            var n = rate * ms / 1000;
            var fade = rate * 8 / 1000;
            for (var i = 0; i < n; i++)
            {
                var env = Math.Min(1.0, Math.Min(i, n - i) / (double)fade);
                // A square-ish wave (fundamental + 3rd harmonic) carries in a noisy lab better than a pure sine.
                var t = 2 * Math.PI * hz * i / rate;
                var v = (Math.Sin(t) + Math.Sin(3 * t) / 3) * 0.55 * env;
                samples.Add((short)(v * short.MaxValue));
            }
            samples.AddRange(Enumerable.Repeat((short)0, rate * gap / 1000));
        }
        using var ms2 = new MemoryStream();
        using var w = new BinaryWriter(ms2);
        var dataLen = samples.Count * 2;
        w.Write("RIFF"u8); w.Write(36 + dataLen); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(dataLen);
        foreach (var s in samples) w.Write(s);
        w.Flush();
        return ms2.ToArray();
    }
}
