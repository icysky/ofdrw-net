using System.IO.Compression;
using System.Text;
using Ofd.Archive.Check;
using Ofd.Archive.Check.Rule;
using Ofd.Archive.Convert;
using Ofd.Archive.Convert.Handler;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Reader;
using Xunit;

namespace Ofd.Tests.Archive;

/// <summary>OFD-A 转换器：DocType 转换、处理器管道、可达文件白名单（夹带排除）。</summary>
public class ArchiveConverterTests : IDisposable
{
    private readonly string _root;

    public ArchiveConverterTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ofdnet_conv_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }
        catch
        {
            // ignore
        }
    }

    private string BuildDoc(string name = "src.ofd")
    {
        string path = Path.Combine(_root, name);
        using var doc = new OFDDoc(path);
        doc.Add(new Paragraph("convert me", 4));
        return path;
    }

    private static Dictionary<string, byte[]> ReadEntries(string ofdPath)
    {
        var res = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var zip = ZipFile.OpenRead(ofdPath);
        foreach (var e in zip.Entries)
        {
            using var ms = new MemoryStream();
            using var s = e.Open();
            s.CopyTo(ms);
            res[e.FullName] = ms.ToArray();
        }
        return res;
    }

    [Fact]
    public void Convert_sets_doc_type_to_ofd_a()
    {
        string src = BuildDoc();
        string dst = Path.Combine(_root, "out.ofd");

        new OFDArchiveConverter().Convert(src, dst);

        Assert.True(File.Exists(dst));

        var entries = ReadEntries(dst);
        Assert.Contains("OFD.xml", entries.Keys);
        Assert.Contains("Doc_0/Document.xml", entries.Keys);

        string ofdXml = Encoding.UTF8.GetString(entries["OFD.xml"]);
        Assert.Contains("OFD-A", ofdXml);

        // 检查器不再报告 DocType 违规
        var violations = new OFDArchiveChecker().Check(dst);
        Assert.DoesNotContain(violations, v => v.GetRuleName() == DocTypeRule.RULE_NAME);
    }

    [Fact]
    public void Convert_preserves_page_content()
    {
        string src = BuildDoc("content.ofd");
        string dst = Path.Combine(_root, "content-out.ofd");

        new OFDArchiveConverter().Convert(src, dst);

        using var reader = new OFDReader(dst);
        var page = reader.GetPage(1);
        var texts = page.GetContent()!.GetLayers()
            .SelectMany(l => l.GetPageBlocks())
            .OfType<Ofd.Core.BasicStructure.PageObj.Layer.Block.TextObject>()
            .ToList();

        Assert.Contains(texts, t => t.GetTextCodes()[0].GetContent() == "convert me");
    }

    [Fact]
    public void Convert_excludes_unreferenced_files()
    {
        string src = BuildDoc("stray-src.ofd");

        // 向源包塞入未被引用的文件（模拟夹带）
        string tampered = Path.Combine(_root, "tampered.ofd");
        using (var srcZip = ZipFile.OpenRead(src))
        using (var dstStream = File.Create(tampered))
        using (var dstZip = new ZipArchive(dstStream, ZipArchiveMode.Create))
        {
            foreach (var e in srcZip.Entries)
            {
                var newEntry = dstZip.CreateEntry(e.FullName);
                using var input = e.Open();
                using var output = newEntry.Open();
                input.CopyTo(output);
            }

            var stray = dstZip.CreateEntry("stray.bin");
            using var strayStream = stray.Open();
            var payload = Encoding.UTF8.GetBytes("evil payload");
            strayStream.Write(payload, 0, payload.Length);
        }

        string dst = Path.Combine(_root, "clean.ofd");
        new OFDArchiveConverter().Convert(tampered, dst);

        var entries = ReadEntries(dst);
        Assert.DoesNotContain("stray.bin", entries.Keys);
        Assert.Contains("OFD.xml", entries.Keys);
        Assert.Contains("Doc_0/Document.xml", entries.Keys);
        Assert.Contains(entries.Keys, k => k.EndsWith("Content.xml"));
    }

    [Fact]
    public void Custom_pipeline_runs_only_given_handlers()
    {
        string src = BuildDoc("custom-src.ofd");
        string dst = Path.Combine(_root, "custom-out.ofd");

        // 空管道：不做任何转换
        new OFDArchiveConverter(new List<IArchiveHandler>()).Convert(src, dst);

        var entries = ReadEntries(dst);
        string ofdXml = Encoding.UTF8.GetString(entries["OFD.xml"]);
        Assert.DoesNotContain("OFD-A", ofdXml);
    }

    [Fact]
    public void Convert_validates_input_paths()
    {
        var converter = new OFDArchiveConverter();

        Assert.Throws<ArgumentException>(() =>
            converter.Convert(Path.Combine(_root, "nope.ofd"), Path.Combine(_root, "x.ofd")));
        Assert.Throws<ArgumentException>(() => converter.Convert(BuildDoc("v.ofd"), null!));
    }

    [Fact]
    public void Doc_type_handler_alone_is_idempotent()
    {
        string src = BuildDoc("idem.ofd");
        string first = Path.Combine(_root, "idem1.ofd");
        string second = Path.Combine(_root, "idem2.ofd");

        var pipeline = new List<IArchiveHandler> { new DocTypeHandler() };
        new OFDArchiveConverter(pipeline).Convert(src, first);
        new OFDArchiveConverter(pipeline).Convert(first, second);

        using var reader = new OFDReader(second);
        Assert.Equal("OFD-A", reader.GetOFDDir().GetOfd().GetDocType());
    }
}
