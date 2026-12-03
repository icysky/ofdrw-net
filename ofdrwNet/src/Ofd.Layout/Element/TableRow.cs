namespace Ofd.Layout.Element;

/// <summary>
/// 表格行：固定行高与按列顺序排列的单元格文本。
/// </summary>
public sealed class TableRow
{
    /// <summary>创建表格行。</summary>
    public TableRow(double height, IReadOnlyList<string> cells)
    {
        if (height <= 0) throw new ArgumentException("行高必须大于0", nameof(height));
        Height = height;
        Cells = cells ?? throw new ArgumentException("单元格内容为null", nameof(cells));
    }

    /// <summary>行高（mm）。</summary>
    public double Height { get; }

    /// <summary>单元格文本，索引与列顺序一致。</summary>
    public IReadOnlyList<string> Cells { get; }
}
