namespace Ofd.Layout.Element;

/// <summary>
/// 固定布局表格：按列宽与行高在虚拟页上逐行绘制单元格，支持跨页续表、表头重复与 KeepTogether。
/// </summary>
/// <remarks>
/// <para>
/// 该组件生成的是绝对定位的虚拟页内容，需通过 <c>OFDDoc.AddVPage</c> 加入文档，
/// 不参与流式分段；与正文流混排时请把表格放在独立页面上。
/// </para>
/// <para>
/// 行不会跨页拆分：一行放不下时整行移到下一页；若单行高于整页可用高度，该行会超出页面底部，
/// 调用方应自行控制行高。表头行不占用数据行位置，续页重复时可关闭 <see cref="SetRepeatHeader"/>。
/// </para>
/// </remarks>
public sealed class Table
{
    private readonly double[] _columnWidths;
    private readonly TextAlign[] _columnAligns;
    private readonly List<TableRow> _rows = new();

    private string[]? _header;
    private double _borderWidth = 0.2d;
    private int[] _borderColor = { 0, 0, 0 };
    private int[]? _headerBackground;

    /// <summary>按列宽（mm）创建表格。</summary>
    public Table(params double[] columnWidths)
    {
        if (columnWidths == null || columnWidths.Length == 0)
            throw new ArgumentException("至少需要一列", nameof(columnWidths));

        foreach (double width in columnWidths)
        {
            if (width <= 0) throw new ArgumentException("列宽必须大于0", nameof(columnWidths));
        }

        _columnWidths = (double[])columnWidths.Clone();
        _columnAligns = new TextAlign[_columnWidths.Length];
        Array.Fill(_columnAligns, TextAlign.Left);
    }

    /// <summary>列宽（mm）。</summary>
    public IReadOnlyList<double> ColumnWidths => _columnWidths;

    /// <summary>表格总宽度（各列宽之和）。</summary>
    public double Width
    {
        get
        {
            double total = 0d;
            foreach (double width in _columnWidths) total += width;
            return total;
        }
    }

    /// <summary>默认行高（mm），默认 8。</summary>
    public double RowHeight { get; private set; } = 8d;

    /// <summary>单元格字号，默认 3。</summary>
    public double FontSize { get; private set; } = 3d;

    /// <summary>单元格内边距（四边，mm），默认 0.5。</summary>
    public double CellPadding { get; private set; } = 0.5d;

    /// <summary>是否在续页重复表头，默认 true。</summary>
    public bool RepeatHeader { get; private set; } = true;

    /// <summary>是否尽量把整表放在一页，默认 false。</summary>
    public bool KeepTogether { get; private set; }

    /// <summary>表头单元格文本；未设置时为 null。</summary>
    public IReadOnlyList<string>? Header => _header;

    /// <summary>数据行。</summary>
    public IReadOnlyList<TableRow> Rows => _rows;

    public Table SetRowHeight(double height)
    {
        if (height <= 0) throw new ArgumentException("行高必须大于0", nameof(height));
        RowHeight = height;
        return this;
    }

    public Table SetFontSize(double fontSize)
    {
        if (fontSize <= 0) throw new ArgumentException("字号必须大于0", nameof(fontSize));
        FontSize = fontSize;
        return this;
    }

    public Table SetCellPadding(double padding)
    {
        if (padding < 0) throw new ArgumentException("内边距不能为负数", nameof(padding));
        CellPadding = padding;
        return this;
    }

    /// <summary>设置边框宽度（0 表示无边框）与颜色。</summary>
    public Table SetBorder(double width, int[]? color = null)
    {
        if (width < 0) throw new ArgumentException("边框宽度不能为负数", nameof(width));
        _borderWidth = width;
        if (color != null)
        {
            if (color.Length < 3) throw new ArgumentException("颜色需要 3 个分量", nameof(color));
            _borderColor = new[] { color[0], color[1], color[2] };
        }
        return this;
    }

    /// <summary>设置某一列的对齐方式（表头与数据行同时生效）。</summary>
    public Table SetColumnAlign(int column, TextAlign align)
    {
        if (column < 0 || column >= _columnWidths.Length)
            throw new ArgumentOutOfRangeException(nameof(column), "列索引超出范围");
        _columnAligns[column] = align;
        return this;
    }

    /// <summary>设置表头背景色。</summary>
    public Table SetHeaderBackground(int r, int g, int b)
    {
        _headerBackground = new[] { r, g, b };
        return this;
    }

    public Table SetRepeatHeader(bool repeat)
    {
        RepeatHeader = repeat;
        return this;
    }

    public Table SetKeepTogether(bool keepTogether)
    {
        KeepTogether = keepTogether;
        return this;
    }

    /// <summary>设置表头行；单元格数量不得超过列数，缺少的列按空文本处理。</summary>
    public Table SetHeader(params string[] cells)
    {
        _header = Normalize(cells);
        return this;
    }

    /// <summary>追加数据行（使用默认行高）。</summary>
    public Table AddRow(params string[] cells) => AddRow(RowHeight, cells);

    /// <summary>追加指定行高的数据行。</summary>
    public Table AddRow(double height, params string[] cells)
    {
        if (height <= 0) throw new ArgumentException("行高必须大于0", nameof(height));
        _rows.Add(new TableRow(height, Normalize(cells)));
        return this;
    }

    /// <summary>
    /// 在页面上布置表格并返回涉及的虚拟页。
    /// </summary>
    /// <param name="layout">页面样式，使用其工作区作为表格边界。</param>
    /// <param name="firstPage">可选的首个虚拟页；为 null 时新建页面。</param>
    /// <param name="startY">首个页面的起始 Y（mm）；仅与 <paramref name="firstPage"/> 配合有意义。</param>
    public IReadOnlyList<VirtualPage> BuildPages(PageLayout layout, VirtualPage? firstPage = null, double? startY = null)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var pages = new List<VirtualPage>();
        if (_header == null && _rows.Count == 0) return pages;

        var area = layout.GetWorkerArea();
        double x = area.GetX();
        double top = area.GetY();
        double bottom = top + area.GetHeight();
        double headerHeight = _header != null ? RowHeight : 0d;

        double totalHeight = headerHeight;
        foreach (var row in _rows) totalHeight += row.Height;

        double pageTop = top;
        if (firstPage != null)
        {
            pageTop = startY ?? top;
            if (pageTop < top || pageTop > bottom)
                throw new ArgumentOutOfRangeException(nameof(startY), "起始 Y 超出页面工作区");

            // KeepTogether：整表能放进一页、但当前页剩余空间不足时，整表另起新页。
            if (KeepTogether && totalHeight <= area.GetHeight() && pageTop + totalHeight > bottom)
            {
                firstPage = null;
                pageTop = top;
            }
            else
            {
                pages.Add(firstPage);
            }
        }

        var page = firstPage ?? NewPage(pages, layout);
        double y = pageTop;
        double pageStartY = y;

        if (_header != null)
        {
            if (y + RowHeight > bottom + 1e-9)
            {
                DrawPageOutline(page, x, pageStartY, y - pageStartY);
                page = NewPage(pages, layout);
                y = top;
                pageStartY = top;
            }

            DrawRow(page, _header, x, y, RowHeight, header: true);
            y += RowHeight;
        }

        foreach (var row in _rows)
        {
            if (y + row.Height > bottom + 1e-9)
            {
                DrawPageOutline(page, x, pageStartY, y - pageStartY);

                page = NewPage(pages, layout);
                y = top;
                pageStartY = top;

                if (_header != null && RepeatHeader)
                {
                    DrawRow(page, _header, x, y, RowHeight, header: true);
                    y += RowHeight;
                }
            }

            DrawRow(page, row.Cells, x, y, row.Height, header: false);
            y += row.Height;
        }

        DrawPageOutline(page, x, pageStartY, y - pageStartY);
        return pages;
    }

    private static VirtualPage NewPage(List<VirtualPage> pages, PageLayout layout)
    {
        var page = new VirtualPage(layout);
        pages.Add(page);
        return page;
    }

    private void DrawRow(VirtualPage page, IReadOnlyList<string> cells, double x, double y, double height, bool header)
    {
        double cellX = x;
        for (int i = 0; i < _columnWidths.Length; i++)
        {
            double width = _columnWidths[i];
            double innerWidth = width - CellPadding * 2;
            double innerHeight = height - CellPadding * 2;
            if (CellPadding > 0)
            {
                if (innerWidth <= 0) throw new InvalidOperationException($"第 {i + 1} 列列宽 {width} 不足以容纳内边距 {CellPadding}");
                if (innerHeight <= 0) throw new InvalidOperationException($"行高 {height} 不足以容纳内边距 {CellPadding}");
            }

            var box = new Div(cellX, y, width, height);
            box.SetBorderRight(_borderWidth).SetBorderBottom(_borderWidth).SetBorderColor(_borderColor);
            if (header && _headerBackground != null) box.SetBackgroundColor(_headerBackground);
            page.Add(box);

            string text = i < cells.Count ? cells[i] : string.Empty;
            if (!string.IsNullOrEmpty(text))
            {
                var paragraph = new Paragraph(
                    cellX + CellPadding,
                    y + CellPadding,
                    innerWidth,
                    innerHeight,
                    text,
                    FontSize);
                paragraph.SetTextAlign(_columnAligns[i]);
                page.Add(paragraph);
            }

            cellX += width;
        }
    }

    private void DrawPageOutline(VirtualPage page, double x, double y, double height)
    {
        if (_borderWidth <= 0 || height <= 0) return;

        var outline = new Div(x, y, Width, height);
        outline.SetBorderTop(_borderWidth).SetBorderLeft(_borderWidth).SetBorderColor(_borderColor);
        page.Add(outline);
    }

    private string[] Normalize(string[]? cells)
    {
        if (cells == null) throw new ArgumentException("单元格内容为null");
        if (cells.Length > _columnWidths.Length)
            throw new ArgumentException($"单元格数量 {cells.Length} 超过列数 {_columnWidths.Length}");

        if (cells.Length == _columnWidths.Length) return (string[])cells.Clone();

        var result = new string[_columnWidths.Length];
        for (int i = 0; i < result.Length; i++)
            result[i] = i < cells.Length ? (cells[i] ?? string.Empty) : string.Empty;
        return result;
    }
}
