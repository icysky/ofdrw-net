using Ofd.Conversion;
using Ofd.Conversion.Pdf;
using Ofd.Conversion.Svg;
using Ofd.Reader;
using Ofd.Tests.Integration.FeatureMatrix;
using SkiaSharp;
using Xunit;

namespace Ofd.Tests.Conversion;

/// <summary>多页批量转换：页码选择、乱序/重复、命名模式、预检与覆盖策略。</summary>
public class BatchConversionTests : IDisposable
{
    private readonly FeatureWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void Svg_ConvertPages_keeps_order_and_duplicates()
    {
        string input = _workspace.BuildPagedDocument("batch-svg.ofd", 5);
        string dir = NewBatchDirectory();

        var results = new OfdToSvgConverter().ConvertPages(input, new[] { 3, 1, 1 }, dir);

        Assert.Equal(3, results.Count);
        Assert.Equal("page-1.svg", Path.GetFileName(results[0].OutputPath!));
        Assert.Equal("page-2.svg", Path.GetFileName(results[1].OutputPath!));
        Assert.Equal("page-3.svg", Path.GetFileName(results[2].OutputPath!));
        Assert.All(results, result => Assert.True(result.IsSuccess));

        using var reader = new OFDReader(input);
        var converter = new OfdToSvgConverter();
        Assert.Equal(converter.RenderPage(reader, 3).Svg, File.ReadAllText(results[0].OutputPath!));
        Assert.Equal(converter.RenderPage(reader, 1).Svg, File.ReadAllText(results[1].OutputPath!));
        Assert.Equal(results[1].OutputBytes, results[2].OutputBytes);
    }

    [Fact]
    public void Image_ConvertPages_writes_png_per_page_and_matches_single_page()
    {
        string input = _workspace.BuildPagedDocument("batch-img.ofd", 5);
        string dir = NewBatchDirectory();

        var results = new OfdToImageConverter().ConvertPages(input, new[] { 3, 1, 1 }, dir);

        Assert.Equal(3, results.Count);
        Assert.All(results, result =>
            Assert.EndsWith(".png", result.OutputPath!, StringComparison.OrdinalIgnoreCase));

        using var bitmap = SKBitmap.Decode(results[0].OutputPath!);
        Assert.True(bitmap.Width > 0 && bitmap.Height > 0);

        string single = _workspace.PathOf("batch-page3.png");
        Assert.True(new OfdToImageConverter().ConvertPage(input, 3, single).IsSuccess);
        Assert.Equal(File.ReadAllBytes(single), File.ReadAllBytes(results[0].OutputPath!));
    }

    [Fact]
    public void Image_ConvertPages_uses_jpeg_extension()
    {
        string input = _workspace.BuildPagedDocument("batch-jpeg.ofd", 3);
        string dir = NewBatchDirectory();

        var results = new OfdToImageConverter().ConvertPages(
            input,
            new[] { 2 },
            dir,
            imageOptions: new OfdToImageOptions { Format = OfdRasterFormat.Jpeg });

        Assert.Single(results);
        Assert.EndsWith(".jpg", results[0].OutputPath!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Pdf_ConvertPages_writes_one_multipage_pdf_in_requested_order()
    {
        string input = _workspace.BuildPagedDocument("batch-pdf.ofd", 5);
        string output = _workspace.PathOf("batch-pages.pdf");

        var result = new OfdToPdfConverter().ConvertPages(input, output, new[] { 3, 1 });

        Assert.True(result.IsSuccess);

        using var document = UglyToad.PdfPig.PdfDocument.Open(output);
        Assert.Equal(2, document.NumberOfPages);
        Assert.Contains("第3页正文", Text(document.GetPage(1)));
        Assert.Contains("第1页正文", Text(document.GetPage(2)));
    }

    [Fact]
    public void Empty_page_list_means_all_pages()
    {
        string input = _workspace.BuildPagedDocument("batch-all.ofd", 5);

        var svg = new OfdToSvgConverter().ConvertAll(input, NewBatchDirectory());
        var images = new OfdToImageConverter().ConvertPages(input, Array.Empty<int>(), NewBatchDirectory());
        var pdf = new OfdToPdfConverter().ConvertPages(input, _workspace.PathOf("batch-all.pdf"), null);

        Assert.Equal(5, svg.Count);
        Assert.Equal(5, images.Count);
        Assert.True(pdf.IsSuccess);

        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf.OutputPath!);
        Assert.Equal(5, document.NumberOfPages);
    }

    [Fact]
    public void Index_base_page_uses_page_numbers_in_filenames()
    {
        string input = _workspace.BuildPagedDocument("batch-bypage.ofd", 5);
        string dir = NewBatchDirectory();

        var results = new OfdToSvgConverter().ConvertPages(
            input,
            new[] { 2, 4 },
            dir,
            batchOptions: new BatchOutputOptions { FilenamePattern = "p-{0:D2}", IndexBase = BatchIndexBase.Page });

        Assert.Equal(new[] { "p-02.svg", "p-04.svg" }, results.Select(r => Path.GetFileName(r.OutputPath!)));
    }

    [Fact]
    public void Page_out_of_range_rejected_before_any_file_written()
    {
        string input = _workspace.BuildPagedDocument("batch-range.ofd", 3);
        string dir = NewBatchDirectory();

        var exception = Assert.Throws<ConversionRejectedException>(() =>
            new OfdToSvgConverter().ConvertPages(input, new[] { 1, 9 }, dir));

        Assert.Equal(ConversionDiagnosticCodes.PageOutOfRange, exception.Code);
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Theory]
    [InlineData("a/{0}")]
    [InlineData("{0}-{1}")]
    [InlineData("{{0}}")]
    [InlineData("")]
    public void Invalid_filename_pattern_rejected(string pattern)
    {
        string input = _workspace.BuildPagedDocument("batch-pattern.ofd", 3);
        string dir = NewBatchDirectory();

        var exception = Assert.Throws<ConversionRejectedException>(() =>
            new OfdToSvgConverter().ConvertPages(
                input,
                new[] { 1 },
                dir,
                batchOptions: new BatchOutputOptions { FilenamePattern = pattern }));

        Assert.Equal(ConversionDiagnosticCodes.BatchPatternInvalid, exception.Code);
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public void Duplicate_page_with_page_index_base_conflicts_before_writing()
    {
        string input = _workspace.BuildPagedDocument("batch-conflict.ofd", 3);
        string dir = NewBatchDirectory();

        var exception = Assert.Throws<ConversionRejectedException>(() =>
            new OfdToImageConverter().ConvertPages(
                input,
                new[] { 2, 2 },
                dir,
                batchOptions: new BatchOutputOptions { IndexBase = BatchIndexBase.Page }));

        Assert.Equal(ConversionDiagnosticCodes.BatchOutputConflict, exception.Code);
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public void Missing_output_directory_rejected()
    {
        string input = _workspace.BuildPagedDocument("batch-dir.ofd", 3);

        var exception = Assert.Throws<ConversionRejectedException>(() =>
            new OfdToSvgConverter().ConvertPages(input, new[] { 1 }, _workspace.PathOf("no-such-dir")));

        Assert.Equal(ConversionDiagnosticCodes.OutputDirectoryMissing, exception.Code);
    }

    [Fact]
    public void Overwrite_policy_is_enforced_for_every_batch_file()
    {
        string input = _workspace.BuildPagedDocument("batch-overwrite.ofd", 3);
        string dir = NewBatchDirectory();
        var converter = new OfdToSvgConverter();

        Assert.True(converter.ConvertPages(input, new[] { 1, 2 }, dir).All(r => r.IsSuccess));

        var exception = Assert.Throws<ConversionRejectedException>(() =>
            converter.ConvertPages(input, new[] { 1, 2 }, dir));

        Assert.Equal(ConversionDiagnosticCodes.OutputExists, exception.Code);

        var overwritten = converter.ConvertPages(
            input,
            new[] { 1, 2 },
            dir,
            options: new ConversionOptions { Overwrite = true });

        Assert.True(overwritten.All(r => r.IsSuccess));
    }

    private string NewBatchDirectory()
    {
        string dir = _workspace.PathOf("batch-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string Text(UglyToad.PdfPig.Content.Page page) =>
        System.Text.RegularExpressions.Regex.Replace(page.Text, @"\s+", string.Empty);
}
