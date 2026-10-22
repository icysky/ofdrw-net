using Ofd.Font;
using Xunit;

namespace Ofd.Tests.Font;

/// <summary>随包子集字体（Assets/Noto）：存在性、可加载、体积与覆盖档位。</summary>
public class BundledFontsTests
{
    [Theory]
    [InlineData(BundledFontWeight.Medium, BundledFontTier.Gb2312)]
    [InlineData(BundledFontWeight.Medium, BundledFontTier.Gbk)]
    [InlineData(BundledFontWeight.Bold, BundledFontTier.Gb2312)]
    [InlineData(BundledFontWeight.Bold, BundledFontTier.Gbk)]
    public void Bundled_font_exists_and_is_reasonably_sized(BundledFontWeight weight, BundledFontTier tier)
    {
        string? path = BundledFonts.ResolvePath(weight, tier);

        Assert.NotNull(path);
        var info = new FileInfo(path!);
        Assert.True(info.Length > 1024 * 1024, $"字体过小: {info.Length} 字节");
        Assert.True(info.Length < 10 * 1024 * 1024, $"字体过大: {info.Length} 字节");
    }

    [Fact]
    public void Bgk_tier_loads_and_reports_font_file()
    {
        string? path = BundledFonts.ResolvePath(BundledFontWeight.Medium, BundledFontTier.Gbk);
        Assert.NotNull(path);

        var font = BundledFonts.Load(BundledFontWeight.Medium, BundledFontTier.Gbk);
        Assert.NotNull(font);
        Assert.Equal(path, font!.GetFontFile());
        Assert.False(string.IsNullOrEmpty(font.GetName()));
    }

    [Fact]
    public void Unknown_tier_path_is_null_when_file_missing()
    {
        // Cjk / CjkExt 未随包分发（体积大，按需生成），应返回 null 而不是抛异常
        Assert.Null(BundledFonts.ResolvePath(BundledFontWeight.Medium, BundledFontTier.CjkExt));
    }
}
