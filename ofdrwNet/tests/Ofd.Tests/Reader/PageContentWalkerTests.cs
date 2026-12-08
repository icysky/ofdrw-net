using Ofd.Core.BasicStructure.PageObj;
using Ofd.Core.BasicStructure.PageObj.Layer;
using Ofd.Core.BasicStructure.PageObj.Layer.Block;
using Ofd.Core.BasicType;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Reader;
using Ofd.Reader.Model;
using Xunit;
using LayerType = Ofd.Core.BasicStructure.PageObj.Layer.Type;

namespace Ofd.Tests.Reader;

/// <summary>页面图元遍历器：嵌套页块、模板页顺序、CTM 累积与容错。</summary>
public class PageContentWalkerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ofd-walker-" + Guid.NewGuid().ToString("N")[..8]);

    public PageContentWalkerTests()
    {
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
            // 忽略清理失败
        }
    }

    private static CT_Layer MakeLayer(long id, LayerType type, params IPageBlockType[] blocks)
    {
        var layer = new CT_Layer().SetType(type);
        layer.SetObjID(id);
        foreach (var block in blocks) layer.AddPageBlock(block);
        return layer;
    }

    private static TextObject MakeText(long id, double x, double y)
    {
        var text = new TextObject(new ST_ID(id));
        text.SetBoundary(x, y, 10, 10);
        return text;
    }

    private static PageObj MakePage(long layerId, LayerType type, params IPageBlockType[] blocks) =>
        new PageObj().SetContent(new Content().AddLayer(MakeLayer(layerId, type, blocks)));

    [Fact]
    public void Walk_collects_nested_graphics_and_accumulates_ctm()
    {
        var nested = new CT_PageBlock();
        var path = new PathObject(new ST_ID(12));
        path.SetBoundary(1, 2, 3, 4);
        path.SetCTM(new ST_Array(2, 0, 0, 2, 5, 6));
        nested.AddPageBlock(path);

        var image = new ImageObject(new ST_ID(13));
        image.SetBoundary(0, 0, 20, 10);
        image.SetCTM(new ST_Array(1, 0, 0, 1, 10, 20));

        var page = MakePage(1, LayerType.Body, MakeText(11, 0, 0), nested, image);
        var info = new PageInfo().SetIndex(1).SetObj(page);

        var items = PageContentWalker.Walk(info);

        Assert.Equal(3, items.Count);
        Assert.IsType<TextObject>(items[0].Element);
        Assert.Equal(0, items[0].Depth);
        Assert.Equal(1d, items[0].Ctm.Get(0));
        Assert.Equal(0d, items[0].Ctm.Get(4));

        Assert.IsType<PathObject>(items[1].Element);
        Assert.Equal(1, items[1].Depth);
        Assert.Equal(2d, items[1].Ctm.Get(0));
        Assert.Equal(5d, items[1].Ctm.Get(4));
        Assert.Equal(6d, items[1].Ctm.Get(5));

        Assert.IsType<ImageObject>(items[2].Element);
        Assert.Equal(10d, items[2].Ctm.Get(4));

        Assert.All(items, item =>
        {
            Assert.Equal(1, item.PageIndex);
            Assert.Equal(LayerType.Body, item.Layer);
            Assert.Equal(LayerType.Body, item.PageOrder);
            Assert.False(item.IsTemplate);
            Assert.NotNull(item.Boundary);
        });
    }

    [Fact]
    public void Walk_orders_templates_by_zorder_and_marks_source()
    {
        var body = MakePage(1, LayerType.Body, MakeText(11, 0, 0));
        var background = MakePage(2, LayerType.Background, new PathObject(new ST_ID(12)));
        var foreground = MakePage(3, LayerType.Foreground, MakeText(13, 0, 0));

        var info = new PageInfo()
            .SetIndex(2)
            .SetObj(body)
            .SetTemplates(new List<TemplatePageEntity>
            {
                new(LayerType.Foreground, foreground),
                new(LayerType.Background, background),
            });

        var items = PageContentWalker.Walk(info);

        Assert.Equal(3, items.Count);
        Assert.True(items[0].IsTemplate);
        Assert.Equal(LayerType.Background, items[0].PageOrder);
        Assert.IsType<PathObject>(items[0].Element);

        Assert.False(items[1].IsTemplate);
        Assert.Equal(LayerType.Body, items[1].PageOrder);
        Assert.IsType<TextObject>(items[1].Element);

        Assert.True(items[2].IsTemplate);
        Assert.Equal(LayerType.Foreground, items[2].PageOrder);
        Assert.Null(items[2].TemplateId);
    }

    [Fact]
    public void Walk_falls_back_to_parent_ctm_when_local_ctm_is_invalid()
    {
        var path = new PathObject(new ST_ID(12));
        path.SetBoundary(0, 0, 10, 10);
        path.SetCTM(new ST_Array("1", "0", "0"));

        var page = MakePage(1, LayerType.Body, path);
        var info = new PageInfo().SetIndex(1).SetObj(page);

        var item = Assert.Single(PageContentWalker.Walk(info));

        Assert.Equal(3, item.LocalCtm!.Size());
        Assert.Equal(1d, item.Ctm.Get(0));
        Assert.Equal(0d, item.Ctm.Get(4));
    }

    [Fact]
    public void Walk_reads_generated_ofd_and_rejects_invalid_page_number()
    {
        string outPath = Path.Combine(_root, "walker.ofd");

        using (var doc = new OFDDoc(outPath))
        {
            doc.Add(new Paragraph("遍历器", 5));
            doc.Add(new Div(100, 200).SetBackgroundColor(220, 220, 220).SetClear(Clear.Both).SetIntegrity(true));
        }

        using var reader = new OFDReader(outPath);
        var items = PageContentWalker.Walk(reader, 1);

        Assert.Contains(items, item => item.Element is TextObject);
        Assert.Contains(items, item => item.Element is PathObject);
        Assert.All(items, item => Assert.Equal(1, item.PageIndex));

        Assert.Throws<ArgumentOutOfRangeException>(() => PageContentWalker.Walk(reader, 0));
    }
}
