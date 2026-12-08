using System.Globalization;
using Ofd.Core.BasicStructure.Doc;
using Ofd.Core.BasicStructure.PageObj;
using Ofd.Core.BasicStructure.PageObj.Layer;
using Ofd.Core.BasicStructure.PageObj.Layer.Block;
using Ofd.Core.BasicStructure.PageTree;
using Ofd.Core.BasicType;
using Ofd.Core.Graph.PathObj;
using Ofd.Core.PageDescription.Clips;
using Ofd.Core.PageDescription.Color.Color;
using Ofd.Core.PageDescription.DrawParam;
using Ofd.Core.Text;
using Ofd.Core.Text.Text;
using Ofd.Tool.Merge;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Graphics.Core;
using UglyToad.PdfPig.Graphics.Operations;
using UglyToad.PdfPig.Graphics.Operations.General;
using UglyToad.PdfPig.Graphics.Operations.PathConstruction;
using UglyToad.PdfPig.Graphics.Operations.PathPainting;
using UglyToad.PdfPig.Graphics.Operations.SpecialGraphicsState;
using UglyToad.PdfPig.Graphics.Operations.ClippingPaths;
using FontType = Ofd.Font.Font;
using LayerType = Ofd.Core.BasicStructure.PageObj.Layer.Type;
using OfdPage = Ofd.Core.BasicStructure.PageTree.Page;
using PathArea = Ofd.Core.PageDescription.Clips.Area;
using PdfPage = UglyToad.PdfPig.Content.Page;

namespace Ofd.Conversion.Pdf;

/// <summary>
/// PDF → OFD：把 PDF 页面按矢量导入为 OFD 页面（文字、路径、图片各自成为独立图元），
/// 不经过位图。无法可靠表达的内容记录诊断并跳过。
/// </summary>
public sealed class PdfToOfdConverter
{
    /// <summary>把整份 PDF 转换为一个 OFD 文件。</summary>
    public ConversionResult Convert(
        string inputPath,
        string outputPath,
        ConversionOptions? options = null,
        PdfToOfdOptions? pdfOptions = null,
        CancellationToken cancellationToken = default)
    {
        var conversionOptions = options ?? new ConversionOptions();
        using var context = new ConversionContext(conversionOptions, cancellationToken);

        context.ValidateInputFile(inputPath);
        string fullOutputPath = context.ValidateOutputPath(outputPath, inputPath);

        var importOptions = pdfOptions ?? new PdfToOfdOptions();
        var diagnostics = new List<ConversionDiagnostic>();

        string tempPath = Path.Combine(context.EnsureWorkDirectory(), "converted.ofd");
        bool hasUnsupported;

        try
        {
            using var document = Open(inputPath, importOptions);

            context.EnsurePageCount(document.NumberOfPages);

            using var importer = new PdfOfdImporter(
                tempPath,
                importOptions,
                context.EnsureWorkDirectory(),
                diagnostics,
                cancellationToken);

            for (int i = 1; i <= document.NumberOfPages; i++)
            {
                context.ThrowIfCancellationRequested();
                importer.ImportPage(document.GetPage(i), i);
            }

            hasUnsupported = importer.HasUnsupported;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ConversionException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ConversionException(
                ConversionDiagnosticCodes.PdfImportFailed,
                "PDF 导入失败：" + ex.Message,
                ex);
        }

        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Severity == ConversionDiagnosticSeverity.Error)
                context.AddError(diagnostic.Code, diagnostic.Message);
            else
                context.AddWarning(diagnostic.Code, diagnostic.Message);
        }

        if (importOptions.FailOnUnsupported && hasUnsupported)
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.PdfImportUnsupportedElement,
                "存在无法可靠表达的图元，已按配置中止转换");

        return ConversionOutput.WriteFile(context, tempPath, fullOutputPath);
    }

    private static PdfDocument Open(string inputPath, PdfToOfdOptions options)
    {
        var parsingOptions = new ParsingOptions { UseLenientParsing = true };
        if (!string.IsNullOrEmpty(options.Password)) parsingOptions.Password = options.Password;

        try
        {
            return PdfDocument.Open(inputPath, parsingOptions);
        }
        catch (PdfDocumentEncryptedException ex)
        {
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.PdfImportEncrypted,
                "PDF 已加密，请通过 PdfToOfdOptions.Password 提供口令",
                ex);
        }
        catch (Exception ex) when (ex is IOException or PdfDocumentFormatException or InvalidOperationException)
        {
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.PdfImportFailed,
                "PDF 解析失败：" + ex.Message,
                ex);
        }
    }
}

/// <summary>逐页把 PDF 内容写入 OFD 文档。</summary>
internal sealed class PdfOfdImporter : IDisposable
{
    private const double MillimetersPerPoint = 25.4d / 72d;

    private readonly BareOFDDoc _doc;
    private readonly PdfToOfdOptions _options;
    private readonly string _workDirectory;
    private readonly List<ConversionDiagnostic> _diagnostics;
    private readonly CancellationToken _cancellationToken;
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
    private readonly FontType _font = FontType.GetDefault();
    private readonly Dictionary<string, ST_RefID> _fontIds = new(StringComparer.Ordinal);

    private static readonly string DefaultFamily =
        FontType.GetDefault().GetFamilyName() ?? FontType.GetDefault().GetName() ?? "宋体";

    private static readonly Dictionary<string, string> LatinFamilies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Arial"] = "Arial",
        ["ArialMT"] = "Arial",
        ["ArialNarrow"] = "Arial Narrow",
        ["Helvetica"] = "Helvetica",
        ["Times"] = "Times New Roman",
        ["TimesNewRoman"] = "Times New Roman",
        ["TimesNewRomanPSMT"] = "Times New Roman",
        ["Courier"] = "Courier New",
        ["CourierNew"] = "Courier New",
        ["Calibri"] = "Calibri",
        ["Cambria"] = "Cambria",
        ["Verdana"] = "Verdana",
        ["Tahoma"] = "Tahoma",
        ["Georgia"] = "Georgia",
        ["FangSong"] = "FangSong",
        ["FangSong_GB2312"] = "FangSong",
        ["SimSun_GB2312"] = "SimSun",
        ["Symbol"] = "Symbol",
        ["Wingdings"] = "Wingdings",
    };

    private int _imageIndex;
    private List<IPdfImage>? _pendingImages;

    public PdfOfdImporter(
        string outputPath,
        PdfToOfdOptions options,
        string workDirectory,
        List<ConversionDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        _doc = new BareOFDDoc(outputPath);
        _options = options;
        _workDirectory = workDirectory;
        _diagnostics = diagnostics;
        _cancellationToken = cancellationToken;
    }

    public bool HasUnsupported { get; private set; }

    public void ImportPage(PdfPage page, int pageNumber)
    {
        var media = page.MediaBox.Bounds;
        if (media.Width <= 0d || media.Height <= 0d)
        {
            Unsupported(ConversionDiagnosticCodes.PdfImportUnsupportedElement, $"第 {pageNumber} 页尺寸无效，已跳过");
            return;
        }

        var mapper = new PageMapper(media, page.Rotation.Value);

        var area = new CT_PageArea()
            .SetPhysicalBox(0, 0, mapper.Width, mapper.Height)
            .SetApplicationBox(0, 0, mapper.Width, mapper.Height);

        var pageObj = new PageObj();
        pageObj.SetArea(area);

        var content = new Content();
        var layer = new CT_Layer();
        layer.SetType(LayerType.Body);
        layer.SetObjID(_doc.MaxUnitID.IncrementAndGet());
        content.AddLayer(layer);
        pageObj.SetContent(content);

        var pagesDir = _doc.DocDir.ObtainPages();
        var pageDir = pagesDir.NewPageDir();
        _doc.Document.GetPages()!.AddPage(new OfdPage(
            _doc.MaxUnitID.IncrementAndGet(),
            $"Pages/Page_{pageDir.GetIndex()}/Content.xml"));
        pageDir.SetContent(pageObj);

        if (pageNumber == 1) _doc.CData.SetPageArea(area);

        if (_options.IncludePaths) ImportPaths(page, mapper, layer, pageNumber);
        if (_options.IncludeImages) ImportImages(page, mapper, layer, pageNumber);
        if (_options.IncludeText) ImportText(page, mapper, layer, pageNumber);
    }

    /// <summary>重放内容流中的路径算子（含 CTM 栈、颜色、线型与裁剪区），并在 `Do` 处就地输出图片。</summary>
    private void ImportPaths(PdfPage page, PageMapper mapper, CT_PageBlock layer, int pageNumber)
    {
        _pendingImages ??= page.GetImages().ToList();

        var state = new PathState();
        var stack = new Stack<PathState>();
        var data = new AbbreviatedData();
        bool hasSubpath = false;
        double currentX = 0d;
        double currentY = 0d;

        foreach (var operation in page.Operations)
        {
            _cancellationToken.ThrowIfCancellationRequested();

            switch (operation)
            {
                case Push:
                    stack.Push(state.Clone());
                    break;

                case Pop:
                    if (stack.Count > 0) state = stack.Pop();
                    break;

                case ModifyCurrentTransformationMatrix cm when cm.Value.Length == 6:
                    // PDF 语义：CTM_new = cm × CTM_old（行向量约定下先应用 cm 再应用原矩阵）。
                    state.Ctm = new Matrix(cm.Value[0], cm.Value[1], cm.Value[2], cm.Value[3], cm.Value[4], cm.Value[5])
                        .Multiply(state.Ctm);
                    break;

                case BeginNewSubpath move:
                {
                    var (x, y) = Map(state, mapper, move.X, move.Y);
                    data.M(x, y);
                    hasSubpath = true;
                    currentX = move.X;
                    currentY = move.Y;
                    break;
                }

                case AppendStraightLineSegment line:
                {
                    var (x, y) = Map(state, mapper, line.X, line.Y);
                    data.L(x, y);
                    hasSubpath = true;
                    currentX = line.X;
                    currentY = line.Y;
                    break;
                }

                case AppendDualControlPointBezierCurve curve:
                {
                    var (c1X, c1Y) = Map(state, mapper, curve.X1, curve.Y1);
                    var (c2X, c2Y) = Map(state, mapper, curve.X2, curve.Y2);
                    var (x, y) = Map(state, mapper, curve.X3, curve.Y3);
                    data.B(c1X, c1Y, c2X, c2Y, x, y);
                    hasSubpath = true;
                    currentX = curve.X3;
                    currentY = curve.Y3;
                    break;
                }

                case AppendEndControlPointBezierCurve curve:
                {
                    var (startX, startY) = Map(state, mapper, currentX, currentY);
                    var (c2X, c2Y) = Map(state, mapper, curve.X1, curve.Y1);
                    var (x, y) = Map(state, mapper, curve.X3, curve.Y3);
                    data.B(startX, startY, c2X, c2Y, x, y);
                    hasSubpath = true;
                    currentX = curve.X3;
                    currentY = curve.Y3;
                    break;
                }

                case AppendStartControlPointBezierCurve curve:
                {
                    var (c1X, c1Y) = Map(state, mapper, curve.X2, curve.Y2);
                    var (x, y) = Map(state, mapper, curve.X3, curve.Y3);
                    data.B(c1X, c1Y, x, y, x, y);
                    hasSubpath = true;
                    currentX = curve.X3;
                    currentY = curve.Y3;
                    break;
                }

                case AppendRectangle rectangle:
                {
                    var (x0, y0) = Map(state, mapper, rectangle.LowerLeftX, rectangle.LowerLeftY);
                    var (x1, y1) = Map(state, mapper, rectangle.LowerLeftX + rectangle.Width, rectangle.LowerLeftY);
                    var (x2, y2) = Map(state, mapper, rectangle.LowerLeftX + rectangle.Width, rectangle.LowerLeftY + rectangle.Height);
                    var (x3, y3) = Map(state, mapper, rectangle.LowerLeftX, rectangle.LowerLeftY + rectangle.Height);
                    data.M(x0, y0).L(x1, y1).L(x2, y2).L(x3, y3).C();
                    hasSubpath = true;
                    currentX = rectangle.LowerLeftX;
                    currentY = rectangle.LowerLeftY;
                    break;
                }

                case CloseSubpath:
                    data.C();
                    break;

                case FillPathNonZeroWinding or FillPathNonZeroWindingCompatibility:
                    EmitPath(layer, data, hasSubpath, fill: true, stroke: false, evenOdd: false, state, mapper);
                    data = new AbbreviatedData();
                    hasSubpath = false;
                    break;

                case FillPathEvenOddRule:
                    EmitPath(layer, data, hasSubpath, fill: true, stroke: false, evenOdd: true, state, mapper);
                    data = new AbbreviatedData();
                    hasSubpath = false;
                    break;

                case FillPathNonZeroWindingAndStroke:
                    EmitPath(layer, data, hasSubpath, fill: true, stroke: true, evenOdd: false, state, mapper);
                    data = new AbbreviatedData();
                    hasSubpath = false;
                    break;

                case FillPathEvenOddRuleAndStroke:
                    EmitPath(layer, data, hasSubpath, fill: true, stroke: true, evenOdd: true, state, mapper);
                    data = new AbbreviatedData();
                    hasSubpath = false;
                    break;

                case CloseFillPathNonZeroWindingAndStroke:
                    data.C();
                    EmitPath(layer, data, hasSubpath, fill: true, stroke: true, evenOdd: false, state, mapper);
                    data = new AbbreviatedData();
                    hasSubpath = false;
                    break;

                case CloseFillPathEvenOddRuleAndStroke:
                    data.C();
                    EmitPath(layer, data, hasSubpath, fill: true, stroke: true, evenOdd: true, state, mapper);
                    data = new AbbreviatedData();
                    hasSubpath = false;
                    break;

                case StrokePath:
                    EmitPath(layer, data, hasSubpath, fill: false, stroke: true, evenOdd: false, state, mapper);
                    data = new AbbreviatedData();
                    hasSubpath = false;
                    break;

                case CloseAndStrokePath:
                    data.C();
                    EmitPath(layer, data, hasSubpath, fill: false, stroke: true, evenOdd: false, state, mapper);
                    data = new AbbreviatedData();
                    hasSubpath = false;
                    break;

                case EndPath:
                    data = new AbbreviatedData();
                    hasSubpath = false;
                    break;

                case SetLineWidth width:
                    state.LineWidth = width.Width;
                    break;

                case SetLineCap cap:
                    state.Cap = cap.Cap;
                    break;

                case SetLineJoin join:
                    state.Join = join.Join;
                    break;

                case SetMiterLimit miter:
                    state.MiterLimit = miter.Limit;
                    break;

                case SetLineDashPattern dash:
                    state.Dash = dash.Pattern;
                    break;

                case SetNonStrokeColorDeviceGray gray:
                    state.FillColor = ToRgb(gray.Gray);
                    break;

                case SetNonStrokeColorDeviceRgb rgb:
                    state.FillColor = ToRgb(rgb.R, rgb.G, rgb.B);
                    break;

                case SetNonStrokeColorDeviceCmyk cmyk:
                    state.FillColor = ToRgb(cmyk.C, cmyk.M, cmyk.Y, cmyk.K);
                    break;

                case SetStrokeColorDeviceGray gray:
                    state.StrokeColor = ToRgb(gray.Gray);
                    break;

                case SetStrokeColorDeviceRgb rgb:
                    state.StrokeColor = ToRgb(rgb.R, rgb.G, rgb.B);
                    break;

                case SetStrokeColorDeviceCmyk cmyk:
                    state.StrokeColor = ToRgb(cmyk.C, cmyk.M, cmyk.Y, cmyk.K);
                    break;

                case SetNonStrokeColor or SetNonStrokeColorAdvanced or SetStrokeColor or SetStrokeColorAdvanced:
                    Warn(
                        ConversionDiagnosticCodes.PdfImportColorUnsupported,
                        $"第 {pageNumber} 页使用非灰度/RGB/CMYK 颜色空间，已按默认颜色输出");
                    break;

                case ModifyClippingByNonZeroWindingIntersect:
                case ModifyClippingByEvenOddIntersect:
                    if (hasSubpath)
                    {
                        state.Clips.Add(new ClipEntry(
                            data.Clone(),
                            operation is ModifyClippingByEvenOddIntersect));
                    }

                    break;

                case InvokeNamedXObject:
                {
                    // 图片按内容流顺序就地输出，保证与矢量路径的前后遮挡关系正确。
                    var image = TakeImage(UnitSquareBounds(state.Ctm));
                    if (image != null) EmitImage(image, mapper, layer, state.Clips, pageNumber);
                    break;
                }

                default:
                    break;
            }
        }
    }

    private void EmitPath(
        CT_PageBlock layer,
        AbbreviatedData data,
        bool hasSubpath,
        bool fill,
        bool stroke,
        bool evenOdd,
        PathState state,
        PageMapper mapper)
    {
        if (!hasSubpath || (!fill && !stroke)) return;

        var path = new PathObject(new ST_ID(_doc.MaxUnitID.IncrementAndGet()));
        path.SetAbbreviatedData(data.Clone());
        path.SetBoundary(0, 0, mapper.Width, mapper.Height);
        path.SetRule(evenOdd ? Rule.Even_Odd : Rule.NonZero);

        var clips = BuildClips(state.Clips, mapper);
        if (clips != null) path.SetClips(clips);

        if (fill)
        {
            path.SetFill(true);
            path.SetFillColor(CT_Color.Rgb(ToChannels(state.FillColor)));
        }

        if (stroke)
        {
            path.SetStroke(true);
            path.SetStrokeColor(CT_Color.Rgb(ToChannels(state.StrokeColor)));
            path.SetLineWidth(state.LineWidth * MillimetersPerPoint);
            path.SetCap(ToCap(state.Cap));
            path.SetJoin(ToJoin(state.Join));
            if (state.MiterLimit > 0d) path.SetMiterLimit(state.MiterLimit);

            var dash = state.Dash?.Array;
            if (dash is { Count: > 0 })
            {
                double[] pattern = dash.Select(v => v * MillimetersPerPoint).ToArray();
                if (pattern.All(v => v >= 0d))
                {
                    path.SetDashPattern(new ST_Array(pattern));
                    double phase = state.Dash!.Value.Phase;
                    if (phase != 0d) path.SetDashOffset(phase * MillimetersPerPoint);
                }
            }
        }

        layer.AddPageBlock(path);
    }

    /// <summary>导入剩余图片（Form XObject 内绘制、未在内容流 `Do` 处匹配到的图片）。</summary>
    private void ImportImages(PdfPage page, PageMapper mapper, CT_PageBlock layer, int pageNumber)
    {
        _pendingImages ??= page.GetImages().ToList();

        foreach (var image in _pendingImages.ToArray())
        {
            _cancellationToken.ThrowIfCancellationRequested();
            EmitImage(image, mapper, layer, null, pageNumber);
        }

        _pendingImages.Clear();
    }

    /// <summary>把一张 PDF 图片写成 OFD ImageObject：单位边界 + 仿射 CTM，保留旋转。</summary>
    private void EmitImage(
        IPdfImage image,
        PageMapper mapper,
        CT_PageBlock layer,
        List<ClipEntry>? clips,
        int pageNumber)
    {
        var bounds = image.BoundingBox;
        if (bounds.Width <= 0d || bounds.Height <= 0d) return;

        if (!TryGetImageBytes(image, out byte[]? data, out string extension))
        {
            Unsupported(
                ConversionDiagnosticCodes.PdfImportImageFailed,
                $"第 {pageNumber} 页存在无法解码的图片（JPX/JPEG2000 等），已跳过");
            return;
        }

        string path = Path.Combine(_workDirectory, $"pdf-image-{_imageIndex++}{extension}");
        File.WriteAllBytes(path, data!);

        ST_ID? resourceId = _doc.Prm.AddImage(path);
        if (resourceId == null)
        {
            Unsupported(ConversionDiagnosticCodes.PdfImportImageFailed, $"第 {pageNumber} 页图片加入资源失败，已跳过");
            return;
        }

        var p0 = mapper.Map(bounds.Left, bounds.Bottom);
        var p1 = mapper.Map(bounds.Right, bounds.Bottom);
        var p3 = mapper.Map(bounds.Left, bounds.Top);

        var img = new ImageObject(_doc.MaxUnitID.IncrementAndGet());
        img.SetResourceID(new ST_RefID(resourceId));
        img.SetBoundary(0, 0, 1, 1);
        img.SetCTM(new ST_Array(
            p1.X - p0.X,
            p1.Y - p0.Y,
            p3.X - p0.X,
            p3.Y - p0.Y,
            p0.X,
            p0.Y));

        if (clips != null)
        {
            var clipSet = BuildClips(clips, mapper);
            if (clipSet != null) img.SetClips(clipSet);
        }

        layer.AddPageBlock(img);
    }

    /// <summary>按包围盒把 `Do` 调用与 PdfPig 的图片匹配；匹配后从待导入列表移除。</summary>
    private IPdfImage? TakeImage(PdfRectangle bounds)
    {
        if (_pendingImages == null) return null;

        for (int i = 0; i < _pendingImages.Count; i++)
        {
            var image = _pendingImages[i];
            var box = image.BoundingBox;

            if (Math.Abs(box.Left - bounds.Left) > 1d) continue;
            if (Math.Abs(box.Right - bounds.Right) > 1d) continue;
            if (Math.Abs(box.Bottom - bounds.Bottom) > 1d) continue;
            if (Math.Abs(box.Top - bounds.Top) > 1d) continue;

            _pendingImages.RemoveAt(i);
            return image;
        }

        return null;
    }

    /// <summary>导入文字：按字体/字号/颜色/书写方向把相邻字母合成一个 TextObject，逐字给出精确坐标。</summary>
    private void ImportText(PdfPage page, PageMapper mapper, CT_PageBlock layer, int pageNumber)
    {
        var run = new List<Letter>();
        int runAngle = 0;

        foreach (var letter in page.Letters)
        {
            _cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrEmpty(letter.Value)) continue;
            if (letter.RenderingMode is TextRenderingMode.Neither or TextRenderingMode.NeitherClip) continue;

            if (letter.RenderingMode is TextRenderingMode.FillClip or TextRenderingMode.StrokeClip
                or TextRenderingMode.FillThenStrokeClip)
            {
                Warn(
                    ConversionDiagnosticCodes.PdfImportClipUnsupported,
                    $"第 {pageNumber} 页存在文字裁剪，当前未应用");
            }

            if (letter.RenderingMode is TextRenderingMode.Stroke or TextRenderingMode.StrokeClip)
            {
                Warn(
                    ConversionDiagnosticCodes.PdfImportUnsupportedElement,
                    $"第 {pageNumber} 页存在描边文字，已按填充输出");
                HasUnsupported = true;
            }

            if (letter.TextOrientation == TextOrientation.Other)
            {
                Warn(
                    ConversionDiagnosticCodes.PdfImportTextOrientationUnsupported,
                    $"第 {pageNumber} 页存在斜向文字，已按最近的水平/垂直方向输出");
                HasUnsupported = true;
            }

            int angle = ReadDirectionOf(letter, mapper);

            if (run.Count > 0 && !SameRun(run[0], letter, mapper, angle, runAngle))
            {
                FlushRun(run, runAngle, mapper, layer);
                run.Clear();
            }

            if (run.Count == 0) runAngle = angle;
            run.Add(letter);
        }

        if (run.Count > 0) FlushRun(run, runAngle, mapper, layer);
    }

    /// <summary>由基线向量在 OFD 页面空间中的方向推导阅读方向（自动包含页面 /Rotate 的影响）。</summary>
    private static int ReadDirectionOf(Letter letter, PageMapper mapper)
    {
        var (x0, y0) = mapper.Map(letter.StartBaseLine.X, letter.StartBaseLine.Y);
        var (x1, y1) = mapper.Map(letter.EndBaseLine.X, letter.EndBaseLine.Y);

        double dx = x1 - x0;
        double dy = y1 - y0;

        if (Math.Abs(dx) < 1e-6 && Math.Abs(dy) < 1e-6)
        {
            return letter.TextOrientation switch
            {
                TextOrientation.Rotate90 => 90,
                TextOrientation.Rotate180 => 180,
                TextOrientation.Rotate270 => 270,
                _ => 0,
            };
        }

        if (Math.Abs(dx) >= Math.Abs(dy)) return dx >= 0 ? 0 : 180;
        return dy >= 0 ? 90 : 270;
    }

    /// <summary>同一行的判定：字体/字号/颜色/方向一致，且垂直方向的基线位置相同。</summary>
    private static bool SameRun(Letter first, Letter current, PageMapper mapper, int angle, int runAngle)
    {
        if (angle != runAngle) return false;
        if (!string.Equals(first.FontName, current.FontName, StringComparison.Ordinal)) return false;
        if (Math.Abs(first.PointSize - current.PointSize) >= 0.01d) return false;
        if (!string.Equals(ColorKey(first), ColorKey(current), StringComparison.Ordinal)) return false;

        return Math.Abs(LineOffset(first, mapper, angle) - LineOffset(current, mapper, angle)) < 0.5d;
    }

    /// <summary>基线在「行方向」上的偏移：水平文字取 y，垂直文字取 x。</summary>
    private static double LineOffset(Letter letter, PageMapper mapper, int angle)
    {
        var (x, y) = mapper.Map(letter.StartBaseLine.X, letter.StartBaseLine.Y);
        return angle is 90 or 270 ? x : y;
    }

    private void FlushRun(List<Letter> run, int angle, PageMapper mapper, CT_PageBlock layer)
    {
        if (run.Count == 0) return;

        var family = ResolveFamily(run[0].FontName);

        var text = new TextObject(new ST_ID(_doc.MaxUnitID.IncrementAndGet()));
        text.SetBoundary(0, 0, mapper.Width, mapper.Height);
        text.SetFont(GetFontId(family));
        text.SetSize(run[0].PointSize * MillimetersPerPoint);
        text.SetFill(true);
        text.SetFillColor(CT_Color.Rgb(ToChannels(ToRgb(GetFillColor(run[0])))));

        if (angle != 0)
            text.SetReadDirection(DirectionExtensions.GetInstance(angle.ToString(CultureInfo.InvariantCulture)));

        foreach (var letter in run)
        {
            var (x, y) = mapper.Map(letter.StartBaseLine.X, letter.StartBaseLine.Y);
            text.AddTextCode(new TextCode().SetContent(letter.Value).SetX(x).SetY(y));
        }

        layer.AddPageBlock(text);

        var fontName = run[0].FontName;
        if (!string.IsNullOrEmpty(fontName))
        {
            Warn(
                ConversionDiagnosticCodes.PdfImportFontSubstituted,
                $"字体 {fontName} 已替换为 {family}");
        }
    }

    private ST_RefID GetFontId(string family)
    {
        if (_fontIds.TryGetValue(family, out var cached)) return cached;

        var font = string.Equals(family, DefaultFamily, StringComparison.Ordinal)
            ? _font
            : new FontType(family, family);

        var id = new ST_RefID(_doc.Prm.AddFontRet(font).GetObjID()!);
        _fontIds[family] = id;
        return id;
    }

    /// <summary>把 PDF 字体名映射为 OFD 字族：先去子集前缀与样式后缀，再查别名表与常见西文字体表。</summary>
    internal static string ResolveFamily(string? pdfFontName)
    {
        if (string.IsNullOrWhiteSpace(pdfFontName)) return DefaultFamily;

        string name = pdfFontName.Trim();

        // 子集前缀形如 "ABCDEF+SimSun"
        int plus = name.IndexOf('+');
        if (plus is > 0 and <= 6) name = name[(plus + 1)..];

        string? resolved = LookupFamily(name);
        if (resolved != null) return resolved;

        // 样式后缀形如 "Arial-BoldMT" / "SimSun,Italic"
        int cut = name.IndexOfAny(new[] { '-', ',' });
        if (cut > 0)
        {
            resolved = LookupFamily(name[..cut]);
            if (resolved != null) return resolved;
        }

        return DefaultFamily;
    }

    private static string? LookupFamily(string name)
    {
        if (LatinFamilies.TryGetValue(name, out string? latin)) return latin;

        var candidates = Ofd.Font.FontAliases.Candidates(name);
        return candidates.Count > 0 ? candidates[0] : null;
    }

    private static IColor GetFillColor(Letter letter) =>
        letter.FillColor ?? letter.Color ?? RGBColor.Black;

    private static string ColorKey(Letter letter) => GetFillColor(letter).GetType().Name + ":" + GetFillColor(letter);

    private static (double X, double Y) Map(PathState state, PageMapper mapper, double x, double y)
    {
        var (px, py) = state.Ctm.Apply(x, y);
        return mapper.Map(px, py);
    }

    private static double[] ToRgb(double gray) => new[] { gray, gray, gray };

    private static double[] ToRgb(double r, double g, double b) => new[] { r, g, b };

    private static double[] ToRgb(double c, double m, double y, double k) =>
        new[]
        {
            (1d - c) * (1d - k),
            (1d - m) * (1d - k),
            (1d - y) * (1d - k),
        };

    private static double[] ToRgb(IColor color) =>
        color switch
        {
            RGBColor rgb => new[] { rgb.R, rgb.G, rgb.B },
            GrayColor gray => ToRgb(gray.Gray),
            CMYKColor cmyk => ToRgb(cmyk.C, cmyk.M, cmyk.Y, cmyk.K),
            _ => new[] { 0d, 0d, 0d },
        };

    private static int[] ToChannels(double[] rgb) =>
        rgb.Select(v => Math.Clamp((int)Math.Round(v * 255d), 0, 255)).ToArray();

    private static LineCapType ToCap(LineCapStyle cap) =>
        cap switch
        {
            LineCapStyle.Round => LineCapType.Round,
            LineCapStyle.ProjectingSquare => LineCapType.Square,
            _ => LineCapType.Butt,
        };

    private static LineJoinType ToJoin(LineJoinStyle join) =>
        join switch
        {
            LineJoinStyle.Round => LineJoinType.Round,
            LineJoinStyle.Bevel => LineJoinType.Bevel,
            _ => LineJoinType.Miter,
        };

    /// <summary>
    /// 取图片字节：优先 PdfPig 转好的 PNG；DCTDecode 等格式 `TryGetPng` 会失败，
    /// 此时直接用原始字节（JPEG/PNG 原样保留，其他格式用 SkiaSharp 解码后转 PNG）。
    /// </summary>
    private static bool TryGetImageBytes(IPdfImage image, out byte[]? data, out string extension)
    {
        data = null;
        extension = ".png";

        if (image.TryGetPng(out byte[]? png) && png is { Length: > 0 })
        {
            data = png;
            return true;
        }

        byte[] raw = image.RawMemory.ToArray();
        if (raw.Length == 0) return false;

        if (IsJpeg(raw))
        {
            data = raw;
            extension = ".jpg";
            return true;
        }

        if (IsPng(raw))
        {
            data = raw;
            return true;
        }

        try
        {
            using var bitmap = SKBitmap.Decode(raw);
            if (bitmap == null) return false;

            using var encoded = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
            data = encoded.ToArray();
            return data.Length > 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool IsJpeg(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    private static bool IsPng(byte[] bytes) =>
        bytes.Length >= 8
        && bytes[0] == 0x89
        && bytes[1] == (byte)'P'
        && bytes[2] == (byte)'N'
        && bytes[3] == (byte)'G';

    /// <summary>把 PDF 裁剪路径转换为 OFD Clips（多个裁剪区按交集处理）。</summary>
    private Clips? BuildClips(List<ClipEntry> entries, PageMapper mapper)
    {
        if (entries.Count == 0) return null;

        var clips = new Clips();
        foreach (var entry in entries)
        {
            var clipPath = new CT_Path()
                .SetAbbreviatedData(entry.Data.Clone())
                .SetFill(true)
                .SetRule(entry.EvenOdd ? Rule.Even_Odd : Rule.NonZero)
                .SetBoundary(0, 0, mapper.Width, mapper.Height);

            var area = new PathArea().SetClipObj(clipPath);
            clips.AddClip(new CT_Clip().AddArea(area));
        }

        return clips;
    }

    /// <summary>记录 `Do` 调用时图片占据的页面矩形与当时的裁剪区，供图片导入时匹配。</summary>
    private static PdfRectangle UnitSquareBounds(Matrix ctm)
    {
        var (x0, y0) = ctm.Apply(0d, 0d);
        var (x1, y1) = ctm.Apply(1d, 0d);
        var (x2, y2) = ctm.Apply(1d, 1d);
        var (x3, y3) = ctm.Apply(0d, 1d);

        double left = Math.Min(Math.Min(x0, x1), Math.Min(x2, x3));
        double right = Math.Max(Math.Max(x0, x1), Math.Max(x2, x3));
        double bottom = Math.Min(Math.Min(y0, y1), Math.Min(y2, y3));
        double top = Math.Max(Math.Max(y0, y1), Math.Max(y2, y3));

        return new PdfRectangle(left, bottom, right, top);
    }

    private void Unsupported(string code, string message) => Warn(code, message, unsupported: true);

    private void Warn(string code, string message, bool unsupported = false)
    {
        if (unsupported) HasUnsupported = true;
        if (_warned.Add(code + "\u0000" + message))
            _diagnostics.Add(new ConversionDiagnostic(code, ConversionDiagnosticSeverity.Warning, message));
    }

    public void Dispose() => _doc.Dispose();

    /// <summary>PDF 图形状态（q/Q 栈中的一项）。</summary>
    private sealed class PathState
    {
        public Matrix Ctm = Matrix.Identity;
        public double LineWidth = 1d;
        public LineCapStyle Cap = LineCapStyle.Butt;
        public LineJoinStyle Join = LineJoinStyle.Miter;
        public double MiterLimit = 10d;
        public LineDashPattern? Dash;
        public double[] FillColor = { 0d, 0d, 0d };
        public double[] StrokeColor = { 0d, 0d, 0d };
        public List<ClipEntry> Clips = new();

        public PathState Clone() => new()
        {
            Ctm = Ctm,
            LineWidth = LineWidth,
            Cap = Cap,
            Join = Join,
            MiterLimit = MiterLimit,
            Dash = Dash,
            FillColor = FillColor,
            StrokeColor = StrokeColor,
            Clips = new List<ClipEntry>(Clips),
        };
    }

    /// <summary>一条 PDF 裁剪路径（坐标已映射到 OFD 页面空间）。</summary>
    private readonly record struct ClipEntry(AbbreviatedData Data, bool EvenOdd);

    /// <summary>PDF 页面空间（点，y 向上）→ OFD 页面空间（毫米，y 向下）。</summary>
    private readonly struct PageMapper
    {
        private readonly double _left;
        private readonly double _bottom;
        private readonly double _width;
        private readonly double _height;

        public PageMapper(PdfRectangle media, int rotation)
        {
            _left = media.Left;
            _bottom = media.Bottom;
            _width = media.Width;
            _height = media.Height;

            Rotation = ((rotation % 360) + 360) % 360;
            if (Rotation is not (0 or 90 or 180 or 270)) Rotation = 0;
        }

        public int Rotation { get; }

        public double Width => (Rotation is 90 or 270 ? _height : _width) * MillimetersPerPoint;

        public double Height => (Rotation is 90 or 270 ? _width : _height) * MillimetersPerPoint;

        public (double X, double Y) Map(double xPt, double yPt)
        {
            double x = xPt - _left;
            double y = yPt - _bottom;

            return Rotation switch
            {
                90 => (y * MillimetersPerPoint, x * MillimetersPerPoint),
                180 => ((_width - x) * MillimetersPerPoint, y * MillimetersPerPoint),
                270 => ((_height - y) * MillimetersPerPoint, (_width - x) * MillimetersPerPoint),
                _ => (x * MillimetersPerPoint, (_height - y) * MillimetersPerPoint),
            };
        }
    }

    /// <summary>PDF 行向量约定矩阵：[A B C D E F] → (x, y, 1) × 3×3。</summary>
    private readonly struct Matrix
    {
        public Matrix(double a, double b, double c, double d, double e, double f)
        {
            A = a;
            B = b;
            C = c;
            D = d;
            E = e;
            F = f;
        }

        public double A { get; }
        public double B { get; }
        public double C { get; }
        public double D { get; }
        public double E { get; }
        public double F { get; }

        public static Matrix Identity => new(1d, 0d, 0d, 1d, 0d, 0d);

        public (double X, double Y) Apply(double x, double y) =>
            (x * A + y * C + E, x * B + y * D + F);

        /// <summary>组合：先本矩阵再 <paramref name="next"/>。</summary>
        public Matrix Multiply(Matrix next) => new(
            A * next.A + B * next.C,
            A * next.B + B * next.D,
            C * next.A + D * next.C,
            C * next.B + D * next.D,
            E * next.A + F * next.C + next.E,
            E * next.B + F * next.D + next.F);
    }
}
