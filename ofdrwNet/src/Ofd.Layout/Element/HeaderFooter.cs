using Ofd.Layout.Handler;
using LayerType = Ofd.Core.BasicStructure.PageObj.Layer.Type;

namespace Ofd.Layout.Element;

/// <summary>
/// 页面级页眉/页脚装饰器。作为 <see cref="IVPageHandler"/> 传入 <c>OFDDoc.OnPage</c>，
/// 在内容转换为 OFD 页块之前向虚拟页面加入绝对定位文本，不侵入正文流。
/// </summary>
public sealed class HeaderFooter : IVPageHandler
{
    private readonly PageLayout _layout;
    private readonly string? _header;
    private readonly string? _footer;
    private readonly bool _includePageNumber;
    private readonly double _fontSize;
    private readonly LayerType _layer;
    private readonly IVPageHandler? _next;

    /// <summary>
    /// 创建页眉页脚处理器。页码会追加到页脚文本之后；页脚为空但启用页码时只显示页码。
    /// </summary>
    public HeaderFooter(
        PageLayout layout,
        string? header = null,
        string? footer = null,
        bool includePageNumber = true,
        double fontSize = 3d,
        LayerType layer = LayerType.Foreground,
        IVPageHandler? next = null)
    {
        _layout = layout ?? throw new ArgumentException("页面样式(layout)为空");
        _header = header;
        _footer = footer;
        _includePageNumber = includePageNumber;
        _fontSize = fontSize;
        _layer = layer;
        _next = next;
    }

    /// <inheritdoc />
    public void Handle(VirtualPage page)
    {
        double width = _layout.ContentWidth();
        double x = _layout.GetStartX();

        if (!string.IsNullOrEmpty(_header))
        {
            page.Add(CreateLine(x, _layout.GetMarginTop() / 2, width, _header!));
        }

        string footerText = _footer ?? "";
        if (_includePageNumber)
        {
            string number = (page.GetPageNum() ?? 1).ToString();
            footerText = string.IsNullOrEmpty(footerText) ? number : footerText + "  " + number;
        }

        if (!string.IsNullOrEmpty(footerText))
        {
            double height = Math.Max(8d, _fontSize * 3d);
            double y = (_layout.GetHeight() ?? 0d) - _layout.GetMarginBottom() / 2 - height;
            page.Add(CreateLine(x, y, width, footerText));
        }

        _next?.Handle(page);
    }

    private Paragraph CreateLine(double x, double y, double width, string text)
    {
        double height = Math.Max(8d, _fontSize * 3d);
        var paragraph = new Paragraph(x, y, width, height, text, _fontSize);
        paragraph.SetLayer(_layer);
        return paragraph;
    }
}
