using System.Globalization;
using System.Net;
using System.Text;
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

namespace Ofd.Conversion.Html;

/// <summary>
/// OFD → 单文件 HTML：每页一个绝对定位的页面容器，文字输出为可选中、可检索的 <c>&lt;span&gt;</c>，
/// 路径与图片输出为内嵌 SVG 图层（保持与文字的先后遮挡关系）。
/// </summary>
public sealed class OfdToHtmlConverter
{
    /// <summary>把整份 OFD 转换为一个 HTML 文件。</summary>
    public ConversionResult Convert(
        string inputPath,
        string outputPath,
        ConversionOptions? options = null,
        OfdToHtmlOptions? htmlOptions = null,
        CancellationToken cancellationToken = default)
    {
        var conversionOptions = options ?? new ConversionOptions();
        using var context = new ConversionContext(conversionOptions, cancellationToken);

        context.ValidateInputFile(inputPath);
        string fullOutputPath = context.ValidateOutputPath(outputPath, inputPath);

        using var reader = new OFDReader(inputPath);
        int pageCount = reader.GetNumberOfPages();
        context.EnsurePageCount(pageCount);

        var diagnostics = new List<ConversionDiagnostic>();
        var builder = new HtmlDocumentBuilder(
            reader,
            htmlOptions ?? new OfdToHtmlOptions(),
            diagnostics,
            cancellationToken);

        string html = builder.Build();

        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Severity == ConversionDiagnosticSeverity.Error)
                context.AddError(diagnostic.Code, diagnostic.Message);
            else
                context.AddWarning(diagnostic.Code, diagnostic.Message);
        }

        if ((htmlOptions?.FailOnUnsupported ?? false) && builder.HasUnsupported)
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.HtmlUnsupportedElement,
                "存在无法可靠表达的图元，已按配置中止转换");

        byte[] bytes = Encoding.UTF8.GetBytes(html);
        context.EnsureOutputBytes(bytes.Length);

        AtomicFileWriter.Write(
            fullOutputPath,
            stream => stream.Write(bytes, 0, bytes.Length),
            conversionOptions.Overwrite);

        return context.CreateResult(ConversionStatus.Succeeded, fullOutputPath, bytes.Length);
    }

    /// <summary>直接返回整份文档的 HTML 字符串（预览/测试）。</summary>
    public string Render(OFDReader reader, OfdToHtmlOptions? htmlOptions = null)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var diagnostics = new List<ConversionDiagnostic>();
        var builder = new HtmlDocumentBuilder(
            reader,
            htmlOptions ?? new OfdToHtmlOptions(),
            diagnostics,
            CancellationToken.None);

        return builder.Build();
    }
}

/// <summary>整份 HTML 文档构建器。</summary>
internal sealed class HtmlDocumentBuilder
{
    private readonly OFDReader _reader;
    private readonly OfdToHtmlOptions _options;
    private readonly List<ConversionDiagnostic> _diagnostics;
    private readonly CancellationToken _cancellationToken;

    private readonly List<string> _fontCss = new();
    private readonly Dictionary<string, string> _fontFamilies = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _imageUris = new(StringComparer.Ordinal);
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
    private int _clipIndex;

    public HtmlDocumentBuilder(
        OFDReader reader,
        OfdToHtmlOptions options,
        List<ConversionDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        _reader = reader;
        _options = options;
        _diagnostics = diagnostics;
        _cancellationToken = cancellationToken;
    }

    public bool HasUnsupported { get; private set; }

    public string Build()
    {
        var pages = new StringBuilder();

        for (int i = 1; i <= _reader.GetNumberOfPages(); i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            RenderPage(i, pages);
        }

        var head = new StringBuilder();
        head.Append("<!DOCTYPE html>\n<html lang=\"zh-CN\">\n<head>\n<meta charset=\"utf-8\">\n");
        head.Append("<meta name=\"generator\" content=\"OfdNet.Conversion\">\n");
        head.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");

        string? title = _options.Title;
        if (!string.IsNullOrWhiteSpace(title))
            head.Append("<title>").Append(Escape(title)).Append("</title>\n");

        head.Append("<style>\n");
        head.Append("html,body{margin:0;padding:0;background:#e9ecef;}\n");
        head.Append(".ofd-doc{display:flex;flex-direction:column;align-items:center;padding:10mm 0;}\n");
        head.Append(".ofd-page{position:relative;overflow:hidden;margin:0 auto ");
        head.Append(F(_options.PageMargin));
        head.Append("mm auto;box-shadow:0 0 6px rgba(0,0,0,.25);");

        if (!string.IsNullOrWhiteSpace(_options.PageBackground))
            head.Append("background:").Append(_options.PageBackground).Append(';');

        head.Append("}\n");
        head.Append(".ofd-graphics{position:absolute;left:0;top:0;width:100%;height:100%;overflow:visible;}\n");
        head.Append(".ofd-text{position:absolute;white-space:pre;line-height:1;transform-origin:0 0;}\n");
        head.Append("@media print{body{background:#fff;}.ofd-page{box-shadow:none;margin:0;page-break-after:always;}}\n");

        foreach (string css in _fontCss) head.Append(css).Append('\n');
        head.Append("</style>\n</head>\n<body>\n<div class=\"ofd-doc\">\n");

        return head.Append(pages).Append("</div>\n</body>\n</html>\n").ToString();
    }

    private void RenderPage(int pageNum, StringBuilder output)
    {
        var size = _reader.GetPageSize(pageNum);
        var pageInfo = _reader.GetPageInfo(pageNum);

        output.Append("<div class=\"ofd-page\" style=\"width:")
            .Append(F(size.Width)).Append("mm;height:").Append(F(size.Height)).Append("mm\">\n");

        var layer = new SvgLayer(size.Width, size.Height);

        foreach (var item in PageContentWalker.Walk(pageInfo))
        {
            _cancellationToken.ThrowIfCancellationRequested();

            if (item.Element is TextObject text)
            {
                FlushLayer(layer, output);
                RenderText(item, text, output);
                continue;
            }

            layer.Open = true;
            RenderGraphic(item, layer);
        }

        FlushLayer(layer, output);
        output.Append("</div>\n");
    }

    private static void FlushLayer(SvgLayer layer, StringBuilder output)
    {
        if (!layer.Open) return;

        output.Append("<svg class=\"ofd-graphics\" viewBox=\"0 0 ")
            .Append(F(layer.Width)).Append(' ').Append(F(layer.Height))
            .Append("\" preserveAspectRatio=\"none\">");

        if (layer.Defs.Length > 0) output.Append("<defs>").Append(layer.Defs).Append("</defs>");

        output.Append(layer.Body).Append("</svg>\n");

        layer.Reset();
    }

    private void RenderGraphic(PageGraphicItem item, SvgLayer layer)
    {
        string? element;
        Clips? clips;

        switch (item.Element)
        {
            case PathObject path:
                element = BuildPath(path);
                clips = path.GetClips();
                break;
            case ImageObject image:
                element = BuildImage(image);
                clips = image.GetClips();
                break;
            case CompositeObject:
                Unsupported(
                    ConversionDiagnosticCodes.HtmlUnsupportedElement,
                    "CompositeObject 需要解析 ResourceID 指向的矢量内容，暂不支持");
                return;
            default:
                Unsupported(
                    ConversionDiagnosticCodes.HtmlUnsupportedElement,
                    $"不支持的页块类型：{item.Element.GetType().Name}");
                return;
        }

        if (element == null) return;

        var clipIds = new List<string>();
        bool clipFollowsTransform = false;

        if (clips != null && clips.GetClips().Count > 0)
        {
            if (!TryBuildClipIds(clips, layer, out clipIds)) return;
            clipFollowsTransform = clips.GetTransFlag();
        }

        string transform = Matrix(item.Ctm, includeTranslation: true);

        if (clipFollowsTransform)
        {
            // 裁剪在对象空间：clip 位于 transform 内层。
            foreach (string id in clipIds)
                element = "<g clip-path=\"url(#" + id + ")\">" + element + "</g>";

            if (transform.Length > 0)
                element = "<g transform=\"" + transform + "\">" + element + "</g>";
        }
        else
        {
            if (transform.Length > 0)
                element = "<g transform=\"" + transform + "\">" + element + "</g>";

            foreach (string id in clipIds)
                element = "<g clip-path=\"url(#" + id + ")\">" + element + "</g>";
        }

        layer.Body.Append(element).Append('\n');
    }

    private string? BuildPath(PathObject path)
    {
        if (!OfdPathGeometry.TryBuildSvg(path, out string data, out string? unsupportedOperator)
            || string.IsNullOrEmpty(data))
        {
            if (unsupportedOperator != null)
            {
                Unsupported(
                    ConversionDiagnosticCodes.HtmlPathUnsupported,
                    $"路径操作符 {unsupportedOperator} 暂不支持，已跳过该图元");
            }

            return null;
        }

        bool fill = path.GetFill();
        bool stroke = path.GetStroke();
        if (!fill && !stroke) return null;

        var drawParam = ResolveDrawParam(path.GetDrawParam());
        CT_Color? fillColor = path.GetFillColor() ?? drawParam?.GetFillColor();
        CT_Color? strokeColor = path.GetStrokeColor() ?? drawParam?.GetStrokeColor();
        double lineWidth = path.GetLineWidth() ?? drawParam?.GetLineWidth() ?? 0.353d;
        var dash = path.GetDashPattern() ?? drawParam?.GetDashPattern();
        int alpha = path.GetAlpha();

        var sb = new StringBuilder("<path d=\"").Append(data).Append('"');
        sb.Append(" fill=\"").Append(fill ? ToCssColor(fillColor) ?? "#000000" : "none").Append('"');

        if (fill) sb.Append(" fill-rule=\"").Append(path.GetRule() == Rule.Even_Odd ? "evenodd" : "nonzero").Append('"');

        if (stroke)
        {
            sb.Append(" stroke=\"").Append(ToCssColor(strokeColor) ?? "#000000").Append('"');
            sb.Append(" stroke-width=\"").Append(F(lineWidth)).Append('"');
            sb.Append(" stroke-linecap=\"").Append(path.GetCap() switch
            {
                LineCapType.Round => "round",
                LineCapType.Square => "square",
                _ => "butt",
            }).Append('"');
            sb.Append(" stroke-linejoin=\"").Append(path.GetJoin() switch
            {
                LineJoinType.Round => "round",
                LineJoinType.Bevel => "bevel",
                _ => "miter",
            }).Append('"');
            sb.Append(" stroke-miterlimit=\"").Append(F(path.GetMiterLimit())).Append('"');

            double[] pattern = dash?.ToDouble() ?? Array.Empty<double>();
            if (pattern.Length > 0)
            {
                sb.Append(" stroke-dasharray=\"")
                    .Append(string.Join(" ", pattern.Select(F)))
                    .Append("\" stroke-dashoffset=\"").Append(F(path.GetDashOffset())).Append('"');
            }
        }

        if (alpha < 255) sb.Append(" opacity=\"").Append(F(alpha / 255d)).Append('"');

        sb.Append("/>");
        return sb.ToString();
    }

    private string? BuildImage(ImageObject image)
    {
        var resourceId = image.GetResourceID();
        if (resourceId == null)
        {
            Unsupported(ConversionDiagnosticCodes.HtmlImageMissing, "图像对象缺少 ResourceID，已跳过");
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
                Unsupported(ConversionDiagnosticCodes.HtmlImageMissing, $"读取图像资源 {id} 失败：{ex.Message}");
                return null;
            }

            if (bytes == null)
            {
                Unsupported(ConversionDiagnosticCodes.HtmlImageMissing, $"图像资源 {id} 不存在或不是图片");
                return null;
            }

            if (!_options.EmbedImages)
            {
                Warn(ConversionDiagnosticCodes.HtmlImageNotEmbedded, $"图像资源 {id} 未内嵌，已跳过");
                return null;
            }

            string mime = ImageMime(bytes);
            if (mime == "application/octet-stream")
            {
                if (!IsJbig2(bytes))
                {
                    Unsupported(
                        ConversionDiagnosticCodes.HtmlImageMissing,
                        $"图像资源 {id} 格式无法识别（可能是 TIFF/JPEG2000），已跳过");
                    return null;
                }

                uri = DecodeJbig2DataUri(bytes, id);
                if (uri == null) return null;
            }
            else
            {
                uri = "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
            }

            _imageUris[id] = uri;
        }

        var boundary = image.GetBoundary();
        if (boundary == null)
        {
            Unsupported(ConversionDiagnosticCodes.HtmlImageMissing, $"图像资源 {id} 缺少 Boundary，已跳过");
            return null;
        }

        if (image.GetImageMask() != null)
        {
            Warn(ConversionDiagnosticCodes.HtmlImageMissing, $"图像资源 {id} 带蒙版，当前仅输出原图");
        }

        var sb = new StringBuilder("<image x=\"").Append(F(boundary.TopLeftX))
            .Append("\" y=\"").Append(F(boundary.TopLeftY))
            .Append("\" width=\"").Append(F(boundary.Width))
            .Append("\" height=\"").Append(F(boundary.Height))
            .Append("\" preserveAspectRatio=\"none\" href=\"").Append(uri).Append('"');

        int alpha = image.GetAlpha();
        if (alpha < 255) sb.Append(" opacity=\"").Append(F(alpha / 255d)).Append('"');

        sb.Append("/>");
        return sb.ToString();
    }

    private void RenderText(PageGraphicItem item, TextObject text, StringBuilder output)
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
            Unsupported(ConversionDiagnosticCodes.HtmlUnsupportedElement, "文字对象缺少有效字号（Size）");
            return;
        }

        bool fill = text.GetFill();
        bool stroke = text.GetStroke();
        if (!fill && !stroke) return;

        var textClips = text.GetClips();
        if (textClips != null && textClips.GetClips().Count > 0)
        {
            Unsupported(
                ConversionDiagnosticCodes.HtmlUnsupportedClip,
                "文字裁剪暂不支持，文字按未裁剪输出");
        }

        var drawParam = ResolveDrawParam(text.GetDrawParam());
        CT_Color? fillColor = text.GetFillColor() ?? drawParam?.GetFillColor();
        CT_Color? strokeColor = text.GetStrokeColor() ?? drawParam?.GetStrokeColor();
        double lineWidth = text.GetLineWidth() ?? drawParam?.GetLineWidth() ?? 0.353d;
        int alpha = text.GetAlpha();

        if (Math.Abs(text.GetHScale() - 1d) > 1e-9)
        {
            Warn(
                ConversionDiagnosticCodes.HtmlUnsupportedElement,
                "文字水平缩放（HScale）暂不应用，按原始字形宽度输出");
        }

        if (text.GetCharDirection() != Direction.Angle_0)
        {
            Warn(
                ConversionDiagnosticCodes.HtmlUnsupportedElement,
                "逐字符方向（CharDirection）暂不应用");
        }

        string family = ResolveFont(text);
        string color = fill ? ToCssColor(fillColor) ?? "#000000" : "transparent";
        int rotation = (int)text.GetReadDirection() * 90;

        var ctm = ReadCtm(item.Ctm);
        string linear = Matrix(item.Ctm, includeTranslation: false);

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
                AppendTextSpan(output, content, x, y);
                continue;
            }

            for (int i = 0; i < content.Length; i++)
            {
                if (i > 0)
                {
                    if (i - 1 < deltaX.Length) x += deltaX[i - 1];
                    if (i - 1 < deltaY.Length) y += deltaY[i - 1];
                }

                AppendTextSpan(output, content[i].ToString(), x, y);
            }
        }

        void AppendTextSpan(StringBuilder sb, string value, double x, double y)
        {
            // 先按图元 CTM 把锚点映射到页面坐标，线性部分交给 CSS matrix，位移交给 left/top。
            double px = ctm[0] * x + ctm[2] * y + ctm[4];
            double py = ctm[1] * x + ctm[3] * y + ctm[5];

            sb.Append("<span class=\"ofd-text\" style=\"left:").Append(F(px))
                .Append("mm;top:").Append(F(py))
                .Append("mm;font-size:").Append(F(size))
                .Append("mm;font-family:").Append(CssFamily(family))
                .Append(";color:").Append(color);

            if (stroke)
            {
                sb.Append(";-webkit-text-stroke:").Append(F(lineWidth)).Append("mm ")
                    .Append(ToCssColor(strokeColor) ?? "#000000");
            }

            if (alpha < 255) sb.Append(";opacity:").Append(F(alpha / 255d));

            var transform = new StringBuilder();
            if (linear.Length > 0) transform.Append(linear);
            if (rotation != 0) transform.Append(" rotate(").Append(rotation).Append("deg)");

            double ratio = _options.TextBaselineRatio;
            if (ratio > 0d) transform.Append(" translateY(-").Append(F(ratio)).Append("em)");

            if (transform.Length > 0) sb.Append(";transform:").Append(transform);

            sb.Append("\">").Append(Escape(value)).Append("</span>\n");
        }
    }

    private bool TryBuildClipIds(Clips clips, SvgLayer layer, out List<string> ids)
    {
        ids = new List<string>();

        foreach (var clip in clips.GetClips())
        {
            var areas = clip.GetAreas();
            if (areas.Count == 0)
            {
                Unsupported(ConversionDiagnosticCodes.HtmlUnsupportedClip, "裁剪区没有 Area，已跳过该图元");
                return false;
            }

            string id = "ofd-clip-" + _clipIndex++.ToString(CultureInfo.InvariantCulture);
            var sb = new StringBuilder("<clipPath id=\"").Append(id).Append("\" clipPathUnits=\"userSpaceOnUse\">");

            foreach (var area in areas)
            {
                IClipAble? clipObject;
                try
                {
                    clipObject = area.GetClipObj();
                }
                catch (ArgumentException)
                {
                    Unsupported(ConversionDiagnosticCodes.HtmlUnsupportedClip, "裁剪对象类型未知，已跳过该图元");
                    return false;
                }

                if (clipObject is not CT_Path clipPath)
                {
                    Unsupported(
                        ConversionDiagnosticCodes.HtmlUnsupportedClip,
                        $"文字裁剪（{clipObject?.GetType().Name ?? "null"}）暂不支持，已跳过该图元");
                    return false;
                }

                if (!OfdPathGeometry.TryBuildSvg(clipPath, out string data, out _) || string.IsNullOrEmpty(data))
                {
                    Unsupported(ConversionDiagnosticCodes.HtmlUnsupportedClip, "裁剪路径为空或含不支持的操作符");
                    return false;
                }

                sb.Append("<path d=\"").Append(data).Append('"');
                string areaMatrix = Matrix(area.GetCTM(), includeTranslation: true);
                if (areaMatrix.Length > 0) sb.Append(" transform=\"").Append(areaMatrix).Append('"');
                sb.Append("/>");
            }

            sb.Append("</clipPath>");
            layer.Defs.Append(sb);
            ids.Add(id);
        }

        return true;
    }

    private string ResolveFont(CT_Text text)
    {
        var refId = text.GetFont();
        if (refId == null)
        {
            Warn(ConversionDiagnosticCodes.HtmlFontMissing, "文字对象未引用字体资源，使用 sans-serif");
            return "sans-serif";
        }

        string id = refId.ToString();
        var font = _reader.GetResMgt()?.GetFont(id);
        if (font == null)
        {
            Warn(ConversionDiagnosticCodes.HtmlFontMissing, $"字体资源 {id} 不存在，使用 sans-serif");
            return "sans-serif";
        }

        if (_fontFamilies.TryGetValue(id, out string? cached)) return cached;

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
                        ConversionDiagnosticCodes.HtmlFontNotEmbedded,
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
                            "@font-face{font-family:'" + family + "';src:url(data:" + mime + ";base64,"
                            + Convert.ToBase64String(bytes) + ") format('" + format + "');}");
                        _fontFamilies[id] = family;
                        return family;
                    }
                    catch (IOException ex)
                    {
                        Warn(
                            ConversionDiagnosticCodes.HtmlFontNotEmbedded,
                            $"字体文件 {path} 读取失败：{ex.Message}");
                    }
                }
            }
            else
            {
                Warn(
                    ConversionDiagnosticCodes.HtmlFontNotEmbedded,
                    $"字体 {font.GetFamilyName() ?? font.GetFontName()} 没有可嵌入文件");
            }
        }

        string fallback = font.GetFamilyName() ?? font.GetFontName() ?? "sans-serif";
        _fontFamilies[id] = fallback;
        Warn(
            ConversionDiagnosticCodes.HtmlFontNotEmbedded,
            $"字体 {fallback} 未内嵌，HTML 显示依赖查看器字体");
        return fallback;
    }

    private CT_DrawParam? ResolveDrawParam(ST_RefID? id) =>
        id == null ? null : _reader.GetResMgt()?.GetDrawParamFinal(id.ToString());

    private string? ToCssColor(CT_Color? color)
    {
        if (color == null) return null;

        if (color.GetIndex() != null)
        {
            Warn(ConversionDiagnosticCodes.HtmlColorUnsupported, "索引颜色暂不解析，使用默认颜色");
            return null;
        }

        var value = color.GetValue();
        if (value == null) return null;

        var raw = value.GetArray();
        if (raw.Count == 1)
        {
            int gray = Channel(raw[0]);
            return "#" + gray.ToString("X2", CultureInfo.InvariantCulture)
                       + gray.ToString("X2", CultureInfo.InvariantCulture)
                       + gray.ToString("X2", CultureInfo.InvariantCulture);
        }

        if (raw.Count == 3)
        {
            return "#" + Channel(raw[0]).ToString("X2", CultureInfo.InvariantCulture)
                       + Channel(raw[1]).ToString("X2", CultureInfo.InvariantCulture)
                       + Channel(raw[2]).ToString("X2", CultureInfo.InvariantCulture);
        }

        Warn(
            ConversionDiagnosticCodes.HtmlColorUnsupported,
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

    private static double[] ReadCtm(ST_Array? ctm)
    {
        if (ctm == null || ctm.Size() != 6) return new[] { 1d, 0d, 0d, 1d, 0d, 0d };

        try
        {
            return ctm.ToDouble();
        }
        catch (FormatException)
        {
            return new[] { 1d, 0d, 0d, 1d, 0d, 0d };
        }
    }

    private static string Matrix(ST_Array? ctm, bool includeTranslation)
    {
        double[] values = ReadCtm(ctm);

        bool identity = Math.Abs(values[0] - 1d) < 1e-9
                        && Math.Abs(values[1]) < 1e-9
                        && Math.Abs(values[2]) < 1e-9
                        && Math.Abs(values[3] - 1d) < 1e-9
                        && (!includeTranslation
                            || (Math.Abs(values[4]) < 1e-9 && Math.Abs(values[5]) < 1e-9));

        if (identity) return string.Empty;

        double e = includeTranslation ? values[4] : 0d;
        double f = includeTranslation ? values[5] : 0d;

        return "matrix(" + F(values[0]) + "," + F(values[1]) + "," + F(values[2]) + ","
               + F(values[3]) + "," + F(e) + "," + F(f) + ")";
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
                Unsupported(ConversionDiagnosticCodes.HtmlImageMissing, $"图像资源 {id} 的 JBIG2 转 PNG 失败");
                return null;
            }

            return "data:image/png;base64," + Convert.ToBase64String(png.ToArray());
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException)
        {
            Unsupported(
                ConversionDiagnosticCodes.HtmlImageMissing,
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

        return "application/octet-stream";
    }

    private static string CssFamily(string family) =>
        "'" + Sanitize(family) + "',sans-serif";

    private static string Sanitize(string value) =>
        new(value.Select(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_' ? c : '_').ToArray());

    private static string Escape(string value) => WebUtility.HtmlEncode(value);

    private static string F(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private void Unsupported(string code, string message) => Warn(code, message, unsupported: true);

    private void Warn(string code, string message, bool unsupported = false)
    {
        if (unsupported) HasUnsupported = true;
        if (_warned.Add(code + "\u0000" + message))
            _diagnostics.Add(new ConversionDiagnostic(code, ConversionDiagnosticSeverity.Warning, message));
    }

    /// <summary>单个 SVG 图层：<c>&lt;defs&gt;</c> 与图元内容分开收集，收尾时一次输出。</summary>
    private sealed class SvgLayer
    {
        public SvgLayer(double width, double height)
        {
            Width = width;
            Height = height;
        }

        public double Width { get; }

        public double Height { get; }

        public bool Open { get; set; }

        public StringBuilder Defs { get; } = new();

        public StringBuilder Body { get; } = new();

        public void Reset()
        {
            Open = false;
            Defs.Clear();
            Body.Clear();
        }
    }
}
