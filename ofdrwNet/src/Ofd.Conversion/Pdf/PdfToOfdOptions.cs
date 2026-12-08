namespace Ofd.Conversion.Pdf;

/// <summary>PDF→OFD 导入选项。</summary>
public sealed class PdfToOfdOptions
{
    /// <summary>打开加密 PDF 的口令；null 表示按未加密处理。</summary>
    public string? Password { get; init; }

    /// <summary>是否导入文字；默认 true。</summary>
    public bool IncludeText { get; init; } = true;

    /// <summary>是否导入矢量路径；默认 true。</summary>
    public bool IncludePaths { get; init; } = true;

    /// <summary>是否导入图片；默认 true。</summary>
    public bool IncludeImages { get; init; } = true;

    /// <summary>遇到无法可靠表达的图元时是否中止；默认 false，仅记录警告并跳过。</summary>
    public bool FailOnUnsupported { get; init; }
}
