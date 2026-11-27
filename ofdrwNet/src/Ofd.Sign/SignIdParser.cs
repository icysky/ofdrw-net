using System.Globalization;
using System.Text.RegularExpressions;

namespace Ofd.Sign;

/// <summary>签名 ID 解析器（Java SignIdParser）。</summary>
public static class SignIdParser
{
    private static readonly Regex IdPattern = new(@"s(\d+)", RegexOptions.Compiled);

    /// <summary>解析签名 ID 中的数字：匹配 sNNN / sN / N；非法输入抛出 FormatException。</summary>
    public static int ParseIndex(string? id)
    {
        if (string.IsNullOrEmpty(id)) return 0;

        var match = IdPattern.Match(id);
        string numStr = match.Success ? match.Groups[1].Value : id;
        if (!int.TryParse(numStr, NumberStyles.None, CultureInfo.InvariantCulture, out int value))
            throw new FormatException($"签名ID不是合法数字：{id}");
        return value;
    }
}
