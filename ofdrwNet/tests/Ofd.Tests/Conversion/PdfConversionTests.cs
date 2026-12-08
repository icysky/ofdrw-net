using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Ofd.Conversion;
using Ofd.Conversion.Pdf;
using Ofd.Core.BasicStructure.PageObj.Layer.Block;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Reader;
using Ofd.Tests.Integration.FeatureMatrix;
using PdfSharp.Pdf.IO;
using Xunit;

namespace Ofd.Tests.Conversion;

/// <summary>OFD→PDF：页数、页面尺寸、文字/图片/路径输出、字体嵌入与拒绝路径。</summary>
public class PdfConversionTests : IDisposable
{
    private readonly FeatureWorkspace _workspace = new();
    private readonly OfdToPdfConverter _converter = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void Convert_writes_pdf_with_matching_page_count()
    {
        string input = _workspace.BuildPagedDocument("pdf-pages.ofd", 3);
        string output = _workspace.PathOf("doc.pdf");

        var result = _converter.Convert(input, output, pdfOptions: new OfdToPdfOptions { Title = "转换测试" });

        Assert.True(result.IsSuccess);
        Assert.Equal(output, result.OutputPath);
        Assert.True(result.OutputBytes > 0);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(File.ReadAllBytes(output), 0, 5));

        using var document = PdfReader.Open(output, PdfDocumentOpenMode.ReadOnly);
        Assert.Equal(3, document.PageCount);
        Assert.Equal("转换测试", document.Info.Title);
        Assert.InRange(document.Pages[0].Width.Point, 594d, 596d);
        Assert.InRange(document.Pages[0].Height.Point, 841d, 843d);
    }

    [Fact]
    public void Convert_page_writes_single_page_pdf()
    {
        string input = _workspace.BuildPagedDocument("pdf-single.ofd", 3);
        string output = _workspace.PathOf("page2.pdf");

        var result = _converter.ConvertPage(input, 2, output);

        Assert.True(result.IsSuccess);

        using var document = PdfReader.Open(output, PdfDocumentOpenMode.ReadOnly);
        Assert.Equal(1, document.PageCount);
    }

    [Fact]
    public void Convert_emits_text_with_embedded_font()
    {
        string input = _workspace.BuildFlowDocument("pdf-text.ofd");
        string output = _workspace.PathOf("text.pdf");

        var result = _converter.Convert(
            input,
            output,
            pdfOptions: new OfdToPdfOptions { CompressContent = false });

        Assert.True(result.IsSuccess);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == ConversionDiagnosticCodes.PdfFontMissing);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == ConversionDiagnosticCodes.PdfFontSubstituted);

        int glyphs = CountTextGlyphs(input, 1);
        Assert.True(glyphs > 0, "测试文档应包含文字");

        string content = Encoding.Latin1.GetString(File.ReadAllBytes(output));
        Assert.True(CountToken(content, "Tj") >= glyphs, "文本绘制指令数应不少于字形数");

        using var document = PdfReader.Open(output, PdfDocumentOpenMode.ReadOnly);
        var fonts = document.Pages[0].Resources.Elements.GetDictionary("/Font");
        Assert.NotNull(fonts);
        Assert.NotEmpty(fonts.Elements.Keys);
    }

    [Fact]
    public void Convert_keeps_top_left_origin_when_mapping_to_pdf_space()
    {
        // OFD 的 y 从页面顶部向下；PDF 的 y 从底部向上。二者之和应等于页高（点）。
        string input = _workspace.BuildPagedDocument("pdf-origin.ofd", 1);
        string output = _workspace.PathOf("origin.pdf");

        _converter.Convert(input, output, pdfOptions: new OfdToPdfOptions { CompressContent = false });

        double textYmm = ReadFirstTextBaseline(input);
        double tdY = ReadFirstTextTranslateY(output);

        const double scale = 72d / 25.4d;
        Assert.InRange((tdY + textYmm) * scale, 840d, 844d);
    }

    [Fact]
    public void Convert_embeds_image_xobject()
    {
        string input = _workspace.BuildFlowDocument(
            "pdf-image.ofd",
            includeHeaderFooter: false,
            includeTemplate: false,
            includeCanvas: false);
        string output = _workspace.PathOf("image.pdf");

        var result = _converter.Convert(
            input,
            output,
            pdfOptions: new OfdToPdfOptions { CompressContent = false });

        Assert.True(result.IsSuccess);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == ConversionDiagnosticCodes.PdfImageMissing);

        string content = Encoding.Latin1.GetString(File.ReadAllBytes(output));
        Assert.Contains(" Do", content);

        using var document = PdfReader.Open(output, PdfDocumentOpenMode.ReadOnly);
        var xObjects = document.Pages[0].Resources.Elements.GetDictionary("/XObject");
        Assert.NotNull(xObjects);
        Assert.NotEmpty(xObjects.Elements.Keys);
    }

    [Fact]
    public void Convert_renders_jbig2_image()
    {
        string jbig2 = Path.Combine(AppContext.BaseDirectory, "TestData", "jbig2-example.jb2");
        Assert.True(File.Exists(jbig2), $"缺少测试样本：{jbig2}");

        string input = _workspace.PathOf("pdf-jbig2.ofd");
        using (var doc = new OFDDoc(input))
        {
            doc.Add(new Img(20, 20, jbig2));
        }

        string output = _workspace.PathOf("jbig2.pdf");
        var result = _converter.Convert(input, output);

        Assert.True(result.IsSuccess);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == ConversionDiagnosticCodes.PdfImageMissing);
    }

    [Fact]
    public void Convert_draws_filled_path_with_color()
    {
        string input = _workspace.PathOf("pdf-fill.ofd");
        using (var doc = new OFDDoc(input))
        {
            doc.Add(new Div(100, 100).SetBackgroundColor(255, 0, 0).SetClear(Clear.Both).SetIntegrity(true));
        }

        string output = _workspace.PathOf("fill.pdf");
        var result = _converter.Convert(
            input,
            output,
            pdfOptions: new OfdToPdfOptions { CompressContent = false });

        Assert.True(result.IsSuccess);

        string content = Encoding.Latin1.GetString(File.ReadAllBytes(output));
        Assert.Contains("1 0 0 rg", content);
        Assert.Contains(" f", content);
    }

    [Fact]
    public void Convert_rejects_document_over_page_limit()
    {
        string input = _workspace.BuildPagedDocument("pdf-limit.ofd", 3);
        string output = _workspace.PathOf("limit.pdf");

        var exception = Assert.Throws<ConversionRejectedException>(() =>
            _converter.Convert(input, output, new ConversionOptions { MaxPages = 1 }));

        Assert.Equal(ConversionDiagnosticCodes.PageLimitExceeded, exception.Code);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Convert_page_rejects_out_of_range()
    {
        string input = _workspace.BuildPagedDocument("pdf-range.ofd", 2);
        string output = _workspace.PathOf("range.pdf");

        var exception = Assert.Throws<ConversionRejectedException>(() =>
            _converter.ConvertPage(input, 3, output));

        Assert.Equal(ConversionDiagnosticCodes.PageOutOfRange, exception.Code);
    }

    [Fact]
    public void Convert_rejects_existing_output_without_overwrite()
    {
        string input = _workspace.BuildPagedDocument("pdf-overwrite.ofd", 1);
        string output = _workspace.PathOf("overwrite.pdf");

        Assert.True(_converter.Convert(input, output).IsSuccess);

        var exception = Assert.Throws<ConversionRejectedException>(() => _converter.Convert(input, output));
        Assert.Equal(ConversionDiagnosticCodes.OutputExists, exception.Code);

        Assert.True(_converter.Convert(input, output, new ConversionOptions { Overwrite = true }).IsSuccess);
    }

    [Fact]
    public void Convert_marks_broken_image_and_rejects_on_fail_on_unsupported()
    {
        string input = _workspace.BuildFlowDocument(
            "pdf-broken.ofd",
            includeHeaderFooter: false,
            includeTemplate: false,
            includeCanvas: false);

        CorruptImageEntries(input);

        string lenient = _workspace.PathOf("broken-lenient.pdf");
        var result = _converter.Convert(input, lenient);

        Assert.True(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == ConversionDiagnosticCodes.PdfImageMissing);

        string strict = _workspace.PathOf("broken-strict.pdf");
        var exception = Assert.Throws<ConversionRejectedException>(() =>
            _converter.Convert(input, strict, pdfOptions: new OfdToPdfOptions { FailOnUnsupported = true }));

        Assert.Equal(ConversionDiagnosticCodes.PdfUnsupportedElement, exception.Code);
        Assert.False(File.Exists(strict));
    }

    /// <summary>把包内图片资源改写为无效字节，触发解码失败分支。</summary>
    private static void CorruptImageEntries(string ofdPath)
    {
        using var archive = ZipFile.Open(ofdPath, ZipArchiveMode.Update);
        foreach (var entry in archive.Entries.ToArray())
        {
            if (!entry.FullName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;

            using var stream = entry.Open();
            stream.SetLength(0);
            byte[] garbage = "not-an-image"u8.ToArray();
            stream.Write(garbage, 0, garbage.Length);
        }
    }

    private static int CountToken(string text, string token)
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

    /// <summary>统计指定页的文字字形总数（非空 TextCode 的字符数之和）。</summary>
    private static int CountTextGlyphs(string ofdPath, int pageNum)
    {
        using var reader = new OFDReader(ofdPath);
        int glyphs = 0;

        foreach (var item in PageContentWalker.Walk(reader, pageNum))
        {
            if (item.Element is not TextObject text) continue;
            glyphs += text.GetTextCodes().Sum(code => code.GetContent()?.Length ?? 0);
        }

        return glyphs;
    }

    /// <summary>读取指定页第一个文字基线的 y（毫米，页面顶部为 0）。</summary>
    private static double ReadFirstTextBaseline(string ofdPath)
    {
        using var reader = new OFDReader(ofdPath);

        foreach (var item in PageContentWalker.Walk(reader, 1))
        {
            if (item.Element is not TextObject text) continue;

            foreach (var code in text.GetTextCodes())
            {
                if (!string.IsNullOrEmpty(code.GetContent())) return code.GetY() ?? 0d;
            }
        }

        return 0d;
    }

    /// <summary>读取 PDF 内容流中第一段文字（含 /Tf 的 BT…ET 块）的首个 Td 纵向位移。</summary>
    private static double ReadFirstTextTranslateY(string pdfPath)
    {
        string content = Encoding.Latin1.GetString(File.ReadAllBytes(pdfPath));

        foreach (Match block in Regex.Matches(content, @"BT(?<body>(?:(?!ET).)*?)ET", RegexOptions.Singleline))
        {
            string body = block.Groups["body"].Value;
            if (!body.Contains(" Tf", StringComparison.Ordinal) || !body.Contains("Tj", StringComparison.Ordinal))
                continue;

            var translate = Regex.Match(body, @"(-?\d+(?:\.\d+)?) (-?\d+(?:\.\d+)?) Td");
            Assert.True(translate.Success, "内容流中未找到文字定位指令");

            return double.Parse(translate.Groups[2].Value, CultureInfo.InvariantCulture);
        }

        throw new Xunit.Sdk.XunitException("内容流中未找到文字绘制块");
    }
}
