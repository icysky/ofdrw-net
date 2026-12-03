using Ofd.Font;
using Ofd.Pkg.Container;

namespace Ofd.Layout;

/// <summary>
/// OFD 生成选项。默认全部为 null/false，保持既有随机 ID、当前时间与文件系统枚举顺序。
/// </summary>
public sealed class GenerationOptions
{
    /// <summary>确定性模式使用的固定日期（2000-01-01 UTC）。</summary>
    private static readonly DateTime DeterministicBaseDate = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>显式 DocID；为 null 时使用 Guid.NewGuid()。</summary>
    public Guid? DocId { get; init; }

    /// <summary>显式创建日期；为 null 时使用 DateTime.Now。</summary>
    public DateOnly? CreationDate { get; init; }

    /// <summary>显式修改日期；为 null 时使用 DateTime.Now。</summary>
    public DateOnly? ModificationDate { get; init; }

    /// <summary>显式附件创建时间；为 null 时使用 DateTime.Now。</summary>
    public DateTime? AttachmentCreationDate { get; init; }

    /// <summary>显式 ZIP 条目时间；为 null 时每次打包取一次 DateTimeOffset.Now。</summary>
    public DateTimeOffset? ZipEntryTime { get; init; }

    /// <summary>是否对 ZIP 条目按包内路径稳定排序。</summary>
    public bool StableZipEntryOrder { get; init; }

    /// <summary>字体解析选项；为 null 时保持旧行为。</summary>
    public FontResolutionOptions? FontResolution { get; init; }

    /// <summary>资源文件命名选项；默认按源文件名并沿用旧冲突处理。</summary>
    public ResourceNamingOptions? ResourceNaming { get; init; }

    /// <summary>生成后合规检查选项；默认不启用。</summary>
    public GenerationValidationOptions? Validation { get; init; }

    /// <summary>大文档流式生成选项；BatchSize 为 0 时保持旧行为。</summary>
    public GenerationStreamingOptions? Streaming { get; init; }

    /// <summary>
    /// 创建确定性生成选项。固定 DocID、元数据日期、ZIP 条目时间与条目顺序；
    /// 资源文件名冲突仍在容器层按写入顺序处理，不作为本方法的承诺范围。
    /// </summary>
    public static GenerationOptions Deterministic(
        Guid docId,
        DateOnly? creationDate = null,
        DateOnly? modificationDate = null,
        DateTime? attachmentCreationDate = null,
        DateTimeOffset? zipEntryTime = null) => new()
        {
            DocId = docId,
            CreationDate = creationDate ?? DateOnly.FromDateTime(DeterministicBaseDate),
            ModificationDate = modificationDate ?? DateOnly.FromDateTime(DeterministicBaseDate),
            AttachmentCreationDate = attachmentCreationDate ?? DeterministicBaseDate,
            ZipEntryTime = zipEntryTime ?? new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero),
            StableZipEntryOrder = true
        };
}

/// <summary>生成后 OFD-A 合规检查选项；仅在显式启用时产生开销。</summary>
public sealed class GenerationValidationOptions
{
    /// <summary>是否在生成后复用 OFDArchiveChecker 执行检查。</summary>
    public bool RunArchiveCheck { get; init; }

    /// <summary>发现 Error 级违规时是否抛出 InvalidOperationException。</summary>
    public bool FailOnError { get; init; }

    /// <summary>写入结果的最大违规条数；0 表示不限制。</summary>
    public int MaxViolations { get; init; } = 100;
}

/// <summary>大文档流式生成选项；仅影响新建文档的流式内容。</summary>
public sealed class GenerationStreamingOptions
{
    /// <summary>每批处理的虚拟页数；0 表示保持旧的整表生成路径。</summary>
    public int BatchSize { get; init; }

    /// <summary>单批页数上限；0 表示不额外限制。</summary>
    public int MaxBufferedPages { get; init; } = 64;
}
