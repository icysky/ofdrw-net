namespace Ofd.Font;

/// <summary>内置字体字重。</summary>
public enum BundledFontWeight
{
    /// <summary>正文（Noto Sans SC Medium）。</summary>
    Medium,

    /// <summary>标题（Noto Sans SC Bold）。</summary>
    Bold,
}

/// <summary>
/// 内置字体子集档位。体积与覆盖范围递增，按业务需要选择：
/// <list type="table">
/// <item><term>Gb2312</term><description>6763 汉字，约 2.0~2.2 MB；缺 <c>龘 犇 垚 𠮷</c> 等</description></item>
/// <item><term>Gbk</term><description>21003 汉字，约 5.9~6.7 MB；含 <c>龘 犇 垚</c>，缺扩展 B 区 <c>𠮷</c></description></item>
/// <item><term>Cjk</term><description>BMP 全部 CJK，约 7.9~11.2 MB；仍缺扩展 B 区</description></item>
/// <item><term>CjkExt</term><description>BMP + 扩展 B 区，约 8.5~13.5 MB；覆盖 <c>𠮷</c></description></item>
/// </list>
/// </summary>
public enum BundledFontTier
{
    /// <summary>GB2312 全集。</summary>
    Gb2312,

    /// <summary>GBK 全集（推荐：覆盖绝大多数生僻字）。</summary>
    Gbk,

    /// <summary>BMP 内全部 CJK。</summary>
    Cjk,

    /// <summary>BMP + 扩展 B 区全部 CJK。</summary>
    CjkExt,
}

/// <summary>
/// 随包分发的 Noto Sans SC 子集字体（位于 <c>Assets/Noto</c>，构建时复制到输出目录）。
/// <para>
/// 用途：生产环境没有 Python/fonttools、无法做逐文档子集化时的**兜底字体**，
/// 避免把 12~16 MB 的完整 Noto 整包嵌入文档。
/// 生成方式见 <c>tools/fonts/make_subsets.py</c>。
/// </para>
/// </summary>
public static class BundledFonts
{
    /// <summary>字体所在子目录（相对输出目录）。</summary>
    public const string RelativeDir = "Assets/Noto";

    /// <summary>
    /// 默认档位（<see cref="Font.GetDefault"/> 使用）。
    /// <para>默认 GBK：覆盖 21003 汉字（含 龘/犇/垚 等常见生僻字）；
    /// 若对文件体积敏感，可在应用启动时改为 <see cref="BundledFontTier.Gb2312"/>。</para>
    /// </summary>
    public static BundledFontTier DefaultTier { get; set; } = BundledFontTier.Gbk;

    /// <summary>加载默认正文字体（内置 Noto 子集）；缺失时返回 null。</summary>
    public static Font? LoadDefault() => Load(BundledFontWeight.Medium, DefaultTier);

    /// <summary>解析内置字体文件路径；不存在返回 null。</summary>
    public static string? ResolvePath(BundledFontWeight weight, BundledFontTier tier)
    {
        string weightName = weight == BundledFontWeight.Bold ? "bold" : "medium";
        string tierName = TierName(tier);
        string path = Path.Combine(AppContext.BaseDirectory, RelativeDir,
            $"NotoSansSC-{weightName}-{tierName}.ttf");

        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// 加载内置字体（用于排版时的度量与嵌入）；文件缺失返回 null。
    /// </summary>
    public static Font? Load(BundledFontWeight weight, BundledFontTier tier)
    {
        string? path = ResolvePath(weight, tier);
        if (path == null) return null;

        string name = weight == BundledFontWeight.Bold ? "NotoSansSC Bold" : "NotoSansSC";
        return Font.FromFile(name, path);
    }

    private static string TierName(BundledFontTier tier) => tier switch
    {
        BundledFontTier.Gb2312 => "gb2312",
        BundledFontTier.Cjk => "cjk",
        BundledFontTier.CjkExt => "cjk-ext",
        _ => "gbk",
    };
}
