import java.awt.Font;
import java.awt.GraphicsEnvironment;
import java.awt.font.FontRenderContext;
import java.awt.geom.AffineTransform;
import java.awt.geom.Rectangle2D;
import java.util.Locale;

/**
 * AWT 字体度量探针：复刻 FontSetting.box()/EnvFont.FRCtx() 的调用方式，
 * 输出 em 归一化宽度/高度，供 .NET (SkiaSharp/SixLabors) 度量对照。
 * 输出: M\t<font>\t<codepoint>\t<widthEm>\t<heightEm>
 */
public class ProbeFont {
    public static void main(String[] args) {
        System.out.println("#locale=" + Locale.getDefault() + " java=" + System.getProperty("java.version"));
        String[] fonts = {
                "SimSun", "NSimSun", "宋体", "Microsoft YaHei", "微软雅黑",
                "SimHei", "KaiTi", "FangSong", "Times New Roman", "DengXian", "Serif"
        };

        // EnvFont 视角：getAllFonts 索引中的关键字体（fMap 键 = FontName 小写）
        GraphicsEnvironment ge = GraphicsEnvironment.getLocalGraphicsEnvironment();
        System.out.println("#allFontsCount=" + ge.getAllFonts().length);
        for (Font f : ge.getAllFonts()) {
            String fam = f.getFamily();
            String nm = f.getFontName();
            if (fam.toLowerCase(Locale.ROOT).contains("simsun") || fam.contains("宋体")
                    || fam.toLowerCase(Locale.ROOT).contains("yahei") || fam.contains("雅黑")
                    || fam.toLowerCase(Locale.ROOT).contains("times")
                    || fam.toLowerCase(Locale.ROOT).contains("simhei")
                    || fam.toLowerCase(Locale.ROOT).contains("kaiti")
                    || fam.toLowerCase(Locale.ROOT).contains("fangsong")) {
                System.out.println("#IDX\t" + nm + "\t" + fam);
            }
        }

        FontRenderContext frc = new FontRenderContext(new AffineTransform(), true, true);

        StringBuilder test = new StringBuilder();
        for (int i = 32; i <= 126; i++) test.append((char) i); // ASCII
        String hanzi = "的一是了我不人在他有这上们来到时大地为子中你说生国年着就那和要她出也得里后自以会家可下而过天去能对小多然于心学么之都好看起发当没成只如事把还用第样道想作种开美总从无情己面最女但现前些所同日手又行意动方期它头经长儿回位分爱老因很给名法间斯知世什两次使身者被高已亲其进此话常与活正感";
        String hanzi2 = "电子文件存储交换格式版式档阅审批签章验证加密压缩图像矢量化路径填充描边字体轮廓编码解码矩阵变换单位毫米坐标系统页面区块图层注释附件水印超链接目录导航视图书签缩略图";
        String punct = "，。、；：？！“”‘’（）《》〈〉【】〔〕—…·～￥％｜　１２３４５６７８９０ＡＢＣａｂｃ";
        test.append(hanzi).append(hanzi2).append(punct);

        for (String name : fonts) {
            Font f = new Font(name, Font.PLAIN, 100);
            boolean dialog = "Dialog".equals(f.getFamily()) || "DialogInput".equals(f.getFamily());
            System.out.println("#FONT " + name + " -> family=" + f.getFamily()
                    + " fontName=" + f.getFontName()
                    + " canDisplayHan=" + f.canDisplay('中')
                    + (dialog ? " [MISSING-fallback-dialog]" : ""));
            if (dialog) continue;
            for (int i = 0, n = test.length(); i < n; i++) {
                char c = test.charAt(i);
                Rectangle2D r = f.getStringBounds(String.valueOf(c), frc);
                System.out.println("M\t" + name + "\t" + (int) c + "\t"
                        + (r.getWidth() / 100.0) + "\t" + (r.getHeight() / 100.0));
            }
            // 整串测量 vs 单字累加（抽查）
            String s = "中国OFD2026文档，测试。";
            Rectangle2D whole = f.getStringBounds(s, frc);
            double sum = 0;
            for (int i = 0; i < s.length(); i++) sum += f.getStringBounds(String.valueOf(s.charAt(i)), frc).getWidth();
            System.out.println("#WHOLE\t" + name + "\twhole=" + whole.getWidth() / 100.0 + "\tsum=" + sum / 100.0);
        }

        // 线性验证：同一字符不同字号
        Font simsun = new Font("SimSun", Font.PLAIN, 1);
        System.out.println("#LINEAR SimSun 中:");
        for (double size : new double[]{3.7, 5.0, 10.5, 100.0}) {
            Rectangle2D r = simsun.deriveFont((float) size).getStringBounds("中", frc);
            System.out.println("#LIN\t" + size + "\t" + r.getWidth() + "\t" + (r.getWidth() / size));
        }
    }
}
