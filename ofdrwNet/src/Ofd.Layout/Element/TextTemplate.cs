using System.Text;

namespace Ofd.Layout.Element;

/// <summary>
/// 受限文本模板：只把 <c>${name}</c> 替换为数据源中的字符串值。
/// 不解析表达式、不读取文件/网络、不使用反射，未知占位符保持原样。
/// </summary>
/// <remarks>
/// 与 OFD 模板页（<c>Ofd.Core.BasicStructure.PageObj.Template</c>）无关。
/// 占位符名称只允许字母、数字、下划线、点和短横线；<c>$$</c> 转义为字面量 <c>$</c>。
/// 数据值按原文写入，不做二次占位符解析，避免数据内容被当作模板执行。
/// </remarks>
public sealed class TextTemplate
{
    private const char EscapeChar = '$';
    private const char OpenChar = '{';
    private const char CloseChar = '}';

    /// <summary>创建文本模板。</summary>
    public TextTemplate(string text)
    {
        Text = text ?? throw new ArgumentException("模板内容为null");
    }

    /// <summary>模板原文。</summary>
    public string Text { get; }

    /// <summary>按数据源渲染模板；数据为 null 时只处理转义。</summary>
    public string Render(IReadOnlyDictionary<string, string>? data) => Fill(Text, data);

    /// <summary>按数据源渲染模板文本。</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, string>? data)
    {
        if (template == null) throw new ArgumentException("模板内容为null");
        if (template.Length == 0) return string.Empty;

        var builder = new StringBuilder(template.Length);
        int index = 0;
        while (index < template.Length)
        {
            char current = template[index];
            if (current != EscapeChar)
            {
                builder.Append(current);
                index++;
                continue;
            }

            // $$ → 字面量 $
            if (index + 1 < template.Length && template[index + 1] == EscapeChar)
            {
                builder.Append(EscapeChar);
                index += 2;
                continue;
            }

            if (index + 1 < template.Length && template[index + 1] == OpenChar)
            {
                int close = template.IndexOf(CloseChar, index + 2);
                if (close > index + 2 && IsValidName(template, index + 2, close))
                {
                    string name = template.Substring(index + 2, close - index - 2);
                    if (data != null && data.TryGetValue(name, out string? value) && value != null)
                    {
                        builder.Append(value);
                        index = close + 1;
                        continue;
                    }

                    // 未知键：原样保留占位符，便于调用方发现漏填。
                    builder.Append(template, index, close - index + 1);
                    index = close + 1;
                    continue;
                }
            }

            builder.Append(current);
            index++;
        }

        return builder.ToString();
    }

    /// <summary>逐行渲染模板，按 <c>\n</c> / <c>\r\n</c> 拆分。</summary>
    public static IReadOnlyList<string> FillLines(string template, IReadOnlyDictionary<string, string>? data)
    {
        string filled = Fill(template, data);
        return filled.Replace("\r\n", "\n").Split('\n');
    }

    /// <summary>
    /// 渲染模板并拆成相对流段落，每行一个段落；可直接交给 <c>OFDDoc.Add</c>。
    /// 空行保留为空段落。
    /// </summary>
    public static IReadOnlyList<Paragraph> CreateParagraphs(
        string template,
        IReadOnlyDictionary<string, string>? data,
        double fontSize = 3d)
    {
        if (fontSize <= 0) throw new ArgumentException("字号必须大于0", nameof(fontSize));

        var lines = FillLines(template, data);
        var paragraphs = new List<Paragraph>(lines.Count);
        foreach (string line in lines)
        {
            paragraphs.Add(new Paragraph(line, fontSize));
        }
        return paragraphs;
    }

    /// <summary>
    /// 渲染模板并拆成绝对定位段落，每行一个段落、行高固定。
    /// 绝对定位块不参与流式分段，需配合 <c>OFDDoc.AddVPage</c> 或虚拟页使用；
    /// 直接放入 <c>OFDDoc.Add</c> 会被布局引擎忽略。
    /// </summary>
    public static IReadOnlyList<Paragraph> CreateFixedParagraphs(
        string template,
        IReadOnlyDictionary<string, string>? data,
        double x,
        double y,
        double width,
        double lineHeight,
        double fontSize = 3d)
    {
        if (width <= 0) throw new ArgumentException("段落宽度必须大于0", nameof(width));
        if (lineHeight <= 0) throw new ArgumentException("行高必须大于0", nameof(lineHeight));
        if (fontSize <= 0) throw new ArgumentException("字号必须大于0", nameof(fontSize));

        var lines = FillLines(template, data);
        var paragraphs = new List<Paragraph>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            paragraphs.Add(new Paragraph(x, y + i * lineHeight, width, lineHeight, lines[i], fontSize));
        }
        return paragraphs;
    }

    private static bool IsValidName(string template, int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            char c = template[i];
            if (char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '-') continue;
            return false;
        }
        return true;
    }
}
