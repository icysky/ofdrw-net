using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Ofd.Reader;

/// <summary>
/// ZIP 解压工具（Java ZipUtil）：解压 OFD 到工作目录，带路径越界防护与容错。
/// </summary>
public static class ZipUtil
{
    private const uint LocalHeaderSignature = 0x04034B50;
    private const uint DataDescriptorSignature = 0x08074B50;

    /// <summary>解压文件名默认字符集（Java 默认 UTF-8，可通过 SetDefaultCharset 改为 GBK 等）。</summary>
    private static Encoding _charset = new UTF8Encoding(false);

    static ZipUtil()
    {
        // .NET 默认不提供 GBK/GB2312 等代码页编码，Java 开箱即用。
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>设置解压默认字符集（用于解决中文文件名乱码）。</summary>
    public static void SetDefaultCharset(string charset)
    {
        if (string.IsNullOrWhiteSpace(charset))
            throw new ArgumentException("字符集不能为空", nameof(charset));
        _charset = Encoding.GetEncoding(charset);
    }

    /// <summary>获取当前默认字符集名称。</summary>
    public static string GetDefaultCharset() => _charset.WebName;

    /// <summary>解压到指定目录。</summary>
    public static void UnZipFiles(string zipPath, string descDir) => UnZipFiles(new FileInfo(zipPath), descDir);

    /// <summary>解压流到指定目录。</summary>
    public static void UnZipFiles(Stream src, string descDir) => UnZipFileByApacheCommonCompress(src, descDir);

    /// <summary>解压文件到指定目录。</summary>
    public static void UnZipFiles(FileInfo zipFile, string descDir) => UnZipFileByApacheCommonCompress(zipFile, descDir);

    /// <summary>解压文件到指定目录（文件不存在抛 IOException）。</summary>
    public static void UnZipFileByApacheCommonCompress(FileInfo srcFile, string descDir)
    {
        if (srcFile == null || !srcFile.Exists)
            throw new IOException("解压文件不存在: " + srcFile?.FullName);

        using var fin = srcFile.OpenRead();
        UnZipFileByApacheCommonCompress(fin, descDir);
    }

    /// <summary>
    /// 解压流到指定目录。不可 Seek 流先缓冲；中央目录损坏或带自解压前缀时回退到逐本地文件头解压。
    /// </summary>
    public static void UnZipFileByApacheCommonCompress(Stream src, string descDir)
    {
        if (src == null) throw new ArgumentException("解压源流（src）为空");

        string root = Path.GetFullPath(descDir);
        Directory.CreateDirectory(root);

        if (!src.CanSeek)
        {
            using var buffered = new MemoryStream();
            src.CopyTo(buffered);
            buffered.Position = 0;
            UnZipSeekable(buffered, root);
            return;
        }

        long origin = src.Position;
        try
        {
            UnZipSeekable(src, root);
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
        {
            // 部分 OFD 的中央目录缺失/损坏；按本地文件头尽力解压（Java 捕获 EOFException 同理）。
            try
            {
                src.Position = origin;
                long start = FindFirstLocalHeader(src, origin);
                UnzipLocalHeaders(src, root, start);
            }
            catch (Exception fallbackError) when (fallbackError is InvalidDataException or EndOfStreamException)
            {
                // 尽力而为：已成功解压的条目保留。
            }
        }
    }

    private static void UnZipSeekable(Stream src, string root)
    {
        using var zip = new ZipArchive(src, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: _charset);
        foreach (var entry in zip.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            if (string.IsNullOrEmpty(name)) continue;

            string target = ResolveTarget(root, name, null);
            bool isDirectory = name.EndsWith("/", StringComparison.Ordinal)
                               || (entry.Length == 0 && name.EndsWith(".", StringComparison.Ordinal));

            using var es = entry.Open();
            WriteEntry(es, target, isDirectory);
        }
    }

    private static void WriteEntry(Stream input, string target, bool isDirectory)
    {
        if (isDirectory)
        {
            Directory.CreateDirectory(target);
            return;
        }

        string? parent = Path.GetDirectoryName(target);
        if (parent != null) Directory.CreateDirectory(parent);
        using var os = new FileStream(target, FileMode.Create, FileAccess.Write);
        input.CopyTo(os);
    }

    /// <summary>按路径段校验解压目标，阻止 sibling-prefix 形式的 Zip Slip。</summary>
    private static string ResolveTarget(string root, string name, byte[]? rawName)
    {
        string candidate = name.Replace('\\', '/');
        string target;
        try
        {
            target = Path.GetFullPath(Path.Combine(root, candidate));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            if (rawName == null) throw new IOException($"不合法的路径：{name}", e);
            // Java 在 InvalidPathException 时用原始字节按 GBK 重试，保留同样兼容路径。
            candidate = Encoding.GetEncoding("GBK").GetString(rawName);
            target = Path.GetFullPath(Path.Combine(root, candidate));
        }

        string relative = Path.GetRelativePath(root, target);
        if (relative == ".."
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal)
            || Path.IsPathRooted(relative))
            throw new IOException($"不合法的路径：{target}");

        return target;
    }

    private static string DecodeName(byte[] rawName, int flags)
    {
        Encoding encoding = (flags & 0x0800) != 0 ? Encoding.UTF8 : _charset;
        return encoding.GetString(rawName);
    }

    /// <summary>从第一个本地文件头开始顺序解压，覆盖中央目录损坏/自解压前缀场景。</summary>
    private static void UnzipLocalHeaders(Stream src, string root, long start)
    {
        src.Position = start;
        while (TryReadUpTo(src, 4, out var signatureBytes) && ReadUInt32(signatureBytes, 0) == LocalHeaderSignature)
        {
            // 签名已读取但本地头字段偏移按完整 30 字节计算，这里回退 4 字节后整头读取。
            src.Position -= 4;
            var header = ReadExactly(src, 30);
            int flags = ReadUInt16(header, 6);
            int method = ReadUInt16(header, 8);
            uint compressedSize = ReadUInt32(header, 18);
            uint uncompressedSize = ReadUInt32(header, 22);
            int nameLength = ReadUInt16(header, 26);
            int extraLength = ReadUInt16(header, 28);

            var rawName = ReadExactly(src, nameLength);
            src.Position += extraLength;

            string name = DecodeName(rawName, flags);
            string target = ResolveTarget(root, name, rawName);
            bool isDirectory = name.EndsWith("/", StringComparison.Ordinal)
                               || (uncompressedSize == 0 && name.EndsWith(".", StringComparison.Ordinal));

            Stream data = src;
            LimitedStream? limited = null;
            SingleByteReadStream? oneByte = null;
            try
            {
                if ((flags & 0x0008) == 0)
                {
                    limited = new LimitedStream(src, compressedSize);
                    data = limited;
                }
                else
                {
                    // 带 Data Descriptor 的条目本地头中长度为 0，逐字节喂给 DeflateStream 避免越过边界。
                    oneByte = new SingleByteReadStream(src);
                    data = oneByte;
                }

                if (isDirectory)
                {
                    Directory.CreateDirectory(target);
                }
                else if (method == 0)
                {
                    WriteEntry(data, target, false);
                }
                else if (method == 8)
                {
                    using var deflate = new DeflateStream(data, CompressionMode.Decompress, leaveOpen: true);
                    WriteEntry(deflate, target, false);
                }
                else
                {
                    break; // 不支持的压缩方法，停止尽力解压
                }

                if (limited != null && limited.Remaining > 0)
                    src.Position += limited.Remaining;
            }
            catch (InvalidDataException)
            {
                break;
            }
            catch (EndOfStreamException)
            {
                break;
            }
            finally
            {
                limited?.Dispose();
                oneByte?.Dispose();
            }

            if ((flags & 0x0008) != 0) SkipDataDescriptor(src);
        }
    }

    private static void SkipDataDescriptor(Stream src)
    {
        if (!TryReadUpTo(src, 4, out var bytes)) return;
        if (ReadUInt32(bytes, 0) == DataDescriptorSignature) src.Position += 12; // CRC + 压缩/原始大小（ZIP32）
        else src.Position -= bytes.Length;
    }

    private static long FindFirstLocalHeader(Stream src, long origin)
    {
        src.Position = origin;
        const int window = 1 << 20;
        var buffer = new byte[window];
        int read = src.Read(buffer, 0, window);
        for (int i = 0; i + 4 <= read; i++)
        {
            if (ReadUInt32(buffer, i) == LocalHeaderSignature)
            {
                src.Position = origin + i;
                return origin + i;
            }
        }
        src.Position = origin;
        return origin;
    }

    private static byte[] ReadExactly(Stream src, int count)
    {
        var buffer = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int n = src.Read(buffer, offset, count - offset);
            if (n <= 0) throw new EndOfStreamException("ZIP 数据意外结束");
            offset += n;
        }
        return buffer;
    }

    private static bool TryReadUpTo(Stream src, int count, out byte[] bytes)
    {
        bytes = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int n = src.Read(bytes, offset, count - offset);
            if (n <= 0)
            {
                bytes = bytes[..offset];
                return false;
            }
            offset += n;
        }
        return true;
    }

    private static int ReadUInt16(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2));

    private static uint ReadUInt32(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));

    /// <summary>限制读取长度的流包装，用于本地头中带压缩长度的条目。</summary>
    private sealed class LimitedStream : Stream
    {
        private readonly Stream _inner;
        private long _remaining;

        public LimitedStream(Stream inner, long length)
        {
            _inner = inner;
            _remaining = length;
        }

        public long Remaining => _remaining;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_remaining <= 0) return 0;
            int n = _inner.Read(buffer, offset, (int)Math.Min(count, _remaining));
            _remaining -= n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>每次最多读取一个字节，防止 DeflateStream 越过当前条目的压缩数据边界。</summary>
    private sealed class SingleByteReadStream : Stream
    {
        private readonly Stream _inner;

        public SingleByteReadStream(Stream inner) => _inner = inner;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
            => count <= 0 ? 0 : _inner.Read(buffer, offset, 1);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
