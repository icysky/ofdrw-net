namespace Ofd.Conversion.Svg;

/// <summary>OFD→SVG 渲染选项。</summary>
public sealed class OfdToSvgOptions
{
    /// <summary>是否把图片以 data URI 内嵌；默认 true。</summary>
    public bool EmbedImages { get; init; } = true;

    /// <summary>是否把嵌入字体以 @font-face 内嵌；默认 true。</summary>
    public bool EmbedFonts { get; init; } = true;

    /// <summary>页面背景色（CSS 颜色）；null 表示透明。</summary>
    public string? BackgroundColor { get; init; }

    /// <summary>遇到无法可靠表达的图元时是否中止；默认 false，仅记录警告并跳过。</summary>
    public bool FailOnUnsupported { get; init; }
}

/// <summary>单页 SVG 渲染结果。</summary>
public sealed class SvgPageResult
{
    public required string Svg { get; init; }

    public required IReadOnlyList<ConversionDiagnostic> Diagnostics { get; init; }

    /// <summary>是否存在无法可靠表达而被跳过的内容。</summary>
    public required bool HasUnsupported { get; init; }
}
