using System.IO.Compression;
using Ofd.Archive.Check;
using Ofd.Archive.Check.Rule;
using Ofd.Core.BasicStructure.PageObj.Layer.Block;
using Ofd.Font;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Layout.Element.Canvas;
using Ofd.Pkg.Container;
using Ofd.Reader;
using Xunit;

namespace Ofd.Tests.Layout;

/// <summary>虚拟文档门面：新建文档 → 流式内容 → 打包 → 阅读器读回。</summary>
public class OFDDocTests : IDisposable
{
    private readonly string _root;

    public OFDDocTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ofdnet_doc_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }
        catch
        {
            // ignore
        }
    }

    private static List<TextObject> Texts(Ofd.Core.BasicStructure.PageObj.PageObj page) =>
        page.GetContent()!.GetLayers()
            .SelectMany(l => l.GetPageBlocks().OfType<TextObject>())
            .ToList();

    private static void AddPagedContent(OFDDoc doc, int count)
    {
        for (int i = 1; i <= count; i++)
        {
            doc.Add(new Paragraph($"第{i}页", 5));
            doc.Add(new Div(100, 200).SetClear(Clear.Both).SetIntegrity(true));
        }
    }

    private static List<string> AllTexts(Ofd.Core.BasicStructure.PageObj.PageObj page) =>
        page.GetContent()!.GetLayers()
            .SelectMany(l => l.GetPageBlocks().OfType<TextObject>())
            .Select(t => string.Concat(t.GetTextCodes().Select(c => c.GetContent())))
            .ToList();

    private static List<string> PageTexts(string path)
    {
        using var reader = new OFDReader(path);
        var result = new List<string>();
        for (int i = 1; i <= reader.GetNumberOfPages(); i++)
        {
            result.AddRange(AllTexts(reader.GetPage(i)));
        }
        return result;
    }

    [Fact]
    public void New_doc_with_paragraph_is_packaged_and_read_back()
    {
        string outPath = Path.Combine(_root, "a.ofd");

        using (var doc = new OFDDoc(outPath))
        {
            doc.SetDefaultPageLayout(PageLayout.A4());
            doc.Add(new Paragraph("Hello", 5));
        }

        Assert.True(File.Exists(outPath));

        using var reader = new OFDReader(outPath);
        Assert.Equal(1, reader.GetNumberOfPages());

        var page = reader.GetPage(1);
        var texts = Texts(page);
        Assert.Single(texts);
        Assert.Equal("Hello", texts[0].GetTextCodes()[0].GetContent());
        Assert.Equal(5d, texts[0].GetSize(), 6);
    }

    [Fact]
    public void Multiple_block_elements_produce_multiple_pages_or_segments()
    {
        string outPath = Path.Combine(_root, "b.ofd");

        using (var doc = new OFDDoc(outPath))
        {
            // 版心高 246.2mm：每段 200mm（不可拆分）→ 两段各占一页
            doc.Add(new Div(100, 200).SetClear(Clear.Both).SetIntegrity(true).SetBackgroundColor(1, 2, 3));
            doc.Add(new Div(100, 200).SetClear(Clear.Both).SetIntegrity(true).SetBackgroundColor(4, 5, 6));
        }

        using var reader = new OFDReader(outPath);
        Assert.Equal(2, reader.GetNumberOfPages());
    }

    [Fact]
    public void Canvas_content_is_rendered_into_page()
    {
        string outPath = Path.Combine(_root, "c.ofd");

        using (var doc = new OFDDoc(outPath))
        {
            var canvas = new Canvas(50, 20, new Line(50, 20).SetBeginPoint(0, 0).SetEndPoint(20, 20));
            doc.Add(canvas);
        }

        using var reader = new OFDReader(outPath);
        var page = reader.GetPage(1);
        // Canvas 渲染为页块，页块内含线段路径
        var blocks = page.GetContent()!.GetLayers().SelectMany(l => l.GetPageBlocks()).ToList();
        Assert.Contains(blocks, b => b is CT_PageBlock);
    }

    [Fact]
    public void Empty_doc_throws_on_close()
    {
        string outPath = Path.Combine(_root, "empty.ofd");
        var doc = new OFDDoc(outPath);
        Assert.Throws<InvalidOperationException>(() => doc.Close());
    }

    [Fact]
    public void Ctor_validates_output_path()
    {
        Assert.Throws<ArgumentException>(() => new OFDDoc((string)null!));
        Assert.Throws<ArgumentException>(() => new OFDDoc(_root)); // 目录
        Assert.Throws<ArgumentException>(() => new OFDDoc(Path.Combine(_root, "no-such-dir", "x.ofd")));
        Assert.Throws<ArgumentException>(() => new OFDDoc((Stream)null!));
    }

    [Fact]
    public void Output_can_be_written_to_stream()
    {
        using var ms = new MemoryStream();
        using (var doc = new OFDDoc(ms))
        {
            doc.Add(new Paragraph("Stream", 4));
        }

        Assert.True(ms.Length > 0);

        // 流内容应可被阅读器解析
        using var ms2 = new MemoryStream(ms.ToArray());
        using var reader = new OFDReader(ms2);
        Assert.Equal(1, reader.GetNumberOfPages());
    }

    [Fact]
    public void Content_hash_resources_are_deduplicated_and_reported()
    {
        string first = Path.Combine(_root, "first.png");
        string second = Path.Combine(_root, "second.png");
        byte[] content = [1, 2, 3, 4, 5];
        File.WriteAllBytes(first, content);
        File.WriteAllBytes(second, content);

        string outPath = Path.Combine(_root, "dedup.ofd");
        var options = new GenerationOptions
        {
            ResourceNaming = new ResourceNamingOptions { Mode = ResourceNamingMode.ContentHash }
        };

        using var doc = new OFDDoc(outPath, options);
        doc.Add(new Paragraph("资源去重", 4));
        var res = doc.GetResManager();
        res.AddImage(first);
        res.AddImage(second);

        var result = doc.Generate();

        Assert.Equal(1, result.ResourceDedupCount);
        using var zip = ZipFile.OpenRead(outPath);
        var images = zip.Entries
            .Where(e => e.FullName.StartsWith("Doc_0/Res/", StringComparison.Ordinal) &&
                        e.FullName.EndsWith(".png", StringComparison.Ordinal))
            .ToList();
        Assert.Single(images);
    }

    [Fact]
    public void Validation_is_opt_in()
    {
        string outPath = Path.Combine(_root, "no-validation.ofd");
        using var doc = new OFDDoc(outPath);
        doc.Add(new Paragraph("系统字体", 4).SetDefaultFont(FontName.SimSun.Font(), true));

        var result = doc.Generate();

        Assert.Empty(result.ValidationViolations);
        Assert.DoesNotContain(result.Warnings, w => w.Contains("OFD-A 合规"));
    }

    [Fact]
    public void Validation_reports_violations_without_blocking()
    {
        string outPath = Path.Combine(_root, "report-only.ofd");
        var options = new GenerationOptions
        {
            Validation = new GenerationValidationOptions { RunArchiveCheck = true, MaxViolations = 10 }
        };
        using var doc = new OFDDoc(outPath, options);
        doc.Add(new Paragraph("系统字体", 4).SetDefaultFont(FontName.SimSun.Font(), true));

        var result = doc.Generate();

        Assert.Contains(result.ValidationViolations, v => v.GetRuleName() == DocTypeRule.RULE_NAME);
        Assert.Contains(result.ValidationViolations, v => v.GetRuleName() == FontSubsetRule.RULE_NAME);
        Assert.Contains(result.Warnings, w => w.Contains("OFD-A 合规检查发现"));
        Assert.True(File.Exists(outPath));
    }

    [Fact]
    public void Validation_can_run_on_seekable_stream_output()
    {
        using var stream = new MemoryStream();
        var options = new GenerationOptions
        {
            Validation = new GenerationValidationOptions { RunArchiveCheck = true }
        };
        using var doc = new OFDDoc(stream, options);
        doc.Add(new Paragraph("系统字体", 4).SetDefaultFont(FontName.SimSun.Font(), true));

        var result = doc.Generate();

        Assert.NotEmpty(result.ValidationViolations);
        Assert.Equal(stream.Length, stream.Position);
    }

    [Fact]
    public void Validation_fail_on_error_throws_with_rule_names()
    {
        string outPath = Path.Combine(_root, "fail-on-error.ofd");
        var options = new GenerationOptions
        {
            Validation = new GenerationValidationOptions { RunArchiveCheck = true, FailOnError = true }
        };
        using var doc = new OFDDoc(outPath, options);
        doc.Add(new Paragraph("系统字体", 4).SetDefaultFont(FontName.SimSun.Font(), true));

        var exception = Assert.Throws<InvalidOperationException>(() => doc.Generate());

        Assert.Contains("未通过合规检查", exception.Message);
        Assert.Contains(DocTypeRule.RULE_NAME, exception.Message);
    }

    [Fact]
    public void Add_duplicate_element_is_rejected()
    {
        string outPath = Path.Combine(_root, "dup.ofd");
        using var doc = new OFDDoc(outPath);

        var paragraph = new Paragraph("x", 4);
        doc.Add(paragraph);
        Assert.Throws<ArgumentException>(() => doc.Add(paragraph));
    }

    [Fact]
    public void Modify_mode_exposes_addition_vpage()
    {
        string first = Path.Combine(_root, "m1.ofd");
        using (var doc = new OFDDoc(first))
        {
            doc.Add(new Paragraph("base", 4));
        }

        string second = Path.Combine(_root, "m2.ofd");
        using var reader = new OFDReader(first);
        using var doc2 = new OFDDoc(reader, second);

        var avp = doc2.GetAVPage(1);
        Assert.NotNull(avp);
        Assert.Equal(1, avp.GetPageNum());
        Assert.NotNull(avp.GetPageObj());
        Assert.NotNull(avp.GetPageLoc());

        doc2.Close();
        Assert.True(File.Exists(second));
    }

    [Fact]
    public void Render_finish_handler_and_page_handler_are_invoked()
    {
        string outPath = Path.Combine(_root, "h.ofd");
        int renderFinish = 0;
        int pageHandled = 0;

        using (var doc = new OFDDoc(outPath))
        {
            doc.OnRenderFinish(new LambdaFinishHandler((_, _, _) => renderFinish++));
            doc.OnPage(new LambdaPageHandler(_ => pageHandled++));
            doc.Add(new Paragraph("hook", 4));
        }

        Assert.Equal(1, renderFinish);
        Assert.Equal(1, pageHandled);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 2)]
    public void Streaming_generation_matches_default_layout(int batchSize, int maxBufferedPages)
    {
        string normal = Path.Combine(_root, $"normal-{batchSize}-{maxBufferedPages}.ofd");
        string streamed = Path.Combine(_root, $"streamed-{batchSize}-{maxBufferedPages}.ofd");

        using (var doc = new OFDDoc(normal))
            AddPagedContent(doc, 5);

        var options = new GenerationOptions
        {
            Streaming = new GenerationStreamingOptions
            {
                BatchSize = batchSize,
                MaxBufferedPages = maxBufferedPages
            }
        };
        using (var doc = new OFDDoc(streamed, options))
            AddPagedContent(doc, 5);

        using var normalReader = new OFDReader(normal);
        using var streamReader = new OFDReader(streamed);
        Assert.True(normalReader.GetNumberOfPages() > 1);
        Assert.Equal(normalReader.GetNumberOfPages(), streamReader.GetNumberOfPages());
        Assert.Equal(PageTexts(normal), PageTexts(streamed));
    }

    [Fact]
    public void Streaming_generation_reports_count_and_keeps_page_order()
    {
        string outPath = Path.Combine(_root, "streaming-order.ofd");
        var options = new GenerationOptions
        {
            Streaming = new GenerationStreamingOptions { BatchSize = 2 }
        };
        var order = new List<string>();

        using var doc = new OFDDoc(outPath, options);
        doc.OnPage(new LambdaPageHandler(page => order.Add($"p{page.GetPageNum()}")));
        AddPagedContent(doc, 5);

        var result = doc.Generate();

        Assert.True(result.PageCount > 1);
        Assert.Equal(result.PageCount, order.Count);
        Assert.Equal(Enumerable.Range(1, order.Count).Select(i => $"p{i}"), order);
    }

    [Fact]
    public void Header_footer_handler_adds_page_decorations()
    {
        string outPath = Path.Combine(_root, "header-footer.ofd");
        var layout = PageLayout.A4();

        using var doc = new OFDDoc(outPath);
        doc.OnPage(new HeaderFooter(layout, "合同标题", "机密", includePageNumber: true));
        AddPagedContent(doc, 2);

        var result = doc.Generate();

        using var reader = new OFDReader(outPath);
        Assert.True(result.PageCount > 1);
        for (int i = 1; i <= reader.GetNumberOfPages(); i++)
        {
            var texts = AllTexts(reader.GetPage(i));
            Assert.Contains("合同标题", texts);
            Assert.Contains(texts, t => t.StartsWith("机密"));
            Assert.Contains(texts, t => t.EndsWith(i.ToString()));
        }
    }

    [Fact]
    public void Deterministic_options_produce_identical_bytes()
    {
        string first = Path.Combine(_root, "det-1.ofd");
        string second = Path.Combine(_root, "det-2.ofd");
        var options = GenerationOptions.Deterministic(
            Guid.Parse("11111111-1111-1111-1111-111111111111"));

        using (var doc = new OFDDoc(first, options))
            doc.Add(new Paragraph("Deterministic", 5));

        using (var doc = new OFDDoc(second, options))
            doc.Add(new Paragraph("Deterministic", 5));

        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(second));
    }

    [Fact]
    public void Deterministic_options_apply_fixed_metadata()
    {
        string outPath = Path.Combine(_root, "meta.ofd");
        var docId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var options = GenerationOptions.Deterministic(docId);

        using (var doc = new OFDDoc(outPath, options))
            doc.Add(new Paragraph("Metadata", 5));

        using var reader = new OFDReader(outPath);
        var docInfo = reader.GetOFDDir().GetOfd().GetDocBody()!.GetDocInfo()!;
        Assert.Equal(docId.ToString("N"), docInfo.GetDocID());
        Assert.Equal(new DateOnly(2000, 1, 1), docInfo.GetCreationDate());
    }

    [Fact]
    public void Generate_returns_summary()
    {
        string outPath = Path.Combine(_root, "report.ofd");
        using var doc = new OFDDoc(outPath);
        doc.Add(new Paragraph("Report", 5));

        var result = doc.Generate();

        Assert.Equal(1, result.PageCount);
        Assert.True(result.Elapsed >= TimeSpan.Zero);
        Assert.True(result.OutputBytes > 0);
        Assert.Empty(result.Warnings);
        Assert.Null(result.FontSubsetResult);
    }

    private sealed class LambdaFinishHandler : Ofd.Layout.Handler.IRenderFinishHandler
    {
        private readonly Action<Ofd.Layout.Engine.AtomicCounter, Ofd.Pkg.Container.OFDDir, int> _action;

        public LambdaFinishHandler(Action<Ofd.Layout.Engine.AtomicCounter, Ofd.Pkg.Container.OFDDir, int> action) =>
            _action = action;

        public void Handle(Ofd.Layout.Engine.AtomicCounter maxUnitId, Ofd.Pkg.Container.OFDDir ofdDir, int index) =>
            _action(maxUnitId, ofdDir, index);
    }

    private sealed class LambdaPageHandler : Ofd.Layout.Handler.IVPageHandler
    {
        private readonly Action<VirtualPage> _action;

        public LambdaPageHandler(Action<VirtualPage> action) => _action = action;

        public void Handle(VirtualPage page) => _action(page);
    }
}
