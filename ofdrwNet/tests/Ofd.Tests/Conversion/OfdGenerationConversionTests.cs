using Ofd.Conversion;
using Ofd.Tests.Integration.FeatureMatrix;
using Xunit;

namespace Ofd.Tests.Conversion;

/// <summary>纯文本/图片→OFD：读回、JBIG2 输入与拒绝路径。</summary>
public class OfdGenerationConversionTests : IDisposable
{
    private readonly FeatureWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void Text_converts_to_readable_ofd()
    {
        string input = _workspace.CreateTextFile("input.txt", "第一行\n第二行");
        string output = _workspace.PathOf("text.ofd");

        var result = new TextToOfdConverter().Convert(input, output);

        Assert.True(result.IsSuccess);
        Assert.True(result.OutputBytes > 0);
        Assert.Equal(1, FeatureWorkspace.PageCount(output));

        var texts = FeatureWorkspace.ReadTexts(output);
        Assert.Contains(texts, text => text.Contains("第一行"));
        Assert.Contains(texts, text => text.Contains("第二行"));
    }

    [Fact]
    public void Text_rejects_empty_and_invalid_utf8()
    {
        string empty = _workspace.CreateTextFile("empty.txt", "");
        var emptyError = Assert.Throws<ConversionRejectedException>(() =>
            new TextToOfdConverter().Convert(empty, _workspace.PathOf("empty.ofd")));
        Assert.Equal(ConversionDiagnosticCodes.TextEmpty, emptyError.Code);

        string invalid = _workspace.PathOf("invalid.txt");
        File.WriteAllBytes(invalid, new byte[] { 0xFF, 0xFE, 0x00 });
        var encodingError = Assert.Throws<ConversionRejectedException>(() =>
            new TextToOfdConverter().Convert(invalid, _workspace.PathOf("invalid.ofd")));
        Assert.Equal(ConversionDiagnosticCodes.TextInvalidEncoding, encodingError.Code);
    }

    [Fact]
    public void Png_converts_to_single_page_ofd()
    {
        string input = _workspace.CreatePng("input.png", 32, 16);
        string output = _workspace.PathOf("image.ofd");

        var result = new ImageToOfdConverter().Convert(input, output);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, FeatureWorkspace.PageCount(output));
        Assert.Single(FeatureWorkspace.ReadImages(output));
    }

    [Fact]
    public void Jbig2_converts_to_single_page_ofd()
    {
        string input = Path.Combine(AppContext.BaseDirectory, "TestData", "jbig2-example.jb2");
        Assert.True(File.Exists(input), $"缺少测试样本：{input}");

        string output = _workspace.PathOf("jbig2.ofd");
        var result = new ImageToOfdConverter().Convert(input, output);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, FeatureWorkspace.PageCount(output));
        Assert.Single(FeatureWorkspace.ReadImages(output));
    }

    [Fact]
    public void Image_rejects_empty_and_unknown_format()
    {
        string empty = _workspace.CreateTextFile("empty.bin", "");
        var emptyError = Assert.Throws<ConversionRejectedException>(() =>
            new ImageToOfdConverter().Convert(empty, _workspace.PathOf("empty.ofd")));
        Assert.Equal(ConversionDiagnosticCodes.ImageEmpty, emptyError.Code);

        string unknown = _workspace.CreateTextFile("unknown.bin", "not an image");
        var decodeError = Assert.Throws<ConversionRejectedException>(() =>
            new ImageToOfdConverter().Convert(unknown, _workspace.PathOf("unknown.ofd")));
        Assert.Equal(ConversionDiagnosticCodes.ImageDecodeFailed, decodeError.Code);
    }
}
