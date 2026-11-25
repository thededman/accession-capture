using AccessionCapture.Core;

namespace AccessionCapture.Core.Tests;

/// <summary>A temp folder holding a fake app root and a fake share; deleted after the test.</summary>
public sealed class Sandbox : IDisposable
{
    public Sandbox()
    {
        Dir = Path.Combine(Path.GetTempPath(), "ac-test-" + Guid.NewGuid().ToString("N"));
        Paths = new AppPaths(Path.Combine(Dir, "app"));
        Share = Path.Combine(Dir, "share");
        Directory.CreateDirectory(Share);
        Log = new CaptureLog(Paths.Logs);
        Spool = new Spool(Paths, Log);
    }

    public string Dir { get; }
    public AppPaths Paths { get; }
    public string Share { get; set; }
    public CaptureLog Log { get; }
    public Spool Spool { get; }

    public Uploader Uploader(IShareFileSystem? fs = null) => new(Spool, Log, fs ?? new RealShareFileSystem(), () => Share)
    {
        FirstBackoff = TimeSpan.FromMilliseconds(5),
        MaxBackoff = TimeSpan.FromMilliseconds(20),
        IdleRescan = TimeSpan.FromMilliseconds(50),
    };

    public static byte[] Picture(int seed, int size = 200_000)
    {
        var b = new byte[size];
        new Random(seed).NextBytes(b);
        b[0] = 0xFF; b[1] = 0xD8; // looks like a JPEG; content does not matter here
        return b;
    }

    public string[] ShareFiles() => Directory.GetFiles(Share).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray()!;

    public string[] LogLines() =>
        Directory.GetFiles(Paths.Logs).SelectMany(File.ReadAllLines).ToArray();

    public void Dispose()
    {
        try { Directory.Delete(Dir, recursive: true); } catch { }
    }
}

/// <summary>
/// The real file system, except chosen operations throw like a dropped SMB connection, and a copy
/// can be cut short (a partial file left on the share, as a dropped write would).
/// </summary>
public sealed class FlakyShare(Func<string, int, bool> fail) : IShareFileSystem
{
    private readonly RealShareFileSystem _real = new();
    private int _calls;

    public FlakyShare(double failRate, int seed) : this(MakeRandom(failRate, seed)) { }

    private static Func<string, int, bool> MakeRandom(double rate, int seed)
    {
        var r = new Random(seed);
        return (_, _) => r.NextDouble() < rate;
    }

    public int Failures { get; private set; }

    private void Maybe(string op)
    {
        if (fail(op, Interlocked.Increment(ref _calls)))
        {
            Failures++;
            throw new IOException($"The network name cannot be found ({op}).");
        }
    }

    public bool DirectoryExists(string path) { Maybe("dir"); return _real.DirectoryExists(path); }
    public bool FileExists(string path) { Maybe("exists"); return _real.FileExists(path); }
    public long Length(string path) { Maybe("length"); return _real.Length(path); }
    public Stream OpenRead(string path) { Maybe("read"); return _real.OpenRead(path); }

    public void CopyTo(string localSource, string dest)
    {
        if (fail("copy", Interlocked.Increment(ref _calls)))
        {
            // Leave half a file behind, as a dropped connection mid-write does.
            var bytes = File.ReadAllBytes(localSource);
            File.WriteAllBytes(dest, bytes.AsSpan(0, bytes.Length / 2).ToArray());
            Failures++;
            throw new IOException("The specified network name is no longer available (copy).");
        }
        _real.CopyTo(localSource, dest);
    }

    public void MoveNoOverwrite(string source, string dest)
    {
        Maybe("move-before");
        _real.MoveNoOverwrite(source, dest);
        Maybe("move-after"); // the rename happened on the server but the reply was lost
    }

    public void Delete(string path) { Maybe("delete"); _real.Delete(path); }
}
