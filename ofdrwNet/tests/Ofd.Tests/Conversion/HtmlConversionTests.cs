using System.Text.RegularExpressions;
using Ofd.Conversion;
using Ofd.Conversion.Html;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Reader;
using Ofd.Tests.Integration.FeatureMatrix;
using Xunit;

namespace Ofd.Tests.Conversion;

/// <summary>OFD→HTML：页面容器、文字 span、SVG 图层、字体/图片内嵌与拒绝路径。</summary>
public class HtmlConversionTests : IDisposable
{
    private readonly FeatureWorkspace _workspace = new();
    private readonly OfdToHtmlConverter _converter = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void Convert_writes_html_with_one_container_per_page()
    {
        string input = _workspace.BuildFlowDocument("html-pages.ofd");
        string output = _workspace.PathOf("pages.html");

        var result = _converter.Convert(input, output, htmlOptions: new OfdToHtmlOptions { Title = "转换测试" });

        Assert.True(result.IsSuccess);
        Assert.True(result.OutputBytes > 0);

        string html = File.ReadAllText(output);
        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("<meta charset=\"utf-8\">", html);
        Assert.Contains("<title>转换测试</title>", html);

        int pages = FeatureWorkspace.PageCount(input);
        Assert.Equal(pages, Count(html, "class=\"ofd-page\""));
        Assert.Equal(Count(html, "<svg "), Count(html, "</svg>"));
        Assert.Contains("width:210mm", html);
        Assert.Contains("height:297mm", html);
    }

    [Fact]
    public void Convert_outputs_selectable_text_spans()
    {
        string input = _workspace.BuildFlowDocument("html-text.ofd");
        string output = _workspace.PathOf("text.html");

        Assert.True(_converter.Convert(input, output).IsSuccess);

        string html = File.ReadAllText(output);
        Assert.Contains("class=\"ofd-text\"", html);
        Assert.Contains("font-size:5mm", html);

        // 文字基线 5.703mm 应体现在 top 上
        Assert.Contains("top:5.703mm", html);

        // 版面引擎逐字输出 TextCode，去掉标签后应还原原文
        Assert.Contains("正文第一段", PlainText(html));
    }

    [Fact]
    public void Convert_embeds_font_and_image()
    {
        string input = _workspace.BuildFlowDocument("html-assets.ofd");
        string output = _workspace.PathOf("assets.html");

        Assert.True(_converter.Convert(input, output).IsSuccess);

        string html = File.ReadAllText(output);
        Assert.Contains("@font-face{font-family:'OfdFont_", html);
        Assert.Contains("data:font/ttf;base64,", html);
        Assert.Contains("data:image/png;base64,", html);
        Assert.Contains("<image ", html);
    }

    [Fact]
    public void Convert_emits_svg_path_layer()
    {
        string input = _workspace.PathOf("html-path.ofd");
        using (var doc = new OFDDoc(input))
        {
            doc.Add(new Div(100, 100).SetBackgroundColor(255, 0, 0).SetClear(Clear.Both).SetIntegrity(true));
        }

        string output = _workspace.PathOf("path.html");
        var result = _converter.Convert(input, output);

        Assert.True(result.IsSuccess);

        string html = File.ReadAllText(output);
        Assert.Contains("<path d=\"", html);
        Assert.Contains("fill=\"#FF0000\"", html);
        Assert.Contains("class=\"ofd-graphics\"", html);
    }

    [Fact]
    public void Convert_escapes_special_characters()
    {
        string input = _workspace.PathOf("html-escape.ofd");
        using (var doc = new OFDDoc(input))
        {
            doc.Add(new Paragraph("<A&B>", 5));
        }

        string output = _workspace.PathOf("escape.html");
        Assert.True(_converter.Convert(input, output).IsSuccess);

        string html = File.ReadAllText(output);
        Assert.Contains("&lt;", html);
        Assert.Contains("&amp;", html);
        Assert.Contains("&gt;", html);
        Assert.DoesNotContain("<A&B>", html);
        Assert.Contains("<A&B>", System.Net.WebUtility.HtmlDecode(PlainText(html)));
    }

    [Fact]
    public void Convert_keeps_graphics_order_around_text()
    {
        string input = _workspace.PathOf("html-order.ofd");
        using (var doc = new OFDDoc(input))
        {
            doc.Add(new Div(50, 50).SetBackgroundColor(0, 0, 255).SetClear(Clear.Both).SetIntegrity(true));
            doc.Add(new Paragraph("中间文字", 5));
            doc.Add(new Div(50, 50).SetBackgroundColor(255, 0, 0).SetClear(Clear.Both).SetIntegrity(true));
        }

        string output = _workspace.PathOf("order.html");
        Assert.True(_converter.Convert(input, output).IsSuccess);

        string html = File.ReadAllText(output);
        int firstSvg = html.IndexOf("class=\"ofd-graphics\"", StringComparison.Ordinal);
        int firstText = html.IndexOf("class=\"ofd-text\"", StringComparison.Ordinal);
        int lastSvg = html.LastIndexOf("class=\"ofd-graphics\"", StringComparison.Ordinal);

        Assert.True(firstSvg >= 0 && firstText > firstSvg && lastSvg > firstText,
            "图形层应在文字前后各出现一次以保持层叠顺序");
    }

    [Fact]
    public void Render_returns_html_without_writing_file()
    {
        string input = _workspace.BuildFlowDocument("html-render.ofd");

        using var reader = new OFDReader(input);
        string html = _converter.Render(reader);

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("class=\"ofd-page\"", html);
    }

    [Fact]
    public void Convert_rejects_document_over_page_limit()
    {
        string input = _workspace.BuildPagedDocument("html-limit.ofd", 3);
        string output = _workspace.PathOf("limit.html");

        var exception = Assert.Throws<ConversionRejectedException>(() =>
            _converter.Convert(input, output, new ConversionOptions { MaxPages = 1 }));

        Assert.Equal(ConversionDiagnosticCodes.PageLimitExceeded, exception.Code);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Convert_rejects_existing_output_without_overwrite()
    {
        string input = _workspace.BuildPagedDocument("html-overwrite.ofd", 1);
        string output = _workspace.PathOf("overwrite.html");

        Assert.True(_converter.Convert(input, output).IsSuccess);

        var exception = Assert.Throws<ConversionRejectedException>(() => _converter.Convert(input, output));
        Assert.Equal(ConversionDiagnosticCodes.OutputExists, exception.Code);
    }

    [Fact]
    public void Convert_rejects_on_fail_on_unsupported_when_text_clipped()
    {
        string input = _workspace.PathOf("html-clip.ofd");
        using (var doc = new OFDDoc(input))
        {
            doc.Add(new Ofd.Layout.Element.Canvas.Canvas(60, 20, new ClipTextDrawer()));
        }

        string output = _workspace.PathOf("clip.html");
        var lenient = _converter.Convert(input, output);
        Assert.True(lenient.IsSuccess);

        string strict = _workspace.PathOf("clip-strict.html");
        var exception = Assert.Throws<ConversionRejectedException>(() =>
            _converter.Convert(input, strict, htmlOptions: new OfdToHtmlOptions { FailOnUnsupported = true }));

        Assert.Equal(ConversionDiagnosticCodes.HtmlUnsupportedElement, exception.Code);
        Assert.False(File.Exists(strict));
    }

    private static int Count(string text, string token)
    {
        int count = 0;
        int index = 0;

        while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += token.Length;
        }

        return count;
    }

    /// <summary>去掉标签与空白，得到文字内容（用于逐字 span 的拼接校验）。</summary>
    private static string PlainText(string html) =>
        Regex.Replace(Regex.Replace(html, "<[^>]*>", string.Empty), @"\s+", string.Empty);

    /// <summary>画一段带裁剪区的文字，用于验证「文字裁剪暂不支持」的拒绝路径。</summary>
    private sealed class ClipTextDrawer : Ofd.Layout.Element.Canvas.IDrawer
    {
        public void Draw(Ofd.Layout.Element.Canvas.DrawContext ctx) =>
            ctx.BeginPath()
                .Rect(0, 0, 60, 20)
                .Clip()
                .SetDefaultFont(5)
                .FillText("裁剪文字", 2, 12);
    }
}
