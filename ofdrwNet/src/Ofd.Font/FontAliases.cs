namespace Ofd.Font;

/// <summary>
/// 字体名别名候选表。候选仅用于名称未命中后的补查，不覆盖已存在的真实族名映射。
/// </summary>
public static class FontAliases
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Default =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["宋体"] = new[] { "宋体", "SimSun", "SimSun-Regular", "Songti SC" },
            ["SimSun"] = new[] { "SimSun", "宋体", "SimSun-Regular", "Songti SC" },
            ["黑体"] = new[] { "黑体", "SimHei", "SimHei-Regular", "Noto Sans CJK SC", "Noto Sans SC" },
            ["SimHei"] = new[] { "SimHei", "黑体", "SimHei-Regular", "Noto Sans CJK SC" },
            ["微软雅黑"] = new[] { "微软雅黑", "Microsoft YaHei", "msyh", "Noto Sans CJK SC", "Noto Sans SC" },
            ["Microsoft YaHei"] = new[] { "Microsoft YaHei", "微软雅黑", "msyh", "Noto Sans CJK SC" },
            ["楷体"] = new[] { "楷体", "KaiTi", "Kaiti SC", "Noto Serif CJK SC" },
            ["KaiTi"] = new[] { "KaiTi", "楷体", "Kaiti SC", "Noto Serif CJK SC" },
            ["仿宋"] = new[] { "仿宋", "FangSong", "FangSong_GB2312", "Noto Serif CJK SC", "Noto Serif SC" },
            ["FangSong"] = new[] { "FangSong", "仿宋", "FangSong_GB2312", "Noto Serif CJK SC" },
            ["serif"] = new[] { "serif", "Noto Serif CJK SC", "Noto Serif SC", "宋体", "Times New Roman" },
            ["sans-serif"] = new[] { "sans-serif", "Noto Sans CJK SC", "Noto Sans SC", "微软雅黑", "黑体" },
            ["sansserif"] = new[] { "sansserif", "Noto Sans CJK SC", "Noto Sans SC", "微软雅黑", "黑体" },
        };

    /// <summary>获取名称的别名候选；未知名称返回空集合。</summary>
    public static IReadOnlyList<string> Candidates(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return Array.Empty<string>();
        return Default.TryGetValue(name.Trim(), out var candidates) ? candidates : Array.Empty<string>();
    }
}
