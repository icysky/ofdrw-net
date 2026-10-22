import org.ofdrw.archive.convert.OFDArchiveConverter;
import org.ofdrw.core.basicStructure.pageObj.Page;
import org.ofdrw.core.basicStructure.pageObj.layer.CT_Layer;
import org.ofdrw.core.basicStructure.pageObj.layer.PageBlockType;
import org.ofdrw.core.basicStructure.pageObj.layer.block.PathObject;
import org.ofdrw.core.basicStructure.pageObj.layer.block.TextObject;
import org.ofdrw.core.basicType.ST_Box;
import org.ofdrw.font.FontName;
import org.ofdrw.layout.OFDDoc;
import org.ofdrw.layout.edit.Annotation;
import org.ofdrw.core.annotation.pageannot.AnnotType;
import org.ofdrw.layout.element.Paragraph;
import org.ofdrw.layout.element.Span;
import org.ofdrw.reader.OFDReader;

import java.io.PrintWriter;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;
import java.util.zip.*;

/**
 * Java 侧探针：用与 C# 端 golden 完全相同的场景生成 OFD，导出「结构签名」，
 * 再执行 OFD-A 转换并导出包结构，供 .NET 端逐字段对拍。
 */
public class Probe {

    public static void main(String[] args) throws Exception {
        // 子命令：validate <ofd> —— 用 Java 侧验签器校验签名/签章
        if (args.length >= 2 && "validate".equals(args[0])) {
            validate(Paths.get(args[1]));
            return;
        }

        Path outDir = Paths.get(args[0]);
        Path sealDer = args.length > 1 ? Paths.get(args[1]) : null;
        Path userP12 = args.length > 2 ? Paths.get(args[2]) : null;
        Files.createDirectories(outDir);
        Path report = outDir.resolve("java-probe.txt");

        Path layoutOfd = outDir.resolve("java-layout.ofd");
        buildDocument(layoutOfd);

        try (PrintWriter w = new PrintWriter(Files.newBufferedWriter(report, StandardCharsets.UTF_8))) {
            w.print(signature(layoutOfd));

            // 场景 8：SES V4 签章（外部 .esl 印章 + PKCS12）→ 签章结构摘要
            if (sealDer != null && userP12 != null && Files.exists(sealDer) && Files.exists(userP12)) {
                Path sealOfd = outDir.resolve("java-seal.ofd");
                buildSealSignedDocument(layoutOfd, sealOfd, userP12, sealDer);
                w.println();
                w.println("### seal");
                w.print(sealSignatureSummary(sealOfd));
            }

            // 场景 7：文本+图像（PublicRes 与 DocumentRes 同时存在）→ 归档转换
            Path fullOfd = outDir.resolve("java-full.ofd");
            buildTextImageDocument(fullOfd, outDir);
            Path fullArchived = outDir.resolve("java-full-archived.ofd");
            w.println();
            w.println("### archive-full");
            try {
                new OFDArchiveConverter().convert(fullOfd, fullArchived);
                w.print(archiveSignature(fullArchived));
            } catch (Exception e) {
                w.print("FAILED " + e.getClass().getSimpleName() + ": " + e.getMessage());
                for (int k = 0; k < Math.min(4, e.getStackTrace().length); k++) {
                    w.print(" | at " + e.getStackTrace()[k]);
                }
                Throwable cause = e.getCause();
                if (cause != null) w.print(" | cause=" + cause.getClass().getSimpleName() + ": " + cause.getMessage());
                if (java.nio.file.Files.exists(fullArchived)) {
                    try (ZipFile z = new ZipFile(fullArchived.toFile())) {
                        w.print(" | outputEntries=" + z.size());
                    } catch (Exception ignored) {
                    }
                }
            }

            // 场景 6：加密（口令）→ 加密包结构摘要
            Path encOfd = outDir.resolve("java-encrypted.ofd");
            buildEncryptedDocument(layoutOfd, encOfd);
            w.println();
            w.println("### encryption");
            w.print(encryptionSummary(encOfd));

            // 场景 5：数字签名（GB/T 35275 容器）→ 签名结构摘要
            Path signedOfd = outDir.resolve("java-signed.ofd");
            buildSignedDocument(layoutOfd, signedOfd);
            w.println();
            w.println("### signature");
            w.print(signatureSummary(signedOfd));

            // 场景 4：水印（分页注释平铺）→ 结构签名
            Path wmOfd = outDir.resolve("java-watermark.ofd");
            buildWatermarkDocument(layoutOfd, wmOfd);
            w.println();
            w.println("### watermark");
            w.print(watermarkSignature(wmOfd));

            // 场景 3：注释（修改模式写入）→ 注释结构签名
            Path annotOfd = outDir.resolve("java-annot.ofd");
            buildAnnotationDocument(layoutOfd, annotOfd);
            w.println();
            w.println("### annotation");
            w.print(annotationSignature(annotOfd));

            // 场景 2：含图像（DocumentRes 存在）→ 归档转换 + 包条目
            Path imgOfd = outDir.resolve("java-image.ofd");
            buildImageDocument(imgOfd, outDir);
            Path imgArchived = outDir.resolve("java-image-archived.ofd");
            w.println();
            w.println("### archive-image");
            try {
                new OFDArchiveConverter().convert(imgOfd, imgArchived);
                w.print(archiveSignature(imgArchived));
            } catch (Exception e) {
                w.print("FAILED " + e.getClass().getSimpleName() + ": " + e.getMessage());
            }

            Path archived = outDir.resolve("java-archived.ofd");
            try {
                new OFDArchiveConverter().convert(layoutOfd, archived);
                w.println();
                w.print(archiveSignature(archived));
            } catch (Exception e) {
                w.println();
                w.print("archive=FAILED " + e.getClass().getSimpleName() + ": " + e.getMessage());
            }
        }

        System.out.println("PROBE-OK " + report.toAbsolutePath());
    }

    private static void buildDocument(Path out) throws Exception {
        try (OFDDoc doc = new OFDDoc(out)) {
            Paragraph p1 = new Paragraph(80d, null);
            p1.add(new Span("Golden测试").setFontSize(5d).setFont(FontName.TimesNewRoman.font()));
            doc.add(p1);

            Paragraph p2 = new Paragraph(60d, null);
            p2.add(new Span("second line").setFontSize(4d).setFont(FontName.TimesNewRoman.font()));
            doc.add(p2);
        }
    }

    private static String signature(Path ofd) throws Exception {
        StringBuilder sb = new StringBuilder();
        try (OFDReader reader = new OFDReader(ofd)) {
            sb.append("pages=").append(reader.getNumberOfPages()).append('\n');
            sb.append("docType=").append(reader.getOFDDir().getOfd().getDocType()).append('\n');

            for (int i = 1; i <= reader.getNumberOfPages(); i++) {
                Page page = reader.getPage(i);
                List<CT_Layer> layers = page.getContent() == null
                        ? Collections.emptyList() : page.getContent().getLayers();
                sb.append("page").append(i).append(".layers=").append(layers.size()).append('\n');

                for (CT_Layer layer : layers) {
                    List<PageBlockType> blocks = layer.getPageBlocks();
                    sb.append("page").append(i).append(".layer[").append(layer.getType())
                            .append("].blocks=").append(blocks.size()).append('\n');
                    walk(blocks, sb, "page" + i);
                }
            }
        }
        return sb.toString();
    }

    private static void walk(List<PageBlockType> blocks, StringBuilder sb, String prefix) {
        for (PageBlockType block : blocks) {
            if (block instanceof TextObject) {
                TextObject text = (TextObject) block;
                StringBuilder content = new StringBuilder();
                text.getTextCodes().forEach(c -> content.append(c.getContent() == null ? "" : c.getContent()));
                sb.append(prefix).append(".text \"").append(content).append("\" size=").append(fmt(text.getSize()))
                        .append(" bnd=").append(box(text.getBoundary()))
                        .append(" font=").append(text.getFont() != null)
                        .append(" codes=").append(text.getTextCodes().size()).append('\n');
            } else if (block instanceof PathObject) {
                PathObject path = (PathObject) block;
                sb.append(prefix).append(".path data=\"").append(path.getAbbreviatedData())
                        .append("\" bnd=").append(box(path.getBoundary()))
                        .append(" stroke=").append(path.getStroke())
                        .append(" fill=").append(path.getFill()).append('\n');
            } else if (block instanceof org.ofdrw.core.basicStructure.pageObj.layer.block.CT_PageBlock) {
                org.ofdrw.core.basicStructure.pageObj.layer.block.CT_PageBlock pb =
                        (org.ofdrw.core.basicStructure.pageObj.layer.block.CT_PageBlock) block;
                sb.append(prefix).append(".pageblock children=").append(pb.getPageBlocks().size()).append('\n');
                walk(pb.getPageBlocks(), sb, prefix + "/pb");
            } else {
                sb.append(prefix).append(".other ").append(block.getClass().getSimpleName()).append('\n');
            }
        }
    }

    /// <summary>Java 侧验签：按签名类型自动选择 GBT35275 / SESV4 验签器。</summary>
    private static void validate(Path ofd) throws Exception {
        String type;
        try (ZipFile zip = new ZipFile(ofd.toFile(), StandardCharsets.UTF_8)) {
            ZipEntry e = zip.getEntry("Doc_0/Signs/Signatures.xml");
            if (e == null) {
                System.out.println("VALIDATE-FAILED no Signatures.xml");
                return;
            }
            try (java.io.InputStream in = zip.getInputStream(e)) {
                String xml = new String(in.readAllBytes(), StandardCharsets.UTF_8);
                type = firstMatch(xml, "Type=\"([^\"]+)\"");
            }
        }

        try (OFDReader reader = new OFDReader(ofd);
             org.ofdrw.sign.verify.OFDValidator validator = new org.ofdrw.sign.verify.OFDValidator(reader)) {
            if ("Seal".equals(type)) {
                validator.setValidator(new org.ofdrw.sign.verify.container.SESV4ValidateContainer());
            } else {
                validator.setValidator(new org.ofdrw.sign.verify.container.GBT35275ValidateContainer());
            }
            validator.exeValidate();
            System.out.println("VALIDATE-OK type=" + type);
        } catch (Exception ex) {
            System.out.println("VALIDATE-FAILED type=" + type + " :: " + ex.getClass().getSimpleName() + ": " + ex.getMessage());
        }
    }

    private static void buildSealSignedDocument(Path src, Path out, Path p12, Path der) throws Exception {
        java.security.PrivateKey priv = org.ofdrw.gm.cert.PKCS12Tools.ReadPrvKey(p12, "private", "777777");
        java.security.cert.Certificate cert = org.ofdrw.gm.cert.PKCS12Tools.ReadUserCert(p12, "private", "777777");
        org.ofdrw.gm.ses.v4.SESeal seal = org.ofdrw.gm.ses.v4.SESeal.getInstance(Files.readAllBytes(der));

        try (OFDReader reader = new OFDReader(src);
             org.ofdrw.sign.OFDSigner signer = new org.ofdrw.sign.OFDSigner(reader, out)) {
            signer.setSignContainer(new org.ofdrw.sign.signContainer.SESV4Container(priv, seal, cert)).exeSign();
        }
    }

    private static String sealSignatureSummary(Path ofd) throws Exception {
        StringBuilder sb = new StringBuilder();
        java.util.Map<String, byte[]> entries = new java.util.LinkedHashMap<>();
        try (ZipFile zip = new ZipFile(ofd.toFile(), StandardCharsets.UTF_8)) {
            Enumeration<? extends ZipEntry> e = zip.entries();
            while (e.hasMoreElements()) {
                ZipEntry ze = e.nextElement();
                if (ze.isDirectory()) continue;
                try (java.io.InputStream in = zip.getInputStream(ze)) {
                    entries.put(ze.getName(), in.readAllBytes());
                }
            }
        }
        List<String> names = new ArrayList<>();
        for (String n : entries.keySet()) if (n.contains("Sign")) names.add(n);
        Collections.sort(names);
        for (String n : names) sb.append("entry=").append(n).append('\n');

        String sigList = new String(entries.getOrDefault("Doc_0/Signs/Signatures.xml", new byte[0]), StandardCharsets.UTF_8);
        String sig = new String(entries.getOrDefault("Doc_0/Signs/Sign_0/Signature.xml", new byte[0]), StandardCharsets.UTF_8);
        sb.append("signatures=").append(count(sigList, "<ofd:Signature "))
                .append(" type=").append(firstMatch(sigList, "Type=\"([^\"]+)\""))
                .append(" hasSealElement=").append(sig.contains("<ofd:Seal") ? 1 : 0)
                .append(" sealFile=").append(entries.containsKey("Doc_0/Signs/Sign_0/Seal.esl") ? 1 : 0)
                .append(" references=").append(count(sig, "<ofd:Reference "))
                .append(" provider=").append(firstMatch(sig, "ProviderName=\"([^\"]+)\""))
                .append('\n');
        return sb.toString();
    }

    private static void buildTextImageDocument(Path out, Path workDir) throws Exception {
        java.awt.image.BufferedImage bi = new java.awt.image.BufferedImage(8, 8, java.awt.image.BufferedImage.TYPE_INT_RGB);
        java.awt.Graphics2D g = bi.createGraphics();
        g.setColor(java.awt.Color.WHITE);
        g.fillRect(0, 0, 8, 8);
        g.dispose();
        Path png = workDir.resolve("full.png");
        javax.imageio.ImageIO.write(bi, "PNG", png.toFile());

        try (OFDDoc doc = new OFDDoc(out)) {
            Paragraph p = new Paragraph(80d, null);
            p.add(new Span("全文").setFontSize(5d));
            doc.add(p);
            doc.add(new org.ofdrw.layout.element.Img(20, 20, png));
        }
    }

    private static void buildEncryptedDocument(Path src, Path out) throws Exception {
        try (org.ofdrw.crypto.OFDEncryptor encryptor = new org.ofdrw.crypto.OFDEncryptor(src, out)) {
            encryptor.addUser(new org.ofdrw.crypto.enryptor.UserPasswordEncryptor("张三", "12345678"));
            encryptor.encrypt();
        }
    }

    private static String encryptionSummary(Path ofd) throws Exception {
        StringBuilder sb = new StringBuilder();
        java.util.Map<String, byte[]> entries = new java.util.LinkedHashMap<>();
        try (ZipFile zip = new ZipFile(ofd.toFile(), StandardCharsets.UTF_8)) {
            Enumeration<? extends ZipEntry> e = zip.entries();
            while (e.hasMoreElements()) {
                ZipEntry ze = e.nextElement();
                if (ze.isDirectory()) continue;
                try (java.io.InputStream in = zip.getInputStream(ze)) {
                    entries.put(ze.getName(), in.readAllBytes());
                }
            }
        }
        List<String> names = new ArrayList<>(entries.keySet());
        Collections.sort(names);
        for (String n : names) sb.append("entry=").append(n).append('\n');

        String enc = new String(entries.getOrDefault("Encryptions.xml", new byte[0]), StandardCharsets.UTF_8);
        sb.append("encryptInfos=").append(count(enc, "<ofd:EncryptInfo "))
                .append(" scope=").append(firstMatch(enc, "EncryptScope>([^<]+)<"))
                .append(" provider=").append(firstMatch(enc, "Provider [^>]*Name=\"([^\"]+)\""))
                .append(" company=").append(firstMatch(enc, "Provider [^>]*Company=\"([^\"]+)\""))
                .append(" seed=").append(firstMatch(enc, "DecryptSeedLoc>([^<]+)<"))
                .append(" map=").append(firstMatch(enc, "EntriesMapLoc>([^<]+)<"))
                .append('\n');

        return sb.toString();
    }

    private static void buildSignedDocument(Path src, Path out) throws Exception {
        java.security.Security.addProvider(new org.bouncycastle.jce.provider.BouncyCastleProvider());

        java.security.KeyPairGenerator kpg = java.security.KeyPairGenerator.getInstance("EC", "BC");
        kpg.initialize(new java.security.spec.ECGenParameterSpec("sm2p256v1"));
        java.security.KeyPair kp = kpg.generateKeyPair();

        org.bouncycastle.asn1.x500.X500Name subject = new org.bouncycastle.asn1.x500.X500Name("CN=Probe,O=OFD,C=CN");
        java.math.BigInteger serial = java.math.BigInteger.valueOf(100L);
        java.util.Date notBefore = new java.util.Date(System.currentTimeMillis() - 86400000L);
        java.util.Date notAfter = new java.util.Date(System.currentTimeMillis() + 86400000L);

        org.bouncycastle.cert.jcajce.JcaX509v3CertificateBuilder builder =
                new org.bouncycastle.cert.jcajce.JcaX509v3CertificateBuilder(
                        subject, serial, notBefore, notAfter, subject, kp.getPublic());
        org.bouncycastle.operator.ContentSigner cs =
                new org.bouncycastle.operator.jcajce.JcaContentSignerBuilder("SM3withSM2")
                        .setProvider("BC").build(kp.getPrivate());
        java.security.cert.X509Certificate cert =
                new org.bouncycastle.cert.jcajce.JcaX509CertificateConverter()
                        .setProvider("BC").getCertificate(builder.build(cs));

        try (OFDReader reader = new OFDReader(src);
             org.ofdrw.sign.OFDSigner signer = new org.ofdrw.sign.OFDSigner(reader, out)) {
            signer.setSignContainer(new org.ofdrw.sign.signContainer.GBT35275DSContainer(cert, kp.getPrivate())).exeSign();
        }
    }

    private static String signatureSummary(Path ofd) throws Exception {
        StringBuilder sb = new StringBuilder();
        List<String> names = new ArrayList<>();
        java.util.Map<String, byte[]> entries = new java.util.LinkedHashMap<>();

        try (ZipFile zip = new ZipFile(ofd.toFile(), StandardCharsets.UTF_8)) {
            Enumeration<? extends ZipEntry> e = zip.entries();
            while (e.hasMoreElements()) {
                ZipEntry ze = e.nextElement();
                if (ze.isDirectory()) continue;
                try (java.io.InputStream in = zip.getInputStream(ze)) {
                    entries.put(ze.getName(), in.readAllBytes());
                }
            }
        }
        for (String n : entries.keySet()) if (n.contains("Sign")) names.add(n);
        Collections.sort(names);
        for (String n : names) sb.append("entry=").append(n).append('\n');

        String sigList = new String(entries.getOrDefault("Doc_0/Signs/Signatures.xml", new byte[0]), StandardCharsets.UTF_8);
        String sig = new String(entries.getOrDefault("Doc_0/Signs/Sign_0/Signature.xml", new byte[0]), StandardCharsets.UTF_8);

        sb.append("signatures=").append(count(sigList, "<ofd:Signature "))
                .append(" type=").append(firstMatch(sigList, "Type=\"([^\"]+)\""))
                .append(" provider=").append(firstMatch(sig, "ProviderName=\"([^\"]+)\""))
                .append(" method=").append(firstMatch(sig, "SignatureMethod>([^<]+)<"))
                .append(" checkMethod=").append(firstMatch(sig, "CheckMethod=\"([^\"]+)\""))
                .append(" references=").append(count(sig, "<ofd:Reference "))
                .append(" signedValue=").append(entries.containsKey("Doc_0/Signs/Sign_0/SignedValue.dat") ? 1 : 0)
                .append(" seal=").append(entries.containsKey("Doc_0/Signs/Sign_0/Seal.esl") ? 1 : 0)
                .append(" maxSignId=").append(firstMatch(sigList, "MaxSignId>([^<]+)<"))
                .append('\n');

        return sb.toString();
    }
    private static int count(String text, String needle) {
        int c = 0, i = 0;
        while ((i = text.indexOf(needle, i)) >= 0) { c++; i += needle.length(); }
        return c;
    }

    private static String firstMatch(String text, String regex) {
        java.util.regex.Matcher m = java.util.regex.Pattern.compile(regex).matcher(text);
        return m.find() ? m.group(1) : "none";
    }
    private static void buildWatermarkDocument(Path src, Path out) throws Exception {
        try (OFDReader reader = new OFDReader(src); OFDDoc doc = new OFDDoc(reader, out)) {
            org.ofdrw.layout.edit.Watermark wm = new org.ofdrw.layout.edit.Watermark(org.ofdrw.layout.PageLayout.A4())
                    .setValue("CONF")
                    .setGlobalAlpha(0.2d)
                    .setAngle(30d)
                    .setIntervalX(40d)
                    .setIntervalY(40d);
            doc.addWatermark(wm);
        }
    }

    private static String watermarkSignature(Path ofd) throws Exception {
        StringBuilder sb = new StringBuilder();
        List<String> names = new ArrayList<>();
        try (ZipFile zip = new ZipFile(ofd.toFile(), StandardCharsets.UTF_8)) {
            Enumeration<? extends ZipEntry> e = zip.entries();
            while (e.hasMoreElements()) {
                String n = e.nextElement().getName();
                if (n.contains("Annot")) names.add(n);
            }
        }
        Collections.sort(names);
        for (String n : names) sb.append("entry=").append(n).append('\n');

        try (OFDReader reader = new OFDReader(ofd)) {
            for (org.ofdrw.reader.model.AnnotionEntity entity : reader.getAnnotationEntities()) {
                sb.append("page=").append(entity.getPageId())
                        .append(" annots=").append(entity.getAnnots().size()).append('\n');
                for (org.ofdrw.core.annotation.pageannot.Annot a : entity.getAnnots()) {
                    int blocks = a.getAppearance() == null ? 0 : a.getAppearance().getPageBlocks().size();
                    sb.append("annot type=").append(a.getType())
                            .append(" visible=").append(a.getVisible())
                            .append(" blocks=").append(blocks)
                            .append(" bnd=").append(box(a.getAppearance() == null ? null : a.getAppearance().getBoundary())).append('\n');
                }
            }
        }
        return sb.toString();
    }

    private static void buildAnnotationDocument(Path src, Path out) throws Exception {
        try (OFDReader reader = new OFDReader(src); OFDDoc doc = new OFDDoc(reader, out)) {
            Annotation annot = new Annotation(new ST_Box(10, 10, 20, 20),
                    AnnotType.Path,
                    ctx -> {
                        ctx.setLineWidth(0.5);
                        ctx.beginPath();
                        ctx.moveTo(0, 0);
                        ctx.lineTo(10, 10);
                        ctx.stroke();
                    });
            annot.setCreator("probe");
            doc.addAnnotation(1, annot);
        }
    }

    private static String annotationSignature(Path ofd) throws Exception {
        StringBuilder sb = new StringBuilder();
        List<String> names = new ArrayList<>();
        try (ZipFile zip = new ZipFile(ofd.toFile(), StandardCharsets.UTF_8)) {
            Enumeration<? extends ZipEntry> e = zip.entries();
            while (e.hasMoreElements()) {
                String n = e.nextElement().getName();
                if (n.contains("Annot")) names.add(n);
            }
        }
        Collections.sort(names);
        for (String n : names) sb.append("entry=").append(n).append('\n');

        try (OFDReader reader = new OFDReader(ofd)) {
            for (org.ofdrw.reader.model.AnnotionEntity entity : reader.getAnnotationEntities()) {
                sb.append("page=").append(entity.getPageId())
                        .append(" annots=").append(entity.getAnnots().size()).append('\n');
                for (org.ofdrw.core.annotation.pageannot.Annot a : entity.getAnnots()) {
                    sb.append("annot type=").append(a.getType())
                            .append(" visible=").append(a.getVisible())
                            .append(" readonly=").append(a.getReadOnly())
                            .append(" bnd=").append(box(a.getAppearance() == null ? null : a.getAppearance().getBoundary())).append('\n');
                }
            }
        }
        return sb.toString();
    }

    private static void buildImageDocument(Path out, Path workDir) throws Exception {
        java.awt.image.BufferedImage bi = new java.awt.image.BufferedImage(8, 8, java.awt.image.BufferedImage.TYPE_INT_RGB);
        java.awt.Graphics2D g = bi.createGraphics();
        g.setColor(java.awt.Color.WHITE);
        g.fillRect(0, 0, 8, 8);
        g.setColor(java.awt.Color.RED);
        g.fillRect(0, 0, 4, 4);
        g.dispose();
        Path png = workDir.resolve("probe.png");
        javax.imageio.ImageIO.write(bi, "PNG", png.toFile());

        try (OFDDoc doc = new OFDDoc(out)) {
            doc.add(new org.ofdrw.layout.element.Img(20, 20, png));
        }
    }

    private static String archiveSignature(Path ofd) throws Exception {
        StringBuilder sb = new StringBuilder();
        try (OFDReader reader = new OFDReader(ofd)) {
            sb.append("docType=").append(reader.getOFDDir().getOfd().getDocType()).append('\n');
            boolean hasSig = false;
            try {
                hasSig = reader.getDefaultSignatures() != null
                        && !reader.getDefaultSignatures().getSignatures().isEmpty();
            } catch (Exception ignored) {
            }
            sb.append("hasSignatures=").append(hasSig).append('\n');
        }
        List<String> names = new ArrayList<>();
        try (ZipFile zip = new ZipFile(ofd.toFile(), StandardCharsets.UTF_8)) {
            Enumeration<? extends ZipEntry> e = zip.entries();
            while (e.hasMoreElements()) names.add(e.nextElement().getName());
        }
        Collections.sort(names);
        for (String n : names) sb.append("entry=").append(n).append('\n');
        return sb.toString();
    }

    private static String fmt(Double v) {
        if (v == null) return "none";
        String s = String.format(Locale.ROOT, "%.3f", v);
        s = s.replaceAll("0+$", "").replaceAll("\\.$", "");
        return s;
    }

    private static String box(ST_Box box) {
        if (box == null) return "none";
        return fmt(box.getTopLeftX()) + "," + fmt(box.getTopLeftY()) + ","
                + fmt(box.getWidth()) + "," + fmt(box.getHeight());
    }
}