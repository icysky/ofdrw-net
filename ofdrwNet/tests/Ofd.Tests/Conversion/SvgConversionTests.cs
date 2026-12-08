using System.Xml.Linq;
using Ofd.Conversion;
using Ofd.Conversion.Svg;
using Ofd.Core.BasicStructure.Doc;
using Ofd.Core.BasicStructure.Ofd;
using Ofd.Core.BasicStructure.PageObj;
using Ofd.Core.BasicStructure.PageObj.Layer;
using Ofd.Core.BasicStructure.PageObj.Layer.Block;
using Ofd.Core.BasicStructure.PageTree;
using Ofd.Core.BasicType;
using Ofd.Font;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Layout.Element.Canvas;
using Ofd.Pkg.Container;
using Ofd.Reader;
using Ofd.Tests.Integration.FeatureMatrix;
using Xunit;
using LayerType = Ofd.Core.BasicStructure.PageObj.Layer.Type;
using PageNode = Ofd.Core.BasicStructure.PageTree.Page;
using PageObjType = Ofd.Core.BasicStructure.PageObj.PageObj;

namespace Ofd.Tests.Conversion;

/// <summary>OFD→SVG：文本/路径/图片、字体内嵌、输出策略与预算。</summary>
public class SvgConversionTests : IDisposable
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    private readonly FeatureWorkspace _workspace = new();
    private readonly OfdToSvgConverter _converter = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void Render_text_path_and_image_as_self_contained_svg()
    {
        string input = _workspace.BuildFlowDocument("svg-flow.ofd");

        using var reader = new OFDReader(input);
        var result = _converter.RenderPage(reader, 1, new OfdToSvgOptions { BackgroundColor = "#FFFFFF" });

        var document = XDocument.Parse(result.Svg);
        var root = document.Root!;

        Assert.Equal(Svg + "svg", root.Name);
        Assert.Equal("0 0 210 297", (string?)root.Attribute("viewBox"));

        var texts = root.Descendants(Svg + "text").ToList();
        Assert.NotEmpty(texts);
        Assert.Contains(texts, text => text.Value.Contains("正文第一段"));

        Assert.NotEmpty(root.Descendants(Svg + "path"));
        Assert.NotEmpty(root.Descendants(Svg + "rect"));

        var image = Assert.Single(root.Descendants(Svg + "image"));
        Assert.StartsWith("data:image/png;base64,", (string?)image.Attribute("href"));
        Assert.Equal("none", (string?)image.Attribute("preserveAspectRatio"));
    }

    [Fact]
    public void Embedded_font_is_written_as_font_face()
    {
        string? fontPath = BuiltinFonts.NotoSerifPath();
        Assert.NotNull(fontPath);

        var font = Ofd.Font.Font.FromFile("Noto Serif SC", fontPath!);
        string input = _workspace.PathOf("svg-font.ofd");

        using (var doc = new OFDDoc(input))
        {
            doc.Add(new Paragraph("字体 ABC 123", 5).SetDefaultFont(font, true));
        }

        using var reader = new OFDReader(input);
        var result = _converter.RenderPage(reader, 1);

        Assert.True(
            result.Svg.Contains("@font-face"),
            string.Join(" | ", result.Diagnostics.Select(d => d.Code + ":" + d.Message)));
        Assert.Contains("font-family=\"OfdFont_", result.Svg);
        Assert.DoesNotContain(result.Diagnostics, diagnostic =>
            diagnostic.Code == ConversionDiagnosticCodes.SvgFontNotEmbedded);
    }

    [Fact]
    public void Convert_page_writes_svg_and_honors_output_policy()
    {
        string input = _workspace.BuildFlowDocument("svg-policy.ofd");
        string output = _workspace.PathOf("page.svg");

        var result = _converter.ConvertPage(input, 1, output);

        Assert.True(result.IsSuccess);
        Assert.Equal(Path.GetFullPath(output), result.OutputPath);
        Assert.True(result.OutputBytes > 0);
        Assert.True(File.Exists(output));

        byte[] original = File.ReadAllBytes(output);
        var exists = Assert.Throws<ConversionRejectedException>(() =>
            _converter.ConvertPage(input, 1, output));
        Assert.Equal(ConversionDiagnosticCodes.OutputExists, exists.Code);
        Assert.Equal(original, File.ReadAllBytes(output));
    }

    [Fact]
    public void Convert_page_rejects_output_budget_and_page_out_of_range()
    {
        string input = _workspace.BuildFlowDocument("svg-budget.ofd");

        string budgetOutput = _workspace.PathOf("budget.svg");
        var budget = Assert.Throws<ConversionRejectedException>(() =>
            _converter.ConvertPage(input, 1, budgetOutput, new ConversionOptions { MaxOutputBytes = 16 }));
        Assert.Equal(ConversionDiagnosticCodes.OutputTooLarge, budget.Code);
        Assert.False(File.Exists(budgetOutput));

        var page = Assert.Throws<ConversionRejectedException>(() =>
            _converter.ConvertPage(input, 99, _workspace.PathOf("page-99.svg")));
        Assert.Equal(ConversionDiagnosticCodes.PageOutOfRange, page.Code);
    }

    [Fact]
    public void Path_commands_are_mapped_to_svg_syntax()
    {
        string input = _workspace.PathOf("svg-curve.ofd");

        using (var doc = new OFDDoc(input))
        {
            doc.Add(new Canvas(50, 20, new CurveDrawer()));
        }

        using var reader = new OFDReader(input);
        var result = _converter.RenderPage(reader, 1);
        var data = XDocument.Parse(result.Svg)
            .Descendants(Svg + "path")
            .Select(path => (string?)path.Attribute("d"))
            .Where(value => !string.IsNullOrEmpty(value))
            .ToList();

        Assert.Contains(data, value => value!.Contains("C "));
        Assert.DoesNotContain(data, value => value!.Contains("B "));
    }

    [Fact]
    public void Clip_is_written_as_clip_path()
    {
        string input = _workspace.PathOf("svg-clip.ofd");

        using (var doc = new OFDDoc(input))
        {
            doc.Add(new Canvas(50, 20, new ClipDrawer()));
        }

        using var reader = new OFDReader(input);
        var result = _converter.RenderPage(reader, 1);

        Assert.Contains("clipPath", result.Svg);
        Assert.Contains("clip-path", result.Svg);
    }

    [Fact]
    public void Composite_object_is_reported_and_can_fail_conversion()
    {
        string input = _workspace.PathOf("svg-composite.ofd");
        var ofdDir = new OFDDir(Path.Combine(_workspace.Root, "composite-work"));
        var doc = ofdDir.NewDoc();

        doc.SetDocument(new Document()
            .SetCommonData(new CT_CommonData().SetMaxUnitID(10))
            .SetPages(new Pages().AddPage(
                new PageNode().SetID(new ST_ID(1))
                    .SetBaseLoc(new ST_Loc("Pages/Page_0/Content.xml")))));

        var layer = new CT_Layer().SetType(LayerType.Body);
        layer.SetObjID(2);

        var composite = new CompositeObject(new ST_ID(3));
        composite.SetBoundary(0, 0, 10, 10);
        composite.SetResourceID(new ST_RefID(99));
        layer.AddPageBlock(composite);

        doc.ObtainPages().NewPageDir().SetContent(
            new PageObjType().SetContent(new Content().AddLayer(layer)));

        ofdDir.SetOfd(new OFD().AddDocBody(new DocBody().SetDocRoot(new ST_Loc("Doc_0/Document.xml"))));
        ofdDir.Flush();
        ofdDir.Jar(input);

        using var reader = new OFDReader(input);
        var rendered = _converter.RenderPage(reader, 1);

        Assert.True(rendered.HasUnsupported);
        Assert.Contains(rendered.Diagnostics, diagnostic =>
            diagnostic.Code == ConversionDiagnosticCodes.SvgUnsupportedElement);

        var exception = Assert.Throws<ConversionRejectedException>(() =>
            _converter.ConvertPage(
                input,
                1,
                _workspace.PathOf("composite.svg"),
                svgOptions: new OfdToSvgOptions { FailOnUnsupported = true }));

        Assert.Equal(ConversionDiagnosticCodes.SvgUnsupportedElement, exception.Code);
    }

    [Fact]
    public void Jbig2_image_is_decoded_and_embedded_as_png()
    {
        string jbig2 = Path.Combine(AppContext.BaseDirectory, "TestData", "jbig2-example.jb2");
        Assert.True(File.Exists(jbig2), $"缺少测试样本：{jbig2}");

        string input = _workspace.PathOf("svg-jbig2.ofd");
        using (var doc = new OFDDoc(input))
        {
            doc.Add(new Img(20, 20, jbig2));
        }

        using var reader = new OFDReader(input);
        var result = _converter.RenderPage(reader, 1);

        var image = Assert.Single(XDocument.Parse(result.Svg).Descendants(Svg + "image"));
        Assert.StartsWith("data:image/png;base64,", (string?)image.Attribute("href"));
        Assert.False(result.HasUnsupported);
    }

    private sealed class CurveDrawer : IDrawer
    {
        public void Draw(DrawContext ctx)
        {
            ctx.BeginPath().MoveTo(0, 0).BezierCurveTo(5, 5, 10, 5, 15, 0).Stroke();
        }
    }

    private sealed class ClipDrawer : IDrawer
    {
        public void Draw(DrawContext ctx)
        {
            ctx.BeginPath().Rect(0, 0, 10, 10).Clip();
            ctx.BeginPath().MoveTo(0, 0).LineTo(20, 20).Stroke();
        }
    }
}
