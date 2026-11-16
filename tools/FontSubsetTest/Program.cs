using Ofd.Layout;
using Ofd.Layout.Element.Canvas;
using Ofd.Font;
using Ofd.Font.Subset;
using FontType = Ofd.Font.Font;

/// <summary>
/// 为字体子集矩阵生成最小 OFD 测试样本。
///
/// 用法：
///   dotnet run --project tools/FontSubsetTest -- --fonts-dir &lt;字体目录&gt; --out &lt;输出目录&gt;
///
/// 每个字体变体会生成两个 OFD：
///   *.delta.ofd    一个 TextCode + DeltaX（现有排版行为）
///   *.perchar.ofd  每个字符独立 TextCode（排除阅读器不认 DeltaX 的情况）
/// </summary>
internal static class Program
{
    private const string LineDigits = "0123456789ABCDEFX";
    private const string LineChinese = "一二三四五六七八九十";
    private const string LineMixed = "123ABC中文456DEF";

    public static int Main(string[] args)
    {
        string? fontsDir = null;
        string? outDir = null;
        string? font = null;
        string? only = null;
        string? sealPath = @"E:\NewProjects\大庆\backend\bin\ManualRun\印章\stamp.png";
        string? subsetOfdInput = null;
        string? subsetOfdOutput = null;
        bool complex = false;
        bool invoice = false;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--fonts-dir" && i + 1 < args.Length)
            {
                fontsDir = args[++i];
            }
            else if (args[i] == "--out" && i + 1 < args.Length)
            {
                outDir = args[++i];
            }
            else if (args[i] == "--font" && i + 1 < args.Length)
            {
                font = args[++i];
            }
            else if (args[i] == "--only" && i + 1 < args.Length)
            {
                only = args[++i];
            }
            else if (args[i] == "--complex")
            {
                complex = true;
            }
            else if (args[i] == "--invoice")
            {
                invoice = true;
            }
            else if (args[i] == "--seal" && i + 1 < args.Length)
            {
                sealPath = args[++i];
            }
            else if (args[i] == "--subset-ofd" && i + 2 < args.Length)
            {
                subsetOfdInput = args[++i];
                subsetOfdOutput = args[++i];
            }
        }

        if (subsetOfdInput is not null)
        {
            var subsetResult = OfdFontSubsetter.SubsetFile(subsetOfdInput, subsetOfdOutput!);
            Console.WriteLine(
                $"OFD 字体子集化: fonts={subsetResult.FontCount}, " +
                $"{subsetResult.OriginalSize / 1024} KB -> {subsetResult.SubsetSize / 1024} KB");
            foreach (string subsetFont in subsetResult.Fonts)
            {
                Console.WriteLine($"  {subsetFont}");
            }

            return 0;
        }

        if (fontsDir is null && font is null)
        {
            Console.Error.WriteLine("用法: --fonts-dir <目录> [--out <目录>] [--complex] [--invoice] [--only <子串1,子串2>] 或 --font <字体文件> 或 --subset-ofd <输入.ofd> <输出.ofd>");
            return 1;
        }

        outDir ??= "out/fontsubset-ofds";
        Directory.CreateDirectory(outDir);

        var fontFiles = new List<string>();
        if (fontsDir is not null)
        {
            fontFiles.AddRange(Directory.EnumerateFiles(fontsDir, "*.ttf", SearchOption.AllDirectories));
        }
        else if (font is not null)
        {
            fontFiles.Add(font);
        }

        if (!string.IsNullOrWhiteSpace(only))
        {
            var keywords = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            fontFiles = fontFiles
                .Where(p => keywords.Any(k => Path.GetFileNameWithoutExtension(p)
                    .Contains(k, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        if (fontFiles.Count == 0)
        {
            Console.Error.WriteLine("未找到字体文件。");
            return 1;
        }

        foreach (var path in fontFiles.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var variant = Path.GetFileNameWithoutExtension(path);
                var fontName = GetFontName(path, variant);

                Console.WriteLine($"生成 {variant}: {Path.GetFileName(path)}  fontName={fontName}");

                if (complex)
                {
                    GenerateComplex(path, fontName, Path.Combine(outDir, $"{variant}-complex.ofd"));
                }
                else if (invoice)
                {
                    GenerateInvoice(path, fontName, Path.Combine(outDir, $"{variant}-invoice.ofd"), sealPath, statement: false);
                    GenerateInvoice(path, fontName, Path.Combine(outDir, $"{variant}-statement.ofd"), sealPath, statement: true);
                }
                else
                {
                    Generate(path, fontName, Path.Combine(outDir, $"{variant}-delta.ofd"), perChar: false);
                    Generate(path, fontName, Path.Combine(outDir, $"{variant}-perchar.ofd"), perChar: true);
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"  [跳过] {path}: {ex.Message}");
            }
        }

        Console.WriteLine($"完成: {outDir}");
        return 0;
    }

    private static string GetFontName(string path, string variant)
    {
        using var typeface = SkiaSharp.SKTypeface.FromFile(path);
        var family = typeface?.FamilyName;
        if (string.IsNullOrWhiteSpace(family))
        {
            family = Path.GetFileNameWithoutExtension(path);
        }

        return $"{family} {variant}".Trim();
    }

    private static void Generate(string fontPath, string fontName, string outputPath, bool perChar)
    {
        using var doc = new OFDDoc(outputPath);
        doc.Add(new Canvas(140d, 100d, new SampleDrawer(fontName, fontPath, perChar)));
    }

    private static void GenerateComplex(string fontPath, string fontName, string outputPath)
    {
        using var doc = new OFDDoc(outputPath);
        doc.Add(new Canvas(140d, 220d, new ComplexDrawer(fontName, fontPath)));
    }

    private static void GenerateInvoice(string fontPath, string fontName, string outputPath, string? sealPath, bool statement)
    {
        using var doc = new OFDDoc(outputPath);
        doc.Add(new Canvas(140d, 220d, new InvoiceDrawer(fontName, fontPath, sealPath, statement)));
    }

    private sealed class SampleDrawer : IDrawer
    {
        private readonly string _fontName;
        private readonly string _fontPath;
        private readonly bool _perChar;

        public SampleDrawer(string fontName, string fontPath, bool perChar)
        {
            _fontName = fontName;
            _fontPath = fontPath;
            _perChar = perChar;
        }

        public void Draw(DrawContext ctx)
        {
            ctx.AddFont(_fontName, _fontPath);

            var font = FontType.FromFile(_fontName, _fontPath);
            ctx.SetFont(new FontSetting(5d, font));
            ctx.SetFillColor(0, 0, 0);

            var y = 24d;
            foreach (var line in new[] { LineDigits, LineChinese, LineMixed })
            {
                if (_perChar)
                {
                    DrawPerChar(ctx, line, 10d, y, _fontPath);
                }
                else
                {
                    ctx.FillText(line, 10d, y);
                }

                y += 16d;
            }
        }

        private static void DrawPerChar(DrawContext ctx, string text, double startX, double y, string fontPath)
        {
            // 这里必须用「嵌入字体文件」的真实度量。
            // 不能用 ctx.MeasureText：它会按 FontName 去找系统字体，找不到时回退默认字体，
            // 导致所有子集字体都得到同一套 2.5/5mm 的错误 DeltaX。
            using var typeface = SkiaSharp.SKTypeface.FromFile(fontPath)
                ?? throw new InvalidOperationException($"无法加载字体: {fontPath}");
            using var skFont = new SkiaSharp.SKFont(typeface, 5f);

            double x = startX;
            foreach (var ch in text)
            {
                if (ch == ' ')
                {
                    x += skFont.MeasureText(" ");
                    continue;
                }

                ctx.FillText(ch.ToString(), x, y);
                var width = skFont.MeasureText(ch.ToString());
                x += Math.Max(width, 0.5d) + 0.2d;
            }
        }
    }

    private sealed class ComplexDrawer : IDrawer
    {
        private static readonly string[] Lines =
        {
            "测试合同/Invoice",
            "合同编号：HT-2026-00123",
            "甲方：北京示例科技有限公司",
            "乙方：上海测试设备有限公司",
            "产品名称：高精度测试仪器 Pro X100",
            "规格型号：PX-1000/220V",
            "单价：￥12,345.67",
            "数量：100 台",
            "金额：￥1,234,567.89",
            "税率：13%",
            "交付日期：2027年01月15日前",
            "ABCdefGHI1234567890",
            "备注：本合同一式两份，甲乙双方各执一份，具有同等法律效力。",
        };

        private readonly string _fontName;
        private readonly string _fontPath;

        public ComplexDrawer(string fontName, string fontPath)
        {
            _fontName = fontName;
            _fontPath = fontPath;
        }

        public void Draw(DrawContext ctx)
        {
            ctx.AddFont(_fontName, _fontPath);

            var font = FontType.FromFile(_fontName, _fontPath);
            ctx.SetFillColor(0, 0, 0);

            double y = 16d;
            for (int i = 0; i < Lines.Length; i++)
            {
                double size = i == 0 ? 6d : 4.2d;
                ctx.SetFont(new FontSetting(size, font));
                DrawLine(ctx, Lines[i], 8d, y, _fontPath, size);
                y += 15.5d;
            }
        }

        private static void DrawLine(DrawContext ctx, string text, double startX, double y, string fontPath, double size)
        {
            // 只用嵌入字体文件的真实 advance，不再额外加间距。
            using var typeface = SkiaSharp.SKTypeface.FromFile(fontPath)
                ?? throw new InvalidOperationException($"无法加载字体: {fontPath}");
            using var skFont = new SkiaSharp.SKFont(typeface, (float)size);

            double x = startX;
            foreach (var ch in text)
            {
                ctx.FillText(ch.ToString(), x, y);
                x += skFont.MeasureText(ch.ToString());
            }
        }
    }

    private sealed class InvoiceDrawer : IDrawer
    {
        private static readonly double[] ColumnWidths = [12, 48, 16, 24, 24];
        private static readonly string[][] Rows =
        [
            ["1", "月租费", "1", "58.00", "58.00"],
            ["2", "国内语音", "120", "0.15", "18.00"],
            ["3", "国内流量", "20", "3.00", "60.00"],
            ["4", "短信费", "50", "0.10", "5.00"],
            ["5", "其他费用", "1", "9.00", "9.00"],
        ];

        private readonly string _fontName;
        private readonly string _fontPath;
        private readonly string? _sealPath;
        private readonly bool _statement;

        public InvoiceDrawer(string fontName, string fontPath, string? sealPath, bool statement)
        {
            _fontName = fontName;
            _fontPath = fontPath;
            _sealPath = sealPath;
            _statement = statement;
        }

        public void Draw(DrawContext ctx)
        {
            ctx.AddFont(_fontName, _fontPath);
            var font = FontType.FromFile(_fontName, _fontPath);
            ctx.SetFillColor(0, 0, 0);

            using var typeface = SkiaSharp.SKTypeface.FromFile(_fontPath)
                ?? throw new InvalidOperationException($"无法加载字体: {_fontPath}");

            string title = _statement ? "通信费用结算单" : "通讯费发票";
            string[] info = _statement
                ?
                [
                    "结算单号：JS-2026-00123",
                    "客户名称：北京示例科技有限公司",
                    "结算周期：2026年10月01日-2026年10月31日",
                ]
                :
                [
                    "发票代码：011002600111　　发票号码：12345678",
                    "开票日期：2026年11月16日",
                    "客户名称：北京示例科技有限公司",
                    "客户号码：13800138000　费用期间：2026年10月",
                ];

            string[] headers = _statement
                ? ["序号", "项目", "数量", "单价", "金额"]
                : ["序号", "费用项目", "数量", "单价", "金额"];

            double y = 16d;
            DrawText(ctx, font, typeface, title, 8d, y, 6.5d);
            y += 12d;

            foreach (string line in info)
            {
                DrawText(ctx, font, typeface, line, 8d, y, 4d);
                y += 7d;
            }

            double tableTop = y + 2d;
            double tableBottom = DrawTable(ctx, font, typeface, tableTop, headers);
            y = tableBottom + 10d;

            string[] footer = _statement
                ?
                [
                    "合计：￥150.00",
                    "大写：壹佰伍拾元整",
                    "备注：本结算单为测试样本，仅用于字体渲染验证。",
                    "制表人：王五　审核人：赵六",
                ]
                :
                [
                    "合计：￥150.00",
                    "大写：壹佰伍拾元整",
                    "备注：本发票为测试样本，仅用于字体渲染验证。",
                    "开票人：张三　复核人：李四",
                    "收款人：中国移动通信集团北京有限公司",
                ];

            foreach (string line in footer)
            {
                DrawText(ctx, font, typeface, line, 8d, y, 4d);
                y += 7d;
            }

            if (!string.IsNullOrWhiteSpace(_sealPath) && File.Exists(_sealPath))
            {
                ctx.SetGlobalAlpha(0.78);
                ctx.DrawImage(_sealPath, 88d, 150d, 40d, 40d);
                ctx.SetGlobalAlpha(1d);
            }
        }

        private static double DrawTable(
            DrawContext ctx,
            FontType font,
            SkiaSharp.SKTypeface typeface,
            double top,
            string[] headers)
        {
            const double startX = 8d;
            const double rowHeight = 7.5d;
            double width = ColumnWidths.Sum();
            double height = rowHeight * (Rows.Length + 1);

            ctx.SetStrokeColor(0, 0, 0);
            ctx.SetLineWidth(0.2d);
            ctx.BeginPath();

            double x = startX;
            ctx.MoveTo(x, top);
            ctx.LineTo(x, top + height);
            foreach (double columnWidth in ColumnWidths)
            {
                x += columnWidth;
                ctx.MoveTo(x, top);
                ctx.LineTo(x, top + height);
            }

            for (int row = 0; row <= Rows.Length + 1; row++)
            {
                double lineY = top + row * rowHeight;
                ctx.MoveTo(startX, lineY);
                ctx.LineTo(startX + width, lineY);
            }

            ctx.Stroke();

            DrawRow(ctx, font, typeface, headers, top, startX, rowHeight, 3.5d);
            for (int i = 0; i < Rows.Length; i++)
            {
                DrawRow(ctx, font, typeface, Rows[i], top + (i + 1) * rowHeight, startX, rowHeight, 3.5d);
            }

            return top + height;
        }

        private static void DrawRow(
            DrawContext ctx,
            FontType font,
            SkiaSharp.SKTypeface typeface,
            string[] cells,
            double rowTop,
            double startX,
            double rowHeight,
            double size)
        {
            double x = startX;
            for (int i = 0; i < cells.Length; i++)
            {
                DrawText(ctx, font, typeface, cells[i], x + 1.2d, rowTop + rowHeight - 2.2d, size);
                x += ColumnWidths[i];
            }
        }

        private static void DrawText(
            DrawContext ctx,
            FontType font,
            SkiaSharp.SKTypeface typeface,
            string text,
            double startX,
            double y,
            double size)
        {
            ctx.SetFont(new FontSetting(size, font));
            using var skFont = new SkiaSharp.SKFont(typeface, (float)size);
            double x = startX;
            foreach (char ch in text)
            {
                ctx.FillText(ch.ToString(), x, y);
                x += skFont.MeasureText(ch.ToString());
            }
        }
    }
}
