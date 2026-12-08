using Ofd.Conversion;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Reader;
using Ofd.Tests.Integration.FeatureMatrix;
using Xunit;

namespace Ofd.Tests.Conversion;

/// <summary>OFD→PNG/JPEG：尺寸、编码、JBIG2 与像素上限。</summary>
public class OfdToImageConverterTests : IDisposable
{
    private readonly FeatureWorkspace _workspace = new();
    private readonly OfdToImageConverter _converter = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void Render_page_produces_expected_pixel_size()
    {
        string input = _workspace.BuildFlowDocument("raster-flow.ofd");

        using var reader = new OFDReader(input);
        using var result = _converter.RenderPage(reader, 1);

        Assert.True(result.Bitmap.Width is >= 793 and <= 795);
        Assert.True(result.Bitmap.Height is >= 1122 and <= 1124);
        Assert.False(result.HasUnsupported);
    }

    [Fact]
    public void Convert_page_writes_png_and_jpeg()
    {
        string input = _workspace.BuildFlowDocument("raster-codec.ofd");
        string png = _workspace.PathOf("page.png");
        string jpeg = _workspace.PathOf("page.jpg");

        var pngResult = _converter.ConvertPage(input, 1, png);
        var jpegResult = _converter.ConvertPage(
            input,
            1,
            jpeg,
            imageOptions: new OfdToImageOptions { Format = OfdRasterFormat.Jpeg, JpegQuality = 80 });

        Assert.True(pngResult.IsSuccess);
        Assert.True(jpegResult.IsSuccess);

        byte[] pngBytes = File.ReadAllBytes(png);
        byte[] jpegBytes = File.ReadAllBytes(jpeg);

        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, pngBytes[..4]);
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, jpegBytes[..2]);
    }

    [Fact]
    public void Raster_rejects_page_over_pixel_budget()
    {
        string input = _workspace.BuildFlowDocument("raster-large.ofd");

        using var reader = new OFDReader(input);

        var exception = Assert.Throws<ConversionRejectedException>(() =>
            _converter.RenderPage(reader, 1, new OfdToImageOptions { MaxPixels = 100 }));

        Assert.Equal(ConversionDiagnosticCodes.RasterPageTooLarge, exception.Code);
    }

    [Fact]
    public void Raster_draws_filled_path()
    {
        string input = _workspace.PathOf("raster-fill.ofd");
        using (var doc = new OFDDoc(input))
        {
            doc.Add(new Div(100, 100).SetBackgroundColor(255, 0, 0).SetClear(Clear.Both).SetIntegrity(true));
        }

        using var reader = new OFDReader(input);
        using var result = _converter.RenderPage(reader, 1);

        bool foundRed = false;
        for (int y = 0; y < result.Bitmap.Height && !foundRed; y += 8)
        {
            for (int x = 0; x < result.Bitmap.Width; x += 8)
            {
                var pixel = result.Bitmap.GetPixel(x, y);
                if (pixel.Red > 200 && pixel.Green < 40 && pixel.Blue < 40)
                {
                    foundRed = true;
                    break;
                }
            }
        }

        Assert.True(foundRed);
    }

    [Fact]
    public void Raster_renders_jbig2_image()
    {
        string jbig2 = Path.Combine(AppContext.BaseDirectory, "TestData", "jbig2-example.jb2");
        Assert.True(File.Exists(jbig2), $"缺少测试样本：{jbig2}");

        string input = _workspace.PathOf("raster-jbig2.ofd");
        using (var doc = new OFDDoc(input))
        {
            doc.Add(new Img(20, 20, jbig2));
        }

        using var reader = new OFDReader(input);
        using var result = _converter.RenderPage(reader, 1);

        Assert.False(result.HasUnsupported);
        Assert.True(result.Bitmap.Width > 0);
        Assert.True(result.Bitmap.Height > 0);
    }
}
