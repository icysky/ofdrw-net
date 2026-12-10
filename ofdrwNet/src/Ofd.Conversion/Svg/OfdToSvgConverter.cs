using System.Globalization;
using System.Text;
using System.Xml.Linq;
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

namespace Ofd.Conversion.Svg;

/// <summary>
/// OFD 单页 → 自包含 SVG。文本、路径、图片按页面顺序输出，保留 CTM、透明度与裁剪；
/// 无法可靠表达的图元记录诊断并跳过，不静默丢失。
/// </summary>
public sealed class OfdToSvgConverter
{
    /// <summary>渲染指定页为 SVG 字符串，返回诊断与不支持标记。</summary>
    public SvgPageResult RenderPage(OFDReader reader, int pageNum, OfdToSvgOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(reader);

        int pageCount = reader.GetNumberOfPages();
        if (pageNum < 1 || pageNum > pageCount)
            throw new ArgumentOutOfRangeException(nameof(pageNum), $"页码超出范围：{pageNum}，总页数 {pageCount}");

        var diagnostics = new List<ConversionDiagnostic>();
        var builder = new SvgPageBuilder(reader, options ?? new OfdToSvgOptions(), diagnostics, CancellationToken.None);
        string svg = builder.Build(pageNum);

        return new SvgPageResult
        {
            Svg = svg,
            Diagnostics = diagnostics,
            HasUnsupported = builder.HasUnsupported,
        };
    }

    /// <summary>
    /// 把指定页转换为 SVG 文件：校验预算、原子写出，并把渲染诊断合并到结果。
    /// </summary>
    public ConversionResult ConvertPage(
        string inputPath,
        int pageNum,
        string outputPath,
        ConversionOptions? options = null,
        OfdToSvgOptions? svgOptions = null,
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

        var diagnostics = new List<ConversionDiagnostic>();
        var builder = new SvgPageBuilder(reader, svgOptions ?? new OfdToSvgOptions(), diagnostics, cancellationToken);
        string svg = builder.Build(pageNum);

        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Severity == ConversionDiagnosticSeverity.Error)
                context.AddError(diagnostic.Code, diagnostic.Message);
            else
                context.AddWarning(diagnostic.Code, diagnostic.Message);
        }

        if ((svgOptions?.FailOnUnsupported ?? false) && builder.HasUnsupported)
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.SvgUnsupportedElement,
                "存在无法可靠表达的图元，已按配置中止转换");

        byte[] bytes = Encoding.UTF8.GetBytes(svg);
        context.EnsureOutputBytes(bytes.Length);

        AtomicFileWriter.Write(
            fullOutputPath,
            stream => stream.Write(bytes, 0, bytes.Length),
            conversionOptions.Overwrite);

        return context.CreateResult(ConversionStatus.Succeeded, fullOutputPath, bytes.Length);
    }

    /// <summary>
    /// 批量转换指定页为多个 SVG 文件：页码 1 起，可乱序、可重复；null/空 = 全部页。
    /// 返回结果顺序与输入的页码列表一致。
    /// </summary>
    public IReadOnlyList<ConversionResult> ConvertPages(
        string inputPath,
        IReadOnlyList<int>? pageNumbers,
        string outputDirectory,
        ConversionOptions? options = null,
        OfdToSvgOptions? svgOptions = null,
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

        string[] paths = PageBatch.PreparePaths(context, inputPath, outputDirectory, pages, batchOptions, ".svg");
        var formatOptions = svgOptions ?? new OfdToSvgOptions();
        var results = new List<ConversionResult>(pages.Length);

        for (int i = 0; i < pages.Length; i++)
        {
            context.ThrowIfCancellationRequested();

            var diagnostics = new List<ConversionDiagnostic>();
            var builder = new SvgPageBuilder(reader, formatOptions, diagnostics, cancellationToken);
            string svg = builder.Build(pages[i]);

            if (formatOptions.FailOnUnsupported && builder.HasUnsupported)
                throw new ConversionRejectedException(
                    ConversionDiagnosticCodes.SvgUnsupportedElement,
                    "存在无法可靠表达的图元，已按配置中止转换");

            byte[] bytes = Encoding.UTF8.GetBytes(svg);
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

    /// <summary>整份 OFD 的每一页输出一个 SVG 文件。</summary>
    public IReadOnlyList<ConversionResult> ConvertAll(
        string inputPath,
        string outputDirectory,
        ConversionOptions? options = null,
        OfdToSvgOptions? svgOptions = null,
        BatchOutputOptions? batchOptions = null,
        CancellationToken cancellationToken = default) =>
        ConvertPages(inputPath, null, outputDirectory, options, svgOptions, batchOptions, cancellationToken);
}

/// <summary>单页 SVG 构建器。</summary>
internal sealed class SvgPageBuilder
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    private readonly OFDReader _reader;
    private readonly OfdToSvgOptions _options;
    private readonly List<ConversionDiagnostic> _diagnostics;
    private readonly CancellationToken _cancellationToken;

    private readonly List<XElement> _defs = new();
    private readonly List<string> _fontCss = new();
    private readonly Dictionary<string, string> _fontFamilies = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _imageUris = new(StringComparer.Ordinal);
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
    private int _clipIndex;

    public SvgPageBuilder(
        OFDReader reader,
        OfdToSvgOptions options,
        List<ConversionDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        _reader = reader;
        _options = options;
        _diagnostics = diagnostics;
        _cancellationToken = cancellationToken;
    }

    public bool HasUnsupported { get; private set; }

    public string Build(int pageNum)
    {
        _cancellationToken.ThrowIfCancellationRequested();

        var pageInfo = _reader.GetPageInfo(pageNum);
        var pageSize = _reader.GetPageSize(pageNum);

        var root = new XElement(
            Svg + "svg",
            new XAttribute("version", "1.2"),
            new XAttribute("width", F(pageSize.Width) + "mm"),
            new XAttribute("height", F(pageSize.Height) + "mm"),
            new XAttribute("viewBox", $"0 0 {F(pageSize.Width)} {F(pageSize.Height)}"));

        if (!string.IsNullOrWhiteSpace(_options.BackgroundColor))
        {
            root.Add(new XElement(
                Svg + "rect",
                new XAttribute("x", "0"),
                new XAttribute("y", "0"),
                new XAttribute("width", F(pageSize.Width)),
                new XAttribute("height", F(pageSize.Height)),
                new XAttribute("fill", _options.BackgroundColor!)));
        }

        var body = new XElement(Svg + "g");
        foreach (var item in PageContentWalker.Walk(pageInfo))
        {
            _cancellationToken.ThrowIfCancellationRequested();
            RenderItem(item, body);
        }

        if (_fontCss.Count > 0)
        {
            _defs.Insert(
                0,
                new XElement(
                    Svg + "style",
                    new XAttribute("type", "text/css"),
                    new XCData(string.Join("\n", _fontCss))));
        }

        if (_defs.Count > 0) root.Add(new XElement(Svg + "defs", _defs));
        root.Add(body);

        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>" + root.ToString(SaveOptions.DisableFormatting);
    }

    private void RenderItem(PageGraphicItem item, XElement parent)
    {
        XElement? element;
        Clips? clips;

        switch (item.Element)
        {
            case TextObject text:
                element = RenderText(text);
                clips = text.GetClips();
                break;
            case PathObject path:
                element = RenderPath(path);
                clips = path.GetClips();
                break;
            case ImageObject image:
                element = RenderImage(image);
                clips = image.GetClips();
                break;
            case CompositeObject:
                Unsupported(
                    ConversionDiagnosticCodes.SvgUnsupportedElement,
                    "CompositeObject 需要解析 ResourceID 指向的矢量内容，暂不支持");
                return;
            default:
                Unsupported(
                    ConversionDiagnosticCodes.SvgUnsupportedElement,
                    $"不支持的页块类型：{item.Element.GetType().Name}");
                return;
        }

        if (element == null) return;

        string? transform = Matrix(item.Ctm);
        var clipIds = new List<string>();
        bool clipFollowsTransform = false;

        if (clips != null && clips.GetClips().Count > 0)
        {
            if (!TryBuildClipIds(clips, out clipIds)) return;
            clipFollowsTransform = clips.GetTransFlag();
        }

        if (clipFollowsTransform)
        {
            foreach (string id in clipIds) element = Wrap(element, "clip-path", $"url(#{id})");
            if (transform != null) element = Wrap(element, "transform", transform);
        }
        else
        {
            if (transform != null) element = Wrap(element, "transform", transform);
            foreach (string id in clipIds) element = Wrap(element, "clip-path", $"url(#{id})");
        }

        parent.Add(element);
    }

    private XElement? RenderText(TextObject text)
    {
        var codes = text.GetTextCodes();
        if (codes.Count == 0) return null;

        double fontSize;
        try
        {
            fontSize = text.GetSize();
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException)
        {
            Unsupported(ConversionDiagnosticCodes.SvgUnsupportedElement, "文字对象缺少有效字号（Size）");
            return null;
        }

        var drawParam = ResolveDrawParam(text.GetDrawParam());
        CT_Color? fillColor = text.GetFillColor() ?? drawParam?.GetFillColor();
        CT_Color? strokeColor = text.GetStrokeColor() ?? drawParam?.GetStrokeColor();
        double lineWidth = text.GetLineWidth() ?? drawParam?.GetLineWidth() ?? 0.353d;
        var dash = text.GetDashPattern() ?? drawParam?.GetDashPattern();
        var (fontFamily, font) = ResolveFont(text);

        bool fill = text.GetFill();
        bool stroke = text.GetStroke();
        int alpha = text.GetAlpha();
        int weight = (int)text.GetWeight();

        if (Math.Abs(text.GetHScale() - 1d) > 1e-9)
        {
            Warn(
                ConversionDiagnosticCodes.SvgHScaleUnsupported,
                "文字水平缩放（HScale）暂不应用，按原始字形宽度输出");
        }

        if (text.GetCharDirection() != Direction.Angle_0)
        {
            Warn(
                ConversionDiagnosticCodes.SvgTextDirectionUnsupported,
                "逐字符方向（CharDirection）暂不应用");
        }

        var group = new XElement(Svg + "g");

        foreach (var code in codes)
        {
            string? content = code.GetContent();
            if (string.IsNullOrEmpty(content)) continue;

            double x = code.GetX() ?? 0d;
            double y = code.GetY() ?? 0d;
            double[] deltaX = ReadDelta(code.GetDeltaX());
            double[] deltaY = ReadDelta(code.GetDeltaY());

            var (xAttribute, yAttribute) = BuildPositions(x, y, content.Length, deltaX, deltaY);

            var textElement = new XElement(
                Svg + "text",
                new XAttribute("x", xAttribute),
                new XAttribute("y", yAttribute),
                new XAttribute("font-size", F(fontSize)),
                new XAttribute("font-family", fontFamily),
                new XAttribute(XNamespace.Xml + "space", "preserve"));

            if (weight != 400 || font?.GetBold() == true)
                textElement.Add(new XAttribute("font-weight", font?.GetBold() == true ? "700" : weight.ToString(CultureInfo.InvariantCulture)));
            if (font?.GetItalic() == true)
                textElement.Add(new XAttribute("font-style", "italic"));

            AddPaintAttributes(
                textElement,
                fill,
                stroke,
                fillColor,
                strokeColor,
                lineWidth,
                alpha,
                dash,
                text.GetDashOffset(),
                text.GetCap(),
                text.GetJoin(),
                text.GetMiterLimit());

            if (text.GetReadDirection() != Direction.Angle_0)
            {
                int angle = (int)text.GetReadDirection() * 90;
                textElement.Add(new XAttribute("transform", $"rotate({angle} {F(x)} {F(y)})"));
            }

            textElement.Add(new XText(content));
            group.Add(textElement);
        }

        return group.HasElements ? group : null;
    }

    private XElement? RenderPath(PathObject path)
    {
        string? data = BuildPathData(path);
        if (string.IsNullOrEmpty(data)) return null;

        bool fill = path.GetFill();
        bool stroke = path.GetStroke();
        if (!fill && !stroke) return null;

        var drawParam = ResolveDrawParam(path.GetDrawParam());
        CT_Color? fillColor = path.GetFillColor() ?? drawParam?.GetFillColor();
        CT_Color? strokeColor = path.GetStrokeColor() ?? drawParam?.GetStrokeColor();
        double lineWidth = path.GetLineWidth() ?? drawParam?.GetLineWidth() ?? 0.353d;
        var dash = path.GetDashPattern() ?? drawParam?.GetDashPattern();

        var element = new XElement(Svg + "path", new XAttribute("d", data));

        AddPaintAttributes(
            element,
            fill,
            stroke,
            fillColor,
            strokeColor,
            lineWidth,
            path.GetAlpha(),
            dash,
            path.GetDashOffset(),
            path.GetCap(),
            path.GetJoin(),
            path.GetMiterLimit());

        if (fill)
        {
            element.Add(new XAttribute(
                "fill-rule",
                path.GetRule() == Rule.Even_Odd ? "evenodd" : "nonzero"));
        }

        return element;
    }

    private XElement? RenderImage(ImageObject image)
    {
        var resourceId = image.GetResourceID();
        if (resourceId == null)
        {
            Unsupported(ConversionDiagnosticCodes.SvgImageMissing, "图像对象缺少 ResourceID，已跳过");
            return null;
        }

        string id = resourceId.ToString();

        if (!_imageUris.TryGetValue(id, out string? uri))
        {
            byte[]? bytes;
            try
            {
                bytes = _reader.GetResMgt()?.GetImageByteArray(id);
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException)
            {
                Unsupported(ConversionDiagnosticCodes.SvgImageMissing, $"读取图像资源 {id} 失败：{ex.Message}");
                return null;
            }

            if (bytes == null)
            {
                Unsupported(ConversionDiagnosticCodes.SvgImageMissing, $"图像资源 {id} 不存在或不是图片");
                return null;
            }

            if (!_options.EmbedImages)
            {
                Warn(ConversionDiagnosticCodes.SvgImageNotEmbedded, $"图像资源 {id} 未内嵌，已跳过");
                return null;
            }

            string mime = ImageMime(bytes);
            if (mime == "application/octet-stream")
            {
                if (IsJbig2(bytes))
                {
                    uri = DecodeJbig2DataUri(bytes, id);
                    if (uri == null) return null;
                    _imageUris[id] = uri;
                }
                else
                {
                    Unsupported(
                        ConversionDiagnosticCodes.SvgImageMissing,
                        $"图像资源 {id} 格式无法识别（可能是 TIFF/JPEG2000），已跳过");
                    return null;
                }
            }
            else
            {
                uri = "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
                _imageUris[id] = uri;
            }
        }

        var boundary = image.GetBoundary();
        if (boundary == null)
        {
            Unsupported(ConversionDiagnosticCodes.SvgImageMissing, $"图像资源 {id} 缺少 Boundary，已跳过");
            return null;
        }

        if (image.GetImageMask() != null)
        {
            Warn(
                ConversionDiagnosticCodes.SvgImageMaskUnsupported,
                $"图像资源 {id} 带蒙版，当前仅输出原图");
        }

        var element = new XElement(
            Svg + "image",
            new XAttribute("x", F(boundary.TopLeftX)),
            new XAttribute("y", F(boundary.TopLeftY)),
            new XAttribute("width", F(boundary.Width)),
            new XAttribute("height", F(boundary.Height)),
            new XAttribute("href", uri!),
            new XAttribute("preserveAspectRatio", "none"));

        int alpha = image.GetAlpha();
        if (alpha < 255) element.Add(new XAttribute("opacity", F(alpha / 255d)));

        return element;
    }

    private void AddPaintAttributes(
        XElement element,
        bool fill,
        bool stroke,
        CT_Color? fillColor,
        CT_Color? strokeColor,
        double lineWidth,
        int alpha,
        ST_Array? dash,
        double dashOffset,
        LineCapType cap,
        LineJoinType join,
        double miterLimit)
    {
        element.Add(new XAttribute("fill", fill ? ToSvgColor(fillColor) ?? "#000000" : "none"));

        if (stroke)
        {
            element.Add(new XAttribute("stroke", ToSvgColor(strokeColor) ?? "#000000"));
            element.Add(new XAttribute("stroke-width", F(lineWidth)));
            element.Add(new XAttribute("stroke-linecap", cap switch
            {
                LineCapType.Round => "round",
                LineCapType.Square => "square",
                _ => "butt",
            }));
            element.Add(new XAttribute("stroke-linejoin", join switch
            {
                LineJoinType.Round => "round",
                LineJoinType.Bevel => "bevel",
                _ => "miter",
            }));
            element.Add(new XAttribute("stroke-miterlimit", F(miterLimit)));

            if (dash != null)
            {
                double[] pattern = dash.ToDouble();
                if (pattern.Length > 0)
                {
                    element.Add(new XAttribute("stroke-dasharray", string.Join(" ", pattern.Select(F))));
                    element.Add(new XAttribute("stroke-dashoffset", F(dashOffset)));
                }
            }
        }
        else
        {
            element.Add(new XAttribute("stroke", "none"));
        }

        if (alpha < 255) element.Add(new XAttribute("opacity", F(alpha / 255d)));
    }

    private bool TryBuildClipIds(Clips clips, out List<string> ids)
    {
        ids = new List<string>();

        foreach (var clip in clips.GetClips())
        {
            var areas = clip.GetAreas();
            if (areas.Count == 0)
            {
                Unsupported(ConversionDiagnosticCodes.SvgUnsupportedClip, "裁剪区没有 Area，已跳过该图元");
                return false;
            }

            string id = "ofd-clip-" + _clipIndex++.ToString(CultureInfo.InvariantCulture);
            var clipPath = new XElement(
                Svg + "clipPath",
                new XAttribute("id", id),
                new XAttribute("clipPathUnits", "userSpaceOnUse"));

            foreach (var area in areas)
            {
                IClipAble? clipObject;
                try
                {
                    clipObject = area.GetClipObj();
                }
                catch (ArgumentException)
                {
                    Unsupported(ConversionDiagnosticCodes.SvgUnsupportedClip, "裁剪对象类型未知，已跳过该图元");
                    return false;
                }

                if (clipObject is not CT_Path clipPathObject)
                {
                    Unsupported(
                        ConversionDiagnosticCodes.SvgUnsupportedClip,
                        $"文字裁剪（{clipObject?.GetType().Name ?? "null"}）暂不支持，已跳过该图元");
                    return false;
                }

                string? data = BuildPathData(clipPathObject);
                if (string.IsNullOrEmpty(data))
                {
                    Unsupported(ConversionDiagnosticCodes.SvgUnsupportedClip, "裁剪路径为空或含不支持的操作符");
                    return false;
                }

                var pathElement = new XElement(Svg + "path", new XAttribute("d", data));
                string? areaTransform = Matrix(area.GetCTM());
                if (areaTransform != null) pathElement.Add(new XAttribute("transform", areaTransform));
                clipPath.Add(pathElement);
            }

            _defs.Add(clipPath);
            ids.Add(id);
        }

        return true;
    }

    private string? BuildPathData(CT_Path path)
    {
        if (OfdPathGeometry.TryBuildSvg(path, out string data, out string? unsupportedOperator))
            return data;

        if (unsupportedOperator != null)
        {
            Unsupported(
                ConversionDiagnosticCodes.SvgPathUnsupported,
                $"路径操作符 {unsupportedOperator} 暂不支持，已跳过该图元");
        }

        return null;
    }

    private (string Family, CT_Font? Font) ResolveFont(CT_Text text)
    {
        var refId = text.GetFont();
        if (refId == null)
        {
            Warn(ConversionDiagnosticCodes.SvgFontMissing, "文字对象未引用字体资源，使用 sans-serif");
            return ("sans-serif", null);
        }

        string id = refId.ToString();
        var font = _reader.GetResMgt()?.GetFont(id);
        if (font == null)
        {
            Warn(ConversionDiagnosticCodes.SvgFontMissing, $"字体资源 {id} 不存在，使用 sans-serif");
            return ("sans-serif", null);
        }

        if (_fontFamilies.TryGetValue(id, out string? cached)) return (cached, font);

        if (_options.EmbedFonts)
        {
            var fontFile = font.GetFontFile();
            string? path = fontFile == null
                ? null
                : Path.GetFullPath(Path.Combine(
                    _reader.GetWorkDir(),
                    fontFile.Loc.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));

            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                string extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension == ".ttc")
                {
                    Warn(
                        ConversionDiagnosticCodes.SvgFontNotEmbedded,
                        $"字体 {font.GetFamilyName() ?? font.GetFontName()} 为 TTC，暂不内嵌");
                }
                else
                {
                    try
                    {
                        byte[] bytes = File.ReadAllBytes(path);
                        string mime = extension == ".otf" ? "font/otf" : "font/ttf";
                        string format = extension == ".otf" ? "opentype" : "truetype";
                        string family = "OfdFont_" + Sanitize(id);

                        _fontCss.Add(
                            $"@font-face{{font-family:'{family}';src:url(data:{mime};base64,{Convert.ToBase64String(bytes)}) format('{format}');}}");
                        _fontFamilies[id] = family;
                        return (family, font);
                    }
                    catch (IOException ex)
                    {
                        Warn(
                            ConversionDiagnosticCodes.SvgFontNotEmbedded,
                            $"字体文件 {path} 读取失败：{ex.Message}");
                    }
                }
            }
            else
            {
                Warn(
                    ConversionDiagnosticCodes.SvgFontNotEmbedded,
                    $"字体 {font.GetFamilyName() ?? font.GetFontName()} 没有可嵌入文件");
            }
        }

        string fallback = font.GetFamilyName() ?? font.GetFontName();
        _fontFamilies[id] = fallback;
        Warn(
            ConversionDiagnosticCodes.SvgFontNotEmbedded,
            $"字体 {fallback} 未内嵌，SVG 显示依赖查看器字体");
        return (fallback, font);
    }

    private CT_DrawParam? ResolveDrawParam(ST_RefID? id) =>
        id == null ? null : _reader.GetResMgt()?.GetDrawParamFinal(id.ToString());

    private string? ToSvgColor(CT_Color? color)
    {
        if (color == null) return null;

        if (color.GetIndex() != null)
        {
            Warn(ConversionDiagnosticCodes.SvgColorUnsupported, "索引颜色暂不解析，使用默认颜色");
            return null;
        }

        var value = color.GetValue();
        if (value == null) return null;

        var raw = value.GetArray();
        if (raw.Count == 1)
        {
            int gray = Channel(raw[0]);
            return $"#{gray:X2}{gray:X2}{gray:X2}";
        }

        if (raw.Count == 3)
            return $"#{Channel(raw[0]):X2}{Channel(raw[1]):X2}{Channel(raw[2]):X2}";

        Warn(
            ConversionDiagnosticCodes.SvgColorUnsupported,
            $"颜色通道数 {raw.Count} 暂不支持，使用默认颜色");
        return null;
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

    private static (string X, string Y) BuildPositions(
        double x,
        double y,
        int length,
        double[] deltaX,
        double[] deltaY)
    {
        if (length <= 1 || (deltaX.Length == 0 && deltaY.Length == 0))
            return (F(x), F(y));

        var xs = new List<double>(length) { x };
        var ys = new List<double>(length) { y };

        for (int i = 1; i < length; i++)
        {
            if (i - 1 < deltaX.Length) x += deltaX[i - 1];
            if (i - 1 < deltaY.Length) y += deltaY[i - 1];
            xs.Add(x);
            ys.Add(y);
        }

        return (string.Join(" ", xs.Select(F)), string.Join(" ", ys.Select(F)));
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

    private static string? Matrix(ST_Array? ctm)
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

        if (IsIdentity(values)) return null;

        return $"matrix({F(values[0])} {F(values[1])} {F(values[2])} {F(values[3])} {F(values[4])} {F(values[5])})";
    }

    private static bool IsIdentity(double[] values)
    {
        const double epsilon = 1e-9;
        return Math.Abs(values[0] - 1d) < epsilon
               && Math.Abs(values[1]) < epsilon
               && Math.Abs(values[2]) < epsilon
               && Math.Abs(values[3] - 1d) < epsilon
               && Math.Abs(values[4]) < epsilon
               && Math.Abs(values[5]) < epsilon;
    }

    private static XElement Wrap(XElement child, string attribute, string value) =>
        new(Svg + "g", new XAttribute(attribute, value), child);

    private string? DecodeJbig2DataUri(byte[] bytes, string id)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            using var bitmap = ImageUtils.ReadJb2(stream);
            using var image = SKImage.FromBitmap(bitmap);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);

            if (png == null)
            {
                Unsupported(ConversionDiagnosticCodes.SvgImageMissing, $"图像资源 {id} 的 JBIG2 转 PNG 失败");
                return null;
            }

            return "data:image/png;base64," + Convert.ToBase64String(png.ToArray());
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException)
        {
            Unsupported(
                ConversionDiagnosticCodes.SvgImageMissing,
                $"图像资源 {id} 的 JBIG2 解码失败：{ex.Message}");
            return null;
        }
    }

    private static bool IsJbig2(byte[] data) =>
        data.Length >= 4
        && data[0] == 0x97
        && data[1] == (byte)'J'
        && data[2] == (byte)'B'
        && data[3] == (byte)'2';

    private static string ImageMime(byte[] data)
    {
        if (data.Length >= 8
            && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
            return "image/png";

        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            return "image/jpeg";

        if (data.Length >= 6
            && data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'8')
            return "image/gif";

        if (data.Length >= 2 && data[0] == (byte)'B' && data[1] == (byte)'M')
            return "image/bmp";

        if (data.Length >= 4 && data[0] == (byte)'<' && data[1] == (byte)'s')
            return "image/svg+xml";

        return "application/octet-stream";
    }

    private static string Sanitize(string value) =>
        new(value.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

    private static string F(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private void Unsupported(string code, string message) => Warn(code, message, unsupported: true);

    private void Warn(string code, string message, bool unsupported = false)
    {
        if (unsupported) HasUnsupported = true;
        if (_warned.Add(code + "\u0000" + message))
            _diagnostics.Add(new ConversionDiagnostic(code, ConversionDiagnosticSeverity.Warning, message));
    }
}
