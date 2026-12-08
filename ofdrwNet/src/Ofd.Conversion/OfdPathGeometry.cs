using System.Globalization;
using System.Text;
using Ofd.Core.Graph.PathObj;
using SkiaSharp;

namespace Ofd.Conversion;

/// <summary>OFD 紧缩路径数据 → SVG path / SkiaSharp SKPath 的共用转换。</summary>
internal static class OfdPathGeometry
{
    public static bool TryBuildSvg(CT_Path path, out string data, out string? unsupportedOperator)
    {
        data = string.Empty;
        unsupportedOperator = null;

        var options = path.GetAbbreviatedDataEle()?.GetRawOptVal();
        if (options == null || options.Count == 0) return false;

        var builder = new StringBuilder();
        foreach (var option in options)
        {
            switch (option.Opt)
            {
                case "S":
                case "M":
                    AppendCommand(builder, "M", option.ExpectValues());
                    break;
                case "L":
                    AppendCommand(builder, "L", option.ExpectValues());
                    break;
                case "Q":
                    AppendCommand(builder, "Q", option.ExpectValues());
                    break;
                case "B":
                    AppendCommand(builder, "C", option.ExpectValues());
                    break;
                case "A":
                    AppendCommand(builder, "A", option.ExpectValues());
                    break;
                case "C":
                    builder.Append("Z ");
                    break;
                default:
                    unsupportedOperator = option.Opt;
                    return false;
            }
        }

        data = builder.ToString().Trim();
        return data.Length > 0;
    }

    public static bool TryBuildSkia(CT_Path path, out SKPath? skPath, out string? unsupportedOperator)
    {
        skPath = null;
        unsupportedOperator = null;

        var options = path.GetAbbreviatedDataEle()?.GetRawOptVal();
        if (options == null || options.Count == 0) return false;

        var result = new SKPath();
        foreach (var option in options)
        {
            var values = option.ExpectValues();
            switch (option.Opt)
            {
                case "S":
                case "M":
                    result.MoveTo((float)values[0], (float)values[1]);
                    break;
                case "L":
                    result.LineTo((float)values[0], (float)values[1]);
                    break;
                case "Q":
                    result.QuadTo(
                        (float)values[0], (float)values[1],
                        (float)values[2], (float)values[3]);
                    break;
                case "B":
                    result.CubicTo(
                        (float)values[0], (float)values[1],
                        (float)values[2], (float)values[3],
                        (float)values[4], (float)values[5]);
                    break;
                case "A":
                    result.ArcTo(
                        (float)values[0], (float)values[1], (float)values[2],
                        values[3] != 0d ? SKPathArcSize.Large : SKPathArcSize.Small,
                        values[4] != 0d ? SKPathDirection.Clockwise : SKPathDirection.CounterClockwise,
                        (float)values[5], (float)values[6]);
                    break;
                case "C":
                    result.Close();
                    break;
                default:
                    unsupportedOperator = option.Opt;
                    result.Dispose();
                    return false;
            }
        }

        if (result.IsEmpty)
        {
            result.Dispose();
            return false;
        }

        skPath = result;
        return true;
    }

    private static void AppendCommand(StringBuilder builder, string command, double[] values)
    {
        builder.Append(command);
        foreach (double value in values)
            builder.Append(' ').Append(Format(value));
        builder.Append(' ');
    }

    private static string Format(double value) =>
        value.ToString("0.######", CultureInfo.InvariantCulture);
}
