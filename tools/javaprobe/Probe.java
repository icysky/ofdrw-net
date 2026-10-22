import org.ofdrw.archive.convert.OFDArchiveConverter;
import org.ofdrw.core.basicStructure.pageObj.Page;
import org.ofdrw.core.basicStructure.pageObj.layer.CT_Layer;
import org.ofdrw.core.basicStructure.pageObj.layer.PageBlockType;
import org.ofdrw.core.basicStructure.pageObj.layer.block.PathObject;
import org.ofdrw.core.basicStructure.pageObj.layer.block.TextObject;
import org.ofdrw.core.basicType.ST_Box;
import org.ofdrw.font.FontName;
import org.ofdrw.layout.OFDDoc;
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
        Path outDir = Paths.get(args[0]);
        Files.createDirectories(outDir);
        Path report = outDir.resolve("java-probe.txt");

        Path layoutOfd = outDir.resolve("java-layout.ofd");
        buildDocument(layoutOfd);

        try (PrintWriter w = new PrintWriter(Files.newBufferedWriter(report, StandardCharsets.UTF_8))) {
            w.print(signature(layoutOfd));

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
