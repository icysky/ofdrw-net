using System.Text;
using Ofd.Layout;
using Ofd.Layout.Element;

namespace Ofd.Conversion;

/// <summary>纯文本→OFD 选项。</summary>
public sealed class TextToOfdOptions
{
    /// <summary>页面样式；默认 A4。</summary>
    public PageLayout? PageLayout { get; init; }

    /// <summary>正文字号（mm），默认 4。</summary>
    public double FontSize { get; init; } = 4d;

    /// <summary>可选嵌入字体文件路径；为空时使用生成端默认字体。</summary>
    public string? FontPath { get; init; }
}

/// <summary>
/// 纯文本→OFD：严格 UTF-8，按行生成段落，复用现有排版与字体解析。
/// </summary>
public sealed class TextToOfdConverter
{
    public ConversionResult Convert(
        string inputPath,
        string outputPath,
        ConversionOptions? options = null,
        TextToOfdOptions? textOptions = null,
        CancellationToken cancellationToken = default)
    {
        var conversionOptions = options ?? new ConversionOptions();
        using var context = new ConversionContext(conversionOptions, cancellationToken);

        var input = context.ValidateInputFile(inputPath);
        string fullOutputPath = context.ValidateOutputPath(outputPath, inputPath);

        double fontSize = textOptions?.FontSize ?? 4d;
        if (fontSize <= 0) throw new ArgumentOutOfRangeException(nameof(textOptions), "字号必须大于0");

        string text;
        try
        {
            text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(File.ReadAllBytes(input.FullName));
        }
        catch (DecoderFallbackException ex)
        {
            throw new ConversionRejectedException(
                ConversionDiagnosticCodes.TextInvalidEncoding,
                "输入不是有效的 UTF-8 文本",
                ex);
        }

        if (string.IsNullOrWhiteSpace(text))
            throw new ConversionRejectedException(ConversionDiagnosticCodes.TextEmpty, "输入文本为空");

        Ofd.Font.Font? font = null;
        if (!string.IsNullOrWhiteSpace(textOptions?.FontPath))
        {
            string fontPath = Path.GetFullPath(textOptions!.FontPath!);
            if (!File.Exists(fontPath))
                throw new ConversionRejectedException(
                    ConversionDiagnosticCodes.TextFontMissing,
                    $"字体文件不存在：{fontPath}");

            try
            {
                font = Ofd.Font.Font.FromFile(Path.GetFileNameWithoutExtension(fontPath), fontPath);
            }
            catch (ArgumentException ex)
            {
                throw new ConversionRejectedException(
                    ConversionDiagnosticCodes.TextFontMissing,
                    $"字体文件无法加载：{fontPath}",
                    ex);
            }
        }

        string workDirectory = context.EnsureWorkDirectory();
        string tempPath = Path.Combine(workDirectory, "text-" + Guid.NewGuid().ToString("N") + ".ofd");

        GenerationResult generation;
        using (var doc = new OFDDoc(tempPath))
        {
            doc.SetDefaultPageLayout(textOptions?.PageLayout ?? PageLayout.A4());

            foreach (string line in SplitLines(text))
            {
                var paragraph = new Paragraph(line, fontSize);
                if (font != null) paragraph.SetDefaultFont(font, true);
                doc.Add(paragraph);
            }

            generation = doc.Generate();
        }

        context.EnsurePageCount(generation.PageCount);
        foreach (string warning in generation.Warnings) context.AddWarning("OFD_GENERATION_WARNING", warning);

        return ConversionOutput.WriteOfd(context, tempPath, fullOutputPath);
    }

    private static IEnumerable<string> SplitLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');
}
