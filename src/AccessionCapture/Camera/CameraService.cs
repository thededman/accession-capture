using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

namespace AccessionCapture.Camera;

public sealed record CameraInfo(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A still frame: BGRA pixels as the camera delivered them.</summary>
public sealed record Frame(byte[] Pixels, int Width, int Height, int Stride, DateTimeOffset TakenAt);

/// <summary>
/// The document camera, through Windows MediaCapture (Media Foundation: the same pipeline the
/// Windows Camera app uses). Runs at the camera's largest resolution; every frame that arrives is
/// kept as the "latest", so the picture saved is exactly the full-resolution frame on screen when
/// the case number was scanned.
/// </summary>
public sealed class CameraService : IAsyncDisposable
{
    private readonly object _gate = new();
    private MediaCapture? _capture;
    private MediaFrameReader? _reader;
    private byte[]? _latest, _spare;
    private int _width, _height, _stride;
    private long _frameCount;
    private DateTimeOffset _lastFrameAt;

    public CameraInfo? Current { get; private set; }
    public string FormatText { get; private set; } = "";
    /// <summary>True when another program held the camera and we could only share it (resolution not ours to choose).</summary>
    public bool Shared { get; private set; }
    public long FrameCount => Interlocked.Read(ref _frameCount);
    public DateTimeOffset LastFrameAt { get { lock (_gate) return _lastFrameAt; } }
    public bool Running => _reader != null;

    /// <summary>Raised on a camera thread when the camera reports a failure (unplugged, taken by another app).</summary>
    public event Action<string>? Failed;

    public static async Task<IReadOnlyList<CameraInfo>> ListAsync()
    {
        var groups = await MediaFrameSourceGroup.FindAllAsync();
        return groups
            .Where(g => g.SourceInfos.Any(IsColorVideo))
            .Select(g => new CameraInfo(g.Id, g.DisplayName))
            .ToList();
    }

    private static bool IsColorVideo(MediaFrameSourceInfo i) =>
        i.SourceKind == MediaFrameSourceKind.Color &&
        (i.MediaStreamType == MediaStreamType.VideoRecord || i.MediaStreamType == MediaStreamType.VideoPreview);

    /// <summary>The saved camera; see <see cref="AccessionCapture.Core.CameraChoice"/>. Never silently another camera.</summary>
    public static CameraInfo? Choose(IReadOnlyList<CameraInfo> cams, string? id, string? name) =>
        AccessionCapture.Core.CameraChoice.Choose(cams, c => c.Id, c => c.Name, id, name);

    public async Task StartAsync(CameraInfo cam)
    {
        await StopAsync();
        var group = (await MediaFrameSourceGroup.FindAllAsync()).FirstOrDefault(g => g.Id == cam.Id)
                    ?? throw new CameraException($"{cam.Name} is not connected.");

        MediaCapture capture;
        try
        {
            capture = await InitAsync(group, MediaCaptureSharingMode.ExclusiveControl);
            Shared = false;
        }
        catch (UnauthorizedAccessException)
        {
            throw new CameraException("Windows is blocking camera access. Open Settings > Privacy & security > Camera and turn on \"Let desktop apps access your camera\".");
        }
        catch (Exception)
        {
            // Another program has it (often the camera maker's Visualizer app). Share it rather than fail.
            try
            {
                capture = await InitAsync(group, MediaCaptureSharingMode.SharedReadOnly);
                Shared = true;
            }
            catch (Exception e2)
            {
                throw new CameraException($"Cannot open {cam.Name}: {e2.Message}. Close any other program using the camera.");
            }
        }

        try
        {
            var source = capture.FrameSources.Values
                .Where(s => IsColorVideo(s.Info))
                .OrderBy(s => s.Info.MediaStreamType == MediaStreamType.VideoRecord ? 0 : 1)
                .FirstOrDefault() ?? throw new CameraException($"{cam.Name} has no colour video stream.");

            if (!Shared)
            {
                var best = source.SupportedFormats
                    .Where(f => f.VideoFormat != null && f.VideoFormat.Width > 0)
                    .OrderByDescending(f => (long)f.VideoFormat.Width * f.VideoFormat.Height)
                    .ThenByDescending(f => f.FrameRate.Denominator == 0 ? 0 : (double)f.FrameRate.Numerator / f.FrameRate.Denominator)
                    .FirstOrDefault();
                if (best != null) await source.SetFormatAsync(best);
            }
            var fmt = source.CurrentFormat;
            var fps = fmt.FrameRate.Denominator == 0 ? 0 : (double)fmt.FrameRate.Numerator / fmt.FrameRate.Denominator;
            FormatText = $"{fmt.VideoFormat.Width} x {fmt.VideoFormat.Height} · {fps:0.#} fps · {fmt.Subtype}" + (Shared ? " · shared" : "");

            // Ask Media Foundation to decode (MJPEG/NV12/YUY2) to BGRA for us.
            var reader = await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            reader.FrameArrived += OnFrame;
            capture.Failed += (_, e) => Failed?.Invoke($"{e.Message} (0x{e.Code:X8})");

            var status = await reader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success)
            {
                reader.Dispose();
                throw new CameraException(status switch
                {
                    MediaFrameReaderStartStatus.DeviceNotAvailable => $"{cam.Name} is not available. Check the USB cable.",
                    MediaFrameReaderStartStatus.ExclusiveControlNotAvailable => $"Another program is using {cam.Name}. Close it.",
                    _ => $"{cam.Name} would not start ({status}).",
                });
            }

            lock (_gate) { _capture = capture; _reader = reader; _latest = null; _lastFrameAt = DateTimeOffset.Now; }
            Current = cam;
        }
        catch
        {
            capture.Dispose();
            throw;
        }
    }

    private static async Task<MediaCapture> InitAsync(MediaFrameSourceGroup group, MediaCaptureSharingMode mode)
    {
        var c = new MediaCapture();
        try
        {
            await c.InitializeAsync(new MediaCaptureInitializationSettings
            {
                SourceGroup = group,
                SharingMode = mode,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                StreamingCaptureMode = StreamingCaptureMode.Video,
            });
            return c;
        }
        catch
        {
            c.Dispose();
            throw;
        }
    }

    private void OnFrame(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        try
        {
            using var frame = sender.TryAcquireLatestFrame();
            var src = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (src == null) return;
            using var bmp = src.BitmapPixelFormat == BitmapPixelFormat.Bgra8 ? null : SoftwareBitmap.Convert(src, BitmapPixelFormat.Bgra8);
            var b = bmp ?? src;

            int stride, offset;
            using (var buf = b.LockBuffer(BitmapBufferAccessMode.Read))
            {
                var plane = buf.GetPlaneDescription(0);
                stride = plane.Stride;
                offset = plane.StartIndex;
            }
            var needed = offset + stride * b.PixelHeight;

            byte[] target;
            lock (_gate) { target = _spare is { } s && s.Length == needed ? s : new byte[needed]; _spare = null; }
            b.CopyToBuffer(target.AsBuffer());
            if (offset != 0) System.Buffer.BlockCopy(target, offset, target, 0, stride * b.PixelHeight);

            lock (_gate)
            {
                _spare = _latest;
                _latest = target;
                _width = b.PixelWidth; _height = b.PixelHeight; _stride = stride;
                _lastFrameAt = DateTimeOffset.Now;
            }
            Interlocked.Increment(ref _frameCount);
        }
        catch (Exception)
        {
            // A bad frame is skipped; the watchdog notices if frames stop altogether.
        }
    }

    /// <summary>A copy of the newest frame, or null if none has arrived.</summary>
    public Frame? Snapshot()
    {
        lock (_gate)
        {
            if (_latest == null) return null;
            return new Frame((byte[])_latest.Clone(), _width, _height, _stride, _lastFrameAt);
        }
    }

    /// <summary>
    /// The newest frame as gray, shrunk by <paramref name="factor"/>, for the QR reader; null if there is
    /// no frame newer than 1 second. Made straight from the frame, without a full copy of it.
    /// </summary>
    public byte[]? GrayLatest(int factor, out int width, out int height)
    {
        lock (_gate)
        {
            width = height = 0;
            if (_latest == null || DateTimeOffset.Now - _lastFrameAt > TimeSpan.FromSeconds(1)) return null;
            return AccessionCapture.Core.QrReader.ToGray(_latest, _width, _height, _stride, factor, out width, out height);
        }
    }

    /// <summary>Copies the newest frame into <paramref name="into"/> for the preview, if one newer than <paramref name="seen"/> exists.</summary>
    public bool TryCopyLatest(ref long seen, Action<byte[], int, int, int> into)
    {
        var count = FrameCount;
        if (count == seen) return false;
        lock (_gate)
        {
            if (_latest == null) return false;
            into(_latest, _width, _height, _stride);
        }
        seen = count;
        return true;
    }

    public async Task StopAsync()
    {
        MediaFrameReader? r;
        MediaCapture? c;
        lock (_gate) { r = _reader; c = _capture; _reader = null; _capture = null; }
        if (r != null)
        {
            r.FrameArrived -= OnFrame;
            try { await r.StopAsync(); } catch { /* already gone (unplugged) */ }
            r.Dispose();
        }
        c?.Dispose();
        Current = null;
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    /// <summary>JPEG-encodes a frame (Windows Imaging Component, quality 0.92, as the prototype used).</summary>
    public static async Task<byte[]> EncodeJpegAsync(Frame f, double quality = 0.92)
    {
        using var stream = new InMemoryRandomAccessStream();
        var props = new BitmapPropertySet { { "ImageQuality", new BitmapTypedValue((float)quality, Windows.Foundation.PropertyType.Single) } };
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, stream, props);
        enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)f.Width, (uint)f.Height, 96, 96, Pack(f));
        await enc.FlushAsync();
        var bytes = new byte[stream.Size];
        stream.Seek(0);
        await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }

    private static byte[] Pack(Frame f)
    {
        var row = f.Width * 4;
        if (f.Stride == row) return f.Pixels.Length == row * f.Height ? f.Pixels : f.Pixels[..(row * f.Height)];
        var packed = new byte[row * f.Height];
        for (var y = 0; y < f.Height; y++) System.Buffer.BlockCopy(f.Pixels, y * f.Stride, packed, y * row, row);
        return packed;
    }
}

public sealed class CameraException(string message) : Exception(message);
