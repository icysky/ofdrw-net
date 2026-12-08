using System.IO.Compression;
using Ofd.Archive.Convert;
using Ofd.Core.BasicStructure.PageObj.Layer.Block;
using Ofd.Crypto;
using Ofd.Crypto.Decryptor;
using Ofd.Crypto.Encryptor;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Layout.Element.Canvas;
using Ofd.Reader;
using Ofd.Sign;
using Ofd.Sign.SignContainer;
using Ofd.Sign.Verify;
using Ofd.Sign.Verify.Container;
using Ofd.Tests.Sign;
using Ofd.Tool.Merge;
using SkiaSharp;

namespace Ofd.Tests.Integration.FeatureMatrix;

/// <summary>
/// 功能矩阵测试工作区：统一临时目录、文档构造、读回、签名/加密/归档/合并/删页助手。
/// </summary>
internal sealed class FeatureWorkspace : IDisposable
{
    public FeatureWorkspace()
    {
        Root = Path.Combine(Path.GetTempPath(), "ofd-matrix-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string PathOf(string name) => Path.Combine(Root, name);

    public string CreatePng(string name = "sample.png", int width = 8, int height = 8)
    {
        string path = PathOf(name);
        using var bitmap = new SKBitmap(width, height);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
        return path;
    }

    public string CreateTextFile(string name, string content)
    {
        string path = PathOf(name);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>生成含正文、模板、页眉页脚、图片与画布的流式文档。</summary>
    public string BuildFlowDocument(
        string name = "flow.ofd",
        bool includeHeaderFooter = true,
        bool includeTemplate = true,
        bool includeImage = true,
        bool includeCanvas = true)
    {
        string path = PathOf(name);
        var layout = PageLayout.A4();

        using var doc = new OFDDoc(path);
        if (includeHeaderFooter)
            doc.OnPage(new HeaderFooter(layout, "综合页眉", "综合页脚", includePageNumber: true));

        doc.Add(new Paragraph("正文第一段", 5));

        if (includeTemplate)
        {
            var data = new Dictionary<string, string> { ["no"] = "HT-001", ["party"] = "甲方" };
            foreach (var paragraph in TextTemplate.CreateParagraphs("合同：${no}\n甲方：${party}", data, fontSize: 4))
                doc.Add(paragraph);
        }

        if (includeImage) doc.Add(new Img(20, 20, CreatePng()));
        if (includeCanvas) doc.Add(new Canvas(50, 20, new Line(50, 20).SetBeginPoint(0, 0).SetEndPoint(20, 10)));

        // 触发分页，保证上述内容落到虚拟页。
        doc.Add(new Div(100, 200).SetClear(Clear.Both).SetIntegrity(true));
        return path;
    }

    /// <summary>生成多页流式文档，每页一段。</summary>
    public string BuildPagedDocument(string name, int pages, GenerationOptions? options = null)
    {
        string path = PathOf(name);
        using var doc = options == null ? new OFDDoc(path) : new OFDDoc(path, options);
        for (int i = 1; i <= pages; i++)
            doc.Add(new Paragraph($"第{i}页正文", 5).SetHeight(240));
        return path;
    }

    /// <summary>生成固定布局表格文档（续页重复表头）。</summary>
    public string BuildTableDocument(string name = "table.ofd", int rows = 30)
    {
        string path = PathOf(name);
        var table = new Table(45, 45)
            .SetRowHeight(20)
            .SetHeader("序号", "内容");

        for (int i = 1; i <= rows; i++) table.AddRow(i.ToString(), $"数据{i}");

        using var doc = new OFDDoc(path);
        foreach (var page in table.BuildPages(PageLayout.A4())) doc.AddVPage(page);
        return path;
    }

    public string Sign(string source, string name = "signed.ofd", long serial = 51)
    {
        var (priv, cert) = SignTestKit.NewSm2Cert(serial);
        string dest = PathOf(name);

        using var reader = new OFDReader(source);
        using var signer = new OFDSigner(reader, dest);
        signer.SetSignContainer(new GBT35275DSContainer(cert, priv)).ExeSign();
        return dest;
    }

    public void VerifySignature(string signed)
    {
        using var reader = new OFDReader(signed);
        using var validator = new OFDValidator(reader);
        validator.SetValidator(new GBT35275ValidateContainer());
        validator.ExeValidate();
    }

    public string Encrypt(string source, string name, string user, string password)
    {
        string dest = PathOf(name);
        using var encryptor = new OFDEncryptor(source, dest);
        encryptor.AddUser(new UserPasswordEncryptor(user, password));
        encryptor.Encrypt();
        return dest;
    }

    public string Decrypt(string source, string name, string user, string password)
    {
        string dest = PathOf(name);
        using var decryptor = new OFDDecryptor(source, dest);
        decryptor.AddUser(new UserPasswordDecryptor(user, password));
        decryptor.Decrypt();
        return dest;
    }

    public string Archive(string source, string name = "archived.ofd")
    {
        string dest = PathOf(name);
        new OFDArchiveConverter().Convert(source, dest);
        return dest;
    }

    public string Merge(string name, params string[] sources)
    {
        string dest = PathOf(name);
        using var merger = new OFDMerger(dest);
        foreach (string source in sources) merger.Add(source);
        return dest;
    }

    public string DeletePage(string source, string name, int index)
    {
        string dest = PathOf(name);
        using var deleter = new OFDPageDeleter(source, dest);
        deleter.Delete(index);
        return dest;
    }

    public static int PageCount(string path)
    {
        using var reader = new OFDReader(path);
        return reader.GetNumberOfPages();
    }

    public static List<string> ReadTexts(string path) =>
        ReadTextsByPage(path).SelectMany(page => page).ToList();

    public static List<List<string>> ReadTextsByPage(string path)
    {
        using var reader = new OFDReader(path);
        var result = new List<List<string>>();

        for (int i = 1; i <= reader.GetNumberOfPages(); i++)
        {
            var pageTexts = new List<string>();
            foreach (var item in PageContentWalker.Walk(reader, i))
            {
                if (item.Element is TextObject text)
                    pageTexts.AddRange(text.GetTextCodes().Select(code => code.GetContent() ?? string.Empty));
            }
            result.Add(pageTexts);
        }

        return result;
    }

    public static List<PathObject> ReadPaths(string path) =>
        ReadGraphics(path).Select(item => item.Element).OfType<PathObject>().ToList();

    public static List<ImageObject> ReadImages(string path) =>
        ReadGraphics(path).Select(item => item.Element).OfType<ImageObject>().ToList();

    public static List<PageGraphicItem> ReadGraphics(string path)
    {
        using var reader = new OFDReader(path);
        var result = new List<PageGraphicItem>();

        for (int i = 1; i <= reader.GetNumberOfPages(); i++)
            result.AddRange(PageContentWalker.Walk(reader, i));

        return result;
    }

    public static List<string> ZipEntryNames(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.Select(entry => entry.FullName).ToList();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
        }
        catch
        {
            // 忽略清理失败
        }
    }
}
