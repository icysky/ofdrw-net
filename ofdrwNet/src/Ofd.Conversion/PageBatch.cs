namespace Ofd.Conversion;

/// <summary>批量导出文件名中的序号基准。</summary>
public enum BatchIndexBase
{
    /// <summary>按导出顺序编号（1、2、3…），允许页码重复。</summary>
    Sequence,

    /// <summary>按源文档页码编号；重复页码会产生文件名冲突。</summary>
    Page,
}

/// <summary>批量导出的文件命名选项。</summary>
public sealed class BatchOutputOptions
{
    /// <summary>
    /// 文件名模式，<c>string.Format</c> 语义，必须且只能含一个 <c>{0}</c>，例如
    /// <c>page-{0}</c> 或 <c>page-{0:D3}</c>。扩展名由转换器按目标格式追加。
    /// </summary>
    public string FilenamePattern { get; init; } = "page-{0}";

    /// <summary>序号基准，默认按导出顺序编号。</summary>
    public BatchIndexBase IndexBase { get; init; } = BatchIndexBase.Sequence;

    internal void ValidatePattern()
    {
        string pattern = FilenamePattern ?? string.Empty;
        bool valid = false;

        try
        {
            int open = pattern.IndexOf('{');
            int close = pattern.IndexOf('}');

            valid = open >= 0
                    && close > open
                    && pattern.IndexOf('{', open + 1) < 0
                    && pattern.IndexOf('}', close + 1) < 0
                    && pattern[(open + 1)..close].StartsWith("0", StringComparison.Ordinal);

            if (valid)
            {
                string literal = string.Concat(pattern.AsSpan(0, open), pattern.AsSpan(close + 1));
                valid = literal.Length > 0
                        && literal.IndexOfAny(new[] { '/', '\\', ':' }) < 0
                        && literal.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
            }

            if (valid)
            {
                string sample = string.Format(System.Globalization.CultureInfo.InvariantCulture, pattern, 1);
                valid = sample.Length > 0 && sample.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
            }
        }
        catch (FormatException)
        {
            valid = false;
        }

        if (!valid)
        {
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.BatchPatternInvalid,
                $"批量文件名模式无效：{FilenamePattern}");
        }
    }

    internal string BuildPath(string outputDirectory, int sequence, int pageNum, string extension)
    {
        int index = IndexBase == BatchIndexBase.Page ? pageNum : sequence;

        string name;
        try
        {
            name = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                FilenamePattern,
                index);
        }
        catch (FormatException ex)
        {
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.BatchPatternInvalid,
                $"批量文件名模式无效：{FilenamePattern}",
                ex);
        }

        return Path.Combine(outputDirectory, name + extension);
    }
}

/// <summary>页码列表归一化与批量输出路径预检。</summary>
internal static class PageBatch
{
    /// <summary>null/空 = 全部页（1..N）；页码 1 起，可乱序、可重复。</summary>
    internal static int[] Normalize(IReadOnlyList<int>? pages, int pageCount)
    {
        if (pages is null || pages.Count == 0)
            return Enumerable.Range(1, pageCount).ToArray();

        var result = new int[pages.Count];
        for (int i = 0; i < pages.Count; i++)
        {
            int page = pages[i];
            if (page < 1 || page > pageCount)
            {
                throw new ConversionRejectedException(
                    ConversionDiagnosticCodes.PageOutOfRange,
                    $"页码超出范围：{page}，总页数 {pageCount}");
            }

            result[i] = page;
        }

        return result;
    }

    /// <summary>
    /// 先算好并校验全部输出路径（目录、与输入同路径、覆盖策略、文件名冲突），
    /// 全部通过后才允许调用方写第一个文件，避免留下半批输出。
    /// </summary>
    internal static string[] PreparePaths(
        ConversionContext context,
        string inputPath,
        string outputDirectory,
        IReadOnlyList<int> pages,
        BatchOutputOptions? options,
        string extension)
    {
        var batch = options ?? new BatchOutputOptions();
        batch.ValidatePattern();

        if (string.IsNullOrWhiteSpace(outputDirectory) || !Directory.Exists(outputDirectory))
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.OutputDirectoryMissing,
                $"输出目录不存在：{outputDirectory}");

        var comparison = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var seen = new HashSet<string>(comparison);
        var paths = new string[pages.Count];

        for (int i = 0; i < pages.Count; i++)
        {
            string candidate = batch.BuildPath(outputDirectory, i + 1, pages[i], extension);
            string full = context.ValidateOutputPath(candidate, inputPath);

            if (!seen.Add(full))
            {
                throw new ConversionRejectedException(
                    ConversionDiagnosticCodes.BatchOutputConflict,
                    $"批量输出文件名冲突：{full}（按页码编号时不能重复选择同一页）");
            }

            paths[i] = full;
        }

        return paths;
    }
}
