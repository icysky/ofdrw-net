using Ofd.Conversion;
using Ofd.Conversion.Pdf;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Reader;
using Ofd.Tests.Integration.FeatureMatrix;
using SkiaSharp;
using Xunit;

namespace Ofd.Tests.Conversion;

/// <summary>PDF→OFD：页数/页面尺寸、文字与路径导入、真实样本与拒绝路径。</summary>
public class PdfImportConversionTests : IDisposable
{
    private readonly FeatureWorkspace _workspace = new();
    private readonly PdfToOfdConverter _converter = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void Convert_roundtrips_generated_ofd_through_pdf()
    {
        string source = _workspace.BuildFlowDocument("import-roundtrip.ofd");
        string pdf = _workspace.PathOf("import-roundtrip.pdf");
        Assert.True(new OfdToPdfConverter().Convert(source, pdf).IsSuccess);

        string imported = _workspace.PathOf("import-roundtrip-back.ofd");
        var result = _converter.Convert(pdf, imported);

        Assert.True(result.IsSuccess);
        Assert.True(result.OutputBytes > 0);

        using var reader = new OFDReader(imported);
        Assert.Equal(FeatureWorkspace.PageCount(source), reader.GetNumberOfPages());

        var size = reader.GetPageSize(1);
        Assert.InRange(size.Width, 209d, 211d);
        Assert.InRange(size.Height, 296d, 298d);

        string text = string.Concat(FeatureWorkspace.ReadTexts(imported));
        Assert.Contains("正文第一段", text);
        Assert.Contains("综合页眉", text);
    }

    [Fact]
    public void Convert_imports_paths_from_generated_ofd()
    {
        string source = _workspace.PathOf("import-path.ofd");
        using (var doc = new OFDDoc(source))
        {
            doc.Add(new Div(100, 100)
                .SetBackgroundColor(255, 0, 0)
                .SetClear(Clear.Both)
                .SetIntegrity(true));
        }

        string pdf = _workspace.PathOf("import-path.pdf");
        Assert.True(new OfdToPdfConverter().Convert(source, pdf).IsSuccess);

        string output = _workspace.PathOf("import-path-back.ofd");
        var result = _converter.Convert(pdf, output);

        Assert.True(result.IsSuccess);
        Assert.NotEmpty(FeatureWorkspace.ReadPaths(output));
    }

    [Fact]
    public void Convert_real_pdf_keeps_page_and_text()
    {
        string input = Path.Combine(AppContext.BaseDirectory, "TestData", "pdf", "helloworld.pdf");
        Assert.True(File.Exists(input), $"缺少测试样本：{input}");

        string output = _workspace.PathOf("hello.ofd");
        var result = _converter.Convert(input, output);

        Assert.True(result.IsSuccess);

        using var reader = new OFDReader(output);
        Assert.Equal(1, reader.GetNumberOfPages());

        string text = string.Concat(FeatureWorkspace.ReadTexts(output));
        Assert.Contains("OFD Reader", text);
    }

    [Fact]
    public void Convert_real_pdf_with_paths_emits_path_objects()
    {
        string input = Path.Combine(AppContext.BaseDirectory, "TestData", "pdf", "path_unstd.pdf");
        Assert.True(File.Exists(input), $"缺少测试样本：{input}");

        string output = _workspace.PathOf("paths.ofd");
        var result = _converter.Convert(input, output);

        Assert.True(result.IsSuccess);
        Assert.NotEmpty(FeatureWorkspace.ReadPaths(output));
    }

    [Fact]
    public void Convert_real_pdf_with_chinese_text()
    {
        string input = Path.Combine(AppContext.BaseDirectory, "TestData", "pdf", "chineseDir.pdf");
        Assert.True(File.Exists(input), $"缺少测试样本：{input}");

        string output = _workspace.PathOf("chinese.ofd");
        var result = _converter.Convert(input, output);

        Assert.True(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == ConversionDiagnosticCodes.PdfImportFontSubstituted);
    }

    [Fact]
    public void Convert_keeps_text_position_of_source_document()
    {
        string source = _workspace.BuildPagedDocument("import-position.ofd", 1);
        string pdf = _workspace.PathOf("import-position.pdf");
        Assert.True(new OfdToPdfConverter().Convert(source, pdf).IsSuccess);

        string output = _workspace.PathOf("import-position-back.ofd");
        Assert.True(_converter.Convert(pdf, output).IsSuccess);

        var (sourceX, sourceY) = ReadFirstTextOrigin(source);
        var (importedX, importedY) = ReadFirstTextOrigin(output);

        Assert.InRange(Math.Abs(importedX - sourceX), 0d, 0.5d);
        Assert.InRange(Math.Abs(importedY - sourceY), 0d, 0.5d);
    }

    [Fact]
    public void Convert_imports_image_from_pdf()
    {
        string png = _workspace.CreatePng("import-image.png", 32, 32);
        string pdf = _workspace.PathOf("import-image.pdf");
        CreatePdfWithImage(pdf, png, 50d, 60d, 40d, 30d);

        string output = _workspace.PathOf("import-image.ofd");
        var result = _converter.Convert(pdf, output);

        Assert.True(result.IsSuccess);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == ConversionDiagnosticCodes.PdfImportImageFailed);

        var images = FeatureWorkspace.ReadImages(output);
        Assert.Single(images);

        var boundary = images[0].GetBoundary();
        Assert.NotNull(boundary);
        Assert.Equal(1d, boundary!.Width, 3);
        Assert.Equal(1d, boundary.Height, 3);
    }

    [Fact]
    public void Converted_page_renders_with_ink()
    {
        string input = Path.Combine(AppContext.BaseDirectory, "TestData", "pdf", "helloworld.pdf");
        string output = _workspace.PathOf("render.ofd");
        Assert.True(_converter.Convert(input, output).IsSuccess);

        using var reader = new OFDReader(output);
        using var page = new OfdToImageConverter().RenderPage(
            reader,
            1,
            new OfdToImageOptions { Dpi = 96d });

        int ink = 0;
        for (int y = 0; y < page.Bitmap.Height; y += 4)
        {
            for (int x = 0; x < page.Bitmap.Width; x += 4)
            {
                var pixel = page.Bitmap.GetPixel(x, y);
                if (pixel.Red < 200 || pixel.Green < 200 || pixel.Blue < 200) ink++;
            }
        }

        Assert.True(ink > 0, "导入后的页面渲染应为非空白");
    }

    private static (double X, double Y) ReadFirstTextOrigin(string ofdPath)
    {
        using var reader = new OFDReader(ofdPath);

        foreach (var item in PageContentWalker.Walk(reader, 1))
        {
            if (item.Element is not Ofd.Core.BasicStructure.PageObj.Layer.Block.TextObject text) continue;

            foreach (var code in text.GetTextCodes())
            {
                if (!string.IsNullOrEmpty(code.GetContent())) return (code.GetX() ?? 0d, code.GetY() ?? 0d);
            }
        }

        return (0d, 0d);
    }

    private static void CreatePdfWithImage(
        string path,
        string pngPath,
        double x,
        double y,
        double width,
        double height)
    {
        using var document = new PdfSharp.Pdf.PdfDocument();
        var page = document.AddPage();
        page.Width = PdfSharp.Drawing.XUnit.FromMillimeter(210d);
        page.Height = PdfSharp.Drawing.XUnit.FromMillimeter(297d);

        using (var graphics = PdfSharp.Drawing.XGraphics.FromPdfPage(page))
        using (var stream = File.OpenRead(pngPath))
        using (var image = PdfSharp.Drawing.XImage.FromStream(stream))
        {
            graphics.DrawImage(image, x, y, width, height);
        }

        document.Save(path);
    }

    [Fact]
    public void Convert_replays_transformations_like_pdfpig()
    {
        string pdf = _workspace.PathOf("transform.pdf");
        CreatePdfWithTransformedRects(pdf);

        List<UglyToad.PdfPig.Core.PdfRectangle> expected;
        using (var document = UglyToad.PdfPig.PdfDocument.Open(pdf))
        {
            var page = document.GetPage(1);
            expected = page.Paths
                .Where(p => !p.IsClipping)
                .Select(p => p.GetBoundingRectangle())
                .Where(r => r.HasValue)
                .Select(r => r!.Value)
                .ToList();
        }

        Assert.NotEmpty(expected);

        string output = _workspace.PathOf("transform.ofd");
        Assert.True(_converter.Convert(pdf, output).IsSuccess);

        var paths = FeatureWorkspace.ReadPaths(output);
        Assert.Equal(expected.Count, paths.Count);

        const double mmPerPoint = 25.4d / 72d;
        const double pageHeightPt = 297d / mmPerPoint;

        for (int i = 0; i < expected.Count; i++)
        {
            var box = paths[i].GetBoundary();
            Assert.NotNull(box);

            var data = paths[i].GetAbbreviatedDataText();
            Assert.False(string.IsNullOrWhiteSpace(data));

            var (minX, minY, maxX, maxY) = BoundsOf(data!);

            // OFD 毫米 + y 向下 → PDF 点 + y 向上
            double left = minX / mmPerPoint;
            double right = maxX / mmPerPoint;
            double top = pageHeightPt - minY / mmPerPoint;
            double bottom = pageHeightPt - maxY / mmPerPoint;

            Assert.InRange(Math.Abs(left - expected[i].Left), 0d, 1d);
            Assert.InRange(Math.Abs(right - expected[i].Right), 0d, 1d);
            Assert.InRange(Math.Abs(top - expected[i].Top), 0d, 1d);
            Assert.InRange(Math.Abs(bottom - expected[i].Bottom), 0d, 1d);
        }
    }

    private static (double MinX, double MinY, double MaxX, double MaxY) BoundsOf(string abbreviatedData)
    {
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;

        string[] parts = abbreviatedData
            .Replace("\r", " ")
            .Replace("\n", " ")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var values = new List<double>();
        foreach (string part in parts)
        {
            if (double.TryParse(part, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double value))
            {
                values.Add(value);
                continue;
            }

            for (int i = 0; i + 1 < values.Count; i += 2)
            {
                minX = Math.Min(minX, values[i]);
                maxX = Math.Max(maxX, values[i]);
                minY = Math.Min(minY, values[i + 1]);
                maxY = Math.Max(maxY, values[i + 1]);
            }

            values.Clear();
        }

        return (minX, minY, maxX, maxY);
    }

    private static void CreatePdfWithTransformedRects(string path)
    {
        using var document = new PdfSharp.Pdf.PdfDocument();
        var page = document.AddPage();
        page.Width = PdfSharp.Drawing.XUnit.FromMillimeter(210d);
        page.Height = PdfSharp.Drawing.XUnit.FromMillimeter(297d);

        using var graphics = PdfSharp.Drawing.XGraphics.FromPdfPage(page);

        graphics.DrawRectangle(PdfSharp.Drawing.XBrushes.Red, 20d, 20d, 30d, 20d);

        graphics.Save();
        graphics.TranslateTransform(60d, 80d);
        graphics.ScaleTransform(1.5d, 1.5d);
        graphics.DrawRectangle(PdfSharp.Drawing.XBrushes.Blue, 20d, 20d, 30d, 20d);
        graphics.Restore();

        document.Save(path);
    }

    [Theory]
    [InlineData("ABCDEF+SimSun", "SimSun")]
    [InlineData("Arial-BoldMT", "Arial")]
    [InlineData("TimesNewRomanPSMT", "Times New Roman")]
    [InlineData("Helvetica", "Helvetica")]
    [InlineData("SimHei", "SimHei")]
    [InlineData("GOJNNE+FangSong_GB2312", "FangSong")]
    public void Resolve_family_strips_subset_prefix_and_style(string pdfFontName, string expected)
    {
        Assert.Equal(expected, PdfOfdImporter.ResolveFamily(pdfFontName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("SomeUnknownFont")]
    public void Resolve_family_falls_back_to_default(string? pdfFontName)
    {
        string family = PdfOfdImporter.ResolveFamily(pdfFontName);
        Assert.False(string.IsNullOrWhiteSpace(family));
    }

    [Fact]
    public void Convert_applies_clipping_to_paths()
    {
        string pdf = _workspace.PathOf("clip-path.pdf");
        CreatePdfWithClippedRectangle(pdf);

        string output = _workspace.PathOf("clip-path.ofd");
        var result = _converter.Convert(pdf, output);

        Assert.True(result.IsSuccess);

        var paths = FeatureWorkspace.ReadPaths(output);
        Assert.Single(paths);
        Assert.NotEmpty(paths[0].GetClips().GetClips());

        using var reader = new OFDReader(output);
        using var page = new OfdToImageConverter().RenderPage(reader, 1, new OfdToImageOptions { Dpi = 96 });

        // 裁剪区 20~40pt（≈7.1~14.1mm，96dpi 下 ≈27~53px），大矩形 20~120pt（≈27~160px）
        AssertRed(page.Bitmap, 40, 40);
        AssertWhite(page.Bitmap, 80, 80);
    }

    [Fact]
    public void Convert_applies_clipping_to_images()
    {
        string png = _workspace.CreatePng("clip-image.png", 16, 16);
        string pdf = _workspace.PathOf("clip-image.pdf");
        CreatePdfWithClippedImage(pdf, png);

        string output = _workspace.PathOf("clip-image.ofd");
        var result = _converter.Convert(pdf, output);

        Assert.True(result.IsSuccess);

        var images = FeatureWorkspace.ReadImages(output);
        Assert.Single(images);
        Assert.NotEmpty(images[0].GetClips().GetClips());
    }

    private static void AssertRed(SKBitmap bitmap, int x, int y)
    {
        var pixel = bitmap.GetPixel(x, y);
        Assert.True(pixel.Red > 180 && pixel.Green < 90 && pixel.Blue < 90,
            $"({x},{y}) 期望红色，实际 {pixel}");
    }

    private static void AssertWhite(SKBitmap bitmap, int x, int y)
    {
        var pixel = bitmap.GetPixel(x, y);
        Assert.True(pixel.Red > 240 && pixel.Green > 240 && pixel.Blue > 240,
            $"({x},{y}) 期望白色，实际 {pixel}");
    }

    private static void CreatePdfWithClippedRectangle(string path)
    {
        using var document = new PdfSharp.Pdf.PdfDocument();
        var page = document.AddPage();
        page.Width = PdfSharp.Drawing.XUnit.FromMillimeter(210d);
        page.Height = PdfSharp.Drawing.XUnit.FromMillimeter(297d);

        using var graphics = PdfSharp.Drawing.XGraphics.FromPdfPage(page);

        graphics.Save();
        graphics.IntersectClip(new PdfSharp.Drawing.XRect(20d, 20d, 20d, 20d));
        graphics.DrawRectangle(PdfSharp.Drawing.XBrushes.Red, 20d, 20d, 100d, 100d);
        graphics.Restore();

        document.Save(path);
    }

    private static void CreatePdfWithClippedImage(string path, string pngPath)
    {
        using var document = new PdfSharp.Pdf.PdfDocument();
        var page = document.AddPage();
        page.Width = PdfSharp.Drawing.XUnit.FromMillimeter(210d);
        page.Height = PdfSharp.Drawing.XUnit.FromMillimeter(297d);

        using var graphics = PdfSharp.Drawing.XGraphics.FromPdfPage(page);
        using var stream = File.OpenRead(pngPath);
        using var image = PdfSharp.Drawing.XImage.FromStream(stream);

        graphics.Save();
        graphics.IntersectClip(new PdfSharp.Drawing.XRect(20d, 20d, 20d, 20d));
        graphics.DrawImage(image, 20d, 20d, 100d, 100d);
        graphics.Restore();

        document.Save(path);
    }

    [Fact]
    public void Convert_rejects_document_over_page_limit()
    {
        string input = _workspace.BuildPagedDocument("import-limit.pdf-source.ofd", 2);
        string pdf = _workspace.PathOf("import-limit.pdf");
        Assert.True(new OfdToPdfConverter().Convert(input, pdf).IsSuccess);

        string output = _workspace.PathOf("import-limit.ofd");
        var exception = Assert.Throws<ConversionRejectedException>(() =>
            _converter.Convert(pdf, output, new ConversionOptions { MaxPages = 1 }));

        Assert.Equal(ConversionDiagnosticCodes.PageLimitExceeded, exception.Code);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Convert_rejects_missing_input()
    {
        string exception = Assert.Throws<ConversionRejectedException>(() =>
            _converter.Convert(_workspace.PathOf("missing.pdf"), _workspace.PathOf("out.ofd"))).Code;

        Assert.Equal(ConversionDiagnosticCodes.InputNotFound, exception);
    }

    [Fact]
    public void Convert_rejects_existing_output_without_overwrite()
    {
        string input = _workspace.BuildFlowDocument("import-overwrite.ofd");
        string pdf = _workspace.PathOf("import-overwrite.pdf");
        Assert.True(new OfdToPdfConverter().Convert(input, pdf).IsSuccess);

        string output = _workspace.PathOf("import-overwrite-out.ofd");
        Assert.True(_converter.Convert(pdf, output).IsSuccess);

        var exception = Assert.Throws<ConversionRejectedException>(() => _converter.Convert(pdf, output));
        Assert.Equal(ConversionDiagnosticCodes.OutputExists, exception.Code);
    }
}
