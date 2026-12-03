namespace Ofd.Font;

/// <summary>
/// 字体解析选项。默认全部关闭，保持既有解析与度量行为。
/// </summary>
public sealed class FontResolutionOptions
{
    /// <summary>是否启用内置别名候选补查。</summary>
    public bool EnableAliases { get; init; }

    /// <summary>额外别名覆盖：键为输入名，值为按优先级排列的候选字体名。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? AliasOverrides { get; init; }

    /// <summary>显式回退字体文件路径；不存在时忽略。</summary>
    public string? FallbackFontPath { get; init; }

    /// <summary>是否允许回退到随包内置字体（仿宋 / Noto Serif SC）。</summary>
    public bool PreferBuiltinFallback { get; init; }

    /// <summary>是否把字体回退写入生成结果警告。</summary>
    public bool EmitFallbackWarnings { get; init; } = true;
}
