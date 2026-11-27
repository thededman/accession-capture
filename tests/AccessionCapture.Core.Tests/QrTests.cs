using System.Diagnostics;
using AccessionCapture.Core;
using ZXing;
using ZXing.Common;

namespace AccessionCapture.Core.Tests;

/// <summary>Synthetic camera frames: a grey textured desk with codes drawn on it.</summary>
internal sealed class FakeFrame
{
    public const int W = 3264, H = 2448;
    public readonly byte[] Bgra = new byte[W * H * 4];
    public int Stride => W * 4;

    public FakeFrame(int seed = 1)
    {
        var r = new Random(seed);
        for (var i = 0; i < Bgra.Length; i += 4)
        {
            var v = (byte)(150 + r.Next(40)); // a mottled desk, not a clean white page
            Bgra[i] = v; Bgra[i + 1] = v; Bgra[i + 2] = (byte)Math.Min(255, v + 10); Bgra[i + 3] = 255;
        }
    }

    /// <summary>Draws a code centred at (cx, cy), <paramref name="size"/> pixels across, turned by <paramref name="degrees"/>.</summary>
    public FakeFrame Draw(BarcodeFormat format, string text, int cx, int cy, int size, double degrees = 0)
    {
        var m = new MultiFormatWriter().encode(text, format, 0, 0, new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = 2 });
        var a = degrees * Math.PI / 180;
        var (cos, sin) = (Math.Cos(a), Math.Sin(a));
        var half = size * 0.75; // covers the rotated square
        for (var y = (int)(cy - half); y < cy + half; y++)
        for (var x = (int)(cx - half); x < cx + half; x++)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) continue;
            // Map back into the code's own square.
            var dx = x - cx; var dy = y - cy;
            var u = (dx * cos + dy * sin) / size + 0.5;
            var v = (-dx * sin + dy * cos) / size + 0.5;
            if (u < 0 || v < 0 || u >= 1 || v >= 1) continue;
            var dark = m[(int)(u * m.Width), (int)(v * m.Height)];
            var px = (byte)(dark ? 30 : 235); // printed black on white paper, as a camera sees it
            var i = (y * W + x) * 4;
            Bgra[i] = px; Bgra[i + 1] = px; Bgra[i + 2] = px;
        }
        return this;
    }

    public IReadOnlyList<string> Read(int factor = 2)
    {
        var g = QrReader.ToGray(Bgra, W, H, Stride, factor, out var w, out var h);
        return QrReader.Read(g, w, h);
    }
}

public class QrReaderTests
{
    [Fact]
    public void ReadsAFolderCodeAtHalfSize()
    {
        var f = new FakeFrame().Draw(BarcodeFormat.QR_CODE, "TEST-26-00123", 900, 700, 260);
        var sw = Stopwatch.StartNew();
        Assert.Equal(["TEST-26-00123"], f.Read());
        Assert.True(sw.ElapsedMilliseconds < 2000, $"took {sw.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData(30)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(-45)]
    public void ReadsAFolderTurnedAnyWay(double degrees) =>
        Assert.Equal(["TEST-26-00123"], new FakeFrame().Draw(BarcodeFormat.QR_CODE, "TEST-26-00123", 1600, 1200, 300, degrees).Read());

    [Fact]
    public void ReadsTwoCodesAsTwo()
    {
        var f = new FakeFrame()
            .Draw(BarcodeFormat.QR_CODE, "TEST-26-00123", 800, 800, 280)
            .Draw(BarcodeFormat.QR_CODE, "TEST-26-00999", 2400, 1600, 280);
        Assert.Equal(["TEST-26-00123", "TEST-26-00999"], f.Read().Order().ToArray());
    }

    [Fact]
    public void IgnoresDataMatrixAndOneDBarcodes()
    {
        var f = new FakeFrame()
            .Draw(BarcodeFormat.DATA_MATRIX, "SLIDE-A1-HE", 800, 800, 220)
            .Draw(BarcodeFormat.CODE_128, "SLIDE-A2", 2200, 900, 500);
        Assert.Empty(f.Read());
    }

    [Fact]
    public void NothingInViewReadsNothing() => Assert.Empty(new FakeFrame().Read());

    [Fact]
    public void CodeTextIsCleanedForAFileName() =>
        Assert.Equal(["TEST2600123"], new FakeFrame().Draw(BarcodeFormat.QR_CODE, " TEST/26:00123\r\n", 1000, 1000, 300).Read());

    [Fact]
    public void GrayHalvesTheFrameAndAveragesBlocks()
    {
        var bgra = new byte[4 * 4 * 4];
        for (var i = 0; i < bgra.Length; i += 4) { bgra[i] = bgra[i + 1] = bgra[i + 2] = 200; }
        var g = QrReader.ToGray(bgra, 4, 4, 16, 2, out var w, out var h);
        Assert.Equal((2, 2), (w, h));
        Assert.All(g, v => Assert.InRange(v, 198, 200));
    }
}

public class CaseQrTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset At(double s) => T0.AddSeconds(s);

    [Fact]
    public void FillsOnlyAfterTwoMatchingReads()
    {
        var t = new CaseQrTracker();
        t.Observe(["A1"], At(0));
        Assert.Null(t.FillFor(""));        // one read could be a misread
        t.Observe(["A1"], At(0.3));
        Assert.Equal("A1", t.FillFor(""));
    }

    [Fact]
    public void NeverFillsABoxThatHasText()
    {
        var t = new CaseQrTracker();
        t.Observe(["A1"], At(0)); t.Observe(["A1"], At(0.3));
        Assert.Null(t.FillFor("B2"));
    }

    [Fact]
    public void AFlickeringMisreadDoesNotFill()
    {
        var t = new CaseQrTracker();
        t.Observe(["A1"], At(0)); t.Observe(["A7"], At(0.3)); t.Observe(["A1"], At(0.6));
        Assert.Null(t.FillFor(""));
    }

    [Fact]
    public void AHandPassingOverTheCodeDoesNotDropIt()
    {
        var t = new CaseQrTracker();
        t.Observe(["A1"], At(0)); t.Observe(["A1"], At(0.3));
        t.Observe([], At(1.0));
        Assert.Equal("A1", t.Current);
        t.Observe([], At(2.0)); // gone for over 1.5 s
        Assert.Null(t.Current);
        Assert.Equal(QrView.None, t.View);
    }

    [Fact]
    public void TwoCodesFillNothing()
    {
        var t = new CaseQrTracker();
        t.Observe(["A1", "B2"], At(0)); t.Observe(["A1", "B2"], At(0.3));
        Assert.Equal(QrView.Several, t.View);
        Assert.Null(t.FillFor(""));
    }

    [Fact]
    public void ASecondCodeReadOnlyNowAndThenStillBlocksTheFill()
    {
        // Found on the camera test (Nov 27): a sheet with two folder codes in view; the reader decoded
        // only one of them in most frames, and that one filled the box.
        var t = new CaseQrTracker();
        t.Observe(["B2"], At(0));
        t.Observe(["A1"], At(0.3));      // the other code, caught once
        t.Observe(["B2"], At(0.6));
        t.Observe(["B2"], At(0.9));
        Assert.Equal(QrView.Several, t.View);
        Assert.Null(t.FillFor(""));
        t.Observe(["B2"], At(2.0));      // A1 not read for 1.7 s: really gone
        t.Observe(["B2"], At(2.3));
        Assert.Equal("B2", t.FillFor(""));
    }

    [Fact]
    public void MismatchBlocksAndMatchingClears()
    {
        var t = new CaseQrTracker();
        t.Observe(["A1"], At(0)); t.Observe(["A1"], At(0.3));
        Assert.Equal(["A1"], t.MismatchWith("B2"));
        Assert.Null(t.MismatchWith("a1"));   // same number, any case
        Assert.Null(t.MismatchWith(""));
    }

    [Fact]
    public void WithTwoCodesTheBoxMayMatchEither()
    {
        var t = new CaseQrTracker();
        t.Observe(["A1", "B2"], At(0));
        Assert.Null(t.MismatchWith("B2"));
        Assert.Equal(["A1", "B2"], t.MismatchWith("C3"));
    }

    [Fact]
    public void NothingInViewNeverBlocks()
    {
        var t = new CaseQrTracker();
        Assert.Null(t.MismatchWith("B2"));
    }

    [Fact]
    public void TheFolderJustSavedDoesNotRefillOrBlock()
    {
        var t = new CaseQrTracker();
        t.Observe(["A1"], At(0)); t.Observe(["A1"], At(0.3));
        t.Saved("A1", At(1));
        t.Observe(["A1"], At(1.3)); // still lying under the camera
        Assert.Null(t.FillFor(""));
        Assert.Null(t.MismatchWith("B2"));  // tech scans the next case by hand: not blocked by the old folder
    }

    [Fact]
    public void TheNextFolderFillsWhileTheSavedOneIsIgnored()
    {
        var t = new CaseQrTracker();
        t.Observe(["A1"], At(0)); t.Observe(["A1"], At(0.3));
        t.Saved("A1", At(1));
        t.Observe(["B2"], At(1.3)); t.Observe(["B2"], At(1.6));
        Assert.Equal("B2", t.FillFor(""));
    }

    [Fact]
    public void TheSavedFolderCanFillAgainAfterLeavingView()
    {
        var t = new CaseQrTracker();
        t.Observe(["A1"], At(0)); t.Observe(["A1"], At(0.3));
        t.Saved("A1", At(1));
        t.Observe([], At(1.5)); t.Observe([], At(2.2)); // gone over 1 s (and past the 1.5 s hold)
        t.Observe(["A1"], At(3.0)); t.Observe(["A1"], At(3.3));
        Assert.Equal("A1", t.FillFor(""));
    }
}
