using Ofd.Reader.Tools;
using Xunit;

namespace Ofd.Tests.Reader;

/// <summary>JBIG2 解码：官方测试样本与损坏输入。</summary>
public class ImageUtilsTests
{
    [Fact]
    public void ReadJb2_decodes_sample_to_bitmap()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "TestData", "jbig2-example.jb2");
        Assert.True(File.Exists(path), $"缺少测试样本：{path}");

        using var stream = File.OpenRead(path);
        using var bitmap = ImageUtils.ReadJb2(stream);

        Assert.True(bitmap.Width > 0);
        Assert.True(bitmap.Height > 0);
        Assert.Equal(255, bitmap.GetPixel(0, 0).Alpha);
    }

    [Fact]
    public void ReadJb2_rejects_empty_input()
    {
        using var stream = new MemoryStream();

        Assert.Throws<InvalidDataException>(() => ImageUtils.ReadJb2(stream));
    }
}
