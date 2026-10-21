import java.util.Locale;
import java.util.Random;

/**
 * STBase.fmt 行为探针：逐行拷贝 ofdrw-core STBase.fmt（2.4.0），
 * 输出边界值与固定种子随机值的格式化结果，供 .NET 侧对照。
 * 输出格式: <tag>\t<bitsHex>\t<javaDoubleToString>\t<fmtResult>
 */
public class ProbeFmt {
    public static int MAX_KEEP_DECIMAL = 3;

    public static String fmt(double d) {
        if (d == (long) d) {
            return String.format("%d", (long) d);
        } else if (-1 < d && d < 1) {
            String str = String.format("%.8f", d);
            if (str.equals("0.00000000")) {
                return "0";
            }
            int len = str.length();
            for (int i = 0; i < len; i++) {
                char c = str.charAt(i);
                if (c - '0' <= 0) {
                    continue;
                }
                if (i + MAX_KEEP_DECIMAL <= len) {
                    return str.substring(0, i + MAX_KEEP_DECIMAL);
                }
                return str.substring(0, len);
            }
            return str;
        } else {
            return String.format("%." + MAX_KEEP_DECIMAL + "f", d);
        }
    }

    static void emit(String tag, double d) {
        System.out.println(tag + "\t" + Long.toHexString(Double.doubleToLongBits(d)) + "\t" + d + "\t" + fmt(d));
    }

    public static void main(String[] args) {
        System.out.println("#locale=" + Locale.getDefault() + " java=" + System.getProperty("java.version"));
        // locale 对照：确认 %f 在默认 locale 下的分隔符
        System.out.println("#fmtLocaleDefault=" + String.format("%.3f", 1234.5678)
                + " fmtROOT=" + String.format(Locale.ROOT, "%.3f", 1234.5678));

        double[] cases = {
                0.0, -0.0, 1.0, -1.0, 0.5, -0.5, 0.999, -0.999,
                2.675, -2.675, 1.005, 0.0005, 1e-8, 1e-9, -1e-9, 5e-9, -5e-9,
                123.4565, 0.12345678, -0.0012, 0.9999999, 100.0, -0.00000001,
                0.001, 0.0009, 25.4, 33.35, 210.0, 297.0, 0.3527, 3.14159265,
                Double.NaN, Double.POSITIVE_INFINITY, Double.NEGATIVE_INFINITY,
                -0.00049999, 0.99995, 7.0 / 3, 1.0 / 3, 2.0 / 3, 0.1 + 0.2,
                1.0005, 1.9995, 2.5, 0.15, 0.25, 0.35, 0.45, 8.835, 16.665
        };
        for (double d : cases) emit("C", d);

        Random r = new Random(42);
        for (int i = 0; i < 3000; i++) {
            double d;
            int sel = i % 5;
            if (sel == 0) d = (r.nextDouble() - 0.5) * 2000;      // 大范围
            else if (sel == 1) d = (r.nextDouble() - 0.5) * 2;    // (-1,1) 核心区
            else if (sel == 2) d = r.nextDouble() * 300;          // 页面尺寸量级
            else if (sel == 3) d = Math.round((r.nextDouble() - 0.5) * 1000 * 1000) / 1000.0; // 3 位小数
            else d = Math.round((r.nextDouble() - 0.5) * 10 * 1e8) / 1e8; // 8 位小数（触发截断分支）
            emit("R", d);
        }
    }
}
