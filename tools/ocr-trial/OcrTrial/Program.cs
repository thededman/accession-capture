// OCR trial (issue #21): can Windows' built-in text reader find the case number on the paperwork?
//
//   OcrTrial <folder of .png/.jpg> [expected.csv] [--text]
//
// expected.csv lines are "<file-name prefix>,<case number>"; a picture is scored against the longest prefix
// that starts its name. Without it, the tool only lists what it finds. --text also prints everything read.
// Everything runs on this PC: Windows.Media.Ocr is offline. Use mock forms or TEST numbers only.

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;

var argv = args.Where(a => !a.StartsWith("--")).ToArray();
var showText = args.Contains("--text");
if (argv.Length < 1 || !Directory.Exists(argv[0]))
{
    Console.Error.WriteLine("usage: OcrTrial <folder of pictures> [expected.csv] [--text]");
    return 2;
}

var engine = OcrEngine.TryCreateFromLanguage(new Language("en-US")) ?? OcrEngine.TryCreateFromUserProfileLanguages();
if (engine == null)
{
    Console.Error.WriteLine("No Windows OCR language is installed (Settings > Time & language > Language: add English with OCR).");
    return 3;
}
Console.Error.WriteLine($"Windows OCR: {engine.RecognizerLanguage.LanguageTag}, largest picture side {OcrEngine.MaxImageDimension} px");

var expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
if (argv.Length > 1)
    foreach (var line in File.ReadAllLines(argv[1]))
        if (line.Split(',') is [var prefix, var number] && prefix.Length > 0) expected[prefix.Trim()] = number.Trim();

var files = Directory.GetFiles(argv[0])
    .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

Console.WriteLine("picture,expected,result,found,fixed_by_rules,ms,width,height,mock_form_in_view");
var tally = new Dictionary<string, int>();
foreach (var path in files)
{
    var name = Path.GetFileNameWithoutExtension(path);
    var want = expected.Where(e => name.StartsWith(e.Key, StringComparison.OrdinalIgnoreCase))
                       .OrderByDescending(e => e.Key.Length).Select(e => e.Value).FirstOrDefault();

    var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
    using var stream = await file.OpenReadAsync();
    var decoder = await BitmapDecoder.CreateAsync(stream);
    SoftwareBitmap bitmap;
    var max = OcrEngine.MaxImageDimension;
    if (decoder.PixelWidth > max || decoder.PixelHeight > max)
    {
        var k = (double)max / Math.Max(decoder.PixelWidth, decoder.PixelHeight);
        var t = new BitmapTransform { ScaledWidth = (uint)(decoder.PixelWidth * k), ScaledHeight = (uint)(decoder.PixelHeight * k), InterpolationMode = BitmapInterpolationMode.Fant };
        bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, t, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
    }
    else
        bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

    var sw = Stopwatch.StartNew();
    var result = await engine.RecognizeAsync(bitmap);
    sw.Stop();

    var lines = result.Lines.Select(l => l.Text).ToList();
    var found = CaseFinder.Find(lines);
    var numbers = found.Select(f => f.Number).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    string verdict = want == null ? (numbers.Count == 0 ? "none" : numbers.Count == 1 ? "one" : "several")
        : numbers.Count == 0 ? "none"
        : numbers.Count > 1 ? (numbers.Contains(want, StringComparer.OrdinalIgnoreCase) ? "several-incl-right" : "several-wrong")
        : string.Equals(numbers[0], want, StringComparison.OrdinalIgnoreCase) ? "right" : "WRONG";
    tally[verdict] = tally.GetValueOrDefault(verdict) + 1;

    Console.WriteLine(string.Join(",", name, want ?? "", verdict, string.Join(" ", numbers),
        string.Join(" ", found.Where(f => f.Fixed).Select(f => f.Raw.Replace(",", ";") + "->" + f.Number)),
        sw.ElapsedMilliseconds, bitmap.PixelWidth, bitmap.PixelHeight,
        lines.Any(l => l.Contains("MOCK", StringComparison.OrdinalIgnoreCase) || l.Contains("NOT A REAL", StringComparison.OrdinalIgnoreCase)) ? "yes" : "no"));
    if (showText) foreach (var l in lines) Console.WriteLine("    | " + l);
}
Console.Error.WriteLine($"{files.Count} pictures: " + string.Join(", ", tally.OrderBy(t => t.Key).Select(t => $"{t.Key} {t.Value}")));
return 0;

/// <summary>Finds case-number shapes (letters, two-digit year, dash, digits: S26-1234, R26-12345) in OCR text.</summary>
static class CaseFinder
{
    // Digit places allow the letters OCR mistakes for digits; the prefix allows only letters.
    private const string D = "[0-9OoQDIl|SsBZz]";
    private static readonly Regex Shape = new(
        $@"(?<![A-Za-z0-9])(?<pre>[A-Z]{{1,3}})\s?(?<yy>{D}{{2}})\s?[-–—]\s?(?<num>{D}{{4,6}})(?![A-Za-z0-9])", RegexOptions.CultureInvariant);

    public sealed record Hit(string Raw, string Number, bool Fixed);

    public static List<Hit> Find(IEnumerable<string> lines)
    {
        var hits = new List<Hit>();
        foreach (var line in lines)
            foreach (Match m in Shape.Matches(line))
            {
                var yy = Digits(m.Groups["yy"].Value);
                var num = Digits(m.Groups["num"].Value);
                var number = $"{m.Groups["pre"].Value}{yy}-{num}";
                var plain = $"{m.Groups["pre"].Value}{m.Groups["yy"].Value}-{m.Groups["num"].Value}";
                hits.Add(new Hit(m.Value, number, !string.Equals(plain, number, StringComparison.Ordinal) || m.Value != plain));
            }
        return hits;
    }

    private static string Digits(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var c in s)
            b.Append(c switch
            {
                'O' or 'o' or 'Q' or 'D' => '0',
                'I' or 'l' or '|' => '1',
                'S' or 's' => '5',
                'B' => '8',
                'Z' or 'z' => '2',
                _ => c,
            });
        return b.ToString();
    }
}
