using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Reader;
using Ofd.Sign;
using Ofd.Sign.SignContainer;
using Org.BouncyCastle.Asn1.GM;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.X509;
using BcX509Certificate = Org.BouncyCastle.X509.X509Certificate;

// 生成「C# 签名/签章」样本，供 Java 侧验签（反方向互操作验证）。
// 用法：dotnet run --project tools/SignProbe -- <sign|seal> <输出.ofd>

if (args.Length < 2)
{
    Console.WriteLine("用法: SignProbe <sign|seal> <输出.ofd>");
    return 2;
}

string mode = args[0];
string output = args[1];

string root = Path.Combine(Path.GetTempPath(), "ofdnet_signprobe_" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(root);

try
{
    // 1) 生成一份基础文档
    string plain = Path.Combine(root, "plain.ofd");
    using (var doc = new OFDDoc(plain))
    {
        doc.Add(new Paragraph("C# 互操作样本", 5));
    }

    // 2) SM2 自签证书
    var (priv, cert) = NewSm2Cert();

    // 3) 签名 / 签章
    using (var reader = new OFDReader(plain))
    using (var signer = new OFDSigner(reader, output))
    {
        if (mode == "seal")
        {
            var seal = BuildSealV4(cert, priv);
            signer.SetSignContainer(new SESV4Container(priv, seal, cert));
        }
        else
        {
            signer.SetSignContainer(new GBT35275DSContainer(cert, priv));
        }

        signer.ExeSign();
    }

    Console.WriteLine($"SIGNED mode={mode} -> {Path.GetFullPath(output)}");
    return 0;
}
finally
{
    try
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
    catch
    {
        // ignore
    }
}

static (ECPrivateKeyParameters, BcX509Certificate) NewSm2Cert(long serial = 71)
{
    var curve = ECNamedCurveTable.GetByName("sm2p256v1");
    var domain = new ECDomainParameters(curve.Curve, curve.G, curve.N, curve.H);
    var gen = new Org.BouncyCastle.Crypto.Generators.ECKeyPairGenerator();
    gen.Init(new ECKeyGenerationParameters(domain, new Org.BouncyCastle.Security.SecureRandom()));
    var kp = gen.GenerateKeyPair();

    var certGen = new X509V3CertificateGenerator();
    certGen.SetSerialNumber(Org.BouncyCastle.Math.BigInteger.ValueOf(serial));
    certGen.SetIssuerDN(new Org.BouncyCastle.Asn1.X509.X509Name("CN=Sign-Probe"));
    certGen.SetSubjectDN(new Org.BouncyCastle.Asn1.X509.X509Name("CN=Sign-Probe"));
    certGen.SetNotBefore(DateTime.UtcNow.AddDays(-1));
    certGen.SetNotAfter(DateTime.UtcNow.AddYears(1));
    certGen.SetPublicKey(kp.Public);
    var cert = certGen.Generate(
        new Org.BouncyCastle.Crypto.Operators.Asn1SignatureFactory("SM3withSM2", kp.Private));

    return ((ECPrivateKeyParameters)kp.Private, cert);
}

static Ofd.Gm.Ses.V4.SESeal BuildSealV4(BcX509Certificate cert, ECPrivateKeyParameters priv)
{
    // 最小合法 PNG 头（与测试夹具一致，仅需可解析的图像类型标识）
    byte[] png =
    {
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
    };

    var property = new Ofd.Gm.Ses.V4.SES_ESPropertyInfo()
        .SetType(new Org.BouncyCastle.Asn1.DerInteger(1))
        .SetName(new Org.BouncyCastle.Asn1.DerUtf8String("互操作印章"))
        .SetCertListType(Ofd.Gm.Ses.V4.SES_ESPropertyInfo.CertListType)
        .SetCertList(new Ofd.Gm.Ses.V4.SES_CertList(
            new Ofd.Gm.Ses.V4.CertInfoList().Add(new Org.BouncyCastle.Asn1.DerOctetString(cert.GetEncoded()))))
        .SetCreateDate(new Org.BouncyCastle.Asn1.DerGeneralizedTime("20260101000000Z"))
        .SetValidStart(new Org.BouncyCastle.Asn1.DerGeneralizedTime("20260101000000Z"))
        .SetValidEnd(new Org.BouncyCastle.Asn1.DerGeneralizedTime("20270101000000Z"));

    var sealInfo = new Ofd.Gm.Ses.V4.SES_SealInfo()
        .SetHeader(new Ofd.Gm.Ses.V1.SES_Header().SetVersion(4).SetVid("INTEROP-VID"))
        .SetEsID("ES-INTEROP-001")
        .SetProperty(property)
        .SetPicture(new Ofd.Gm.Ses.V1.SES_ESPictrueInfo()
            .SetType("PNG")
            .SetData(png)
            .SetWidth(40)
            .SetHeight(40));

    byte[] tbs = sealInfo.GetEncoded();
    var signer = new SM2Signer();
    signer.Init(true, priv);
    signer.BlockUpdate(tbs, 0, tbs.Length);
    byte[] sealSig = signer.GenerateSignature();

    return new Ofd.Gm.Ses.V4.SESeal(sealInfo, new Org.BouncyCastle.Asn1.DerOctetString(cert.GetEncoded()),
        GMObjectIdentifiers.sm2sign_with_sm3, new Org.BouncyCastle.Asn1.DerBitString(sealSig));
}
