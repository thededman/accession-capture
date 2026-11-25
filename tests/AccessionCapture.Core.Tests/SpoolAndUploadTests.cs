using AccessionCapture.Core;

namespace AccessionCapture.Core.Tests;

public class SpoolTests
{
    [Fact]
    public void AddWritesPictureAndManifest()
    {
        using var sb = new Sandbox();
        var pic = Sandbox.Picture(1);
        var item = sb.Spool.Add(pic, "S26-1_Materials", DateTimeOffset.Now);

        Assert.Equal(pic, File.ReadAllBytes(sb.Spool.PicturePath(item)));
        var pending = Assert.Single(sb.Spool.Pending());
        Assert.Equal("S26-1_Materials", pending.BaseName);
        Assert.Equal(pic.Length, pending.Size);
    }

    [Fact]
    public void PendingIsOldestFirst()
    {
        using var sb = new Sandbox();
        var t = DateTimeOffset.Now;
        sb.Spool.Add(Sandbox.Picture(2), "B", t.AddSeconds(5));
        sb.Spool.Add(Sandbox.Picture(1), "A", t);
        Assert.Equal(["A", "B"], sb.Spool.Pending().Select(i => i.BaseName));
    }

    [Fact]
    public void RecoverSetsAsideHalfWrittenItemsWithoutDeletingThem()
    {
        using var sb = new Sandbox();
        var good = sb.Spool.Add(Sandbox.Picture(1), "Good", DateTimeOffset.Now);
        File.WriteAllBytes(Path.Combine(sb.Spool.Folder, "20261125-000000-000-DEAD.jpg"), Sandbox.Picture(2)); // crashed before manifest
        File.WriteAllText(Path.Combine(sb.Spool.Folder, "20261125-000000-001-BEEF.json"), "{}");                  // manifest, no picture
        File.WriteAllText(Path.Combine(sb.Spool.Folder, "x.json.tmp"), "half");

        Assert.Equal(3, sb.Spool.Recover());
        Assert.Equal(good.Id, Assert.Single(sb.Spool.Pending()).Id);
        Assert.Equal(3, Directory.GetFiles(sb.Spool.OrphanedFolder).Length);
        Assert.Equal(1, sb.Spool.OrphanCount);
        Assert.Contains(sb.LogLines(), l => l.Contains(LogEvents.Orphan));
    }

    [Fact]
    public void RefusesEmptyPictureOrName()
    {
        using var sb = new Sandbox();
        Assert.Throws<ArgumentException>(() => sb.Spool.Add([], "A", DateTimeOffset.Now));
        Assert.Throws<ArgumentException>(() => sb.Spool.Add(Sandbox.Picture(1), "", DateTimeOffset.Now));
        Assert.Empty(sb.Spool.Pending());
    }
}

public class UploaderTests
{
    [Fact]
    public void CopiesVerifiesAndClearsTheSpool()
    {
        using var sb = new Sandbox();
        var pic = Sandbox.Picture(1);
        var item = sb.Spool.Add(pic, "S26-1_Materials", DateTimeOffset.Now);
        using var up = sb.Uploader();
        UploadResult? got = null;
        up.Uploaded += r => got = r;

        Assert.True(up.TryUpload(item));

        Assert.Equal(["S26-1_Materials.jpg"], sb.ShareFiles());
        Assert.Equal(pic, File.ReadAllBytes(Path.Combine(sb.Share, "S26-1_Materials.jpg")));
        Assert.Empty(sb.Spool.Pending());
        Assert.False(got!.Renamed);
        Assert.Equal(ShareState.Reachable, up.State);
        Assert.Contains(sb.LogLines(), l => l.Contains(LogEvents.Uploaded) && l.Contains("S26-1_Materials.jpg") && l.Contains(pic.Length.ToString()));
    }

    [Fact]
    public void NeverOverwritesAndReportsTheRename()
    {
        using var sb = new Sandbox();
        var existing = Sandbox.Picture(99);
        File.WriteAllBytes(Path.Combine(sb.Share, "S26-1.jpg"), existing);
        File.WriteAllBytes(Path.Combine(sb.Share, "S26-1_2.jpg"), existing);
        var item = sb.Spool.Add(Sandbox.Picture(1), "S26-1", DateTimeOffset.Now);
        using var up = sb.Uploader();
        UploadResult? got = null;
        up.Uploaded += r => got = r;

        Assert.True(up.TryUpload(item));

        Assert.Equal("S26-1_3.jpg", got!.FinalName);
        Assert.True(got.Renamed);
        Assert.Equal(existing, File.ReadAllBytes(Path.Combine(sb.Share, "S26-1.jpg")));
        Assert.Contains(sb.LogLines(), l => l.Contains(LogEvents.Renamed) && l.Contains("S26-1_3.jpg"));
    }

    [Fact]
    public void TwoScansOfOneNameBothKept()
    {
        using var sb = new Sandbox();
        var t = DateTimeOffset.Now;
        var a = sb.Spool.Add(Sandbox.Picture(1), "S26-1", t);
        var b = sb.Spool.Add(Sandbox.Picture(2), "S26-1", t.AddSeconds(1));
        using var up = sb.Uploader();
        Assert.True(up.TryUpload(a));
        Assert.True(up.TryUpload(b));
        Assert.Equal(["S26-1.jpg", "S26-1_2.jpg"], sb.ShareFiles());
    }

    [Fact]
    public void ShareDownKeepsThePictureAndRetriesLater()
    {
        using var sb = new Sandbox();
        var realShare = sb.Share;
        sb.Share = Path.Combine(sb.Dir, "not-there");
        var item = sb.Spool.Add(Sandbox.Picture(1), "S26-1", DateTimeOffset.Now);
        using var up = sb.Uploader();

        Assert.False(up.TryUpload(item));
        Assert.Equal(ShareState.Unreachable, up.State);
        var still = Assert.Single(sb.Spool.Pending());
        Assert.Equal(1, still.Attempts);
        Assert.True(File.Exists(sb.Spool.PicturePath(still)));
        Assert.Contains(sb.LogLines(), l => l.Contains(LogEvents.Retry));

        sb.Share = realShare;
        Assert.True(up.TryUpload(still));
        Assert.Equal(["S26-1.jpg"], sb.ShareFiles());
        Assert.Empty(sb.Spool.Pending());
    }

    [Fact]
    public void RenameDoneButReplyLostDoesNotMakeADuplicate()
    {
        using var sb = new Sandbox();
        var item = sb.Spool.Add(Sandbox.Picture(1), "S26-1", DateTimeOffset.Now);
        var first = true;
        using var up = sb.Uploader(new FlakyShare((op, _) => op == "move-after" && first && !(first = false)));

        Assert.False(up.TryUpload(item));                // the rename happened; the reply was lost
        Assert.Equal(["S26-1.jpg"], sb.ShareFiles());
        Assert.True(up.TryUpload(sb.Spool.Pending()[0])); // finds its own file, no S26-1_2.jpg
        Assert.Equal(["S26-1.jpg"], sb.ShareFiles());
        Assert.Empty(sb.Spool.Pending());
    }

    [Fact]
    public void HalfCopiedFileIsNeverLeftUnderTheRealName()
    {
        using var sb = new Sandbox();
        var pic = Sandbox.Picture(1);
        var item = sb.Spool.Add(pic, "S26-1", DateTimeOffset.Now);
        var n = 0;
        using var up = sb.Uploader(new FlakyShare((op, _) => op == "copy" && n++ == 0));

        Assert.False(up.TryUpload(item));
        Assert.DoesNotContain("S26-1.jpg", sb.ShareFiles()); // only the ~ac_ temp holds the half file
        Assert.True(up.TryUpload(sb.Spool.Pending()[0]));
        Assert.Equal(["S26-1.jpg"], sb.ShareFiles());        // temp tidied away
        Assert.Equal(pic, File.ReadAllBytes(Path.Combine(sb.Share, "S26-1.jpg")));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void FlakyShareLosesNothingAndDuplicatesNothing(int seed)
    {
        using var sb = new Sandbox();
        var pics = new Dictionary<string, byte[]>();
        var t = DateTimeOffset.Now;
        for (var i = 0; i < 25; i++)
        {
            var name = i % 5 == 4 ? "S26-3" : $"S26-{i}"; // a few repeat scans of one case
            var pic = Sandbox.Picture(seed * 1000 + i, 20_000 + i);
            pics[Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pic))] = pic;
            sb.Spool.Add(pic, name, t.AddMilliseconds(i));
        }
        var flaky = new FlakyShare(0.3, seed);
        using var up = sb.Uploader(flaky);

        for (var guard = 0; sb.Spool.Pending().Count > 0; guard++)
        {
            Assert.True(guard < 5000, "uploads never finished");
            up.TryUpload(sb.Spool.Pending()[0]);
        }

        Assert.True(flaky.Failures > 10);
        var files = sb.ShareFiles();
        Assert.DoesNotContain(files, f => f.EndsWith(".partial"));
        Assert.Equal(25, files.Length);                     // every picture once, none twice
        var onShare = files.Select(f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(sb.Share, f))))).ToHashSet();
        Assert.Equal(pics.Keys.ToHashSet(), onShare);       // byte-for-byte the pictures taken
        Assert.Equal(["S26-3.jpg", "S26-3_2.jpg", "S26-3_3.jpg", "S26-3_4.jpg", "S26-3_5.jpg", "S26-3_6.jpg"],
            files.Where(f => f.StartsWith("S26-3.") || f.StartsWith("S26-3_")).ToArray());
    }

    [Fact]
    public async Task BackgroundLoopDrainsTheSpool()
    {
        using var sb = new Sandbox();
        using var up = sb.Uploader(new FlakyShare(0.2, 7));
        var uploaded = 0;
        up.Uploaded += _ => Interlocked.Increment(ref uploaded);
        up.Start();
        for (var i = 0; i < 10; i++) { sb.Spool.Add(Sandbox.Picture(i), $"C{i}", DateTimeOffset.Now.AddMilliseconds(i)); up.Wake(); }

        for (var w = 0; w < 200 && sb.Spool.Pending().Count > 0; w++) await Task.Delay(50);
        Assert.Empty(sb.Spool.Pending());
        Assert.Equal(10, uploaded);
        Assert.Equal(10, sb.ShareFiles().Length);
    }

    [Fact]
    public async Task QuickExistsCheckAnswersOrGivesUp()
    {
        using var sb = new Sandbox();
        File.WriteAllBytes(Path.Combine(sb.Share, "A.jpg"), [1]);
        using var up = sb.Uploader();
        Assert.True(await up.NameExistsOnShareAsync("A.jpg", TimeSpan.FromSeconds(2)));
        Assert.False(await up.NameExistsOnShareAsync("B.jpg", TimeSpan.FromSeconds(2)));

        using var slow = sb.Uploader(new SlowShare());
        Assert.Null(await slow.NameExistsOnShareAsync("A.jpg", TimeSpan.FromMilliseconds(50)));
    }

    private sealed class SlowShare : IShareFileSystem
    {
        public bool DirectoryExists(string path) => true;
        public bool FileExists(string path) { Thread.Sleep(500); return true; }
        public long Length(string path) => 0;
        public Stream OpenRead(string path) => Stream.Null;
        public void CopyTo(string localSource, string dest) { }
        public void MoveNoOverwrite(string source, string dest) { }
        public void Delete(string path) { }
    }
}
