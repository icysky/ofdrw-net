using Ofd.Core.BasicStructure.PageObj;
using Ofd.Core.BasicStructure.PageObj.Layer;
using Ofd.Core.BasicStructure.PageObj.Layer.Block;
using Ofd.Core.BasicType;
using Ofd.Core.PageDescription;
using LayerType = Ofd.Core.BasicStructure.PageObj.Layer.Type;

namespace Ofd.Reader;

/// <summary>
/// 页面图元遍历项：图元对象、所属页面/图层、模板来源与累积变换矩阵。
/// </summary>
/// <remarks>
/// <see cref="Boundary"/> 与图元自身坐标均位于其父级坐标系，需配合 <see cref="Ctm"/>
/// 才能得到页面坐标；<see cref="Ctm"/> 已按父级到子级顺序组合。
/// </remarks>
public sealed class PageGraphicItem
{
    internal PageGraphicItem(
        IPageBlockType element,
        int pageIndex,
        LayerType layer,
        LayerType pageOrder,
        bool isTemplate,
        string? templateId,
        string? templatePageName,
        ST_Array ctm,
        ST_Array? localCtm,
        int depth)
    {
        Element = element;
        PageIndex = pageIndex;
        Layer = layer;
        PageOrder = pageOrder;
        IsTemplate = isTemplate;
        TemplateId = templateId;
        TemplatePageName = templatePageName;
        Ctm = ctm;
        LocalCtm = localCtm;
        Depth = depth;
    }

    /// <summary>原始页块对象（TextObject / PathObject / ImageObject / CompositeObject）。</summary>
    public IPageBlockType Element { get; }

    /// <summary>图元接口视图；元素不是图元时返回 null。</summary>
    public IGraphicUnit? Graphic => Element as IGraphicUnit;

    /// <summary>页码，从 1 起。</summary>
    public int PageIndex { get; }

    /// <summary>所在图层类型（背景 / 正文 / 前景）。</summary>
    public LayerType Layer { get; }

    /// <summary>页面或模板页的呈现顺序（ZOrder）。</summary>
    public LayerType PageOrder { get; }

    /// <summary>是否来自模板页。</summary>
    public bool IsTemplate { get; }

    /// <summary>模板标识；仅模板页且存在模板信息时非 null。</summary>
    public string? TemplateId { get; }

    /// <summary>模板页名称；可能为 null。</summary>
    public string? TemplatePageName { get; }

    /// <summary>父级到当前图元的累积变换矩阵（恒为 6 元素）。</summary>
    public ST_Array Ctm { get; }

    /// <summary>图元自身的 CTM；未设置或非法时为 null。</summary>
    public ST_Array? LocalCtm { get; }

    /// <summary>嵌套页块深度；图层内直接子项为 0。</summary>
    public int Depth { get; }

    /// <summary>图元外接矩形；元素不是图元时返回 null。</summary>
    public ST_Box? Boundary => Graphic?.GetBoundaryBox();
}

/// <summary>
/// 页面内容遍历器：按呈现顺序递归遍历页面与模板页的图层、页块，输出所有图元。
/// </summary>
/// <remarks>
/// 遍历顺序为：模板页/正文页按 ZOrder（背景→正文→前景）→ 图层按类型顺序 → 页块内文档顺序。
/// 只做结构遍历，不解析图片字节、字体或绘制参数；<see cref="CompositeObject"/> 作为叶子返回，
/// 其 ResourceID 指向的矢量内容需由调用方另行解析。
/// </remarks>
public static class PageContentWalker
{
    /// <summary>遍历指定页（页码从 1 起）。</summary>
    public static IReadOnlyList<PageGraphicItem> Walk(OFDReader reader, int pageNum)
    {
        ArgumentNullException.ThrowIfNull(reader);

        int pageCount = reader.GetNumberOfPages();
        if (pageNum < 1 || pageNum > pageCount)
            throw new ArgumentOutOfRangeException(nameof(pageNum), $"页码超出范围：{pageNum}，总页数 {pageCount}");

        return Walk(reader.GetPageInfo(pageNum));
    }

    /// <summary>遍历页面信息中的正文页与模板页。</summary>
    public static IReadOnlyList<PageGraphicItem> Walk(PageInfo pageInfo)
    {
        ArgumentNullException.ThrowIfNull(pageInfo);

        var items = new List<PageGraphicItem>();
        int pageIndex = pageInfo.GetIndex();

        foreach (var source in OrderedPages(pageInfo))
        {
            var content = source.Page.GetContent();
            if (content == null) continue;

            foreach (var layer in content.GetOrderedLayers())
            {
                var context = new WalkContext(
                    pageIndex,
                    layer.GetType(),
                    source.IsTemplate,
                    source.TemplateId,
                    source.TemplatePageName,
                    source.Order);

                WalkBlock(layer, ST_Array.UnitCTM(), 0, context, items);
            }
        }

        return items;
    }

    private static List<PageSource> OrderedPages(PageInfo pageInfo)
    {
        var sources = new List<PageSource>();
        foreach (var template in pageInfo.GetTemplates())
        {
            sources.Add(new PageSource(
                template.GetPage(),
                IsTemplate: true,
                template.GetID(),
                template.GetTemplatePageName(),
                template.GetZOrder()));
        }

        var body = pageInfo.GetObj();
        if (body != null)
        {
            sources.Add(new PageSource(body, IsTemplate: false, null, null, LayerType.Body));
        }

        // OrderBy 为稳定排序：同序时保持模板在正文之前，与 PageInfo.GetOrderRelatedPageList 一致。
        return sources.OrderBy(s => s.Order.Order()).ToList();
    }

    private static void WalkBlock(
        CT_PageBlock block,
        ST_Array parentCtm,
        int depth,
        WalkContext context,
        List<PageGraphicItem> items)
    {
        foreach (var child in block.GetPageBlocks())
        {
            switch (child)
            {
                case CT_Layer nestedLayer:
                    WalkBlock(nestedLayer, parentCtm, depth, context, items);
                    continue;
                case CT_PageBlock nestedBlock:
                    WalkBlock(nestedBlock, parentCtm, depth + 1, context, items);
                    continue;
                case IGraphicUnit graphic:
                    var localCtm = graphic.GetCtmArray();
                    items.Add(new PageGraphicItem(
                        (IPageBlockType)child,
                        context.PageIndex,
                        context.Layer,
                        context.PageOrder,
                        context.IsTemplate,
                        context.TemplateId,
                        context.TemplatePageName,
                        ComposeCtm(parentCtm, localCtm),
                        localCtm,
                        depth));
                    continue;
            }
        }
    }

    /// <summary>组合累积 CTM；自身 CTM 缺失或格式非法时沿用父级矩阵，避免遍历因单条脏数据中断。</summary>
    private static ST_Array ComposeCtm(ST_Array parentCtm, ST_Array? localCtm)
    {
        if (localCtm == null || localCtm.Size() != 6) return parentCtm;

        try
        {
            return parentCtm.MtxMul(localCtm);
        }
        catch (FormatException)
        {
            return parentCtm;
        }
        catch (ArgumentException)
        {
            return parentCtm;
        }
    }

    private readonly record struct PageSource(
        PageObj Page,
        bool IsTemplate,
        string? TemplateId,
        string? TemplatePageName,
        LayerType Order);

    private readonly record struct WalkContext(
        int PageIndex,
        LayerType Layer,
        bool IsTemplate,
        string? TemplateId,
        string? TemplatePageName,
        LayerType PageOrder);
}
