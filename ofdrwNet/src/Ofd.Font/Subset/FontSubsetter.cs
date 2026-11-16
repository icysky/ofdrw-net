using System.Buffers.Binary;
using System.Text;

namespace Ofd.Font.Subset;

/// <summary>
/// 纯 C# TrueType 字体子集化。
/// <para>
/// 策略：保留原始 glyph id，只清空未用字形轮廓；保留 cmap/hmtx/GSUB/GPOS/name 等表。
/// 这样不会改变字符到 glyph 的映射和字宽，阅读器不会因 glyph 重编号出现字符叠加。
/// </para>
/// </summary>
public static class FontSubsetter
{
    /// <summary>对字体二进制做子集化。</summary>
    public static FontSubsetResult Subset(
        byte[] fontData,
        string text,
        FontSubsetOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(fontData);
        ArgumentNullException.ThrowIfNull(text);

        var font = new TrueTypeFont(fontData);
        return font.Subset(text, options ?? new FontSubsetOptions());
    }

    /// <summary>读取字体文件，子集化后写入目标文件。</summary>
    public static FontSubsetResult SubsetToFile(
        string sourcePath,
        string text,
        string outputPath,
        FontSubsetOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(text);

        var result = Subset(File.ReadAllBytes(sourcePath), text, options);

        string? directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(outputPath, result.Data);
        return result;
    }

    private sealed class TrueTypeFont
    {
        private const uint TrueTypeVersion = 0x00010000;
        private const uint AppleTrueTypeVersion = 0x74727565; // 'true'

        private readonly byte[] _data;
        private readonly Dictionary<string, TableRecord> _tables = new(StringComparer.Ordinal);
        private readonly int _glyphCount;
        private readonly int _indexToLocFormat;
        private readonly int[] _loca;
        private readonly int _glyfOffset;
        private readonly int _glyfLength;
        private readonly CmapSubtable _cmap;

        public TrueTypeFont(byte[] data)
        {
            _data = data;
            ParseTableDirectory();

            if (!_tables.TryGetValue("head", out TableRecord head))
            {
                throw new NotSupportedException("字体缺少 head 表。");
            }

            if (!_tables.TryGetValue("maxp", out TableRecord maxp))
            {
                throw new NotSupportedException("字体缺少 maxp 表。");
            }

            if (!_tables.TryGetValue("loca", out TableRecord loca))
            {
                throw new NotSupportedException("字体缺少 loca 表，仅支持 TrueType glyf 字体。");
            }

            if (!_tables.TryGetValue("glyf", out TableRecord glyf))
            {
                throw new NotSupportedException("字体缺少 glyf 表，仅支持 TrueType glyf 字体。");
            }

            int headOffset = CheckedOffset(head.Offset);
            int maxpOffset = CheckedOffset(maxp.Offset);
            _glyphCount = ReadU16(maxpOffset + 4);
            _indexToLocFormat = ReadS16(headOffset + 50);
            _glyfOffset = CheckedOffset(glyf.Offset);
            _glyfLength = checked((int)glyf.Length);

            _loca = ReadLoca(CheckedOffset(loca.Offset), checked((int)loca.Length));
            _cmap = CmapSubtable.Parse(_data, _tables);
        }

        public FontSubsetResult Subset(string text, FontSubsetOptions options)
        {
            var usedGlyphs = new HashSet<int> { 0 };
            var missingCodePoints = new List<int>();
            var pending = new Queue<int>();
            pending.Enqueue(0);

            foreach (Rune rune in text.EnumerateRunes())
            {
                if (_cmap.TryGetGlyphId(rune.Value, out int glyphId) &&
                    glyphId >= 0 && glyphId < _glyphCount)
                {
                    if (usedGlyphs.Add(glyphId))
                    {
                        pending.Enqueue(glyphId);
                    }
                }
                else if (!missingCodePoints.Contains(rune.Value))
                {
                    missingCodePoints.Add(rune.Value);
                }
            }

            while (pending.Count > 0)
            {
                int glyphId = pending.Dequeue();
                foreach (int component in GetComponentGlyphIds(glyphId))
                {
                    if (usedGlyphs.Add(component))
                    {
                        pending.Enqueue(component);
                    }
                }
            }

            byte[] glyf = BuildGlyf(usedGlyphs, out byte[] loca);
            var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);

            foreach ((string tag, TableRecord record) in _tables)
            {
                if (tag is "glyf" or "loca" or "head")
                {
                    continue;
                }

                if (options.DropDigitalSignature && tag == "DSIG")
                {
                    continue;
                }

                tables[tag] = CopyTable(record);
            }

            byte[] head = CopyTable(_tables["head"]);
            WriteU16(head, 50, 1); // indexToLocFormat = long
            WriteU32(head, 8, 0);  // checksumAdjustment 先归零

            tables["glyf"] = glyf;
            tables["loca"] = loca;
            tables["head"] = head;

            byte[] output = BuildFont(tables);
            return new FontSubsetResult
            {
                Data = output,
                OriginalSize = _data.Length,
                GlyphCount = _glyphCount,
                UsedGlyphCount = usedGlyphs.Count,
                MissingCodePoints = missingCodePoints,
            };
        }

        private void ParseTableDirectory()
        {
            if (_data.Length < 12)
            {
                throw new NotSupportedException("不是有效的 TrueType 字体。");
            }

            uint version = ReadU32(0);
            if (version == 0x74746366) // 'ttcf'
            {
                throw new NotSupportedException("暂不支持 TTC 字体集合，请先拆分为单个 TTF。");
            }

            if (version is not (TrueTypeVersion or AppleTrueTypeVersion))
            {
                // OTTO/CFF 没有 glyf/loca；保留明确错误，避免静默生成坏字体。
                if (version == 0x4F54544F) // 'OTTO'
                {
                    throw new NotSupportedException("暂不支持 CFF/OTF 字体，仅支持 TrueType glyf 字体。");
                }
            }

            int tableCount = ReadU16(4);
            if (tableCount <= 0 || 12 + tableCount * 16 > _data.Length)
            {
                throw new NotSupportedException("TrueType 表目录损坏。");
            }

            for (int i = 0; i < tableCount; i++)
            {
                int recordOffset = 12 + i * 16;
                string tag = Encoding.ASCII.GetString(_data, recordOffset, 4);
                uint checksum = ReadU32(recordOffset + 4);
                uint offset = ReadU32(recordOffset + 8);
                uint length = ReadU32(recordOffset + 12);

                if (offset > _data.Length || length > _data.Length - offset)
                {
                    throw new NotSupportedException($"TrueType 表 {tag} 越界。");
                }

                _tables[tag] = new TableRecord(checksum, offset, length);
            }
        }

        private int[] ReadLoca(int offset, int length)
        {
            int entrySize = _indexToLocFormat == 0 ? 2 : 4;
            int required = checked((_glyphCount + 1) * entrySize);
            if (length < required)
            {
                throw new NotSupportedException("loca 表长度与 glyph 数量不匹配。");
            }

            var result = new int[_glyphCount + 1];
            for (int i = 0; i <= _glyphCount; i++)
            {
                result[i] = _indexToLocFormat == 0
                    ? ReadU16(offset + i * 2) * 2
                    : checked((int)ReadU32(offset + i * 4));

                if (result[i] < 0 || result[i] > _glyfLength)
                {
                    throw new NotSupportedException("loca 偏移超出 glyf 表范围。");
                }
            }

            return result;
        }

        private IEnumerable<int> GetComponentGlyphIds(int glyphId)
        {
            if (glyphId < 0 || glyphId >= _glyphCount)
            {
                yield break;
            }

            int start = _loca[glyphId];
            int end = _loca[glyphId + 1];
            if (end <= start)
            {
                yield break;
            }

            int glyphOffset = _glyfOffset + start;
            if (ReadS16(glyphOffset) >= 0)
            {
                // 简单字形，没有组件。
                yield break;
            }

            int p = glyphOffset + 10;
            while (true)
            {
                EnsureGlyphRange(p, 4, end - start, glyphId);
                ushort flags = ReadU16(p);
                p += 2;
                ushort component = ReadU16(p);
                p += 2;
                yield return component;

                p += (flags & 0x0001) != 0 ? 4 : 2; // ARG_1_AND_2_ARE_WORDS
                if ((flags & 0x0008) != 0)
                {
                    p += 2; // WE_HAVE_A_SCALE
                }
                else if ((flags & 0x0040) != 0)
                {
                    p += 4; // WE_HAVE_AN_X_AND_Y_SCALE
                }
                else if ((flags & 0x0080) != 0)
                {
                    p += 8; // WE_HAVE_A_TWO_BY_TWO
                }

                if ((flags & 0x0020) == 0) // MORE_COMPONENTS
                {
                    yield break;
                }

                EnsureGlyphRange(p, 4, end - start, glyphId);
            }
        }

        private void EnsureGlyphRange(int offset, int size, int glyphLength, int glyphId)
        {
            int relative = offset - (_glyfOffset + _loca[glyphId]);
            if (relative < 0 || relative + size > glyphLength)
            {
                throw new NotSupportedException($"字形 {glyphId} 的复合组件数据越界。");
            }
        }

        private byte[] BuildGlyf(HashSet<int> usedGlyphs, out byte[] loca)
        {
            using var glyfStream = new MemoryStream(_glyfLength);
            var offsets = new uint[_glyphCount + 1];

            for (int glyphId = 0; glyphId < _glyphCount; glyphId++)
            {
                offsets[glyphId] = checked((uint)glyfStream.Position);
                if (!usedGlyphs.Contains(glyphId))
                {
                    continue;
                }

                int start = _loca[glyphId];
                int end = _loca[glyphId + 1];
                if (end > start)
                {
                    glyfStream.Write(_data, _glyfOffset + start, end - start);
                }

                while ((glyfStream.Position & 3) != 0)
                {
                    glyfStream.WriteByte(0);
                }
            }

            offsets[_glyphCount] = checked((uint)glyfStream.Position);
            loca = new byte[(_glyphCount + 1) * 4];
            for (int i = 0; i <= _glyphCount; i++)
            {
                BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(i * 4, 4), offsets[i]);
            }

            return glyfStream.ToArray();
        }

        private byte[] BuildFont(SortedDictionary<string, byte[]> tables)
        {
            int tableCount = tables.Count;
            int directoryLength = 12 + tableCount * 16;
            int maxPower = 1;
            while (maxPower * 2 <= tableCount)
            {
                maxPower *= 2;
            }

            int searchRange = maxPower * 16;
            int entrySelector = (int)Math.Log2(maxPower);
            int rangeShift = tableCount * 16 - searchRange;

            int totalLength = directoryLength;
            foreach (byte[] table in tables.Values)
            {
                totalLength = Align4(totalLength);
                totalLength += Align4(table.Length);
            }

            var output = new byte[totalLength];
            _data.AsSpan(0, 4).CopyTo(output);
            WriteU16(output, 4, tableCount);
            WriteU16(output, 6, searchRange);
            WriteU16(output, 8, entrySelector);
            WriteU16(output, 10, rangeShift);

            int tableOffset = Align4(directoryLength);
            int recordOffset = 12;
            uint checksumSum = 0;

            foreach ((string tag, byte[] table) in tables)
            {
                uint checksum = CalculateChecksum(table);
                checksumSum = unchecked(checksumSum + checksum);

                Encoding.ASCII.GetBytes(tag, 0, 4, output, recordOffset);
                WriteU32(output, recordOffset + 4, checksum);
                WriteU32(output, recordOffset + 8, (uint)tableOffset);
                WriteU32(output, recordOffset + 12, (uint)table.Length);

                table.CopyTo(output, tableOffset);
                tableOffset = Align4(tableOffset + table.Length);
                recordOffset += 16;
            }

            // head 的 checkSumAdjustment 不在 head 表 checksum 中参与计算。
            int headOffset = FindTableOffset(output, tableCount, "head");
            if (headOffset >= 0)
            {
                uint adjustment = unchecked(0xB1B0AFBA - checksumSum);
                WriteU32(output, headOffset + 8, adjustment);
            }

            return output;
        }

        private int FindTableOffset(byte[] data, int tableCount, string tag)
        {
            for (int i = 0; i < tableCount; i++)
            {
                int recordOffset = 12 + i * 16;
                if (data[recordOffset] == tag[0] &&
                    data[recordOffset + 1] == tag[1] &&
                    data[recordOffset + 2] == tag[2] &&
                    data[recordOffset + 3] == tag[3])
                {
                    return checked((int)BinaryPrimitives.ReadUInt32BigEndian(
                        data.AsSpan(recordOffset + 8, 4)));
                }
            }

            return -1;
        }

        private byte[] CopyTable(TableRecord record)
        {
            var result = new byte[checked((int)record.Length)];
            Array.Copy(_data, CheckedOffset(record.Offset), result, 0, result.Length);
            return result;
        }

        private int CheckedOffset(uint offset)
        {
            if (offset > int.MaxValue)
            {
                throw new NotSupportedException("字体表偏移超出支持范围。");
            }

            return (int)offset;
        }

        private static int Align4(int value) => (value + 3) & ~3;

        private static uint CalculateChecksum(byte[] table)
        {
            uint sum = 0;
            int i = 0;
            for (; i + 4 <= table.Length; i += 4)
            {
                sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(i, 4)));
            }

            if (i < table.Length)
            {
                uint last = 0;
                for (int shift = 24; i < table.Length; i++, shift -= 8)
                {
                    last |= (uint)table[i] << shift;
                }

                sum = unchecked(sum + last);
            }

            return sum;
        }

        private ushort ReadU16(int offset)
        {
            EnsureOffset(offset, 2);
            return BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(offset, 2));
        }

        private short ReadS16(int offset)
        {
            EnsureOffset(offset, 2);
            return BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(offset, 2));
        }

        private uint ReadU32(int offset)
        {
            EnsureOffset(offset, 4);
            return BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(offset, 4));
        }

        private void EnsureOffset(int offset, int size)
        {
            if (offset < 0 || offset > _data.Length - size)
            {
                throw new NotSupportedException("字体表读取越界。");
            }
        }

        private static void WriteU16(byte[] data, int offset, int value)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset, 2), checked((ushort)value));
        }

        private static void WriteU32(byte[] data, int offset, uint value)
        {
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset, 4), value);
        }
    }

    private readonly record struct TableRecord(uint Checksum, uint Offset, uint Length);

    private sealed class CmapSubtable
    {
        private readonly byte[] _data;
        private readonly int _offset;
        private readonly int _format;
        private readonly int _length;

        private readonly int[]? _endCodes;
        private readonly int[]? _startCodes;
        private readonly short[]? _idDeltas;
        private readonly ushort[]? _idRangeOffsets;
        private readonly int _idRangeOffsetTableOffset;
        private readonly int _glyphIdArrayOffset;

        private readonly int[]? _groupStarts;
        private readonly int[]? _groupEnds;
        private readonly int[]? _groupGlyphIds;

        private readonly int _firstCode;
        private readonly int _entryCount;

        private CmapSubtable(byte[] data, int offset, int format, int length)
        {
            _data = data;
            _offset = offset;
            _format = format;
            _length = length;

            switch (format)
            {
                case 4:
                    int segCountX2 = ReadU16(offset + 6);
                    int segCount = segCountX2 / 2;
                    _endCodes = new int[segCount];
                    _startCodes = new int[segCount];
                    _idDeltas = new short[segCount];
                    _idRangeOffsets = new ushort[segCount];

                    for (int i = 0; i < segCount; i++)
                    {
                        _endCodes[i] = ReadU16(offset + 14 + i * 2);
                    }

                    int startOffset = offset + 14 + segCountX2 + 2;
                    int deltaOffset = startOffset + segCountX2;
                    int rangeOffset = deltaOffset + segCountX2;
                    _idRangeOffsetTableOffset = rangeOffset;
                    _glyphIdArrayOffset = rangeOffset + segCountX2;

                    for (int i = 0; i < segCount; i++)
                    {
                        _startCodes[i] = ReadU16(startOffset + i * 2);
                        _idDeltas[i] = ReadS16(deltaOffset + i * 2);
                        _idRangeOffsets[i] = ReadU16(rangeOffset + i * 2);
                    }
                    break;

                case 12:
                    uint groupCountValue = ReadU32(offset + 12);
                    if (groupCountValue > int.MaxValue)
                    {
                        throw new NotSupportedException("cmap format 12 分组数量过大。");
                    }

                    int groupCount = (int)groupCountValue;
                    _groupStarts = new int[groupCount];
                    _groupEnds = new int[groupCount];
                    _groupGlyphIds = new int[groupCount];
                    for (int i = 0; i < groupCount; i++)
                    {
                        int groupOffset = offset + 16 + i * 12;
                        _groupStarts[i] = checked((int)ReadU32(groupOffset));
                        _groupEnds[i] = checked((int)ReadU32(groupOffset + 4));
                        _groupGlyphIds[i] = checked((int)ReadU32(groupOffset + 8));
                    }
                    break;

                case 6:
                    _firstCode = ReadU16(offset + 6);
                    _entryCount = ReadU16(offset + 8);
                    _glyphIdArrayOffset = offset + 10;
                    break;

                case 0:
                    _glyphIdArrayOffset = offset + 6;
                    _entryCount = 256;
                    break;

                default:
                    throw new NotSupportedException($"暂不支持 cmap format {format}。");
            }
        }

        public static CmapSubtable Parse(byte[] data, Dictionary<string, TableRecord> tables)
        {
            if (!tables.TryGetValue("cmap", out TableRecord cmap))
            {
                throw new NotSupportedException("字体缺少 cmap 表。");
            }

            int offset = checked((int)cmap.Offset);
            int tableLength = checked((int)cmap.Length);
            int count = ReadU16Static(data, offset + 2);
            var candidates = new List<(int Score, int Offset)>();

            for (int i = 0; i < count; i++)
            {
                int recordOffset = offset + 4 + i * 8;
                if (recordOffset + 8 > data.Length)
                {
                    break;
                }

                int platform = ReadU16Static(data, recordOffset);
                int encoding = ReadU16Static(data, recordOffset + 2);
                int subOffset = checked((int)ReadU32Static(data, recordOffset + 4));
                int absolute = offset + subOffset;
                if (absolute < 0 || absolute + 4 > data.Length || absolute + 4 > offset + tableLength)
                {
                    continue;
                }

                int score = (platform, encoding) switch
                {
                    (3, 10) => 100,
                    (0, 4) or (0, 6) => 90,
                    (3, 1) => 80,
                    (0, 3) => 70,
                    (0, 0) => 60,
                    _ => 10,
                };

                candidates.Add((score, absolute));
            }

            foreach ((int score, int absolute) in candidates.OrderByDescending(c => c.Score))
            {
                int format = ReadU16Static(data, absolute);
                if (format is not (0 or 4 or 6 or 12))
                {
                    continue;
                }

                int length = format switch
                {
                    12 => checked((int)ReadU32Static(data, absolute + 4)),
                    _ => ReadU16Static(data, absolute + 2),
                };

                if (length <= 0 || absolute + length > data.Length)
                {
                    continue;
                }

                return new CmapSubtable(data, absolute, format, length);
            }

            throw new NotSupportedException("没有找到可用的 cmap 子表（format 0/4/6/12）。");
        }

        public bool TryGetGlyphId(int codePoint, out int glyphId)
        {
            glyphId = 0;
            if (codePoint < 0)
            {
                return false;
            }

            return _format switch
            {
                0 => TryGetFormat0(codePoint, out glyphId),
                4 => TryGetFormat4(codePoint, out glyphId),
                6 => TryGetFormat6(codePoint, out glyphId),
                12 => TryGetFormat12(codePoint, out glyphId),
                _ => false,
            };
        }

        private bool TryGetFormat0(int codePoint, out int glyphId)
        {
            glyphId = 0;
            if (codePoint > 255 || _glyphIdArrayOffset + codePoint >= _offset + _length)
            {
                return false;
            }

            glyphId = _data[_glyphIdArrayOffset + codePoint];
            return glyphId != 0;
        }

        private bool TryGetFormat4(int codePoint, out int glyphId)
        {
            glyphId = 0;
            if (codePoint > 0xFFFF || _endCodes is null || _startCodes is null ||
                _idDeltas is null || _idRangeOffsets is null)
            {
                return false;
            }

            int low = 0;
            int high = _endCodes.Length - 1;
            while (low <= high)
            {
                int mid = (low + high) / 2;
                if (_endCodes[mid] < codePoint)
                {
                    low = mid + 1;
                }
                else
                {
                    high = mid - 1;
                }
            }

            if (low >= _endCodes.Length || codePoint < _startCodes[low])
            {
                return false;
            }

            int rangeOffset = _idRangeOffsets[low];
            if (rangeOffset == 0)
            {
                glyphId = (codePoint + _idDeltas[low]) & 0xFFFF;
                return glyphId != 0;
            }

            int address = _idRangeOffsetTableOffset + low * 2 + rangeOffset + (codePoint - _startCodes[low]) * 2;
            if (address < 0 || address + 2 > _offset + _length)
            {
                return false;
            }

            int raw = ReadU16(address);
            if (raw == 0)
            {
                return false;
            }

            glyphId = (raw + _idDeltas[low]) & 0xFFFF;
            return glyphId != 0;
        }

        private bool TryGetFormat6(int codePoint, out int glyphId)
        {
            glyphId = 0;
            int index = codePoint - _firstCode;
            if (index < 0 || index >= _entryCount)
            {
                return false;
            }

            int address = _glyphIdArrayOffset + index * 2;
            if (address + 2 > _offset + _length)
            {
                return false;
            }

            glyphId = ReadU16(address);
            return glyphId != 0;
        }

        private bool TryGetFormat12(int codePoint, out int glyphId)
        {
            glyphId = 0;
            if (_groupStarts is null || _groupEnds is null || _groupGlyphIds is null)
            {
                return false;
            }

            int low = 0;
            int high = _groupStarts.Length - 1;
            while (low <= high)
            {
                int mid = (low + high) / 2;
                if (_groupEnds[mid] < codePoint)
                {
                    low = mid + 1;
                }
                else
                {
                    high = mid - 1;
                }
            }

            if (low >= _groupStarts.Length || codePoint < _groupStarts[low])
            {
                return false;
            }

            long value = (long)_groupGlyphIds[low] + codePoint - _groupStarts[low];
            if (value <= 0 || value > ushort.MaxValue)
            {
                return false;
            }

            glyphId = (int)value;
            return true;
        }

        private ushort ReadU16(int offset) => ReadU16Static(_data, offset);

        private short ReadS16(int offset) => BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(offset, 2));

        private uint ReadU32(int offset) => ReadU32Static(_data, offset);

        private static ushort ReadU16Static(byte[] data, int offset)
        {
            if (offset < 0 || offset + 2 > data.Length)
            {
                throw new NotSupportedException("cmap 表读取越界。");
            }

            return BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));
        }

        private static uint ReadU32Static(byte[] data, int offset)
        {
            if (offset < 0 || offset + 4 > data.Length)
            {
                throw new NotSupportedException("cmap 表读取越界。");
            }

            return BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
        }
    }
}
