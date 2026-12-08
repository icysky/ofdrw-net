using SkiaSharp;

namespace Ofd.Conversion;

/// <summary>位图输出格式。</summary>
public enum OfdRasterFormat
{
    Png,
    Jpeg,
}

/// <summary>OFD→位图选项。</summary>
public sealed class OfdToImageOptions
{
    /// <summary>输出格式，默认 PNG。</summary>
    public OfdRasterFormat Format { get; init; } = OfdRasterFormat.Png;

    /// <summary>渲染分辨率（DPI），默认 96。</summary>
    public double Dpi { get; init; } = 96d;

    /// <summary>页面背景色；默认白色，PNG 可设为透明。</summary>
    public SKColor BackgroundColor { get; init; } = SKColors.White;

    /// <summary>JPEG 质量（0-100），默认 90。</summary>
    public int JpegQuality { get; init; } = 90;

    /// <summary>最大像素数，默认 5000 万；超出时拒绝，避免分配过大位图。</summary>
    public long MaxPixels { get; init; } = 50_000_000L;

    /// <summary>遇到无法可靠表达的图元时是否中止；默认 false。</summary>
    public bool FailOnUnsupported { get; init; }
}

/// <summary>单页位图渲染结果；调用方负责释放 <see cref="Bitmap"/>。</summary>
public sealed class RasterPageResult : IDisposable
{
    public required SKBitmap Bitmap { get; init; }

    public required IReadOnlyList<ConversionDiagnostic> Diagnostics { get; init; }

    public required bool HasUnsupported { get; init; }

    public void Dispose() => Bitmap.Dispose();
}
