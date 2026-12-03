using Ofd.Core.BasicStructure.PageObj.Layer.Block;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Reader;
using Xunit;

namespace Ofd.Tests.Layout;

public class TextTemplateTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ofd-template-" + Guid.NewGuid().ToString("N"));

    public TextTemplateTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { /* 临时目录清理失败不影响测试结论 */ }
    }

    [Fact]
    public void Fill_replaces_known_placeholders()
    {
        var data = new Dictionary<string, string>
        {
            ["no"] = "A-001",
            ["party"] = "甲方公司",
            ["amount"] = "100.00"
        };

        string text = TextTemplate.Fill("合同 ${no} / ${party} / ${amount} 元", data);

        Assert.Equal("合同 A-001 / 甲方公司 / 100.00 元", text);
    }

    [Fact]
    public void Fill_keeps_unknown_placeholders()
    {
        var data = new Dictionary<string, string> { ["no"] = "A-001" };

        string text = TextTemplate.Fill("${no} 与 ${missing}", data);

        Assert.Equal("A-001 与 ${missing}", text);
    }

    [Fact]
    public void Fill_respects_escape_and_does_not_evaluate_expressions()
    {
        // 名称含路径分隔符/括号，不属于合法占位符，必须原样保留。
        string text = TextTemplate.Fill("$${no} ${System.IO.File.ReadAllText(\"a.txt\")}", null);

        Assert.Equal("${no} ${System.IO.File.ReadAllText(\"a.txt\")}", text);
    }

    [Fact]
    public void Fill_does_not_reprocess_inserted_values()
    {
        var data = new Dictionary<string, string>
        {
            ["a"] = "${b}",
            ["b"] = "不应出现"
        };

        string text = TextTemplate.Fill("${a}", data);

        Assert.Equal("${b}", text);
    }

    [Fact]
    public void Fill_lines_splits_and_renders_each_line()
    {
        var data = new Dictionary<string, string> { ["name"] = "张三" };

        var lines = TextTemplate.FillLines("姓名：${name}\r\n日期：${date}", data);

        Assert.Equal(new[] { "姓名：张三", "日期：${date}" }, lines);
    }

    [Fact]
    public void Create_paragraphs_rejects_invalid_geometry()
    {
        Assert.Throws<ArgumentException>(() => TextTemplate.CreateParagraphs("x", null, 0));
        Assert.Throws<ArgumentException>(() => TextTemplate.CreateFixedParagraphs("x", null, 0, 0, 0, 5));
        Assert.Throws<ArgumentException>(() => TextTemplate.CreateFixedParagraphs("x", null, 0, 0, 10, 0));
        Assert.Throws<ArgumentException>(() => TextTemplate.CreateFixedParagraphs("x", null, 0, 0, 10, 5, 0));
    }

    [Fact]
    public void Fixed_paragraphs_are_absolute_and_flow_paragraphs_are_static()
    {
        var flow = TextTemplate.CreateParagraphs("a\nb", null);
        var fixedLines = TextTemplate.CreateFixedParagraphs("a\nb", null, 10, 20, 100, 10);

        Assert.Equal(Position.Static, flow[0].GetPosition());
        Assert.Equal(Position.Absolute, fixedLines[0].GetPosition());
        Assert.Equal(2, fixedLines.Count);
    }

    [Fact]
    public void Template_generates_ofd_readable_by_reader()
    {
        string outPath = Path.Combine(_root, "template.ofd");
        var data = new Dictionary<string, string>
        {
            ["no"] = "HT-2026-001",
            ["party"] = "甲方公司"
        };

        var paragraphs = TextTemplate.CreateParagraphs(
            "合同编号：${no}\n甲方：${party}",
            data,
            fontSize: 3);

        Assert.Equal(2, paragraphs.Count);

        using (var doc = new OFDDoc(outPath))
        {
            foreach (var paragraph in paragraphs) doc.Add(paragraph);
            doc.Add(new Div(100, 200).SetClear(Clear.Both).SetIntegrity(true));
        }

        using var reader = new OFDReader(outPath);
        Assert.True(reader.GetNumberOfPages() >= 1);

        var texts = new List<string>();
        for (int i = 1; i <= reader.GetNumberOfPages(); i++)
        {
            texts.AddRange(reader.GetPage(i).GetContent()!.GetLayers()
                .SelectMany(layer => layer.GetPageBlocks().OfType<TextObject>())
                .Select(t => string.Concat(t.GetTextCodes().Select(c => c.GetContent()))));
        }

        Assert.True(texts.Count > 0, $"pages={reader.GetNumberOfPages()} texts={texts.Count}");
        Assert.Contains(texts, t => t.Contains("合同编号：HT-2026-001"));
        Assert.Contains(texts, t => t.Contains("甲方：甲方公司"));
    }
}
