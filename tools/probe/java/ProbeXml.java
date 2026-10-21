import org.dom4j.Document;
import org.dom4j.DocumentHelper;
import org.dom4j.Element;
import org.dom4j.io.XMLWriter;
import org.ofdrw.core.Const;
import org.ofdrw.pkg.tool.OFDNameSpaceModifier;

import java.io.ByteArrayOutputStream;
import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.Locale;

/**
 * dom4j 序列化字节探针：复刻 ElemCup.dump / dumpUpNS 的输出行为，
 * 输出 UTF-8 文本与 HEX，供 .NET XmlWriter 复刻逐字节对照。
 */
public class ProbeXml {

    static byte[] dump(Element e) throws IOException {
        Document doc = DocumentHelper.createDocument();
        if (e.getDocument() != null) {
            e = (Element) e.clone();
        }
        doc.add(e);
        ByteArrayOutputStream bout = new ByteArrayOutputStream();
        XMLWriter w = new XMLWriter(bout);
        w.write(doc);
        w.close();
        return bout.toByteArray();
    }

    static byte[] dumpUpNS(Element e) throws IOException {
        Document doc = DocumentHelper.createDocument();
        if (e.getDocument() != null) {
            e = (Element) e.clone();
        }
        doc.add(e);
        doc.accept(new OFDNameSpaceModifier());
        ByteArrayOutputStream bout = new ByteArrayOutputStream();
        XMLWriter w = new XMLWriter(bout);
        w.write(doc);
        w.close();
        return bout.toByteArray();
    }

    static void report(String tag, byte[] b) {
        System.out.println("=== " + tag + " len=" + b.length);
        System.out.println(new String(b, StandardCharsets.UTF_8));
        StringBuilder hex = new StringBuilder(b.length * 2);
        for (byte x : b) hex.append(String.format("%02X", x));
        System.out.println("HEX:" + hex);
    }

    public static void main(String[] args) throws Exception {
        System.out.println("#locale=" + Locale.getDefault());

        // 1. 标准 OFD.xml：ofd 命名空间、属性顺序混合、浮点、中文、特殊字符、空元素
        Element ofd = DocumentHelper.createElement(new org.dom4j.QName("OFD", Const.OFD_NAMESPACE));
        ofd.addAttribute("DocType", "OFD").addAttribute("Version", "2.0");
        Element docRoot = ofd.addElement(new org.dom4j.QName("DocBody", Const.OFD_NAMESPACE));
        Element docInfo = docRoot.addElement(new org.dom4j.QName("DocInfo", Const.OFD_NAMESPACE));
        docInfo.addElement(new org.dom4j.QName("Title", Const.OFD_NAMESPACE)).setText("测试文档<Title>&\"Quote\"");
        docInfo.addElement(new org.dom4j.QName("Author", Const.OFD_NAMESPACE)).setText("张三 O'Brien");
        docInfo.addElement(new org.dom4j.QName("DocID", Const.OFD_NAMESPACE)).setText("FFFF-1111");
        Element cd = docRoot.addElement(new org.dom4j.QName("CommonData", Const.OFD_NAMESPACE));
        Element pg = cd.addElement(new org.dom4j.QName("PageSpace", Const.OFD_NAMESPACE));
        pg.addAttribute("PhysicalBox", "210 297").addAttribute("Apply", "1");
        Element selfClosed = cd.addElement(new org.dom4j.QName("VirtualBox", Const.OFD_NAMESPACE));
        selfClosed.addAttribute("Container", "");
        Element emptyText = cd.addElement(new org.dom4j.QName("Empty", Const.OFD_NAMESPACE));
        // 属性值中的特殊字符与空格
        pg.addAttribute("Note", "a&b<c>d\"e'f  g");
        // 文本中的换行/制表符
        Element multi = cd.addElement(new org.dom4j.QName("MultiLine", Const.OFD_NAMESPACE));
        multi.setText("line1\nline2\tend");
        report("std-ofd", dump(ofd));

        // 2. 脏文件（无命名空间） → dumpUpNS 统一改写
        Element dirty = DocumentHelper.createElement("Document");
        dirty.addAttribute("DocType", "OFD");
        Element body = dirty.addElement("DocBody");
        body.addElement("DocID").setText("X1");
        Element res = body.addElement("Res");
        res.addAttribute("BaseLoc", "Res/рes.xml"); // 非 ASCII 路径
        report("dirty-upns", dumpUpNS(dirty));

        // 3. 默认命名空间（http://www.ofdspec.org/2016 无前缀）→ 改写为 ofd: 前缀
        Element nsDefault = DocumentHelper.createElement(new org.dom4j.QName("OFD",
                new org.dom4j.Namespace("", Const.OFD_NAMESPACE_URI)));
        nsDefault.addElement(new org.dom4j.QName("DocBody", new org.dom4j.Namespace("", Const.OFD_NAMESPACE_URI)))
                .addElement(new org.dom4j.QName("DocID", new org.dom4j.Namespace("", Const.OFD_NAMESPACE_URI)))
                .setText("Y2");
        report("nsdefault-upns", dumpUpNS(nsDefault));

        // 4. 错误命名空间 → 改写
        Element wrongNs = DocumentHelper.createElement(new org.dom4j.QName("OFD",
                new org.dom4j.Namespace("ofd", "http://wrong.example.com/ofd")));
        wrongNs.addElement(new org.dom4j.QName("DocBody", wrongNs.getNamespace())).setText("Z");
        report("wrongns-upns", dumpUpNS(wrongNs));

        // 5. 含 \r\n 文本的读入→再序列化（行尾规范化验证）
        String src = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Doc xmlns=\"http://www.ofdspec.org/2016\"><T>a\r\nb</T><U>p\rq</U></Doc>";
        org.dom4j.io.SAXReader reader = new org.dom4j.io.SAXReader();
        Document parsed = reader.read(new ByteArrayInputStream(src.getBytes(StandardCharsets.UTF_8)));
        report("crlf-roundtrip", dump(parsed.getRootElement()));

        // 6. CDATA 与注释
        Element cdDoc = DocumentHelper.createElement("C");
        cdDoc.addCDATA("raw <&> data");
        cdDoc.addComment(" a comment ");
        cdDoc.addCDATA("");
        report("cdata-comment", dump(cdDoc));

        // 7. 属性顺序保持（乱序插入）
        Element order = DocumentHelper.createElement("O");
        order.addAttribute("Z", "1").addAttribute("A", "2").addAttribute("M", "3").addAttribute("B", "4");
        report("attr-order", dump(order));
    }
}
