using System.Globalization;
using System.Text;
using SkiaSharp;

// 注：SixLabors.Fonts 3.2.0 Release 构建在无许可证时直接 error（强校验），已排除出候选，
// 此处仅用 SkiaSharp（MIT）做度量对照。
var root = @"e:\NewProjects\OFD\tools\probe";
const int MaxKeep = 3;

// ============================================================
// 1. STBase.fmt 复刻对照（逐值，读 fmt-java.txt）
// ============================================================
Console.WriteLine("==== 1. FMT 对照 ====");

int fmtTotal = 0, fmtBad = 0;
foreach (var line in File.ReadLines(Path.Combine(root, "fmt-java.txt")))
{
    if (line.Length == 0 || line.StartsWith("#")) continue;
    var p = line.Split('\t');
    if (p.Length < 4) continue;
    long bits = long.Parse(p[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    double d = BitConverter.Int64BitsToDouble(bits);
    string net = Fmt(d);
    fmtTotal++;
    if (net != p[3])
    {
        fmtBad++;
        if (fmtBad <= 20) Console.WriteLine($"FMT-DIFF {p[0]} bits={p[1]} javaStr={p[2]} javaFmt={p[3]} net={net}");
    }
}
Console.WriteLine($"FMT: total={fmtTotal} diff={fmtBad}");

// ============================================================
// 2. XML 序列化字节对照（自写序列化器 vs dom4j HEX）
// ============================================================
Console.WriteLine("==== 2. XML 字节对照 ====");

var scenarios = new List<(string Tag, Func<byte[]> Make)>
{
    ("std-ofd", StdOfd),
    ("dirty-upns", DirtyUpns),
    ("nsdefault-upns", NsDefaultUpns),
    ("wrongns-upns", WrongNsUpns),
    ("crlf-roundtrip", Crlf),
    ("cdata-comment", CdataComment),
    ("attr-order", AttrOrder),
};

var javaHex = new Dictionary<string, string>();
string? curTag = null;
foreach (var line in File.ReadLines(Path.Combine(root, "xml-java.txt")))
{
    if (line.StartsWith("=== ")) curTag = line.Substring(4).Split(' ')[0];
    else if (line.StartsWith("HEX:") && curTag != null) javaHex[curTag] = line.Substring(4).Trim();
}

int xmlBad = 0;
foreach (var (tag, make) in scenarios)
{
    byte[] net = make();
    string hex = Convert.ToHexString(net);
    bool ok = javaHex.TryGetValue(tag, out var jh) && hex == jh;
    if (!ok)
    {
        xmlBad++;
        Console.WriteLine($"XML-DIFF {tag}: len net={net.Length} java={(javaHex.TryGetValue(tag, out var j2) ? j2.Length / 2 : -1)}");
        if (javaHex.TryGetValue(tag, out var jh2))
        {
            for (int i = 0; i < Math.Min(hex.Length, jh2.Length); i += 2)
                if (hex[i] != jh2[i])
                {
                    Console.WriteLine($"  first diff at byte {i / 2}: net={hex.Substring(i, Math.Min(16, hex.Length - i))} java={jh2.Substring(i, Math.Min(16, jh2.Length - i))}");
                    break;
                }
        }
    }
    else Console.WriteLine($"XML-OK {tag} ({net.Length} bytes)");
}
Console.WriteLine($"XML: scenarios={scenarios.Count} diff={xmlBad}");

// ============================================================
// 3. 字体度量对照（读 font-java.txt M 行，SkiaSharp 复算宽度）
// ============================================================
Console.WriteLine("==== 3. 字体度量对照 (SkiaSharp) ====");
Dictionary<string, SKFont?> fontCache = new();

int mTotal = 0;
double maxRel = 0, sumRel = 0;
int mMissFont = 0;
var perFont = new Dictionary<string, (int n, double maxRel, double sumRel)>();
foreach (var line in File.ReadLines(Path.Combine(root, "font-java.txt")))
{
    if (!line.StartsWith("M\t")) continue;
    var p = line.Split('\t');
    string fname = p[1];
    int cp = int.Parse(p[2], CultureInfo.InvariantCulture);
    double wJava = double.Parse(p[3], CultureInfo.InvariantCulture);
    var f = GetSkiaFont(fname);
    if (f == null)
    {
        mMissFont++;
        continue;
    }
    string s = char.ConvertFromUtf32(cp);
    float wNet = f.MeasureText(s) / 100f;
    double rel = Math.Abs(wNet - wJava) / Math.Max(wJava, 1e-9);
    mTotal++;
    sumRel += rel; maxRel = Math.Max(maxRel, rel);
    var (n, mx, sm) = perFont.TryGetValue(fname, out var v) ? v : (0, 0.0, 0.0);
    perFont[fname] = (n + 1, Math.Max(mx, rel), sm + rel);
    if (rel > 0.02 && n < 15)
        Console.WriteLine($"FONT-DIFF {fname} U+{cp:X4} '{s}' java={wJava:0.000000} skia={wNet:0.000000} rel={rel:P2}");
}
foreach (var kv in perFont)
    Console.WriteLine($"FONT-SUM {kv.Key}: n={kv.Value.n} avgRel={kv.Value.sumRel / Math.Max(1, kv.Value.n):P4} maxRel={kv.Value.maxRel:P4}");
Console.WriteLine($"FONT: compared={mTotal} (skippedMissingFont={mMissFont}) avgRel={sumRel / Math.Max(1, mTotal):P4} maxRel={maxRel:P4}");

// Skia 度量样本与高度
Console.WriteLine("---- Skia 样本 ----");
foreach (var fname in new[] { "SimSun", "Microsoft YaHei", "Times New Roman" })
{
    var f = GetSkiaFont(fname);
    if (f == null) { Console.WriteLine($"SK-MISS {fname}"); continue; }
    Console.WriteLine($"SK-FONT {fname} -> family={f.Typeface.FamilyName}");
    foreach (var (ch, label) in new[] { ('中', "CJK"), ('A', "ASCII"), ('，', "Punct"), ('W', "ASCII-W") })
        Console.WriteLine($"SK {fname} {label} U+{(int)ch:X4} w={f.MeasureText(ch.ToString()) / 100f:0.000000}");
    var m = f.Metrics;
    Console.WriteLine($"SK-H {fname}: ascent={-m.Ascent / 100f:0.000000} descent={m.Descent / 100f:0.000000} height={(m.Descent - m.Ascent) / 100f:0.000000}");
    float ws = f.MeasureText("中国OFD2026文档，测试。") / 100f;
    Console.WriteLine($"SK-WHOLE {fname} w={ws:0.000000}");
}

Console.WriteLine($"==== DONE fail(fmt)={fmtBad} fail(xml)={xmlBad} ====");

// ================= 局部函数 =================

SKFont? GetSkiaFont(string name)
{
    if (fontCache.TryGetValue(name, out var cached)) return cached;
    SKFont? f = null;
    var tf = SKTypeface.FromFamilyName(name, SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
    if (tf != null && !tf.FamilyName.Equals("Last Resort", StringComparison.OrdinalIgnoreCase))
        f = new SKFont(tf, 100f);
    fontCache[name] = f;
    return f;
}

static long JavaLongCast(double d)
{
    if (double.IsNaN(d)) return 0;
    if (d >= 9223372036854775807.0) return long.MaxValue;
    if (d <= -9223372036854775808.0) return long.MinValue;
    return (long)d;
}

static string JavaF(double d, int digits)
{
    if (double.IsNaN(d)) return "NaN";
    if (double.IsPositiveInfinity(d)) return "Infinity";
    if (double.IsNegativeInfinity(d)) return "-Infinity";
    // Java Formatter %f 语义：对最短往返十进制表示做 HALF_UP（AwayFromZero）舍入，
    // 而非对二进制精确值舍入。用 decimal（28 位精度足够 17 位有效数字）复刻。
    try
    {
        string shortest = d.ToString("R", CultureInfo.InvariantCulture);
        decimal m = decimal.Parse(shortest, NumberStyles.Float, CultureInfo.InvariantCulture);
        decimal rounded = Math.Round(m, digits, MidpointRounding.AwayFromZero);
        string r = rounded.ToString("F" + digits, CultureInfo.InvariantCulture);
        // 负数舍入到 0 时 Java Formatter 保留负号（如 -1e-9 %.8f → "-0.00000000"）
        if (m < 0 && rounded == 0m) r = "-" + r;
        return r;
    }
    catch (OverflowException) // 次正规数（5E-324）decimal 下溢 → 十进制上等同 0
    {
        return (0m).ToString("F" + digits, CultureInfo.InvariantCulture);
    }
}

static string Fmt(double d)
{
    if (d == JavaLongCast(d)) return JavaLongCast(d).ToString(CultureInfo.InvariantCulture);
    if (-1 < d && d < 1)
    {
        string str = JavaF(d, 8);
        if (str == "0.00000000") return "0";
        int len = str.Length;
        for (int i = 0; i < len; i++)
        {
            char c = str[i];
            if (c - '0' <= 0) continue;
            if (i + MaxKeep <= len) return str.Substring(0, i + MaxKeep);
            return str.Substring(0, len);
        }
        return str;
    }
    return JavaF(d, MaxKeep);
}

static string EscText(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
static string EscAttr(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

static void Ser(El e, StringBuilder sb, bool isRoot)
{
    sb.Append('<');
    if (e.Prefix.Length > 0) sb.Append(e.Prefix).Append(':');
    sb.Append(e.Name);
    if (isRoot && e.Uri.Length > 0)
    {
        sb.Append(" xmlns");
        if (e.Prefix.Length > 0) sb.Append(':').Append(e.Prefix);
        sb.Append("=\"").Append(e.Uri).Append('"');
    }
    foreach (var (k, v) in e.Attrs) sb.Append(' ').Append(k).Append("=\"").Append(EscAttr(v)).Append('"');
    if (e.Kids.Count == 0) { sb.Append("/>"); return; }
    sb.Append('>');
    foreach (var k in e.Kids)
    {
        switch (k)
        {
            case El c: Ser(c, sb, false); break;
            case TextNode t: sb.Append(EscText(t.S)); break;
            case CDataNode cd: sb.Append("<![CDATA[").Append(cd.S).Append("]]>"); break;
            case CommentNode cm: sb.Append("<!--").Append(cm.S).Append("-->"); break;
        }
    }
    sb.Append("</");
    if (e.Prefix.Length > 0) sb.Append(e.Prefix).Append(':');
    sb.Append(e.Name).Append('>');
}

static byte[] Dump(El rootEl)
{
    var sb = new StringBuilder();
    sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
    Ser(rootEl, sb, true);
    return Encoding.UTF8.GetBytes(sb.ToString());
}

static void UpNs(El e)
{
    e.Prefix = "ofd"; e.Uri = "http://www.ofdspec.org/2016";
    foreach (var k in e.Kids) if (k is El c) UpNs(c);
}

const string NS = "http://www.ofdspec.org/2016";

static byte[] StdOfd()
{
    var ofd = new El("OFD", "ofd", NS);
    ofd.Attrs.Add(("DocType", "OFD")); ofd.Attrs.Add(("Version", "2.0"));
    var body = ofd.Add(new El("DocBody", "ofd", NS));
    var info = body.Add(new El("DocInfo", "ofd", NS));
    info.Add(new El("Title", "ofd", NS) { Kids = { new TextNode("测试文档<Title>&\"Quote\"") } });
    info.Add(new El("Author", "ofd", NS) { Kids = { new TextNode("张三 O'Brien") } });
    info.Add(new El("DocID", "ofd", NS) { Kids = { new TextNode("FFFF-1111") } });
    var cd = body.Add(new El("CommonData", "ofd", NS));
    var pg = cd.Add(new El("PageSpace", "ofd", NS));
    pg.Attrs.Add(("PhysicalBox", "210 297")); pg.Attrs.Add(("Apply", "1"));
    pg.Attrs.Add(("Note", "a&b<c>d\"e'f  g"));
    cd.Add(new El("VirtualBox", "ofd", NS)).Attrs.Add(("Container", ""));
    cd.Add(new El("Empty", "ofd", NS));
    cd.Add(new El("MultiLine", "ofd", NS) { Kids = { new TextNode("line1\nline2\tend") } });
    return Dump(ofd);
}

static byte[] DirtyUpns()
{
    var d = new El("Document");
    d.Attrs.Add(("DocType", "OFD"));
    var b = d.Add(new El("DocBody"));
    b.Add(new El("DocID") { Kids = { new TextNode("X1") } });
    b.Add(new El("Res")).Attrs.Add(("BaseLoc", "Res/\u0440es.xml"));
    UpNs(d);
    return Dump(d);
}

static byte[] NsDefaultUpns()
{
    var d = new El("OFD", "", NS);
    d.Add(new El("DocBody", "", NS)).Add(new El("DocID", "", NS) { Kids = { new TextNode("Y2") } });
    UpNs(d);
    return Dump(d);
}

static byte[] WrongNsUpns()
{
    var d = new El("OFD", "ofd", "http://wrong.example.com/ofd");
    d.Add(new El("DocBody", "ofd", "http://wrong.example.com/ofd") { Kids = { new TextNode("Z") } });
    UpNs(d);
    return Dump(d);
}

static byte[] Crlf()
{
    var doc = new El("Doc", "", NS);
    doc.Add(new El("T", "", NS) { Kids = { new TextNode("a\nb") } });
    doc.Add(new El("U", "", NS) { Kids = { new TextNode("p\nq") } });
    return Dump(doc);
}

static byte[] CdataComment()
{
    var c = new El("C");
    c.Kids.Add(new CDataNode("raw <&> data"));
    c.Kids.Add(new CommentNode(" a comment "));
    c.Kids.Add(new CDataNode(""));
    return Dump(c);
}

static byte[] AttrOrder()
{
    var o = new El("O");
    o.Attrs.Add(("Z", "1")); o.Attrs.Add(("A", "2")); o.Attrs.Add(("M", "3")); o.Attrs.Add(("B", "4"));
    return Dump(o);
}

// ================= 类型 =================
sealed class El
{
    public string Prefix = "";
    public string Uri = "";
    public string Name = "";
    public List<(string K, string V)> Attrs = new();
    public List<object> Kids = new();
    public El Add(El c) { Kids.Add(c); return c; }
    public El(string name, string prefix = "", string uri = "") { Name = name; Prefix = prefix; Uri = uri; }
}
record TextNode(string S);
record CDataNode(string S);
record CommentNode(string S);
