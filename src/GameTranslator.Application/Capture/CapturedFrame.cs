namespace GameTranslator.Application.Capture;

/// <summary>
/// Contains raw pixels captured for one region at a specific point in time.
/// </summary>
public sealed class CapturedFrame
{
    private readonly byte[] pixelData;

    public CapturedFrame(
        CaptureRegion region,
        int width,
        int height,
        int stride,
        string pixelFormat,
        ReadOnlyMemory<byte> pixelData,
        DateTimeOffset capturedAt)
        : this(region, width, height, stride, pixelFormat, pixelData, capturedAt, null, false)
    {
    }

    public CapturedFrame(
        CaptureRegion region,
        int width,
        int height,
        int stride,
        string pixelFormat,
        ReadOnlyMemory<byte> pixelData,
        DateTimeOffset capturedAt,
        CaptureFrameOrigin? origin,
        bool isCachedReuse = false)
        : this(region, width, height, stride, pixelFormat, pixelData.Length, capturedAt, origin, isCachedReuse)
    {
        pixelData.Span.CopyTo(this.pixelData);
    }

    private CapturedFrame(
        CaptureRegion region,
        int width,
        int height,
        int stride,
        string pixelFormat,
        int pixelDataLength,
        DateTimeOffset capturedAt,
        CaptureFrameOrigin? origin,
        bool isCachedReuse)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Captured frame width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Captured frame height must be positive.");
        }

        if (stride < width)
        {
            throw new ArgumentOutOfRangeException(nameof(stride), "Captured frame stride must cover at least one row.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(pixelFormat);

        var requiredBytes = checked(stride * height);
        if (pixelDataLength < requiredBytes)
        {
            throw new ArgumentException(
                "Captured frame pixel data must contain at least stride times height bytes.",
                nameof(pixelData));
        }

        Region = region;
        Width = width;
        Height = height;
        Stride = stride;
        PixelFormat = pixelFormat;
        pixelData = new byte[pixelDataLength];
        CapturedAt = capturedAt;
        Origin = origin;
        IsCachedReuse = isCachedReuse;
    }

    /// <summary>Copies rows starting at the first pixel of the region into an independently owned, packed frame.</summary>
    public static CapturedFrame CopyRows(
        CaptureRegion region, int rowBytes, string pixelFormat, ReadOnlySpan<byte> sourceRows, int sourceStride,
        DateTimeOffset capturedAt, CaptureFrameOrigin? origin, bool isCachedReuse)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sourceStride, rowBytes);
        var sourceLength = checked((region.Height - 1) * sourceStride + rowBytes);
        if (sourceRows.Length < sourceLength)
            throw new ArgumentException("Source pixels must cover every requested row.", nameof(sourceRows));

        var frame = new CapturedFrame(region, region.Width, region.Height, rowBytes, pixelFormat,
            checked(rowBytes * region.Height), capturedAt, origin, isCachedReuse);
        if (sourceStride == rowBytes)
        {
            sourceRows[..sourceLength].CopyTo(frame.pixelData);
        }
        else
        {
            for (var row = 0; row < region.Height; row++)
                sourceRows.Slice(row * sourceStride, rowBytes).CopyTo(frame.pixelData.AsSpan(row * rowBytes, rowBytes));
        }
        return frame;
    }

    public CaptureRegion Region { get; }

    public int Width { get; }

    public int Height { get; }

    public int Stride { get; }

    public string PixelFormat { get; }

    public ReadOnlyMemory<byte> PixelData => pixelData;

    /// <summary>Legacy delivery timestamp. Use Origin for real source-frame freshness.</summary>
    public DateTimeOffset CapturedAt { get; }

    public CaptureFrameOrigin? Origin { get; }

    public bool IsCachedReuse { get; }
}
