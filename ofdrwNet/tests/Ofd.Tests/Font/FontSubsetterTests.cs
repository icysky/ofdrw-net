using System.IO.Compression;
using Ofd.Font;
using Ofd.Font.Subset;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Reader;
using SkiaSharp;
using Xunit;

namespace Ofd.Tests.Font;

/// <summary>纯 C# 字体子集化与 OFD 包级替换。</summary>
public class FontSubsetterTests
{
    private const string SampleText = "通讯费发票 2026-11-16 ABCabc ￥150.00 北京示例科技";

    [Fact]
    public void TrueType_subset_keeps_glyphs_and_reduces_size()
    {
        string? source = BuiltinFonts.NotoSerifPath();
        Assert.NotNull(source);

        string output = TempPath(".ttf");
        try
        {
            FontSubsetResult result = FontSubsetter.SubsetToFile(source, SampleText, output);

            Assert.Empty(result.MissingCodePoints);
            Assert.True(result.SubsetSize < result.OriginalSize);
            Assert.True(result.UsedGlyphCount > 1);

            using SKTypeface? typeface = SKTypeface.FromFile(output);
            Assert.NotNull(typeface);
            using var font = new SKFont(typeface, 12);
            foreach (char ch in SampleText)
            {
                if (ch == ' ')
                {
                    continue;
                }

                Assert.NotEqual(0, font.GetGlyphs(ch.ToString())[0]);
            }
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Fact]
    public void Missing_code_point_is_reported_without_failing()
    {
        string? source = BuiltinFonts.NotoSerifPath();
        Assert.NotNull(source);

        byte[] fontData = File.ReadAllBytes(source);
        FontSubsetResult result = FontSubsetter.Subset(fontData, "A\U0010FFFD");

        Assert.Contains(0x10FFFD, result.MissingCodePoints);
        Assert.True(result.SubsetSize < result.OriginalSize);
    }

    [Fact]
    public void FangSong_subset_if_available()
    {
        string? source = BuiltinFonts.FangSongPath;
        if (source is null)
        {
            return;
        }

        FontSubsetResult result = FontSubsetter.Subset(File.ReadAllBytes(source), SampleText);
        Assert.Empty(result.MissingCodePoints);
        Assert.True(result.SubsetSize < result.OriginalSize);
    }

    [Fact]
    public void Signed_ofd_is_rejected()
    {
        string source = TempPath(".ofd");
        string output = TempPath(".ofd");
        try
        {
            using (var zip = ZipFile.Open(source, ZipArchiveMode.Create))
            {
                using var stream = zip.CreateEntry("Doc_0/Signs/Signs.xml").Open();
                using var writer = new StreamWriter(stream);
                writer.Write("<Signs/>");
            }

            Assert.Throws<NotSupportedException>(() =>
                OfdFontSubsetter.SubsetFile(source, output));
        }
        finally
        {
            File.Delete(source);
            File.Delete(output);
        }
    }

    [Fact]
    public void Ofd_font_subsetter_replaces_embedded_font()
    {
        string? fontPath = BuiltinFonts.NotoSerifPath();
        Assert.NotNull(fontPath);

        string sourceOfd = TempPath(".ofd");
        string subsetOfd = TempPath(".ofd");
        try
        {
            var embeddedFont = Ofd.Font.Font.FromFile("Noto Serif SC", fontPath);
            using (var doc = new OFDDoc(sourceOfd))
            {
                doc.Add(new Paragraph(SampleText, 5).SetDefaultFont(embeddedFont, true));
            }

            long originalSize = new FileInfo(sourceOfd).Length;
            OfdFontSubsetResult result = OfdFontSubsetter.SubsetFile(sourceOfd, subsetOfd);

            Assert.Equal(1, result.FontCount);
            Assert.True(result.SubsetSize < originalSize);

            using (var reader = new OFDReader(subsetOfd))
            {
                Assert.NotNull(reader.GetPage(1));
            }

            using var zip = ZipFile.OpenRead(subsetOfd);
            ZipArchiveEntry? fontEntry = zip.Entries.FirstOrDefault(e =>
                e.FullName.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(fontEntry);
            Assert.True(fontEntry.Length < new FileInfo(fontPath).Length);
        }
        finally
        {
            File.Delete(sourceOfd);
            File.Delete(subsetOfd);
        }
    }

    [Fact]
    public void Ofd_font_subsetter_works_in_memory()
    {
        string? fontPath = BuiltinFonts.NotoSerifPath();
        Assert.NotNull(fontPath);

        string sourceOfd = TempPath(".ofd");
        string subsetOfd = TempPath(".ofd");
        try
        {
            var embeddedFont = Ofd.Font.Font.FromFile("Noto Serif SC", fontPath);
            using (var doc = new OFDDoc(sourceOfd))
            {
                doc.Add(new Paragraph(SampleText, 5).SetDefaultFont(embeddedFont, true));
            }

            byte[] original = File.ReadAllBytes(sourceOfd);
            byte[] subset = OfdFontSubsetter.Subset(original);
            File.WriteAllBytes(subsetOfd, subset);

            Assert.True(subset.Length < original.Length);
            using (var reader = new OFDReader(subsetOfd))
            {
                Assert.NotNull(reader.GetPage(1));
            }

            using var zip = ZipFile.OpenRead(subsetOfd);
            ZipArchiveEntry? fontEntry = zip.Entries.FirstOrDefault(e =>
                e.FullName.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(fontEntry);
            Assert.True(fontEntry.Length < new FileInfo(fontPath).Length);
        }
        finally
        {
            File.Delete(sourceOfd);
            File.Delete(subsetOfd);
        }
    }

    [Fact]
    public void OFDDoc_enable_font_subsetting_is_opt_in()
    {
        string? fontPath = BuiltinFonts.NotoSerifPath();
        Assert.NotNull(fontPath);

        string output = TempPath(".ofd");
        try
        {
            var embeddedFont = Ofd.Font.Font.FromFile("Noto Serif SC", fontPath);
            using (var doc = new OFDDoc(output))
            {
                doc.EnableFontSubsetting();
                doc.Add(new Paragraph(SampleText, 5).SetDefaultFont(embeddedFont, true));
            }

            using var zip = ZipFile.OpenRead(output);
            ZipArchiveEntry? fontEntry = zip.Entries.FirstOrDefault(e =>
                e.FullName.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(fontEntry);
            Assert.True(fontEntry.Length < new FileInfo(fontPath).Length);
        }
        finally
        {
            File.Delete(output);
        }
    }

    private static string TempPath(string extension)
        => Path.Combine(Path.GetTempPath(), $"ofd-subset-{Guid.NewGuid():N}{extension}");
}
