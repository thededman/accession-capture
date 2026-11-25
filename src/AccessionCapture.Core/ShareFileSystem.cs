namespace AccessionCapture.Core;

/// <summary>The few file operations the uploader does on the share, so tests can make them fail.</summary>
public interface IShareFileSystem
{
    bool DirectoryExists(string path);
    bool FileExists(string path);
    long Length(string path);
    Stream OpenRead(string path);
    /// <summary>Copies a local file to the share, flushing it before returning. Replaces <paramref name="dest"/> if it exists (only ever our own temp file).</summary>
    void CopyTo(string localSource, string dest);
    /// <summary>Renames without replacing: throws <see cref="IOException"/> if <paramref name="dest"/> exists.</summary>
    void MoveNoOverwrite(string source, string dest);
    void Delete(string path);
}

public sealed class RealShareFileSystem : IShareFileSystem
{
    public bool DirectoryExists(string path) => Directory.Exists(path);
    public bool FileExists(string path) => File.Exists(path);
    public long Length(string path) => new FileInfo(path).Length;
    public Stream OpenRead(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);

    public void CopyTo(string localSource, string dest)
    {
        using var src = new FileStream(localSource, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.WriteThrough);
        src.CopyTo(dst);
        dst.Flush(flushToDisk: true);
    }

    public void MoveNoOverwrite(string source, string dest) => File.Move(source, dest, overwrite: false);
    public void Delete(string path) => File.Delete(path);
}
