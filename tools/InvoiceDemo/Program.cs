using System.Diagnostics;
using Ofd.Archive.Convert;
using V1 = Ofd.Gm.Ses.V1;
using V4 = Ofd.Gm.Ses.V4;
using Ofd.Layout;
using Ofd.Layout.Edit;
using Ofd.Layout.Element;
using Ofd.Layout.Element.Canvas;
using Ofd.Reader;
using Ofd.Sign;
using Ofd.Sign.StampPos;
using Ofd.Sign.SignContainer;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.GM;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.X509;
using SkiaSharp;
using BcX509Certificate = Org.BouncyCastle.X509.X509Certificate;

// 演示：自定义字体 + 双行全屏水印 + 真实印章图片签章 + OFD-A 转换
// 用法：dotnet run --project tools/InvoiceDemo -c Release -- [--font-dir 目录] [--seal 图片] [--out 输出目录]

string fontDir = @"E:\NewProjects\大庆\backend\bin\ManualRun\fonts";
string sealPath = @"E:\NewProjects\大庆\backend\bin\ManualRun\印章\stamp.png";
string outDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "out");
bool ride = false;
double sealAlpha = 0.7d;
int sealType = 4;
bool flatten = false;
double wmFontSize = 4.5d;
bool subset = false;

bool watermark = true;
bool opticalKerning = false;

string? bodyFontOverride = null;
string? titleFontOverride = null;
double wmIntervalX = 62d;
double wmIntervalY = 40d;
for (int i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--font-dir") fontDir = args[i + 1];
    else if (args[i] == "--seal") sealPath = args[i + 1];
    else if (args[i] == "--out") outDir = args[i + 1];
    else if (args[i] == "--ride") ride = true;
    else if (args[i] == "--flatten") flatten = true;
    else if (args[i] == "--body-font" && i + 1 < args.Length) bodyFontOverride = args[++i];
    else if (args[i] == "--title-font" && i + 1 < args.Length) titleFontOverride = args[++i];
    else if (args[i] == "--no-subset") subset = false;
    else if (args[i] == "--subset") subset = true;
    else if (args[i] == "--no-watermark") watermark = false;
    else if (args[i] == "--optical-kerning") opticalKerning = true;
    else if (args[i] == "--seal-type" && i + 1 < args.Length)
        sealType = int.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
    else if (args[i] == "--wm-font-size" && i + 1 < args.Length)
        wmFontSize = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
    else if (args[i] == "--wm-interval-x" && i + 1 < args.Length)
        wmIntervalX = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
    else if (args[i] == "--wm-interval-y" && i + 1 < args.Length)
        wmIntervalY = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
    else if (args[i] == "--seal-alpha" && i + 1 < args.Length)
        sealAlpha = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
}

outDir = Path.GetFullPath(outDir);
Directory.CreateDirectory(outDir);

// 默认使用内置 Noto Serif SC（拉丁为比例字宽，数字+字母混排视觉更均匀）；
// 缺失时回退内置仿宋，再回退本机字体目录
string? serifRegular = Ofd.Font.BuiltinFonts.NotoSerifPath();
string? serifBold = Ofd.Font.BuiltinFonts.NotoSerifPath(bold: true);
string? builtinFont = serifRegular ?? Ofd.Font.BuiltinFonts.FangSongPath;
string bodyFontPath = bodyFontOverride ?? builtinFont ?? Path.Combine(fontDir, "仿宋_GB2312.ttf");
string titleFontPath = titleFontOverride ?? serifBold ?? bodyFontPath;

Console.WriteLine($"font dir : {fontDir}");
Console.WriteLine($"body font: {Path.GetFileName(bodyFontPath)} 存在={File.Exists(bodyFontPath)}");
Console.WriteLine($"title    : {Path.GetFileName(titleFontPath)} 存在={File.Exists(titleFontPath)}");
Console.WriteLine($"seal     : {sealPath} 存在={File.Exists(sealPath)}");
if (!File.Exists(bodyFontPath) || !File.Exists(titleFontPath) || !File.Exists(sealPath))
    return 2;

if (ride) return RunRideDemo(bodyFontPath, sealPath, outDir, sealAlpha, flatten, sealType);

// 字体名按文件自动推导（避免把 Serif/Sans 都标成「发票仿宋」）
string BodyFont = FontNames.Of(bodyFontPath);
string TitleFont = FontNames.Of(titleFontPath, "Bold");
const string WatermarkText = "####-####-####-####-####授权无效\n请联系供应商或开发商获取授权";

try
{
    // 1) 排版生成发票
    string plain = Path.Combine(outDir, "invoice-plain.ofd");

    // 两遍排版：第一遍用原始字体确定「实际用到的字符」，再子集化字体后重排，
    // 避免把 12~16MB 的完整中文字体整包嵌入（单份发票会膨胀到 28MB）。
    if (subset)
    {
        BuildPlain(plain, bodyFontPath, titleFontPath);

        string charset = CollectChars(plain) + WatermarkText + " 0123456789-—￥¥";
        Console.WriteLine($"   收集字符 {charset.Distinct().Count()} 个，开始字体子集化 ...");

        (bodyFontPath, titleFontPath) = PrepareSubsets(outDir, bodyFontPath, titleFontPath, charset);
    }

    BuildPlain(plain, bodyFontPath, titleFontPath, opticalKerning);
    Console.WriteLine($"1) 生成: {plain} ({new FileInfo(plain).Length / 1024} KB)");

    // 2) 双行 45° 全屏水印（可用 --no-watermark 跳过，便于定位渲染问题）
    string watermarked = Path.Combine(outDir, watermark ? "invoice-watermark.ofd" : "invoice-nowm.ofd");
    if (!watermark)
    {
        File.Copy(plain, watermarked, true);
        Console.WriteLine($"2) 跳过水印: {watermarked}");
    }
    else
    using (var reader = new OFDReader(plain))
    using (var doc = new OFDDoc(reader, watermarked))
    {
        var wm = new Watermark(PageLayout.A4())
            .SetValue(WatermarkText)
            .SetFont(BodyFont, bodyFontPath)
            .SetFontSize(wmFontSize)
            .SetColor("#C00000")
            .SetGlobalAlpha(0.12)
            .SetAngle(45)
            .SetIntervalX(wmIntervalX)
            .SetIntervalY(wmIntervalY);

        doc.AddWatermark(wm);
    }
    Console.WriteLine($"2) 水印: {watermarked}");

    // 3) 用真实印章图片签章
    var (priv, cert) = NewSm2Cert();
    var seal = BuildSealFromImage(sealPath, cert, priv, outDir, sealAlpha, flatten, sealType);

    string sealedOfd = Path.Combine(outDir, "invoice-sealed.ofd");
    using (var reader = new OFDReader(watermarked))
    using (var signer = new OFDSigner(reader, sealedOfd))
    {
        // 签章外观位置：盖在「合计 / 价税合计」区域（页面坐标 mm，左上角）
        signer.SetSignContainer(new SESV4Container(priv, seal, cert))
            .AddApPos(new NormalStampPos(1, 103, 114, 40, 40))
            .ExeSign();
    }
    Console.WriteLine($"3) 签章: {sealedOfd} ({new FileInfo(sealedOfd).Length / 1024} KB)");

    // 4) 转换为 OFD-A
    string archived = Path.Combine(outDir, "invoice-ofda.ofd");
    new OFDArchiveConverter().Convert(sealedOfd, archived);

    using (var reader = new OFDReader(archived))
    {
        Console.WriteLine($"4) 转换: {archived} 页数={reader.GetNumberOfPages()} DocType={reader.GetOFDDir().GetOfd().GetDocType()}");
        var sigs = reader.GetDefaultSignatures();
        Console.WriteLine($"   签章已移除={(sigs == null || sigs.GetSignatures().Count == 0)}");
    }

    var proc = Process.GetCurrentProcess();
    proc.Refresh();
    Console.WriteLine($"DEMO-OK peak={proc.PeakWorkingSet64 / 1024 / 1024}MB out={outDir}");
    return 0;
}
catch (Exception ex)
{
    Console.WriteLine("DEMO-FAIL " + ex);
    return 1;
}

static (ECPrivateKeyParameters, BcX509Certificate) NewSm2Cert(long serial = 81)
{
    var curve = ECNamedCurveTable.GetByName("sm2p256v1");
    var domain = new ECDomainParameters(curve.Curve, curve.G, curve.N, curve.H);
    var gen = new Org.BouncyCastle.Crypto.Generators.ECKeyPairGenerator();
    gen.Init(new ECKeyGenerationParameters(domain, new Org.BouncyCastle.Security.SecureRandom()));
    var kp = gen.GenerateKeyPair();

    var certGen = new X509V3CertificateGenerator();
    certGen.SetSerialNumber(Org.BouncyCastle.Math.BigInteger.ValueOf(serial));
    certGen.SetIssuerDN(new Org.BouncyCastle.Asn1.X509.X509Name("CN=InvoiceDemo,O=OFD,C=CN"));
    certGen.SetSubjectDN(new Org.BouncyCastle.Asn1.X509.X509Name("CN=InvoiceDemo,O=OFD,C=CN"));
    certGen.SetNotBefore(DateTime.UtcNow.AddDays(-1));
    certGen.SetNotAfter(DateTime.UtcNow.AddYears(1));
    certGen.SetPublicKey(kp.Public);
    var cert = certGen.Generate(new Org.BouncyCastle.Crypto.Operators.Asn1SignatureFactory("SM3withSM2", kp.Private));

    return ((ECPrivateKeyParameters)kp.Private, cert);
}

static byte[] PrepareSealPng(string imagePath, string outDir, double alphaScale, bool flatten)
{
    using var src = SKBitmap.Decode(imagePath)
        ?? throw new InvalidOperationException("无法解码印章图片: " + imagePath);

    // flatten=true：铺白底输出 RGB（兼容性最好，但会和背景一起“糊”住文字）
    // flatten=false：保留 alpha，并可按 alphaScale 整体调淡（推荐，压字不明显）
    if (flatten)
    {
        var opaqueInfo = new SKImageInfo(src.Width, src.Height, SKColorType.Rgb888x, SKAlphaType.Opaque);
        using var opaque = new SKBitmap(opaqueInfo);
        using (var canvas = new SKCanvas(opaque))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(src, 0, 0);
        }

        using var image = SKImage.FromBitmap(opaque);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        byte[] flat = data.ToArray();

        string flatPath = Path.Combine(outDir, "seal-opaque.png");
        File.WriteAllBytes(flatPath, flat);
        Console.WriteLine($"   印章图（铺白底 RGB）: {flatPath} ({flat.Length / 1024} KB)");

        return flat;
    }

    // 保留 alpha：先画到 RGBA 位图，再按比例缩放每个像素的 alpha
    var info = new SKImageInfo(src.Width, src.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
    using var rgba = new SKBitmap(info);
    using (var canvas = new SKCanvas(rgba))
    {
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(src, 0, 0);
    }

    if (alphaScale < 1d)
    {
        for (int y = 0; y < rgba.Height; y++)
        {
            for (int x = 0; x < rgba.Width; x++)
            {
                var pixel = rgba.GetPixel(x, y);
                byte a = (byte)Math.Clamp((int)Math.Round(pixel.Alpha * alphaScale), 0, 255);
                rgba.SetPixel(x, y, new SKColor(pixel.Red, pixel.Green, pixel.Blue, a));
            }
        }
    }

    using var outImage = SKImage.FromBitmap(rgba);
    using var outData = outImage.Encode(SKEncodedImageFormat.Png, 100);
    byte[] bytes = outData.ToArray();

    string saved = Path.Combine(outDir, "seal-alpha.png");
    File.WriteAllBytes(saved, bytes);
    Console.WriteLine($"   印章图（保留 alpha，alpha×{alphaScale:0.##}）: {saved} ({bytes.Length / 1024} KB, 颜色类型={bytes[25]})");

    return bytes;
}

static V4.SESeal BuildSealFromImage(string imagePath, BcX509Certificate cert, ECPrivateKeyParameters priv, string outDir, double alphaScale, bool flatten, int sealType)
{
    // 重新编码为「不透明」PNG：部分阅读器对带 alpha 通道的印章图解码失败，
    // 导致印章既不显示在页面上，也不显示在印章属性中。
    byte[] png = PrepareSealPng(imagePath, outDir, alphaScale, flatten);
    int pxW, pxH;
    using (var bitmap = SKBitmap.Decode(png))
    {
        pxW = bitmap?.Width ?? 400;
        pxH = bitmap?.Height ?? 400;
    }

    // 物理印章固定 40×40mm（与盖章框 Boundary 一致），不随图片像素比例变化
    const double sealMm = 40d;
    double width = sealMm;
    double height = sealMm;

    var property = new V4.SES_ESPropertyInfo()
        .SetType(new DerInteger(sealType))
        .SetName(new DerUtf8String("演示合同专用章"))
        .SetCertListType(V4.SES_ESPropertyInfo.CertListType)
        .SetCertList(new V4.SES_CertList(new V4.CertInfoList().Add(new DerOctetString(cert.GetEncoded()))))
        .SetCreateDate(new DerGeneralizedTime("20260101000000Z"))
        .SetValidStart(new DerGeneralizedTime("20260101000000Z"))
        .SetValidEnd(new DerGeneralizedTime("20270101000000Z"));

    var sealInfo = new V4.SES_SealInfo()
        .SetHeader(new V1.SES_Header().SetVersion(4).SetVid("INVOICE-DEMO"))
        .SetEsID("ES-INVOICE-001")
        .SetProperty(property)
        .SetPicture(new V1.SES_ESPictrueInfo().SetType("PNG").SetData(png).SetWidth(new DerInteger((int)Math.Round(width))).SetHeight(new DerInteger((int)Math.Round(height))));

    byte[] tbs = sealInfo.GetEncoded();
    var signer = new SM2Signer();
    signer.Init(true, priv);
    signer.BlockUpdate(tbs, 0, tbs.Length);
    byte[] sig = signer.GenerateSignature();

    return new V4.SESeal(sealInfo, new DerOctetString(cert.GetEncoded()), GMObjectIdentifiers.sm2sign_with_sm3,
        new DerBitString(sig));
}

static void BuildPlain(string plainPath, string bodyFont, string titleFont, bool opticalKerning = false)
{
    using var doc = new OFDDoc(plainPath);
    // A4 默认页边距 31.7/25.4 → 版心仅 146.6mm 宽；改 15mm 后版心 180×267，容纳 170mm 画布
    doc.SetDefaultPageLayout(PageLayout.A4().SetMargin(15));
    doc.Add(new Canvas(170, 240, new InvoiceDrawer(bodyFont, titleFont, opticalKerning)));
}

/// <summary>从已排版文档的 Content.xml 中收集实际渲染的全部字符。</summary>
static string CollectChars(string ofdPath)
{
    var sb = new System.Text.StringBuilder();
    using var zip = System.IO.Compression.ZipFile.OpenRead(ofdPath);
    foreach (var entry in zip.Entries.Where(e => e.FullName.Contains("Content.xml")))
    {
        using var stream = entry.Open();
        using var reader = new StreamReader(stream);
        string xml = reader.ReadToEnd();
        foreach (System.Text.RegularExpressions.Match m in
                 System.Text.RegularExpressions.Regex.Matches(xml, "<ofd:TextCode[^>]*>([^<]*)</ofd:TextCode>"))
        {
            sb.Append(m.Groups[1].Value);
        }
    }

    return sb.ToString();
}

/// <summary>用 fontTools 子集化两套字体；失败时回退到原字体。</summary>
static (string Body, string Title) PrepareSubsets(string outDir, string bodySrc, string titleSrc, string charset)
{
    string dir = Path.Combine(outDir, "fonts");
    Directory.CreateDirectory(dir);

    string charFile = Path.Combine(dir, "charset.txt");
    File.WriteAllText(charFile, new string(charset.Distinct().ToArray()), new System.Text.UTF8Encoding(false));

    string bodyOut = Path.Combine(dir, "body-subset.ttf");
    string titleOut = Path.Combine(dir, "title-subset.ttf");

    try
    {
        SubsetOne(bodySrc, charFile, bodyOut);
        SubsetOne(titleSrc, charFile, titleOut);

        Console.WriteLine($"   子集字体: body={new FileInfo(bodyOut).Length / 1024} KB, title={new FileInfo(titleOut).Length / 1024} KB");
        return (bodyOut, titleOut);
    }
    catch (Exception ex)
    {
        Console.WriteLine("   [警告] 字体子集化失败，改用原字体: " + ex.Message);

        // 注：不再回退到内置 Noto 子集——实测数科等阅读器对子集字体渲染异常（字符叠加）。
        return (bodySrc, titleSrc);
    }
}

static void SubsetOne(string src, string charFile, string dst)
{
    var psi = new ProcessStartInfo("python")
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    psi.ArgumentList.Add("-m");
    psi.ArgumentList.Add("fontTools.subset");
    psi.ArgumentList.Add(src);
    psi.ArgumentList.Add("--text-file=" + charFile);
    psi.ArgumentList.Add("--output-file=" + dst);
    psi.ArgumentList.Add("--layout-features=*");
    psi.ArgumentList.Add("--glyph-names");
    psi.ArgumentList.Add("--symbol-cmap");
    psi.ArgumentList.Add("--legacy-cmap");
    psi.ArgumentList.Add("--notdef-glyph");
    psi.ArgumentList.Add("--recommended-glyphs");

    using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 python");
    string err = proc.StandardError.ReadToEnd();
    proc.WaitForExit(120000);
    if (proc.ExitCode != 0) throw new InvalidOperationException(err);
}

static int RunRideDemo(string bodyFontPath, string sealPath, string outDir, double sealAlpha, bool flatten, int sealType)
{
    try
    {
        // 3 页合同：每页一段，右侧骑缝章按页数平分 40mm 印章
        string plain = Path.Combine(outDir, "ride-plain.ofd");
        using (var doc = new OFDDoc(plain))
        {
            doc.SetDefaultPageLayout(PageLayout.A4().SetMargin(20));
            doc.Add(new Paragraph("合同首页", 5).SetHeight(200).SetIntegrity(true));
            doc.Add(new Paragraph("合同正文（第二页）", 5).SetHeight(200).SetIntegrity(true));
            doc.Add(new Paragraph("合同末页", 5).SetHeight(200).SetIntegrity(true));
        }

        var (priv, cert) = NewSm2Cert(82);
        var seal = BuildSealFromImage(sealPath, cert, priv, outDir, sealAlpha, flatten, sealType);

        string sealedOfd = Path.Combine(outDir, "ride-sealed.ofd");
        using (var reader = new OFDReader(plain))
        using (var signer = new OFDSigner(reader, sealedOfd))
        {
            signer.SetSignContainer(new SESV4Container(priv, seal, cert))
                .AddApPos(new RidingStampPos(Side.Right, null, 40, 40))
                .ExeSign();
        }

        string? annotInfo = null;
        using (var zip = System.IO.Compression.ZipFile.OpenRead(sealedOfd))
        {
            var entry = zip.Entries.First(e => e.FullName == "Doc_0/Signs/Sign_0/Signature.xml");
            using var stream = entry.Open();
            using var sr = new StreamReader(stream);
            string xml = sr.ReadToEnd();
            var matches = System.Text.RegularExpressions.Regex.Matches(xml, "<ofd:StampAnnot[^>]*>");
            annotInfo = string.Join(" | ", matches.Select(m => m.Value));
        }

        Console.WriteLine($"RIDE-OK {sealedOfd}");
        Console.WriteLine("  " + annotInfo);
        return 0;
    }
    catch (Exception ex)
    {
        Console.WriteLine("RIDE-FAIL " + ex);
        return 1;
    }
}

/// <summary>按字体文件推导 OFD FontName（可变字体/不同字重也能区分）。</summary>
internal static class FontNames
{
    public static string Of(string path, string suffix = "")
    {
        using var typeface = SKTypeface.FromFile(path);
        string name = typeface?.FamilyName ?? Path.GetFileNameWithoutExtension(path);
        return string.IsNullOrEmpty(suffix) ? name : name + " " + suffix;
    }
}

/// <summary>发票版式绘制器：全部使用外部字体。</summary>
internal sealed class InvoiceDrawer : IDrawer
{
    private readonly string _body;
    private readonly string _title;
    private readonly string _bodyName;
    private readonly bool _opticalKerning;
    private readonly string _titleName;

    public InvoiceDrawer(string bodyFontPath, string titleFontPath, bool opticalKerning = false)
    {
        _body = bodyFontPath;
        _title = titleFontPath;
        _opticalKerning = opticalKerning;
        _bodyName = FontNames.Of(bodyFontPath);
        _titleName = FontNames.Of(titleFontPath, "Bold");
    }

    public void Draw(DrawContext ctx)
    {
        ctx.OpticalKerning = _opticalKerning;
        ctx.AddFont(_bodyName, _body);
        ctx.AddFont(_titleName, _title);

        // 标题
        ctx.Font = "9mm " + _titleName;
        ctx.FillStyle = "#1A1A1A";
        ctx.FillText("电子发票（普通发票）", 46, 12);

        // 头部信息
        ctx.Font = "4mm " + _bodyName;
        ctx.FillText("发票代码：044001900111", 0, 24);
        ctx.FillText("发票号码：12345678", 62, 24);
        ctx.FillText("开票日期：2026年10月22日", 122, 24);

        HLine(ctx, 0, 27, 170);

        // 购买方 / 销售方
        ctx.FillText("购买方", 0, 34);
        ctx.FillText("名称：大庆某某科技有限公司", 14, 34);
        ctx.FillText("纳税人识别号：91230600MA1XXXXXXX", 14, 40);

        ctx.FillText("销售方", 0, 50);
        ctx.FillText("名称：哈尔滨某某信息技术有限公司", 14, 50);
        ctx.FillText("纳税人识别号：91230100MA2YYYYYYY", 14, 56);

        HLine(ctx, 0, 60, 170);

        // 明细表
        double top = 60, rowH = 9;
        double[] cols = { 0, 12, 66, 92, 112, 132, 152, 170 };
        string[] header = { "序号", "项目名称", "规格", "数量", "单价", "金额", "税率", "税额" };
        string[][] rows =
        {
            new[] { "1", "技术服务费", "项", "1", "5000.00", "5000.00", "6%", "300.00" },
            new[] { "2", "软件维护费", "项", "1", "2000.00", "2000.00", "6%", "120.00" },
            new[] { "3", "现场实施费", "项", "1", "800.00", "800.00", "6%", "48.00" },
        };

        // 表头底色
        ctx.FillStyle = "#F2F2F2";
        ctx.FillRect(cols[0], top, 170, rowH);

        ctx.FillStyle = "#1A1A1A";
        for (int c = 0; c < header.Length; c++)
            ctx.FillText(header[c], cols[c] + 1.5, top + 6);

        for (int r = 0; r < rows.Length; r++)
        {
            double y = top + rowH * (r + 1);
            for (int c = 0; c < rows[r].Length; c++)
                ctx.FillText(rows[r][c], cols[c] + 1.5, y + 6);
        }

        // 网格线
        double bottom = top + rowH * (rows.Length + 1);
        ctx.StrokeStyle = "#7F7F7F";
        for (int c = 0; c < cols.Length; c++) VLine(ctx, cols[c], top, bottom - top);
        for (int r = 0; r <= rows.Length + 1; r++) HLine(ctx, cols[0], top + rowH * r, 170, "#7F7F7F");

        // 合计
        ctx.StrokeStyle = "#1A1A1A";
        ctx.FillText("合计金额：￥7800.00", 96, bottom + 10);
        ctx.FillText("税额：￥468.00", 96, bottom + 17);
        ctx.FillText("价税合计（大写）：捌仟贰佰陆拾捌圆整", 0, bottom + 10);
        ctx.FillText("（小写）￥8268.00", 96, bottom + 24);

        HLine(ctx, 0, bottom + 30, 170);

        // 备注与落款
        ctx.Font = "3.6mm " + _bodyName;
        ctx.FillText("备注：本发票为版式技术演示数据，不具备任何报销、入账或税务效力。", 0, bottom + 38);
        ctx.FillText("收款人：张三", 0, bottom + 50);
        ctx.FillText("复核：李四", 60, bottom + 50);
        ctx.FillText("开票人：王五", 120, bottom + 50);
    }

    private static void HLine(DrawContext ctx, double x, double y, double w, string color = "#BFBFBF")
    {
        ctx.StrokeStyle = color;
        ctx.BeginPath().MoveTo(x, y).LineTo(x + w, y).Stroke();
    }

    private static void VLine(DrawContext ctx, double x, double y, double h)
    {
        ctx.BeginPath().MoveTo(x, y).LineTo(x, y + h).Stroke();
    }
}
