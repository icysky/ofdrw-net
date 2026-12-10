using System.Globalization;
using Ofd.Core.BasicStructure.PageObj.Layer.Block;
using Ofd.Core.BasicType;
using Ofd.Core.Graph.PathObj;
using Ofd.Core.PageDescription.Clips;
using Ofd.Core.PageDescription.Color.Color;
using Ofd.Core.PageDescription.DrawParam;
using Ofd.Core.Text.Font;
using Ofd.Core.Text.Text;
using Ofd.Reader;
using Ofd.Reader.Tools;
using SkiaSharp;

namespace Ofd.Conversion;

/// <summary>
/// OFD 单页 → PNG/JPEG：使用 SkiaSharp 直接栅格化，不依赖 PDF 引擎。
/// </summary>
public sealed class OfdToImageConverter
{
    public RasterPageResult RenderPage(OFDReader reader, int pageNum, OfdToImageOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(reader);

        int pageCount = reader.GetNumberOfPages();
        if (pageNum < 1 || pageNum > pageCount)
            throw new ArgumentOutOfRangeException(nameof(pageNum), $"页码超出范围：{pageNum}，总页数 {pageCount}");

        var imageOptions = options ?? new OfdToImageOptions();
        if (imageOptions.Dpi <= 0) throw new ArgumentOutOfRangeException(nameof(options), "DPI 必须大于0");
        if (imageOptions.MaxPixels <= 0) throw new ArgumentOutOfRangeException(nameof(options), "最大像素数必须大于0");

        var diagnostics = new List<ConversionDiagnostic>();
        var renderer = new OfdRasterRenderer(reader, imageOptions, diagnostics, CancellationToken.None);
        var bitmap = renderer.Render(pageNum);

        return new RasterPageResult
        {
            Bitmap = bitmap,
            Diagnostics = diagnostics,
            HasUnsupported = renderer.HasUnsupported,
        };
    }

    public ConversionResult ConvertPage(
        string inputPath,
        int pageNum,
        string outputPath,
        ConversionOptions? options = null,
        OfdToImageOptions? imageOptions = null,
        CancellationToken cancellationToken = default)
    {
        var conversionOptions = options ?? new ConversionOptions();
        using var context = new ConversionContext(conversionOptions, cancellationToken);

        context.ValidateInputFile(inputPath);
        string fullOutputPath = context.ValidateOutputPath(outputPath, inputPath);

        using var reader = new OFDReader(inputPath);
        int pageCount = reader.GetNumberOfPages();
        context.EnsurePageCount(pageCount);

        if (pageNum < 1 || pageNum > pageCount)
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.PageOutOfRange,
                $"页码超出范围：{pageNum}，总页数 {pageCount}");

        var rasterOptions = imageOptions ?? new OfdToImageOptions();
        var diagnostics = new List<ConversionDiagnostic>();
        var renderer = new OfdRasterRenderer(reader, rasterOptions, diagnostics, cancellationToken);

        using var bitmap = renderer.Render(pageNum);

        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Severity == ConversionDiagnosticSeverity.Error)
                context.AddError(diagnostic.Code, diagnostic.Message);
            else
                context.AddWarning(diagnostic.Code, diagnostic.Message);
        }

        if (rasterOptions.FailOnUnsupported && renderer.HasUnsupported)
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.RasterUnsupportedElement,
                "存在无法可靠表达的图元，已按配置中止转换");

        using var image = SKImage.FromBitmap(bitmap);
        var format = rasterOptions.Format == OfdRasterFormat.Png
            ? SKEncodedImageFormat.Png
            : SKEncodedImageFormat.Jpeg;

        using var data = image.Encode(format, rasterOptions.JpegQuality)
                         ?? throw new IOException("位图编码失败");
        byte[] bytes = data.ToArray();

        context.EnsureOutputBytes(bytes.Length);
        AtomicFileWriter.Write(
            fullOutputPath,
            stream => stream.Write(bytes, 0, bytes.Length),
            conversionOptions.Overwrite);

        return context.CreateResult(ConversionStatus.Succeeded, fullOutputPath, bytes.Length);
    }

    /// <summary>
    /// 批量转换指定页为多个位图文件：页码 1 起，可乱序、可重复；null/空 = 全部页。
    /// 扩展名按 <see cref="OfdToImageOptions.Format"/> 决定（.png / .jpg）。
    /// </summary>
    public IReadOnlyList<ConversionResult> ConvertPages(
        string inputPath,
        IReadOnlyList<int>? pageNumbers,
        string outputDirectory,
        ConversionOptions? options = null,
        OfdToImageOptions? imageOptions = null,
        BatchOutputOptions? batchOptions = null,
        CancellationToken cancellationToken = default)
    {
        var conversionOptions = options ?? new ConversionOptions();
        using var context = new ConversionContext(conversionOptions, cancellationToken);

        context.ValidateInputFile(inputPath);

        using var reader = new OFDReader(inputPath);
        int pageCount = reader.GetNumberOfPages();
        context.EnsurePageCount(pageCount);

        int[] pages = PageBatch.Normalize(pageNumbers, pageCount);
        context.EnsurePageCount(pages.Length);

        var rasterOptions = imageOptions ?? new OfdToImageOptions();
        string extension = rasterOptions.Format == OfdRasterFormat.Png ? ".png" : ".jpg";
        string[] paths = PageBatch.PreparePaths(context, inputPath, outputDirectory, pages, batchOptions, extension);
        var results = new List<ConversionResult>(pages.Length);

        for (int i = 0; i < pages.Length; i++)
        {
            context.ThrowIfCancellationRequested();

            var diagnostics = new List<ConversionDiagnostic>();
            var renderer = new OfdRasterRenderer(reader, rasterOptions, diagnostics, cancellationToken);
            using var bitmap = renderer.Render(pages[i]);

            if (rasterOptions.FailOnUnsupported && renderer.HasUnsupported)
                throw new ConversionRejectedException(
                    ConversionDiagnosticCodes.RasterUnsupportedElement,
                    "存在无法可靠表达的图元，已按配置中止转换");

            using var image = SKImage.FromBitmap(bitmap);
            var format = rasterOptions.Format == OfdRasterFormat.Png
                ? SKEncodedImageFormat.Png
                : SKEncodedImageFormat.Jpeg;

            using var data = image.Encode(format, rasterOptions.JpegQuality)
                             ?? throw new IOException("位图编码失败");
            byte[] bytes = data.ToArray();

            context.EnsureOutputBytes(bytes.Length);
            AtomicFileWriter.Write(
                paths[i],
                stream => stream.Write(bytes, 0, bytes.Length),
                conversionOptions.Overwrite);

            results.Add(new ConversionResult
            {
                Status = ConversionStatus.Succeeded,
                OutputPath = paths[i],
                OutputBytes = bytes.Length,
                Elapsed = context.Elapsed,
                Diagnostics = diagnostics.ToArray(),
            });
        }

        return results;
    }

    /// <summary>整份 OFD 的每一页输出一个位图文件。</summary>
    public IReadOnlyList<ConversionResult> ConvertAll(
        string inputPath,
        string outputDirectory,
        ConversionOptions? options = null,
        OfdToImageOptions? imageOptions = null,
        BatchOutputOptions? batchOptions = null,
        CancellationToken cancellationToken = default) =>
        ConvertPages(inputPath, null, outputDirectory, options, imageOptions, batchOptions, cancellationToken);
}

/// <summary>单页 SkiaSharp 栅格化。</summary>
internal sealed class OfdRasterRenderer
{
    private readonly OFDReader _reader;
    private readonly OfdToImageOptions _options;
    private readonly List<ConversionDiagnostic> _diagnostics;
    private readonly CancellationToken _cancellationToken;
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);

    public OfdRasterRenderer(
        OFDReader reader,
        OfdToImageOptions options,
        List<ConversionDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        _reader = reader;
        _options = options;
        _diagnostics = diagnostics;
        _cancellationToken = cancellationToken;
    }

    public bool HasUnsupported { get; private set; }

    public SKBitmap Render(int pageNum)
    {
        _cancellationToken.ThrowIfCancellationRequested();

        var pageSize = _reader.GetPageSize(pageNum);
        double scale = _options.Dpi / 25.4d;
        int width = Math.Max(1, (int)Math.Ceiling(pageSize.Width * scale));
        int height = Math.Max(1, (int)Math.Ceiling(pageSize.Height * scale));

        if ((long)width * height > _options.MaxPixels)
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.RasterPageTooLarge,
                $"页面位图 {width}×{height} 超过像素上限 {_options.MaxPixels}");

        SKBitmap bitmap;
        try
        {
            bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException)
        {
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.RasterPageTooLarge,
                $"页面位图 {width}×{height} 分配失败",
                ex);
        }

        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(_options.BackgroundColor);
        canvas.Scale((float)scale);

        var pageInfo = _reader.GetPageInfo(pageNum);
        foreach (var item in PageContentWalker.Walk(pageInfo))
        {
            _cancellationToken.ThrowIfCancellationRequested();
            RenderItem(item, canvas);
        }

        return bitmap;
    }

    private void RenderItem(PageGraphicItem item, SKCanvas canvas)
    {
        canvas.Save();
        try
        {
            var matrix = ToMatrix(item.Ctm);
            if (matrix.HasValue)
            {
                var value = matrix.Value;
                canvas.Concat(in value);
            }

            var clips = GetClips(item.Element);
            if (clips != null && clips.GetClips().Count > 0 && !TryApplyClips(clips, canvas))
                return;

            switch (item.Element)
            {
                case TextObject text:
                    RenderText(text, canvas);
                    break;
                case PathObject path:
                    RenderPath(path, canvas);
                    break;
                case ImageObject image:
                    RenderImage(image, canvas);
                    break;
                case CompositeObject:
                    Unsupported(
                        ConversionDiagnosticCodes.RasterUnsupportedElement,
                        "CompositeObject 需要解析 ResourceID 指向的矢量内容，暂不支持");
                    break;
                default:
                    Unsupported(
                        ConversionDiagnosticCodes.RasterUnsupportedElement,
                        $"不支持的页块类型：{item.Element.GetType().Name}");
                    break;
            }
        }
        finally
        {
            canvas.Restore();
        }
    }

    private void RenderText(TextObject text, SKCanvas canvas)
    {
        var codes = text.GetTextCodes();
        if (codes.Count == 0) return;

        double size;
        try
        {
            size = text.GetSize();
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException)
        {
            Unsupported(ConversionDiagnosticCodes.RasterUnsupportedElement, "文字对象缺少有效字号（Size）");
            return;
        }

        bool fill = text.GetFill();
        bool stroke = text.GetStroke();
        if (!fill && !stroke) return;

        var drawParam = ResolveDrawParam(text.GetDrawParam());
        CT_Color? fillColor = text.GetFillColor() ?? drawParam?.GetFillColor();
        CT_Color? strokeColor = text.GetStrokeColor() ?? drawParam?.GetStrokeColor();
        double lineWidth = text.GetLineWidth() ?? drawParam?.GetLineWidth() ?? 0.353d;
        int alpha = text.GetAlpha();

        if (Math.Abs(text.GetHScale() - 1d) > 1e-9)
        {
            Warn(
                ConversionDiagnosticCodes.RasterUnsupportedElement,
                "文字水平缩放（HScale）暂不应用，按原始字形宽度输出");
        }

        if (text.GetCharDirection() != Direction.Angle_0)
        {
            Warn(
                ConversionDiagnosticCodes.RasterUnsupportedElement,
                "逐字符方向（CharDirection）暂不应用");
        }

        var typeface = ResolveTypeface(text, out bool ownsTypeface);
        try
        {
            using var font = new SKFont(typeface, (float)size);
            using var paint = new SKPaint { IsAntialias = true };

            int rotation = (int)text.GetReadDirection() * 90;

            foreach (var code in codes)
            {
                string? content = code.GetContent();
                if (string.IsNullOrEmpty(content)) continue;

                double x = code.GetX() ?? 0d;
                double y = code.GetY() ?? 0d;
                double[] deltaX = ReadDelta(code.GetDeltaX());
                double[] deltaY = ReadDelta(code.GetDeltaY());

                if (deltaX.Length == 0 && deltaY.Length == 0)
                {
                    DrawTextAt(content, x, y);
                    continue;
                }

                for (int i = 0; i < content.Length; i++)
                {
                    if (i > 0)
                    {
                        if (i - 1 < deltaX.Length) x += deltaX[i - 1];
                        if (i - 1 < deltaY.Length) y += deltaY[i - 1];
                    }

                    DrawTextAt(content[i].ToString(), x, y);
                }
            }

            void DrawTextAt(string value, double x, double y)
            {
                bool rotated = rotation != 0;
                if (rotated)
                {
                    canvas.Save();
                    canvas.RotateDegrees(rotation, (float)x, (float)y);
                }

                if (fill)
                {
                    paint.Style = SKPaintStyle.Fill;
                    paint.Color = ToSKColor(fillColor, (byte)alpha, blackWhenMissing: true);
                    canvas.DrawText(value, (float)x, (float)y, font, paint);
                }

                if (stroke)
                {
                    paint.Style = SKPaintStyle.Stroke;
                    paint.Color = ToSKColor(strokeColor, (byte)alpha, blackWhenMissing: true);
                    paint.StrokeWidth = (float)lineWidth;
                    paint.StrokeCap = ToStrokeCap(text.GetCap());
                    paint.StrokeJoin = ToStrokeJoin(text.GetJoin());
                    paint.StrokeMiter = (float)text.GetMiterLimit();
                    canvas.DrawText(value, (float)x, (float)y, font, paint);
                }

                if (rotated) canvas.Restore();
            }
        }
        finally
        {
            if (ownsTypeface) typeface.Dispose();
        }
    }

    private void RenderPath(PathObject path, SKCanvas canvas)
    {
        bool fill = path.GetFill();
        bool stroke = path.GetStroke();
        if (!fill && !stroke) return;

        if (!OfdPathGeometry.TryBuildSkia(path, out SKPath? skPath, out string? unsupportedOperator))
        {
            if (unsupportedOperator != null)
            {
                Unsupported(
                    ConversionDiagnosticCodes.RasterUnsupportedElement,
                    $"路径操作符 {unsupportedOperator} 暂不支持，已跳过该图元");
            }
            return;
        }

        using (skPath)
        {
            var drawParam = ResolveDrawParam(path.GetDrawParam());
            CT_Color? fillColor = path.GetFillColor() ?? drawParam?.GetFillColor();
            CT_Color? strokeColor = path.GetStrokeColor() ?? drawParam?.GetStrokeColor();
            double lineWidth = path.GetLineWidth() ?? drawParam?.GetLineWidth() ?? 0.353d;
            var dash = path.GetDashPattern() ?? drawParam?.GetDashPattern();
            int alpha = path.GetAlpha();

            skPath!.FillType = path.GetRule() == Rule.Even_Odd
                ? SKPathFillType.EvenOdd
                : SKPathFillType.Winding;

            using var paint = new SKPaint { IsAntialias = true };

            if (fill)
            {
                paint.Style = SKPaintStyle.Fill;
                paint.Color = ToSKColor(fillColor, (byte)alpha, blackWhenMissing: true);
                canvas.DrawPath(skPath, paint);
            }

            if (stroke)
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.Color = ToSKColor(strokeColor, (byte)alpha, blackWhenMissing: true);
                paint.StrokeWidth = (float)lineWidth;
                paint.StrokeCap = ToStrokeCap(path.GetCap());
                paint.StrokeJoin = ToStrokeJoin(path.GetJoin());
                paint.StrokeMiter = (float)path.GetMiterLimit();

                using var effect = CreateDashEffect(dash, path.GetDashOffset());
                paint.PathEffect = effect;
                canvas.DrawPath(skPath, paint);
            }
        }
    }

    private void RenderImage(ImageObject image, SKCanvas canvas)
    {
        var resourceId = image.GetResourceID();
        if (resourceId == null)
        {
            Unsupported(ConversionDiagnosticCodes.RasterImageMissing, "图像对象缺少 ResourceID，已跳过");
            return;
        }

        string id = resourceId.ToString();
        byte[]? bytes;
        try
        {
            bytes = _reader.GetResMgt()?.GetImageByteArray(id);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException)
        {
            Unsupported(ConversionDiagnosticCodes.RasterImageMissing, $"读取图像资源 {id} 失败：{ex.Message}");
            return;
        }

        if (bytes == null)
        {
            Unsupported(ConversionDiagnosticCodes.RasterImageMissing, $"图像资源 {id} 不存在或不是图片");
            return;
        }

        using var bitmap = DecodeImage(bytes);
        if (bitmap == null)
        {
            Unsupported(ConversionDiagnosticCodes.RasterImageMissing, $"图像资源 {id} 解码失败");
            return;
        }

        var boundary = image.GetBoundary();
        if (boundary == null)
        {
            Unsupported(ConversionDiagnosticCodes.RasterImageMissing, $"图像资源 {id} 缺少 Boundary");
            return;
        }

        if (image.GetImageMask() != null)
        {
            Warn(
                ConversionDiagnosticCodes.RasterImageMissing,
                $"图像资源 {id} 带蒙版，当前仅绘制原图");
        }

        using var skImage = SKImage.FromBitmap(bitmap);
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(255, 255, 255, (byte)image.GetAlpha()),
        };

        canvas.DrawImage(
            skImage,
            new SKRect(
                (float)boundary.TopLeftX,
                (float)boundary.TopLeftY,
                (float)(boundary.TopLeftX + boundary.Width),
                (float)(boundary.TopLeftY + boundary.Height)),
            paint);
    }

    private bool TryApplyClips(Clips clips, SKCanvas canvas)
    {
        foreach (var clip in clips.GetClips())
        {
            var areas = clip.GetAreas();
            if (areas.Count == 0)
            {
                Unsupported(ConversionDiagnosticCodes.RasterUnsupportedClip, "裁剪区没有 Area，已跳过该图元");
                return false;
            }

            using var combined = new SKPath();

            foreach (var area in areas)
            {
                IClipAble? clipObject;
                try
                {
                    clipObject = area.GetClipObj();
                }
                catch (ArgumentException)
                {
                    Unsupported(ConversionDiagnosticCodes.RasterUnsupportedClip, "裁剪对象类型未知，已跳过该图元");
                    return false;
                }

                if (clipObject is not CT_Path clipPath)
                {
                    Unsupported(
                        ConversionDiagnosticCodes.RasterUnsupportedClip,
                        $"文字裁剪（{clipObject?.GetType().Name ?? "null"}）暂不支持，已跳过该图元");
                    return false;
                }

                if (!OfdPathGeometry.TryBuildSkia(clipPath, out SKPath? areaPath, out _))
                {
                    Unsupported(ConversionDiagnosticCodes.RasterUnsupportedClip, "裁剪路径为空或含不支持的操作符");
                    return false;
                }

                using (areaPath)
                {
                    var areaMatrix = ToMatrix(area.GetCTM());
                    if (areaMatrix.HasValue) areaPath!.Transform(areaMatrix.Value);
                    combined.AddPath(areaPath!);
                }
            }

            canvas.ClipPath(combined, SKClipOperation.Intersect, antialias: true);
        }

        return true;
    }

    private static Clips? GetClips(Ofd.Core.BasicStructure.PageObj.Layer.IPageBlockType element) =>
        element switch
        {
            TextObject text => text.GetClips(),
            PathObject path => path.GetClips(),
            ImageObject image => image.GetClips(),
            _ => null,
        };

    private SKTypeface ResolveTypeface(CT_Text text, out bool ownsTypeface)
    {
        ownsTypeface = false;

        var refId = text.GetFont();
        if (refId == null)
        {
            Warn(ConversionDiagnosticCodes.RasterFontMissing, "文字对象未引用字体资源，使用默认字体");
            return SKTypeface.Default;
        }

        string id = refId.ToString();
        var font = _reader.GetResMgt()?.GetFont(id);
        if (font == null)
        {
            Warn(ConversionDiagnosticCodes.RasterFontMissing, $"字体资源 {id} 不存在，使用默认字体");
            return SKTypeface.Default;
        }

        var fontFile = font.GetFontFile();
        if (fontFile != null)
        {
            string path = Path.GetFullPath(Path.Combine(
                _reader.GetWorkDir(),
                fontFile.Loc.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));

            if (File.Exists(path))
            {
                var fromFile = SKTypeface.FromFile(path);
                if (fromFile != null)
                {
                    ownsTypeface = true;
                    return fromFile;
                }
            }
        }

        string family = font.GetFamilyName() ?? font.GetFontName();
        var fromFamily = SKTypeface.FromFamilyName(family);
        if (fromFamily != null)
        {
            ownsTypeface = true;
            return fromFamily;
        }

        Warn(
            ConversionDiagnosticCodes.RasterFontMissing,
            $"字体 {family} 无法加载，使用默认字体");
        return SKTypeface.Default;
    }

    private CT_DrawParam? ResolveDrawParam(ST_RefID? id) =>
        id == null ? null : _reader.GetResMgt()?.GetDrawParamFinal(id.ToString());

    private SKColor ToSKColor(CT_Color? color, byte alpha, bool blackWhenMissing)
    {
        if (color == null)
            return new SKColor(0, 0, 0, blackWhenMissing ? alpha : (byte)0);

        if (color.GetIndex() != null)
        {
            Warn(ConversionDiagnosticCodes.RasterColorUnsupported, "索引颜色暂不解析，使用默认颜色");
            return new SKColor(0, 0, 0, alpha);
        }

        var value = color.GetValue();
        if (value == null) return new SKColor(0, 0, 0, alpha);

        var raw = value.GetArray();
        if (raw.Count == 1)
        {
            byte gray = (byte)Channel(raw[0]);
            return new SKColor(gray, gray, gray, alpha);
        }

        if (raw.Count == 3)
            return new SKColor(
                (byte)Channel(raw[0]),
                (byte)Channel(raw[1]),
                (byte)Channel(raw[2]),
                alpha);

        Warn(
            ConversionDiagnosticCodes.RasterColorUnsupported,
            $"颜色通道数 {raw.Count} 暂不支持，使用默认颜色");
        return new SKColor(0, 0, 0, alpha);
    }

    private static int Channel(string value)
    {
        try
        {
            int channel = value.StartsWith('#')
                ? int.Parse(value[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : (int)Math.Round(double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture));
            return Math.Clamp(channel, 0, 255);
        }
        catch (FormatException)
        {
            return 0;
        }
        catch (OverflowException)
        {
            return 255;
        }
    }

    private static SKPathEffect? CreateDashEffect(ST_Array? dash, double dashOffset)
    {
        if (dash == null) return null;

        double[] pattern = dash.ToDouble();
        if (pattern.Length == 0) return null;

        float[] intervals = pattern.Select(value => (float)value).ToArray();
        return SKPathEffect.CreateDash(intervals, (float)dashOffset);
    }

    private static SKStrokeCap ToStrokeCap(LineCapType cap) =>
        cap switch
        {
            LineCapType.Round => SKStrokeCap.Round,
            LineCapType.Square => SKStrokeCap.Square,
            _ => SKStrokeCap.Butt,
        };

    private static SKStrokeJoin ToStrokeJoin(LineJoinType join) =>
        join switch
        {
            LineJoinType.Round => SKStrokeJoin.Round,
            LineJoinType.Bevel => SKStrokeJoin.Bevel,
            _ => SKStrokeJoin.Miter,
        };

    private static SKBitmap? DecodeImage(byte[] bytes)
    {
        try
        {
            if (bytes.Length >= 4
                && bytes[0] == 0x97
                && bytes[1] == (byte)'J'
                && bytes[2] == (byte)'B'
                && bytes[3] == (byte)'2')
            {
                using var stream = new MemoryStream(bytes);
                return ImageUtils.ReadJb2(stream);
            }

            using var imageStream = new MemoryStream(bytes);
            return SKBitmap.Decode(imageStream);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    private static double[] ReadDelta(ST_Array? delta)
    {
        if (delta == null) return Array.Empty<double>();

        try
        {
            return delta.ToDouble();
        }
        catch (FormatException)
        {
            return Array.Empty<double>();
        }
    }

    private static SKMatrix? ToMatrix(ST_Array? ctm)
    {
        if (ctm == null || ctm.Size() != 6) return null;

        double[] values;
        try
        {
            values = ctm.ToDouble();
        }
        catch (FormatException)
        {
            return null;
        }

        return new SKMatrix
        {
            ScaleX = (float)values[0],
            SkewX = (float)values[2],
            TransX = (float)values[4],
            SkewY = (float)values[1],
            ScaleY = (float)values[3],
            TransY = (float)values[5],
            Persp0 = 0,
            Persp1 = 0,
            Persp2 = 1,
        };
    }

    private void Unsupported(string code, string message) => Warn(code, message, unsupported: true);

    private void Warn(string code, string message, bool unsupported = false)
    {
        if (unsupported) HasUnsupported = true;
        if (_warned.Add(code + "\u0000" + message))
            _diagnostics.Add(new ConversionDiagnostic(code, ConversionDiagnosticSeverity.Warning, message));
    }
}
