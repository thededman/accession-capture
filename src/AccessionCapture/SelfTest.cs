using System.Diagnostics;
using System.IO;
using System.Text.Json;
using AccessionCapture.Camera;
using AccessionCapture.Core;

namespace AccessionCapture;

/// <summary>
/// AccessionCapture.exe --selftest [--share \\server\folder] [--camera "name"] [--out report.json] [--keep] [--frames-seconds 5]
///
/// Headless check against the real camera and the real share: opens the camera at full resolution,
/// measures the frame rate, takes and encodes a picture, then sends it through the same spool and
/// uploader the app uses (in a separate spool folder): a normal save, a second save of the same name
/// (must become _2, never overwrite), and a save while the share path is unreachable (must wait in
/// the spool, then copy when it is back). Test files on the share are deleted afterwards unless --keep.
/// Writes a JSON report; exit code 0 = every check passed.
/// </summary>
public static class SelfTest
{
    private sealed class Report
    {
        public string Version { get; set; } = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "";
        public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;
        public string Machine { get; set; } = Environment.MachineName;
        public string User { get; set; } = Environment.UserName;
        public int SessionId { get; set; } = Process.GetCurrentProcess().SessionId;
        public string Os { get; set; } = Environment.OSVersion.VersionString;
        public string Share { get; set; } = "";
        public List<Check> Checks { get; set; } = [];
        public bool Passed => Checks.Count > 0 && Checks.All(c => c.Ok);
    }

    private sealed record Check(string Name, bool Ok, string Detail, long Ms);

    public static async Task<int> RunAsync(string[] args)
    {
        string? Arg(string name)
        {
            var i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        var r = new Report { Share = Arg("--share") ?? App.Settings.SharePath };
        var outFile = Arg("--out") ?? Path.Combine(App.Paths.Root, "selftest-report.json");
        var keep = args.Contains("--keep", StringComparer.OrdinalIgnoreCase);
        var fpsSeconds = int.TryParse(Arg("--frames-seconds"), out var fs) ? fs : 5;

        async Task<T?> Step<T>(string name, Func<Task<(T value, string detail)>> body)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var (v, detail) = await body();
                r.Checks.Add(new Check(name, true, detail, sw.ElapsedMilliseconds));
                Console.WriteLine($"PASS  {name}: {detail}");
                return v;
            }
            catch (Exception e)
            {
                r.Checks.Add(new Check(name, false, e.Message, sw.ElapsedMilliseconds));
                Console.WriteLine($"FAIL  {name}: {e.Message}");
                return default;
            }
        }

        App.Log.Write("SELFTEST", "", 0, $"started; share {r.Share}");
        byte[]? jpeg = null;

        // ---------------------------------------------------------------- camera
        if (!args.Contains("--no-camera", StringComparer.OrdinalIgnoreCase))
        {
            await using var cam = new CameraService();
            var cams = await Step("Camera found", async () =>
            {
                var list = await CameraService.ListAsync();
                if (list.Count == 0) throw new Exception("Windows reports no colour camera.");
                return (list, string.Join("; ", list.Select(c => c.Name)));
            });

            var chosen = cams == null ? null :
                Arg("--camera") is { } want ? cams.FirstOrDefault(c => c.Name.Contains(want, StringComparison.OrdinalIgnoreCase))
                : CameraService.Choose(cams, App.Settings.CameraId, App.Settings.CameraName);

            var started = chosen != null && await Step("Camera opens at full resolution", async () =>
            {
                await cam.StartAsync(chosen);
                if (cam.Shared) throw new Exception($"Opened only in shared mode ({cam.FormatText}): another program holds the camera.");
                return (true, $"{chosen.Name}: {cam.FormatText}");
            });

            if (started)
            {
                await Step("Frames arrive", async () =>
                {
                    var sw = Stopwatch.StartNew();
                    while (cam.FrameCount == 0 && sw.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(20);
                    if (cam.FrameCount == 0) throw new Exception("No frame in 10 seconds.");
                    var first = sw.ElapsedMilliseconds;
                    var n0 = cam.FrameCount;
                    await Task.Delay(TimeSpan.FromSeconds(fpsSeconds));
                    var fps = (cam.FrameCount - n0) / (double)fpsSeconds;
                    if (fps < 2) throw new Exception($"Only {fps:0.0} frames a second.");
                    return (true, $"first frame after {first} ms; {fps:0.0} frames/s delivered over {fpsSeconds} s");
                });

                jpeg = await Step("Picture taken and encoded", async () =>
                {
                    var f = cam.Snapshot() ?? throw new Exception("No frame to take.");
                    if (DateTimeOffset.Now - f.TakenAt > TimeSpan.FromSeconds(2)) throw new Exception("The newest frame is stale.");
                    var sw = Stopwatch.StartNew();
                    var bytes = await CameraService.EncodeJpegAsync(f);
                    if (bytes.Length < 2 || bytes[0] != 0xFF || bytes[1] != 0xD8) throw new Exception("The output is not a JPEG.");
                    var (w, h) = JpegSize(bytes);
                    if (w != f.Width || h != f.Height) throw new Exception($"JPEG is {w} x {h}, frame was {f.Width} x {f.Height}.");
                    // A black or blank frame encodes very small at this size.
                    var blank = bytes.Length < f.Width * f.Height / 200;
                    return (bytes, $"{w} x {h}, {bytes.Length / 1024:N0} KB, encoded in {sw.ElapsedMilliseconds} ms{(blank ? " (very small: is the camera covered or dark?)" : "")}");
                });

                await Step("QR reader (codes in view are reported, none needed)", () => Task.Run(() =>
                {
                    var sw = Stopwatch.StartNew();
                    var gray = cam.GrayLatest(2, out var w, out var h) ?? throw new Exception("No frame to read.");
                    var half = QrReader.ReadWithSize(gray, w, h);
                    var halfMs = sw.ElapsedMilliseconds;
                    sw.Restart();
                    var full = cam.GrayLatest(1, out var fw, out var fh) ?? throw new Exception("No frame to read.");
                    var codes = QrReader.ReadWithSize(full, fw, fh);
                    var fullMs = sw.ElapsedMilliseconds;
                    // The codes are case numbers (patient information): report how many and how big, never what they say.
                    var count = codes.Concat(half).Select(c => c.Text).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                    var size = codes.Count == 0 ? "" :
                        $"; smallest about {codes.Min(c => c.WidthPx)} px wide ({(codes.Min(c => c.WidthPx) >= 80 ? "comfortable" : codes.Min(c => c.WidthPx) >= 55 ? "readable, little margin" : "too small for reliable reading: lower or zoom the camera")})";
                    return (true, $"one read takes {halfMs} ms at half size, {fullMs} ms at full size; {count} QR code(s) in view{size}");
                }));

                await Step("Camera recovers after restart", async () =>
                {
                    await cam.StopAsync();
                    await cam.StartAsync(chosen!);
                    var sw = Stopwatch.StartNew();
                    var n = cam.FrameCount;
                    while (cam.FrameCount == n && sw.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(20);
                    if (cam.FrameCount == n) throw new Exception("No frames after reopening.");
                    return (true, $"frames again after {sw.ElapsedMilliseconds} ms");
                });
            }
        }

        // ---------------------------------------------------------------- share, through the real spool + uploader code
        if (!args.Contains("--no-share", StringComparer.OrdinalIgnoreCase))
        {
            jpeg ??= SyntheticJpeg();
            var root = Path.Combine(App.Paths.Root, "selftest-spool");
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { /* fresh enough */ }
            var paths = new AppPaths(root);
            var spool = new Spool(paths, App.Log);
            var target = r.Share;
            using var up = new Uploader(spool, App.Log, new RealShareFileSystem(), () => target);
            var baseName = $"ACCESSION-CAPTURE-SELFTEST_{Environment.MachineName}_{DateTime.Now:yyyyMMdd-HHmmss}";
            var made = new List<string>();
            UploadResult? last = null;
            up.Uploaded += x => last = x;

            await Step("Share reachable", () => Task.Run(() =>
            {
                if (!Directory.Exists(target)) throw new Exception($"Cannot see {target} as {Environment.UserDomainName}\\{Environment.UserName}.");
                return (true, target);
            }));

            await Step("Save to share and verify", () => Task.Run(() =>
            {
                var sw = Stopwatch.StartNew();
                var item = spool.Add(jpeg, baseName, DateTimeOffset.Now);
                var local = sw.ElapsedMilliseconds;
                if (!up.TryUpload(item)) throw new Exception(up.LastError ?? "upload failed");
                made.Add(last!.FinalName);
                var size = new FileInfo(Path.Combine(target, last.FinalName)).Length;
                if (size != jpeg.Length) throw new Exception($"Size on share {size} != {jpeg.Length}.");
                if (spool.PendingCount != 0) throw new Exception("The spool was not cleared.");
                return (true, $"{last.FinalName}: saved locally in {local} ms, on share and verified in {sw.ElapsedMilliseconds} ms total");
            }));

            await Step("Same name again becomes _2 (nothing overwritten)", () => Task.Run(() =>
            {
                var other = (byte[])jpeg.Clone();
                other[^3] ^= 0x5A; // different bytes, same name
                var item = spool.Add(other, baseName, DateTimeOffset.Now);
                if (!up.TryUpload(item)) throw new Exception(up.LastError ?? "upload failed");
                made.Add(last!.FinalName);
                if (!last.Renamed || last.FinalName != baseName + "_2.jpg") throw new Exception($"Saved as {last.FinalName}, renamed={last.Renamed}.");
                var firstSize = new FileInfo(Path.Combine(target, baseName + ".jpg")).Length;
                if (firstSize != jpeg.Length) throw new Exception("The first file changed.");
                return (true, $"saved as {last.FinalName}, first file untouched");
            }));

            await Step("Share down: picture waits in the spool, then copies", () => Task.Run(() =>
            {
                target = Path.Combine(r.Share, $"~ac_missing_{Guid.NewGuid():N}");
                var item = spool.Add(jpeg, baseName + "_spooltest", DateTimeOffset.Now);
                if (up.TryUpload(item)) throw new Exception("Upload claimed success to a missing folder.");
                if (spool.PendingCount != 1 || !File.Exists(spool.PicturePath(item))) throw new Exception("The picture left the spool.");
                target = r.Share;
                if (!up.TryUpload(spool.Pending()[0])) throw new Exception(up.LastError ?? "retry failed");
                made.Add(last!.FinalName);
                return (true, $"kept in the spool while unreachable; copied as {last.FinalName} once back");
            }));

            await Step("Read-back speed", () => Task.Run(() =>
            {
                var sw = Stopwatch.StartNew();
                foreach (var f in made) _ = File.ReadAllBytes(Path.Combine(r.Share, f));
                return (true, $"{made.Count} file(s) read back in {sw.ElapsedMilliseconds} ms");
            }));

            if (!keep)
            {
                await Step("Test files removed from the share", () => Task.Run(() =>
                {
                    foreach (var f in made) File.Delete(Path.Combine(r.Share, f));
                    return (true, string.Join(", ", made));
                }));
            }
            try { Directory.Delete(root, true); } catch { /* local test spool */ }
        }

        // ---------------------------------------------------------------- Zebra desk scanner (optional, #14)
        await Step("Zebra scanner beeps on save (optional)", async () =>
        {
            if (!App.Settings.ZebraFeedback) return (true, "off in Settings: not used");
            var test = Zebra.ZebraLink.Instance.TestAsync();
            if (await Task.WhenAny(test, Task.Delay(15000)) != test) throw new Exception("the Zebra Scanner SDK did not answer within 15 s");
            var status = await test;
            if (!status.StartsWith("Connected", StringComparison.Ordinal)) throw new Exception(status);
            return (true, status + "; it should have beeped twice and lit green");
        });

        App.Log.Write("SELFTEST", "", 0, r.Passed ? "passed" : "FAILED: " + string.Join("; ", r.Checks.Where(c => !c.Ok).Select(c => c.Name)));
        var json = JsonSerializer.Serialize(r, new JsonSerializerOptions { WriteIndented = true });
        try { File.WriteAllText(outFile, json); } catch (Exception e) { Console.WriteLine("Could not write report: " + e.Message); }
        Console.WriteLine(r.Passed ? "ALL PASSED" : "FAILED");
        Console.WriteLine("Report: " + outFile);
        return r.Passed ? 0 : 1;
    }

    /// <summary>Width and height from a JPEG's SOF marker.</summary>
    internal static (int w, int h) JpegSize(byte[] b)
    {
        var i = 2;
        while (i + 9 < b.Length)
        {
            if (b[i] != 0xFF) { i++; continue; }
            var m = b[i + 1];
            var len = (b[i + 2] << 8) | b[i + 3];
            if (m is >= 0xC0 and <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC)
                return ((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
            i += 2 + len;
        }
        return (0, 0);
    }

    /// <summary>A stand-in picture for --no-camera runs (a 64 x 64 grey JPEG).</summary>
    private static byte[] SyntheticJpeg()
    {
        var f = new Frame(Enumerable.Repeat((byte)128, 64 * 64 * 4).ToArray(), 64, 64, 256, DateTimeOffset.Now);
        return CameraService.EncodeJpegAsync(f).GetAwaiter().GetResult();
    }
}
