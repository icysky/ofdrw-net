namespace Ofd.Font.Subset;

/// <summary>字体子集化结果。</summary>
public sealed class FontSubsetResult
{
    /// <summary>子集字体二进制。</summary>
    public required byte[] Data { get; init; }

    /// <summary>原子节数。</summary>
    public required int OriginalSize { get; init; }

    /// <summary>字体总字形数。</summary>
    public required int GlyphCount { get; init; }

    /// <summary>保留字形的数量（包含 .notdef 与复合字形组件）。</summary>
    public required int UsedGlyphCount { get; init; }

    /// <summary>文本中字体不支持的码点。</summary>
    public required IReadOnlyList<int> MissingCodePoints { get; init; }

    /// <summary>子集字体字节数。</summary>
    public int SubsetSize => Data.Length;
}
