using Ofd.Core.BasicStructure.PageObj.Layer.Block;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Reader;
using Xunit;

namespace Ofd.Tests.Layout;

public class TableTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ofd-table-" + Guid.NewGuid().ToString("N"));

    public TableTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { /* 临时目录清理失败不影响测试结论 */ }
    }

    [Fact]
    public void Table_rejects_invalid_columns_and_cells()
    {
        Assert.Throws<ArgumentException>(() => new Table());
        Assert.Throws<ArgumentException>(() => new Table(0));
        Assert.Throws<ArgumentException>(() => new Table(10).AddRow("a", "b"));
        Assert.Throws<ArgumentException>(() => new Table(10).SetRowHeight(0));
    }

    [Fact]
    public void Table_pads_missing_cells_with_empty_text()
    {
        var table = new Table(20, 30).AddRow("A");

        var row = Assert.Single(table.Rows);
        Assert.Equal(2, row.Cells.Count);
        Assert.Equal("A", row.Cells[0]);
        Assert.Equal("", row.Cells[1]);
    }

    [Fact]
    public void Table_builds_single_page_when_rows_fit()
    {
        var table = new Table(40, 40)
            .SetHeader("列A", "列B")
            .AddRow("a1", "b1")
            .AddRow("a2", "b2");

        var pages = table.BuildPages(PageLayout.A4());

        var page = Assert.Single(pages);
        var texts = PageTexts(page);
        Assert.Contains("列A", texts);
        Assert.Contains("a1", texts);
        Assert.Contains("b2", texts);
    }

    [Fact]
    public void Table_splits_pages_and_repeats_header()
    {
        var table = new Table(40, 40)
            .SetRowHeight(20)
            .SetHeader("列A", "列B");

        for (int i = 1; i <= 40; i++) table.AddRow($"R{i}", $"V{i}");

        var pages = table.BuildPages(PageLayout.A4());

        Assert.True(pages.Count > 1, $"应分页，实际 {pages.Count} 页");
        foreach (var page in pages)
        {
            var texts = PageTexts(page);
            Assert.Contains("列A", texts);
            Assert.Contains("列B", texts);
        }

        var all = pages.SelectMany(PageTexts).ToList();
        for (int i = 1; i <= 40; i++)
        {
            Assert.Equal(1, all.Count(t => t == $"R{i}"));
            Assert.Equal(1, all.Count(t => t == $"V{i}"));
        }
    }

    [Fact]
    public void Table_keep_together_starts_new_page_when_remaining_space_is_small()
    {
        var layout = PageLayout.A4();
        var area = layout.GetWorkerArea();
        double nearBottom = area.GetY() + area.GetHeight() - 5;

        var first = new VirtualPage(layout);
        var table = new Table(40, 40).SetHeader("列A", "列B").AddRow("a1", "b1");

        var kept = table.SetKeepTogether(true).BuildPages(layout, first, nearBottom);
        Assert.Single(kept);
        Assert.NotSame(first, kept[0]);

        var split = new Table(40, 40).SetHeader("列A", "列B").AddRow("a1", "b1")
            .SetKeepTogether(false)
            .BuildPages(layout, first, nearBottom);
        Assert.Same(first, split[0]);
    }

    [Fact]
    public void Table_rejects_row_height_smaller_than_padding()
    {
        var table = new Table(40)
            .SetCellPadding(5)
            .SetRowHeight(4)
            .AddRow("x");

        Assert.Throws<InvalidOperationException>(() => table.BuildPages(PageLayout.A4()));
    }

    [Fact]
    public void Table_generates_ofd_readable_by_reader()
    {
        string outPath = Path.Combine(_root, "table.ofd");
        var table = new Table(45, 45)
            .SetRowHeight(20)
            .SetHeader("序号", "内容")
            .SetColumnAlign(0, TextAlign.Center);

        for (int i = 1; i <= 30; i++) table.AddRow(i.ToString(), $"数据{i}");

        var pages = table.BuildPages(PageLayout.A4());
        Assert.True(pages.Count > 1);

        using (var doc = new OFDDoc(outPath))
        {
            foreach (var page in pages) doc.AddVPage(page);
            var result = doc.Generate();
            Assert.Equal(pages.Count, result.PageCount);
        }

        using var reader = new OFDReader(outPath);
        Assert.Equal(pages.Count, reader.GetNumberOfPages());

        var pageTexts = new List<List<string>>();
        for (int i = 1; i <= reader.GetNumberOfPages(); i++)
        {
            pageTexts.Add(reader.GetPage(i).GetContent()!.GetLayers()
                .SelectMany(layer => layer.GetPageBlocks().OfType<TextObject>())
                .Select(t => string.Concat(t.GetTextCodes().Select(c => c.GetContent())))
                .ToList());
        }

        foreach (var texts in pageTexts)
        {
            Assert.Contains("序号", texts);
            Assert.Contains("内容", texts);
        }

        var all = pageTexts.SelectMany(t => t).ToList();
        for (int i = 1; i <= 30; i++)
        {
            Assert.Contains($"数据{i}", all);
        }
    }

    private static List<string> PageTexts(VirtualPage page) =>
        page.GetContent()
            .OfType<Paragraph>()
            .Select(p => string.Concat(p.GetContents().Select(s => s.GetText())))
            .ToList();
}
