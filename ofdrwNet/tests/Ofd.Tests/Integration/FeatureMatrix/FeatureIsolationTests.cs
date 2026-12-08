using Ofd.Archive.Check;
using Ofd.Archive.Check.Rule;
using Ofd.Conversion;
using Ofd.Font;
using Ofd.Layout;
using Ofd.Layout.Edit;
using Ofd.Layout.Element;
using Ofd.Pkg.Container;
using Ofd.Reader;
using Ofd.Reader.Keyword;
using Xunit;

namespace Ofd.Tests.Integration.FeatureMatrix;

/// <summary>
/// 单功能隔离测试：每项能力独立构造、独立断言，便于按测试名单独运行。
/// </summary>
public class FeatureIsolationTests
{
    [Fact]
    public void Paragraph_and_div_generate_readable_document()
    {
        using var workspace = new FeatureWorkspace();
        string path = workspace.PathOf("basic.ofd");

        using (var doc = new OFDDoc(path))
        {
            doc.Add(new Paragraph("基础段落", 5));
            doc.Add(new Div(100, 200).SetBackgroundColor(230, 240, 255).SetClear(Clear.Both).SetIntegrity(true));
        }

        Assert.Contains("基础段落", FeatureWorkspace.ReadTexts(path));
        Assert.NotEmpty(FeatureWorkspace.ReadPaths(path));
        Assert.Equal(1, FeatureWorkspace.PageCount(path));
    }

    [Fact]
    public void Table_generates_pages_and_repeats_header()
    {
        using var workspace = new FeatureWorkspace();
        string path = workspace.BuildTableDocument(rows: 30);

        Assert.True(FeatureWorkspace.PageCount(path) > 1);

        var pages = FeatureWorkspace.ReadTextsByPage(path);
        Assert.All(pages, page =>
        {
            Assert.Contains("序号", page);
            Assert.Contains("内容", page);
        });

        var all = pages.SelectMany(page => page).ToList();
        Assert.Contains("数据1", all);
        Assert.Contains("数据30", all);
    }

    [Fact]
    public void Header_footer_and_page_number_are_rendered()
    {
        using var workspace = new FeatureWorkspace();
        string path = workspace.BuildFlowDocument(
            "hf.ofd",
            includeTemplate: false,
            includeImage: false,
            includeCanvas: false);

        var pages = FeatureWorkspace.ReadTextsByPage(path);
        Assert.NotEmpty(pages);
        Assert.All(pages, page =>
        {
            Assert.Contains(page, text => text.Contains("综合页眉"));
            Assert.Contains(page, text => text.Contains("综合页脚"));
        });
    }

    [Fact]
    public void Text_template_fills_placeholders()
    {
        using var workspace = new FeatureWorkspace();
        string path = workspace.BuildFlowDocument(
            "template.ofd",
            includeHeaderFooter: false,
            includeImage: false,
            includeCanvas: false);

        var texts = FeatureWorkspace.ReadTexts(path);
        Assert.Contains(texts, text => text.Contains("合同：HT-001"));
        Assert.Contains(texts, text => text.Contains("甲方：甲方"));
        Assert.DoesNotContain(texts, text => text.Contains("${no}"));
    }

    [Fact]
    public void Canvas_draws_paths_and_image_is_embedded()
    {
        using var workspace = new FeatureWorkspace();
        string path = workspace.BuildFlowDocument("graphics.ofd", includeHeaderFooter: false, includeTemplate: false);

        Assert.NotEmpty(FeatureWorkspace.ReadPaths(path));
        Assert.NotEmpty(FeatureWorkspace.ReadImages(path));
    }

    [Fact]
    public void Deterministic_generation_is_byte_stable()
    {
        using var workspace = new FeatureWorkspace();
        var options = GenerationOptions.Deterministic(Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"));

        string first = workspace.BuildPagedDocument("det-a.ofd", 2, options);
        string second = workspace.BuildPagedDocument("det-b.ofd", 2, options);

        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(second));
    }

    [Fact]
    public void Streaming_generation_matches_default_pages()
    {
        using var workspace = new FeatureWorkspace();

        string normal = workspace.BuildPagedDocument("normal.ofd", 5);
        string streamed = workspace.BuildPagedDocument("streamed.ofd", 5, new GenerationOptions
        {
            Streaming = new GenerationStreamingOptions { BatchSize = 2, MaxBufferedPages = 4 }
        });

        Assert.Equal(FeatureWorkspace.PageCount(normal), FeatureWorkspace.PageCount(streamed));
        Assert.Equal(FeatureWorkspace.ReadTexts(normal), FeatureWorkspace.ReadTexts(streamed));
    }

    [Fact]
    public void Resource_content_hash_dedup_counts_once()
    {
        using var workspace = new FeatureWorkspace();
        string first = workspace.CreatePng("first.png");
        string second = workspace.CreatePng("second.png");

        var options = new GenerationOptions
        {
            ResourceNaming = new ResourceNamingOptions { Mode = ResourceNamingMode.ContentHash }
        };

        using var doc = new OFDDoc(workspace.PathOf("dedup.ofd"), options);
        doc.Add(new Paragraph("资源去重", 5));
        doc.GetResManager().AddImage(first);
        doc.GetResManager().AddImage(second);

        var result = doc.Generate();

        Assert.Equal(1, result.ResourceDedupCount);
        Assert.True(result.OutputBytes > 0);
    }

    [Fact]
    public void Font_subsetting_reports_reduced_size()
    {
        using var workspace = new FeatureWorkspace();
        string? fontPath = BuiltinFonts.NotoSerifPath();
        Assert.NotNull(fontPath);

        var font = Ofd.Font.Font.FromFile("Noto Serif SC", fontPath!);
        string output = workspace.PathOf("subset.ofd");

        using var doc = new OFDDoc(output);
        doc.EnableFontSubsetting();
        doc.Add(new Paragraph("字体子集 ABC 123", 5).SetDefaultFont(font, true));

        var result = doc.Generate();

        Assert.NotNull(result.FontSubsetResult);
        Assert.True(result.FontSubsetResult!.SubsetSize < result.FontSubsetResult.OriginalSize);
    }

    [Fact]
    public void Keyword_search_finds_generated_text()
    {
        using var workspace = new FeatureWorkspace();
        string path = workspace.BuildFlowDocument("keyword.ofd", includeHeaderFooter: false);

        using var reader = new OFDReader(path);
        var hits = KeywordExtractor.GetKeyWordPositionList(reader, "正文");

        Assert.NotEmpty(hits);
        Assert.Contains(hits, hit => hit.GetKeyword() == "正文");
    }

    [Fact]
    public void Signing_and_verification_succeeds()
    {
        using var workspace = new FeatureWorkspace();
        string source = workspace.BuildFlowDocument("sign-src.ofd", includeHeaderFooter: false);

        string signed = workspace.Sign(source);
        workspace.VerifySignature(signed);

        var violations = new OFDArchiveChecker().Check(signed);
        Assert.Contains(violations, violation => violation.GetRuleName() == SignatureRule.RULE_NAME);
    }

    [Fact]
    public void Encryption_and_decryption_roundtrip()
    {
        using var workspace = new FeatureWorkspace();
        string source = workspace.BuildFlowDocument("enc-src.ofd", includeHeaderFooter: false);

        string encrypted = workspace.Encrypt(source, "encrypted.ofd", "张三", "12345678");
        string decrypted = workspace.Decrypt(encrypted, "decrypted.ofd", "张三", "12345678");

        Assert.Contains("正文第一段", FeatureWorkspace.ReadTexts(decrypted));
    }

    [Fact]
    public void Archive_conversion_removes_signature_and_keeps_content()
    {
        using var workspace = new FeatureWorkspace();
        string source = workspace.BuildFlowDocument("arc-src.ofd", includeHeaderFooter: false);
        string signed = workspace.Sign(source);

        string archived = workspace.Archive(signed);

        using (var reader = new OFDReader(archived))
        {
            Assert.Equal("OFD-A", reader.GetOFDDir().GetOfd().GetDocType());
            var signatures = reader.GetDefaultSignatures();
            Assert.True(signatures == null || signatures.GetSignatures().Count == 0);
        }

        Assert.Contains("正文第一段", FeatureWorkspace.ReadTexts(archived));
    }

    [Fact]
    public void Merge_and_delete_pages_work_together()
    {
        using var workspace = new FeatureWorkspace();

        string first = workspace.PathOf("merge-a.ofd");
        using (var doc = new OFDDoc(first)) doc.Add(new Paragraph("A 内容", 5).SetHeight(240));

        string second = workspace.PathOf("merge-b.ofd");
        using (var doc = new OFDDoc(second)) doc.Add(new Paragraph("B 内容", 5).SetHeight(240));

        string merged = workspace.Merge("merged.ofd", first, second);
        Assert.Equal(2, FeatureWorkspace.PageCount(merged));
        Assert.Contains("A 内容", FeatureWorkspace.ReadTexts(merged));
        Assert.Contains("B 内容", FeatureWorkspace.ReadTexts(merged));

        string trimmed = workspace.DeletePage(merged, "trimmed.ofd", 0);
        Assert.Equal(1, FeatureWorkspace.PageCount(trimmed));

        var texts = FeatureWorkspace.ReadTexts(trimmed);
        Assert.DoesNotContain("A 内容", texts);
        Assert.Contains("B 内容", texts);
    }

    [Fact]
    public void Walker_reports_text_path_and_image()
    {
        using var workspace = new FeatureWorkspace();
        string path = workspace.BuildFlowDocument("walker.ofd", includeHeaderFooter: false);

        var items = FeatureWorkspace.ReadGraphics(path);

        Assert.Contains(items, item => item.Element is Ofd.Core.BasicStructure.PageObj.Layer.Block.TextObject);
        Assert.Contains(items, item => item.Element is Ofd.Core.BasicStructure.PageObj.Layer.Block.PathObject);
        Assert.Contains(items, item => item.Element is Ofd.Core.BasicStructure.PageObj.Layer.Block.ImageObject);
        Assert.All(items, item => Assert.True(item.PageIndex >= 1));
    }

    [Fact]
    public void Conversion_contract_rejects_input_over_budget()
    {
        using var workspace = new FeatureWorkspace();
        string input = workspace.CreateTextFile("big.bin", "12345");

        using var context = new ConversionContext(new ConversionOptions { MaxInputBytes = 4 });

        var exception = Assert.Throws<ConversionRejectedException>(() => context.ValidateInputFile(input));
        Assert.Equal(ConversionDiagnosticCodes.InputTooLarge, exception.Code);
    }

    [Fact]
    public void Watermark_applies_to_all_pages()
    {
        using var workspace = new FeatureWorkspace();
        string baseDocument = workspace.BuildPagedDocument("wm-base.ofd", 2);
        string watermarked = workspace.PathOf("watermarked.ofd");
        var watermark = new Watermark(PageLayout.A4()).SetValue("内部资料").SetFontSize(6).SetAngle(0);

        using (var reader = new OFDReader(baseDocument))
        using (var doc = new OFDDoc(reader, watermarked))
        {
            doc.AddWatermark(watermark);
        }

        var annotEntries = FeatureWorkspace.ZipEntryNames(watermarked)
            .Where(name => name.StartsWith("Doc_0/Annots/") && name.Contains("Annot_"))
            .ToList();
        Assert.Equal(2, annotEntries.Count);
    }

    [Fact]
    public void Attachment_is_packaged_with_document()
    {
        using var workspace = new FeatureWorkspace();
        string attachmentFile = workspace.CreateTextFile("attach.txt", "附件内容");
        string path = workspace.PathOf("attachment.ofd");

        using (var doc = new OFDDoc(path))
        {
            doc.Add(new Paragraph("附件页", 5));
            doc.AddAttachment(new Attachment("说明书", attachmentFile).SetFormat("txt"));
        }

        var entries = FeatureWorkspace.ZipEntryNames(path);
        Assert.Contains("Doc_0/Attachments.xml", entries);
        Assert.Contains(entries, name => name.StartsWith("Doc_0/Res/") && name.EndsWith("attach.txt"));
    }
}
