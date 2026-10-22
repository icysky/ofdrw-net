using System.Diagnostics;
using Ofd.Archive.Convert;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Layout.Element.Canvas;
using Ofd.Reader;
using SkiaSharp;

// 大文档压力测试：多页 + 图片，逐页采样内存，用于观察驻留曲线是否线性可控。
// 用法：dotnet run --project tools/Stress -c Release -- [页数=120] [--convert]

int pages = 120;
bool convert = false;
string? fontPath = null;

for (int ai = 0; ai < args.Length; ai++)
{
    if (args[ai] == "--convert") convert = true;
    else if (args[ai] == "--font" && ai + 1 < args.Length) fontPath = args[++ai];
    else if (int.TryParse(args[ai], out int n)) pages = n;
}

string root = Path.Combine(Path.GetTempPath(), "ofdnet_stress_" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(root);

var proc = Process.GetCurrentProcess();
long peak = 0;

void Sample(string stage)
{
    proc.Refresh();
    long ws = proc.WorkingSet64;
    if (ws > peak) peak = ws;
    Console.WriteLine($"[MEM {ws / 1024 / 1024,5} MB] {stage}");
}

try
{
    // 准备一张 PNG（8×8，全部页面共用）
    string png = Path.Combine(root, "p.png");
    using (var bmp = new SKBitmap(8, 8))
    using (var img = SKImage.FromBitmap(bmp))
    using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
    using (var fs = File.Create(png))
        data.SaveTo(fs);

    Ofd.Font.Font? font = fontPath != null ? Ofd.Font.Font.FromFile("stress", fontPath) : null;
    if (font != null) Console.WriteLine($"字体: {Path.GetFileName(fontPath)} ({new FileInfo(fontPath!).Length / 1024 / 1024} MB)");

    string ofd = Path.Combine(root, "stress.ofd");
    Sample("start");

    var sw = Stopwatch.StartNew();
    using (var doc = new OFDDoc(ofd))
    {
        for (int i = 1; i <= pages; i++)
        {
            // 每页一段固定高度文字（不可拆分 → 一页一段）
            // 固定高度 200mm 且不可拆分 → 一段独占一页（图片 40mm 可与本段同页）
            var paragraph = new Paragraph($"第 {i} 页 压力测试内容", 5);
            if (font != null) paragraph.SetDefaultFont(font, true);
            paragraph.SetHeight(200).SetIntegrity(true);
            doc.Add(paragraph);

            // 每 3 页插入一张图片
            if (i % 3 == 0)
                doc.Add(new Canvas(40, 40, new ImageDrawer(png)));

            if (i % 20 == 0) Sample($"built {i}/{pages} pages");
        }

        Sample("layout queued");
    }

    sw.Stop();
    Sample($"packed ({sw.ElapsedMilliseconds} ms)");

    using (var reader = new OFDReader(ofd))
    {
        int n = reader.GetNumberOfPages();
        Console.WriteLine($"pages={n}");
        if (n != pages) throw new Exception($"页数不符: 期望 {pages}，实际 {n}");
    }
    Sample("read back");

    if (convert)
    {
        string archived = Path.Combine(root, "stress-ofda.ofd");
        new OFDArchiveConverter().Convert(ofd, archived);
        using var reader = new OFDReader(archived);
        Console.WriteLine($"archived pages={reader.GetNumberOfPages()} docType={reader.GetOFDDir().GetOfd().GetDocType()}");
        Sample("converted");
    }

    Console.WriteLine($"STRESS-OK pages={pages} peak={peak / 1024 / 1024}MB file={new FileInfo(ofd).Length / 1024}KB");
    return 0;
}
catch (Exception ex)
{
    Console.WriteLine("STRESS-FAIL " + ex);
    return 1;
}
finally
{
    try
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
    catch
    {
        // ignore
    }
}

/// <summary>仅绘制图片的绘制器。</summary>
internal sealed class ImageDrawer : IDrawer
{
    private readonly string _path;

    public ImageDrawer(string path) => _path = path;

    public void Draw(DrawContext ctx) => ctx.DrawImage(_path, 0, 0, 40, 40);
}
