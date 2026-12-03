using Ofd.Archive.Check;
using Ofd.Font.Subset;

namespace Ofd.Layout;

/// <summary>
/// 一次 OFD 生成的汇总结果。字段均为低成本统计，不收集绝对文件路径或环境信息。
/// </summary>
public sealed class GenerationResult
{
    /// <summary>最终生成的页数。</summary>
    public required int PageCount { get; init; }

    /// <summary>从 Generate() 开始到打包/子集化完成的耗时。</summary>
    public required TimeSpan Elapsed { get; init; }

    /// <summary>字体子集化结果；未启用时为 null。</summary>
    public OfdFontSubsetResult? FontSubsetResult { get; init; }

    /// <summary>内容哈希模式下合并的重复资源文件数；默认模式为 0。</summary>
    public int ResourceDedupCount { get; init; }

    /// <summary>生成后合规检查结果；未启用检查时为空。</summary>
    public IReadOnlyList<ArchiveViolation> ValidationViolations { get; init; } = Array.Empty<ArchiveViolation>();

    /// <summary>生成过程中的非致命警告（当前版本保留扩展位）。</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    /// <summary>输出文件字节数；输出到流时为 null。</summary>
    public long? OutputBytes { get; init; }
}
