using System.Globalization;

namespace Ofd.Core.BasicType;

/// <summary>
/// ST 基础类型的公共工具（对应 Java org.ofdrw.core.basicType.STBase）。
/// </summary>
public static class STBase
{
    /// <summary>对应 Java STBase.MAXKEEP：fmt 小数保留位数上限。</summary>
    public const int MaxKeep = 3;

    /// <summary>
    /// 数值格式化，与 Java STBase.fmt(double) 输出字节级一致。
    /// golden 基准：tests/Ofd.Tests/TestData/fmt-java.txt（3049/3049 全绿，见 docs/ofdrw-net10-highrisk-recheck.md）。
    /// </summary>
    public static string Fmt(double d)
    {
        if (d == JavaLongCast(d)) return JavaLongCast(d).ToString(CultureInfo.InvariantCulture);
        if (-1 < d && d < 1)
        {
            string str = JavaF(d, 8);
            if (str == "0.00000000") return "0";
            int len = str.Length;
            for (int i = 0; i < len; i++)
            {
                char c = str[i];
                if (c - '0' <= 0) continue;
                if (i + MaxKeep <= len) return str.Substring(0, i + MaxKeep);
                return str.Substring(0, len);
            }
            return str;
        }
        return JavaF(d, MaxKeep);
    }

    /// <summary>Java (long) 强转语义：NaN→0、饱和到 long 边界、向零截断。</summary>
    public static long JavaLongCast(double d)
    {
        if (double.IsNaN(d)) return 0;
        if (d >= 9223372036854775807.0) return long.MaxValue;
        if (d <= -9223372036854775808.0) return long.MinValue;
        return (long)d;
    }

    /// <summary>
    /// Java Formatter %f 语义：对最短往返十进制表示做 HALF_UP（AwayFromZero）舍入，
    /// 而非对二进制精确值舍入（.NET "F" 的行为）。用 decimal（28 位精度足够 17 位有效数字）复刻。
    /// </summary>
    internal static string JavaF(double d, int digits)
    {
        if (double.IsNaN(d)) return "NaN";
        if (double.IsPositiveInfinity(d)) return "Infinity";
        if (double.IsNegativeInfinity(d)) return "-Infinity";
        try
        {
            string shortest = d.ToString("R", CultureInfo.InvariantCulture);
            decimal m = decimal.Parse(shortest, NumberStyles.Float, CultureInfo.InvariantCulture);
            decimal rounded = Math.Round(m, digits, MidpointRounding.AwayFromZero);
            string r = rounded.ToString("F" + digits, CultureInfo.InvariantCulture);
            // 负数舍入到 0 时 Java Formatter 保留负号（如 -1e-9 %.8f → "-0.00000000"）
            if (m < 0 && rounded == 0m) r = "-" + r;
            return r;
        }
        catch (OverflowException) // 次正规数（5E-324）在 decimal 下溢出 → 十进制上等同 0
        {
            return (0m).ToString("F" + digits, CultureInfo.InvariantCulture);
        }
    }
}
