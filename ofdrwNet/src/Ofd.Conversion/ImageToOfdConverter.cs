using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Reader.Tools;
using SkiaSharp;

namespace Ofd.Conversion;

/// <summary>图片→OFD 选项。</summary>
public sealed class ImageToOfdOptions
{
    /// <summary>页面样式；默认 A4。</summary>
    public PageLayout? PageLayout { get; init; }

    /// <summary>是否等比缩放到版心并居中；默认 true。</summary>
    public bool FitToPage { get; init; } = true;

    /// <summary>非缩放模式下的像素密度（DPI），默认 96。</summary>
    public double Dpi { get; init; } = 96d;
}

/// <summary>
/// 图片→OFD：一图一页，等比居中；支持 SkiaSharp 可解码格式与 JBIG2。
/// </summary>
public sealed class ImageToOfdConverter
{
    private static readonly byte[] Jbig2Magic = { 0x97, 0x4A, 0x42, 0x32 };

    public ConversionResult Convert(
        string inputPath,
        string outputPath,
        ConversionOptions? options = null,
        ImageToOfdOptions? imageOptions = null,
        CancellationToken cancellationToken = default)
    {
        var conversionOptions = options ?? new ConversionOptions();
        using var context = new ConversionContext(conversionOptions, cancellationToken);

        var input = context.ValidateInputFile(inputPath);
        string fullOutputPath = context.ValidateOutputPath(outputPath, inputPath);

        byte[] bytes = File.ReadAllBytes(input.FullName);
        if (bytes.Length == 0)
            throw new ConversionRejectedException(ConversionDiagnosticCodes.ImageEmpty, "输入图片为空");

        SKBitmap? decoded = Decode(bytes, Path.GetExtension(input.FullName), out string? decodeError);
        if (decoded == null)
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.ImageDecodeFailed,
                "图片解码失败：" + (decodeError ?? "未知格式或损坏"));

        using var bitmap = decoded;

        var layout = imageOptions?.PageLayout ?? PageLayout.A4();
        double contentWidth = layout.ContentWidth();
        double contentHeight = layout.ContentHeight();
        if (contentWidth <= 0 || contentHeight <= 0)
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.ImageDecodeFailed,
                "页面版心尺寸无效");

        var (width, height) = CalculateSize(bitmap, imageOptions, contentWidth, contentHeight);
        double x = layout.GetStartX() + (contentWidth - width) / 2;
        double y = layout.GetStartY() + (contentHeight - height) / 2;

        string workDirectory = context.EnsureWorkDirectory();
        string pngPath = Path.Combine(workDirectory, "image-" + Guid.NewGuid().ToString("N") + ".png");
        EncodePng(bitmap, pngPath);

        string tempPath = Path.Combine(workDirectory, "image-" + Guid.NewGuid().ToString("N") + ".ofd");
        GenerationResult generation;

        using (var doc = new OFDDoc(tempPath))
        {
            var page = new VirtualPage(layout);
            var image = new Img(width, height, pngPath);
            image.SetPosition(Position.Absolute);
            image.SetX(x);
            image.SetY(y);
            page.Add(image);
            doc.AddVPage(page);

            generation = doc.Generate();
        }

        context.EnsurePageCount(generation.PageCount);
        foreach (string warning in generation.Warnings) context.AddWarning("OFD_GENERATION_WARNING", warning);

        return ConversionOutput.WriteOfd(context, tempPath, fullOutputPath);
    }

    private static (double Width, double Height) CalculateSize(
        SKBitmap bitmap,
        ImageToOfdOptions? options,
        double contentWidth,
        double contentHeight)
    {
        if (bitmap.Width <= 0 || bitmap.Height <= 0)
            throw new ConversionRejectedException(ConversionDiagnosticCodes.ImageDecodeFailed, "图片尺寸无效");

        if (options?.FitToPage ?? true)
        {
            double scale = Math.Min(contentWidth / bitmap.Width, contentHeight / bitmap.Height);
            return (bitmap.Width * scale, bitmap.Height * scale);
        }

        double dpi = options?.Dpi ?? 96d;
        if (dpi <= 0) throw new ArgumentOutOfRangeException(nameof(options), "DPI 必须大于0");

        double width = bitmap.Width / dpi * 25.4d;
        double height = bitmap.Height / dpi * 25.4d;
        double shrink = Math.Min(1d, Math.Min(contentWidth / width, contentHeight / height));

        return (width * shrink, height * shrink);
    }

    private static SKBitmap? Decode(byte[] bytes, string extension, out string? error)
    {
        error = null;

        try
        {
            if (IsJbig2(bytes, extension))
            {
                using var stream = new MemoryStream(bytes);
                return ImageUtils.ReadJb2(stream);
            }

            using var imageStream = new MemoryStream(bytes);
            return SKBitmap.Decode(imageStream);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException or IOException)
        {
            error = ex.Message;
            return null;
        }
    }

    private static bool IsJbig2(byte[] bytes, string extension)
    {
        if (bytes.Length >= 4 && bytes[0] == Jbig2Magic[0] && bytes[1] == Jbig2Magic[1]
            && bytes[2] == Jbig2Magic[2] && bytes[3] == Jbig2Magic[3])
            return true;

        return extension.Equals(".jb2", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".jbig2", StringComparison.OrdinalIgnoreCase);
    }

    private static void EncodePng(SKBitmap bitmap, string path)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
                         ?? throw new InvalidOperationException("图片编码失败");
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }
}
