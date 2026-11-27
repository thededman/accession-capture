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

    /// <summary>Draws a code centred at (cx, cy), <paramref name="size"/> pixels across (margin included), turned by <paramref name="degrees"/>.</summary>
    public FakeFrame Draw(BarcodeFormat format, string text, int cx, int cy, int size, double degrees = 0, int margin = 2)
    {
        var m = new MultiFormatWriter().encode(text, format, 0, 0, new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = margin });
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

    /// <summary>A solid dark block, like a line of printed text beside a code.</summary>
    public FakeFrame Dark(int x0, int y0, int x1, int y1)
    {
        for (var y = y0; y < y1; y++)
        for (var x = x0; x < x1; x++)
        {
            var i = (y * W + x) * 4;
            Bgra[i] = Bgra[i + 1] = Bgra[i + 2] = 30;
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

public class QrSizeTests
{
    // A real case label: 0.87" square, its QR code about 0.22" wide. Under a 3264-px-wide camera that
    // covers ~11" (letter) the code is ~65 px; covering ~16.5" (tabloid) it is ~44 px.
    [Theory]
    [InlineData(65)]
    [InlineData(90)]
    [InlineData(200)]
    public void ReportsAboutHowWideTheCodeIs(int codePx)
    {
        // Draw() sizes include a 2-module margin each side; a short case number is a 21-module code.
        var drawn = codePx * 25 / 21;
        var f = new FakeFrame().Draw(BarcodeFormat.QR_CODE, "TEST-26-00125", 1600, 1200, drawn);
        var g = QrReader.ToGray(f.Bgra, FakeFrame.W, FakeFrame.H, f.Stride, 1, out var w, out var h);
        var code = Assert.Single(QrReader.ReadWithSize(g, w, h));
        Assert.Equal("TEST-26-00125", code.Text);
        Assert.InRange(code.WidthPx, codePx * 0.8, codePx * 1.2);
    }

    [Theory]
    [InlineData(1, 65)]
    [InlineData(1, 90)]
    [InlineData(2, 65)]
    public void ALabelCodeWithAThinMarginAndTextBesideItReads(int margin, int codePx)
    {
        // CaseVu labels print the QR code close to the label's edge and text: margins of a module or two.
        var modules = 21 + 2 * margin;
        var drawn = codePx * modules / 21;
        var f = new FakeFrame();
        // White label around it, then dark "text" right at the code's margin on the right.
        f.Draw(BarcodeFormat.QR_CODE, "TEST-26-00125", 1600, 1200, drawn, margin: margin);
        f.Dark(1600 + drawn / 2 + 1, 1200 - drawn / 2, 1600 + drawn / 2 + 60, 1200 - drawn / 2 + 12);
        f.Dark(1600 + drawn / 2 + 1, 1200, 1600 + drawn / 2 + 50, 1212);
        Assert.Equal(["TEST-26-00125"], f.Read(factor: 1));
    }

    [Fact]
    public void ALabelSizedCodeAtTabloidFieldReadsAtFullSize()
    {
        var f = new FakeFrame().Draw(BarcodeFormat.QR_CODE, "TEST-26-00125", 2000, 900, 44 * 25 / 21);
        Assert.Equal(["TEST-26-00125"], f.Read(factor: 1));
    }
}

public class EndingsTests
{
    [Fact]
    public void DefaultsAreMaterialsThenDocs() =>
        Assert.Equal(["_MATERIALS", "_DOCS"], new AppSettings().Endings);

    [Fact]
    public void CleanedForFileNamesWithoutBlanksOrRepeats() =>
        Assert.Equal(["_MATERIALS", "_DOCS", "_SLIDES"],
            AppSettings.CleanEndings([" _MATERIALS ", "", "_docs/", "_DOCS", "_SLIDES"]).Select(e => e.ToUpperInvariant()));

    [Fact]
    public void AtMostFourAndNeverNone()
    {
        Assert.Equal(4, AppSettings.CleanEndings(["_A", "_B", "_C", "_D", "_E"]).Count);
        Assert.Equal(AppSettings.DefaultEndings, AppSettings.CleanEndings(["", "  ", "/"]));
        Assert.Equal(AppSettings.DefaultEndings, AppSettings.CleanEndings(null));
    }
}

public class CaseQrTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 9, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset At(double s) => T0.AddSeconds(s);

    private static CaseQrTracker Seeing(params (string[] codes, double at)[] reads)
    {
        var t = new CaseQrTracker();
        foreach (var (codes, at) in reads) t.Observe(codes, At(at));
        return t;
    }

    [Fact]
    public void FillsAnEmptyBoxOnlyAfterTwoMatchingReads()
    {
        var t = Seeing((["A1"], 0));
        Assert.Null(t.FillFor("", cameraOwnsBox: false));   // one read could be a misread
        t.Observe(["A1"], At(0.3));
        Assert.Equal("A1", t.FillFor("", cameraOwnsBox: false));
    }

    [Fact]
    public void AFlickeringMisreadDoesNotFill() =>
        Assert.Null(Seeing((["A1"], 0), (["A7"], 0.3), (["A1"], 0.6)).FillFor("", false));

    [Fact]
    public void AHandPassingOverTheCodeDoesNotDropIt()
    {
        var t = Seeing((["A1"], 0), (["A1"], 0.3), ([], 1.0));
        Assert.Equal("A1", t.Current);
        t.Observe([], At(2.0)); // not read for 1.7 s
        Assert.Null(t.Current);
        Assert.Equal(QrView.None, t.View);
    }

    [Fact]
    public void TheNextCasesLabelReplacesANumberTheCameraFilled()
    {
        // MATERIALS and DOCS saved for A1; the next case's label goes under the camera.
        var t = Seeing((["A1"], 0), (["A1"], 0.3), ([], 2.0), (["B2"], 2.3), (["B2"], 2.6));
        Assert.Equal("B2", t.FillFor("A1", cameraOwnsBox: true));
        Assert.Equal(QrBlock.None, t.BlockFor("B2"));
    }

    [Fact]
    public void TheSameLabelStaysForASecondPicture()
    {
        var t = Seeing((["A1"], 0), (["A1"], 0.3));
        Assert.Null(t.FillFor("A1", cameraOwnsBox: true)); // already there: nothing to change
        Assert.Equal(QrBlock.None, t.BlockFor("A1"));
    }

    [Fact]
    public void AHandTypedNumberIsNeverOverwrittenButADifferentLabelBlocks()
    {
        var t = Seeing((["A1"], 0), (["A1"], 0.3));
        Assert.Null(t.FillFor("B2", cameraOwnsBox: false));
        Assert.Equal(QrBlock.Mismatch, t.BlockFor("B2"));
        Assert.Equal(QrBlock.None, t.BlockFor("a1"));      // same number, any case
    }

    [Fact]
    public void TwoLabelsInViewFillNothingAndBlockSavingWhateverTheBoxSays()
    {
        var t = Seeing((["A1", "B2"], 0));
        Assert.Equal(QrView.Several, t.View);
        Assert.Null(t.FillFor("", false));
        Assert.Null(t.FillFor("A1", true));
        Assert.Equal(QrBlock.Several, t.BlockFor("A1"));  // even when the box matches one of them
        Assert.Equal(QrBlock.None, t.BlockFor(""));        // nothing to save yet
    }

    [Fact]
    public void ASecondCodeReadOnlyNowAndThenStillBlocks()
    {
        // Found on the camera test (Nov 27): two folder codes in view, the reader decoded only one of
        // them in most frames, and that one filled the box.
        var t = Seeing((["B2"], 0), (["A1"], 0.3), (["B2"], 0.6), (["B2"], 0.9));
        Assert.Equal(QrView.Several, t.View);
        Assert.Null(t.FillFor("", false));
        t.Observe(["B2"], At(2.0)); t.Observe(["B2"], At(2.3)); // A1 not read for 2 s: really gone
        Assert.Equal("B2", t.FillFor("", false));
    }

    [Fact]
    public void SwappingCasesPassesThroughABlockedMomentNotAWrongSave()
    {
        // Old label still there while the new one arrives: for that moment saving is refused, so a
        // tap cannot save the new samples under the old number.
        var t = Seeing((["A1"], 0), (["A1"], 0.3), (["A1", "B2"], 0.6));
        Assert.Equal(QrBlock.Several, t.BlockFor("A1"));
    }

    [Fact]
    public void NothingInViewNeverBlocks() => Assert.Equal(QrBlock.None, new CaseQrTracker().BlockFor("B2"));

    [Fact]
    public void AfterEscTheLabelStillInViewFillsAgain()
    {
        var t = Seeing((["A1"], 0), (["A1"], 0.3), (["A1"], 0.6));
        Assert.Equal("A1", t.FillFor("", cameraOwnsBox: false));
    }
}
