namespace Ofd.Conversion.Html;

/// <summary>OFD→HTML 输出选项。</summary>
public sealed class OfdToHtmlOptions
{
    /// <summary>是否把图片以 data URI 内嵌；默认 true。</summary>
    public bool EmbedImages { get; init; } = true;

    /// <summary>是否把嵌入字体以 @font-face 内嵌；默认 true。</summary>
    public bool EmbedFonts { get; init; } = true;

    /// <summary>HTML 标题；null 表示不写。</summary>
    public string? Title { get; init; }

    /// <summary>页面背景色（CSS 颜色）；默认白色。</summary>
    public string? PageBackground { get; init; } = "#FFFFFF";

    /// <summary>页面之间的外边距（毫米），默认 10。</summary>
    public double PageMargin { get; init; } = 10d;

    /// <summary>
    /// 文字基线换算比例：文字块的 <c>top</c> 减去 <c>ratio × font-size</c> 作为基线位置。
    /// 默认 0.8（常见中文字体的上升高度约占 0.8em）。
    /// </summary>
    public double TextBaselineRatio { get; init; } = 0.8d;

    /// <summary>遇到无法可靠表达的图元时是否中止；默认 false，仅记录警告并跳过。</summary>
    public bool FailOnUnsupported { get; init; }
}
