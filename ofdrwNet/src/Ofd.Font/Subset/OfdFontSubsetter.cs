using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Ofd.Font.Subset;

/// <summary>OFD 包字体子集化结果。</summary>
public sealed class OfdFontSubsetResult
{
    /// <summary>实际处理的字体数量。</summary>
    public required int FontCount { get; init; }

    /// <summary>处理后保留的字体文件路径。</summary>
    public required IReadOnlyList<string> Fonts { get; init; }

    /// <summary>输入 OFD 字节数。</summary>
    public required long OriginalSize { get; init; }

    /// <summary>输出 OFD 字节数。</summary>
    public required long SubsetSize { get; init; }
}

/// <summary>
/// OFD 包级字体子集化：扫描页面中的文本，按字体资源分组，替换包内字体文件。
/// <para>
/// 只处理未签名、未加密的 OFD；签名/加密文档修改字体后会导致签名失效，因此直接拒绝。
/// </para>
/// </summary>
public static class OfdFontSubsetter
{
    private static readonly Regex SignedEntryPattern = new(
        @"^Doc_\d+/(Signs/|Signatures\.xml$|Encrypt\.xml$|Encrypt/)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DocPrefixPattern = new(
        @"^(Doc_\d+)/",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>在内存中对 OFD 字节做字体子集化，不产生磁盘临时文件。</summary>
    public static byte[] Subset(byte[] input, FontSubsetOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        using var inputStream = new MemoryStream(input, writable: false);
        using var outputStream = new MemoryStream(Math.Max(input.Length / 8, 4096));
        SubsetCore(inputStream, outputStream, input.Length, options ?? new FontSubsetOptions());
        return outputStream.ToArray();
    }

    /// <summary>对 OFD 文件做字体子集化，写入目标文件。</summary>
    public static OfdFontSubsetResult SubsetFile(
        string inputPath,
        string outputPath,
        FontSubsetOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        string fullInput = Path.GetFullPath(inputPath);
        string fullOutput = Path.GetFullPath(outputPath);
        string? outputDirectory = Path.GetDirectoryName(fullOutput);
        if (!string.IsNullOrEmpty(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        string tempPath = fullOutput + ".subset-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            OfdFontSubsetResult result;
            using (var inputStream = File.OpenRead(fullInput))
            using (var outputStream = File.Create(tempPath))
            {
                result = SubsetCore(
                    inputStream,
                    outputStream,
                    inputStream.Length,
                    options ?? new FontSubsetOptions());
            }

            File.Move(tempPath, fullOutput, overwrite: true);
            return result;
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    /// <summary>原地子集化 OFD 文件。</summary>
    public static OfdFontSubsetResult SubsetInPlace(
        string path,
        FontSubsetOptions? options = null)
        => SubsetFile(path, path, options);

    private static OfdFontSubsetResult SubsetCore(
        Stream inputStream,
        Stream outputStream,
        long originalSize,
        FontSubsetOptions options)
    {
        using var input = new ZipArchive(inputStream, ZipArchiveMode.Read, leaveOpen: true);
        if (input.Entries.Any(entry => SignedEntryPattern.IsMatch(entry.FullName)))
        {
            throw new NotSupportedException("签名或加密的 OFD 不支持字体子集化。");
        }

        var xmlDocuments = new Dictionary<string, XDocument>(StringComparer.Ordinal);
        foreach (var entry in input.Entries.Where(e =>
                     e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = entry.Open();
            xmlDocuments[entry.FullName] = XDocument.Load(stream, LoadOptions.None);
        }

        var textByFontPath = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
        foreach (string docPrefix in FindDocumentPrefixes(input.Entries))
        {
            var fontMaps = new Dictionary<string, string>(StringComparer.Ordinal);
            CollectFontMappings(xmlDocuments, docPrefix, "PublicRes.xml", fontMaps);
            CollectFontMappings(xmlDocuments, docPrefix, "DocumentRes.xml", fontMaps);

            foreach ((string entryName, XDocument document) in xmlDocuments)
            {
                if (!entryName.StartsWith(docPrefix + "/Pages/", StringComparison.OrdinalIgnoreCase) ||
                    !entryName.EndsWith("/Content.xml", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                CollectPageText(document, fontMaps, textByFontPath);
            }
        }

        var replacements = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var processedFonts = new List<string>();
        foreach ((string fontPath, StringBuilder text) in textByFontPath)
        {
            if (text.Length == 0)
            {
                continue;
            }

            ZipArchiveEntry? fontEntry = input.Entries.FirstOrDefault(e =>
                string.Equals(e.FullName, fontPath, StringComparison.Ordinal));
            if (fontEntry is null)
            {
                fontEntry = input.Entries.FirstOrDefault(e =>
                    string.Equals(e.FullName, fontPath, StringComparison.OrdinalIgnoreCase));
            }

            if (fontEntry is null)
            {
                continue;
            }

            using var fontStream = fontEntry.Open();
            using var memory = new MemoryStream();
            fontStream.CopyTo(memory);
            byte[] fontData = memory.ToArray();

            FontSubsetResult subset;
            try
            {
                subset = FontSubsetter.Subset(fontData, text.ToString(), options);
            }
            catch (NotSupportedException)
            {
                // CFF/OTF 或特殊字体暂不支持，保留原字体，不影响整个文档。
                continue;
            }

            replacements[fontEntry.FullName] = subset.Data;
            processedFonts.Add(fontEntry.FullName);
        }

        using (var output = new ZipArchive(outputStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in input.Entries)
            {
                ZipArchiveEntry created = output.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                try
                {
                    created.LastWriteTime = entry.LastWriteTime;
                }
                catch (ArgumentOutOfRangeException)
                {
                    // 某些 zip 时间戳超出 ZipArchive 支持范围，忽略。
                }

                if (replacements.TryGetValue(entry.FullName, out byte[]? replacement))
                {
                    using var target = created.Open();
                    target.Write(replacement);
                    continue;
                }

                if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                {
                    continue;
                }

                using var source = entry.Open();
                using var targetStream = created.Open();
                source.CopyTo(targetStream);
            }
        }

        return new OfdFontSubsetResult
        {
            FontCount = processedFonts.Count,
            Fonts = processedFonts,
            OriginalSize = originalSize,
            SubsetSize = outputStream.CanSeek ? outputStream.Length : 0,
        };
    }

    private static IEnumerable<string> FindDocumentPrefixes(IEnumerable<ZipArchiveEntry> entries)
        => entries
            .Select(entry => DocPrefixPattern.Match(entry.FullName))
            .Where(match => match.Success)
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private static void CollectFontMappings(
        Dictionary<string, XDocument> xmlDocuments,
        string docPrefix,
        string resourceFileName,
        Dictionary<string, string> fontMaps)
    {
        string resourceEntryName = $"{docPrefix}/{resourceFileName}";
        if (!xmlDocuments.TryGetValue(resourceEntryName, out XDocument? document))
        {
            return;
        }

        string resourceDirectory = docPrefix;
        foreach (XElement font in document.Descendants().Where(e => e.Name.LocalName == "Font"))
        {
            string? id = (string?)font.Attribute("ID");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            XElement? fontFile = font.Elements().FirstOrDefault(e => e.Name.LocalName == "FontFile");
            if (fontFile is null || string.IsNullOrWhiteSpace(fontFile.Value))
            {
                continue;
            }

            string baseLoc = (string?)document.Root?.Attribute("BaseLoc") ?? "Res";
            fontMaps[id] = ResolveFontPath(
                resourceDirectory,
                baseLoc,
                fontFile.Value.Trim());
        }
    }

    private static void CollectPageText(
        XDocument page,
        Dictionary<string, string> fontMaps,
        Dictionary<string, StringBuilder> textByFontPath)
    {
        foreach (XElement textObject in page.Descendants().Where(e => e.Name.LocalName == "TextObject"))
        {
            string? fontRef = (string?)textObject.Attribute("Font");
            if (string.IsNullOrWhiteSpace(fontRef))
            {
                continue;
            }

            string fontId = fontRef.Trim().TrimStart('#');
            if (!fontMaps.TryGetValue(fontId, out string? fontPath))
            {
                continue;
            }

            if (!textByFontPath.TryGetValue(fontPath, out StringBuilder? builder))
            {
                builder = new StringBuilder();
                textByFontPath[fontPath] = builder;
            }

            foreach (XElement textCode in textObject.Descendants().Where(e => e.Name.LocalName == "TextCode"))
            {
                builder.Append(textCode.Value);
            }
        }
    }

    private static string ResolveFontPath(string resourceDirectory, string baseLoc, string fontFile)
    {
        string normalizedFont = fontFile.Replace('\\', '/');
        string normalizedBase = baseLoc.Replace('\\', '/').Trim('/');

        string combined;
        if (normalizedFont.StartsWith(resourceDirectory + "/", StringComparison.OrdinalIgnoreCase))
        {
            combined = normalizedFont;
        }
        else if (normalizedFont.StartsWith("/", StringComparison.Ordinal))
        {
            combined = normalizedFont.TrimStart('/');
        }
        else if (normalizedFont.StartsWith("Res/", StringComparison.OrdinalIgnoreCase))
        {
            combined = $"{resourceDirectory}/{normalizedFont}";
        }
        else
        {
            combined = string.IsNullOrEmpty(normalizedBase)
                ? $"{resourceDirectory}/{normalizedFont}"
                : $"{resourceDirectory}/{normalizedBase}/{normalizedFont}";
        }

        return NormalizeZipPath(combined);
    }

    private static string NormalizeZipPath(string path)
    {
        var parts = new List<string>();
        foreach (string part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (parts.Count > 0)
                {
                    parts.RemoveAt(parts.Count - 1);
                }

                continue;
            }

            parts.Add(part);
        }

        return string.Join('/', parts);
    }
}
