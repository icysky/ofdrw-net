# OFDRW → .NET 10 移植：高风险区复检报告（实证版）

> 日期：2026-10-21
> 前置文档：`docs/ofdrw-net10-porting-analysis.md`（结构分析）
> 本文目标：**用实测证据回答"高风险区能否自行实现"**，只分析不实现。
> 复检环境：本机 OpenJDK 21.0.12.1（`C:\Program Files\Eclipse Adoptium\jdk-21.0.12.101-hotspot`，无 Maven，探针用 javac + 单 jar）+ .NET SDK 10.0.402 + Windows 11 字体环境。

---

## 0. 结论速览

| # | 高风险区 | 之前判定 | 复检判定 | 自行实现可行性 |
|---|---|---|---|---|
| 1 | `STBase.fmt` 数字格式化 | 高（Java Formatter 语义） | **低风险** | ✅ 已实证：3049 个 golden 值 100% 一致，复刻约 25 行 |
| 2 | dom4j XML 序列化字节 | 中高 | **低风险** | ✅ 已实证：自写序列化器 7/7 场景字节级一致 |
| 3 | AWT 字体度量（排版核心） | 高 | **低风险** | ✅ 已实证：8 种物理字体 × 360 字符 0 偏差（SkiaSharp） |
| 4 | 字体名解析（中文名/逻辑字体） | 未识别 | **中风险（新增）** | ⚠️ 可实现：需自写别名表 + 本地化名解析 |
| 5 | AWT 行高口径 | 未识别 | **低风险（新增）** | ⚠️ 需按 AWT 口径自算行高（差异已知、可校准） |
| 6 | SixLabors.Fonts | 中（构建告警） | **排除** | ❌ Release 构建直接 error（许可强校验），统一 SkiaSharp |
| 7 | 签名链路序列化耦合 | 未明确 | **确认且已满足** | ✅ 签名输入=落盘文件字节，字节一致是互验硬前提（已实测满足） |
| 8 | JBIG2 解码 | 高 | **高风险维持** | ❌ 无 .NET 托管实现，需原生依赖或功能取舍 |
| 9 | PDF→OFD（Graphics2D 回调架构） | 高 | **高风险维持（最大单项工时）** | ⚠️ 可行但需换架构：PDFium 对象枚举 / MuPDF GetDrawings |
| 10 | converter/font（5.4k 行） | 高 | **中风险** | ⚠️ 实为 PDFBox fontbox TTF 解析器内嵌拷贝，可机械直译 |
| 11 | Java 平台行为泄漏点 | 未系统排查 | **低风险** | ✅ 仅 String.hashCode 去重 ×3 处，复刻 Java 算法即可 |

**总体判定：可以自行实现。** 原分析中"确定性核心"三件套（fmt / XML 字节 / 度量）全部实测可复刻；
真正的高风险收敛为两项：**JBIG2 解码**（技术依赖问题）与 **PDF→OFD 架构替换**（工作量问题），
二者都不构成"不可行"，但 PDF→OFD 建议单独排期或做保真度分级。

探针与 golden 基准保留在 `tools/probe/`，可直接作为移植时的回归测试集。

---

## 1. 复检方法

本次复检与上次纯源码阅读不同——**搭建了 Java↔.NET 双侧探针做黑盒对照**：

```
tools/probe/
├── java/                  # Java 探针（javac 直接编译，无需 Maven）
│   ├── ProbeFmt.java      # STBase.fmt 精确拷贝，输出 3049 个值（49 边界 + 3000 固定种子随机）
│   ├── ProbeXml.java      # dom4j 序列化 7 场景，输出 UTF-8 文本 + HEX 字节
│   ├── ProbeFont.java     # AWT 度量，11 字体 × 360 字符，em 归一化输出
│   └── org/ofdrw/...      # 直拷 ofdrw-core/Const.java、ofdrw-pkg/OFDNameSpaceModifier.java
├── net/                   # .NET 10 探针（console，net10.0，SkiaSharp 3.119.0）
│   └── Program.cs         # fmt 复刻对照 / 自写序列化器字节对照 / SkiaSharp 度量对照
├── fmt-java.txt           # golden：3049 行 (tag, bitsHex, javaStr, fmtResult)
├── xml-java.txt           # golden：7 场景 HEX 字节
└── font-java.txt          # golden：3960 行度量值 + 字体索引信息
```

对照口径：double 以 IEEE-754 位模式十六进制传递（`Double.doubleToLongBits` ↔ `BitConverter.DoubleToInt64Bits`），
消除字符串解析歧义。

---

## 2. 实测一：STBase.fmt —— 可自行实现 ✅

### 2.1 差异根因（探针抓到的唯一差异）

Java `String.format("%.3f", 1.0005)` → `"1.001"`，而 .NET `d.ToString("F3")` → `"1.000"`。

根因：**Java Formatter 的 `%f` 是对"最短往返十进制表示"做 HALF_UP**（`FormattedFloatingDecimal` 基于
FloatingDecimal 的最短表示再舍入）；.NET 的 `"F3"` 是对**二进制精确值**（1.00049999999999994…）舍入。
1.0005 的 double 位模式为 `0x3FF0020C49BA5E35`（略小于 1.0005），两种语义在此分叉。

### 2.2 已验证的复刻实现（探针 `net/Program.cs`，3049/3049 全绿）

```csharp
static string JavaF(double d, int digits)
{
    if (double.IsNaN(d)) return "NaN";
    if (double.IsPositiveInfinity(d)) return "Infinity";
    if (double.IsNegativeInfinity(d)) return "-Infinity";
    try
    {
        string shortest = d.ToString("R", CultureInfo.InvariantCulture); // 最短往返
        decimal m = decimal.Parse(shortest, NumberStyles.Float, CultureInfo.InvariantCulture);
        decimal rounded = Math.Round(m, digits, MidpointRounding.AwayFromZero);
        string r = rounded.ToString("F" + digits, CultureInfo.InvariantCulture);
        if (m < 0 && rounded == 0m) r = "-" + r;   // Java 负零保留负号：-1e-9 %.8f → "-0.00000000"
        return r;
    }
    catch (OverflowException) // 次正规数（5E-324）decimal 下溢 → 十进制上等同 0
    {
        return (0m).ToString("F" + digits, CultureInfo.InvariantCulture);
    }
}
```

外层 `fmt` 的三分支结构（整数直接 `(long)`；(-1,1) 用 %.8f 后"自第一个非零字符截 3 字符"；其余 %.3f）
为纯字符串逻辑，逐行直译即可。

### 2.3 必须复刻的"怪"行为清单（已进 golden 集）

| 输入 | Java 输出 | 说明 |
|---|---|---|
| `0.5` | `0.500` | 截断保留**字符数**（含尾随零），不是 3 位有效数字 |
| `0.0005` | `0.000500` | 同上，6 位小数 |
| `-1e-9` | `-0.00000000` | 负零不短路（只有 `+"0.00000000"` 短路为 `0`） |
| `0.3527` | `0.352` | 截断**不**四舍五入（(-1,1) 分支） |
| `1.9995` | `2.000` | HALF_UP 基于最短表示 |
| `-0.0` | `0` | `-0.0 == (long)-0.0` 命中整数分支 |
| `NaN` / `∞` | `NaN` / `Infinity` | .NET 默认输出 `PositiveInfinity`，需特判 |

locale 注意：实测 zh-CN 下 `%f` 小数点为 `.`，与 ROOT 一致；移植时固定 InvariantCulture 即可。

---

## 3. 实测二：dom4j XML 序列化字节 —— 可自行实现 ✅

### 3.1 dom4j 输出契约（探针 `xml-java.txt` 的字节级事实）

以 `ElemCup.dump`（`new XMLWriter(OutputStream)` 默认 OutputFormat）为准：

1. 声明：`<?xml version="1.0" encoding="UTF-8"?>`，**UTF-8 大写**，声明后有**一个 `\n`**，无 BOM，文件尾无换行；
2. 文本转义仅 `& < >`（`"`、`'` 原样）；属性值转义 `& < > "`（`'` 原样）；
3. 空元素自闭合 `<ofd:Empty/>`；空属性 `Container=""` 保留；
4. 文本中 `\n` `\t` 原样输出（无转义）；**读入时 SAX 行尾规范化：`\r\n`→`\n`、`\r`→`\n`**（落盘字节统一 `\n`）；
5. CDATA 原样保留（含空 `<![CDATA[]]>`），注释原样保留；
6. 属性顺序 = 插入顺序（不排序）；
7. `OFDNameSpaceModifier.dumpUpNS`：无论源文件是无命名空间/默认命名空间/错误命名空间，整树改写为
   `ofd:` 前缀 + 根节点单条 `xmlns:ofd="http://www.ofdspec.org/2016"` 声明；
8. 非 ASCII 属性值原样 UTF-8 输出（实测西里尔字符）。

### 3.2 对照结果

.NET 侧自写 80 行轻量序列化器（MiniDom + 按上述契约输出），**7/7 场景 HEX 完全一致**：
`std-ofd(517B)`、`dirty-upns(207B)`、`nsdefault-upns(150B)`、`wrongns-upns(126B)`、
`crlf-roundtrip(106B)`、`cdata-comment(100B)`、`attr-order(67B)`。

实现提示：不要用 `System.Xml.XmlWriter` 直配（默认声明是小写 `utf-8`、`NewLineHandling.Replace` 会把
`\n` 变 `\r\n`、属性值中 `\n` 会被实体化）——自写输出器反而最简单、完全可控。

### 3.3 与签名的耦合（源码确认）

`ofdrw-sign/OFDSigner.java`：
- `buildSignature()` 先把 Signature.xml **落盘**（L578 `signDir.flushFileByName`），
  再对**落盘后的文件字节**做签名（L475-476 `Files.newInputStream(signatureFilePath)` → `signContainer.sign`）；
- References 摘要同样是对文件原始字节 `calculateFileDigest`（L556、L593-602 `DigestInputStream`）。

结论：**.NET 版要写出与 Java 版可互验的 OFD，自写序列化器的字节一致性是硬前提**——本次已实证满足。
（自签自验场景则无此约束。）

---

## 4. 实测三：AWT 字体度量 —— 可自行实现 ✅（两个新增风险项）

### 4.1 主结论：物理字体 advance 宽度 0 偏差

对照 Java AWT `font.getStringBounds(ch, FRC(new AffineTransform(), true, true))`（fractional metrics，
与 `FontSetting.box()` 同参）与 SkiaSharp `SKFont(typeface, 100).MeasureText(ch)`，按字体分组：

| 字体 | n | avgRel | maxRel |
|---|---|---|---|
| SimSun / NSimSun | 360×2 | **0%** | **0%** |
| Microsoft YaHei | 360 | **0%** | **0%** |
| SimHei / KaiTi / FangSong | 360×3 | **0%** | **0%** |
| Times New Roman / DengXian | 360×2 | **0%** | **0%** |
| 宋体（中文名） | 360 | 33.97% | 91.02% |
| 微软雅黑（中文名） | 360 | 28.48% | 77.10% |
| Serif（Java 逻辑字体） | 360 | 29.15% | 45.79% |

**凡是字体解析到同一物理字体的，度量完全一致**（Skia→DirectWrite 与 AWT→FreeType 同源 hmtx 表）。
差异 100% 来自字体名解析层，不是度量能力。

### 4.2 新增风险项 A：字体名解析（中风险，可实现）

- Java `new Font("宋体",…)` 能命中物理宋体（AWT 名称匹配含本地化名/别名）；
  SkiaSharp `SKTypeface.FromFamilyName("宋体")` 解析失败回退默认字体。
- 处理方案（任选/组合）：内置常用中文名别名表（宋体→SimSun 等）；或经 GDI
  `EnumFontFamiliesEx` 枚举本地化名建索引（布局层本就要做系统字体索引，与 `EnvFont` 同位）。
- Java 逻辑字体（`Serif`/`SansSerif`/`Monospace`）需自建映射表（Java 有默认 fontconfig 映射）。

### 4.3 新增风险项 B：行高口径（低风险，需校准）

`getStringBounds().getHeight()` 是 AWT 行高口径：SimSun = **1.140625 em**；
Skia `SKFontMetrics`（Ascent+Descent）= 1.000 em。宽度不受影响；行高只影响 div/box 高度。
处理：实现时按 AWT 口径自算行高（读 OS/2/hhea 表或对常见字体校准），探针 golden 里已有每字体高度数据可对。

---

## 5. SixLabors.Fonts —— 正式排除 ❌

复检发现比之前记录的"构建告警"更严重：**SixLabors.Fonts 3.2.0 在 `dotnet build -c Release` 时直接
构建失败**（无许可证密钥触发 SPL 强校验 error，非警告）。Debug 能编、Release 编不过，不能进入交付链。

**决策：字体能力统一走 SkiaSharp（MIT，无许可问题）**，本次实测也证明其度量与 AWT 完全一致，
无功能性损失。（若未来需要 SixLabors 的复杂排版，须先解决许可，非技术问题。）

---

## 6. JBIG2 解码 —— 高风险维持，需决策 ❌→⚠️

依赖点（全库仅 2 处解码 + 2 处格式检测）：

| 位置 | 用途 | 依赖 |
|---|---|---|
| `ofdrw-converter/.../utils/CommonUtil.java:165` `converJbig2()` | OFD→PDF 时把 OFD 内嵌 JBIG2 解码转位图 | `org.apache.pdfbox.jbig2.JBIG2ImageReader` |
| `ofdrw-reader/.../tools/ImageUtils.java:44` | 读取 OFD 图像转 BufferedImage | 同上 |
| `ofdrw-archive/.../ImageConvertHandler.java` / `ImageFormatRule.java` | 仅魔数检测（`97 4A 42 32`），不解码 | 无 |

现状：.NET 无可用托管 JBIG2 解码器（BouncyCastle/SkiaSharp/PDFium 均不含）。可选路线：

1. **P/Invoke 原生 jbig2dec**（或 leptonica），包装成 `Stream→SKBitmap`，工作量小、可靠；
2. **按需降级**：仅 archive 校验/转换报错提示（存量 OFD 里 JBIG2 占比低）；
3. 移植 pdfbox-jbig2（Java→C#，纯算法可直译，但 JBIG2 算术解码+符号字典工作量大，不建议）。

建议路线 1；若产品确认不含 JBIG2 素材可先路线 2 降级交付。

---

## 7. PDF→OFD —— 高风险维持（最大单项工时），架构必须替换 ⚠️

`PDFConverter` 的架构是 **PDFBox `renderPageToGraphics(index, ofdPageG2d, scale)`**：PDFBox 渲染引擎
（PageDrawer）把矢量/文本/图像以 AWT `Graphics2D` 回调形式写入 `OFDPageGraphics2D`（ofdrw-graphics2d 模块），
后者即时生成 OFD 对象（TextObject/PathObject/ImageObject/DrawParam，含渐变 CT_AxialShd/CT_RadialShd 等）。

.NET 没有可被第三方渲染引擎回调的 Graphics2D 等价抽象，**此架构不可平移**，必须换成"结构化提取→拼 OFD 对象"：

| 提取通道 | 候选 | 覆盖 |
|---|---|---|
| 页面对象枚举 | PDFium（FPDFPage_CountObjects/GetObject → TEXT/IMAGE/PATH + 矩阵 + 字体名/字号），.NET 绑定现成（PDFtoImage/Docnet 等） | 文本/路径/位图对象及其 CTM，保真路径 |
| 结构化提取 | MuPDF.NET `GetDrawings()` / `GetText(detail)` | 矢量路径+颜色+变换、文本 span/字体/字号 |
| 位图兜底 | PDFium/MuPDF 渲染 → 大图贴页 | 渐变/复杂混合模式降级 |

缺口评估：渐变 shading、blend mode、Type3 字体是提取式方案的保真难点，可先用位图兜底。
工作量估计维持原判断（这是整个移植的最大单项），但**技术路线无阻断点**。
`ofdrw-graphics2d` 模块里 OFD 对象生成逻辑（DrawParam→CT_Color/Shade、图形→AbbreviatedData）仍可大量复用，
只是入口从 Graphics2D 回调换成提取结果。

---

## 8. converter/font 目录（5.4k 行）—— 中风险，可直译 ⚠️

类清单证实：`TrueTypeFont / TrueTypeCollection / Glyf*Descript / CmapSubtable / NameRecord /
NamingTable / HorizontalMetricsTable / TTFDataStream…` 是 **PDFBox fontbox `org.apache.fontbox.ttf`
的内嵌拷贝/派生**（供 PDF→OFD 时解析 PDF 嵌入字体流），README.md 有说明。

处理选项（按优先级）：
1. **机械直译为 C#**：纯二进制表解析，无 AWT 依赖，Java→C# 直译风险低（工作量约 5.4k 行的等比）；
2. SkiaSharp 能从内存 TTF 建 `SKTypeface`（`SKTypeface.FromData`）+ `GetGlyphPath`，可覆盖"取字形轮廓/度量"
   一部分，但 cmap 变体/glyf 复合字形细节控制不如直译灵活；
3. 若 PDF→OFD 走 PDFium 字体名声明路线（不还原嵌入字体），此目录可大幅裁剪——与第 7 节路线联动决策。

另含 `type1/`（Type1 字体，PDF→OFD 用到再直译）。

---

## 9. Java 平台行为泄漏点清单（输出确定性）

| 位置 | 行为 | .NET 处理 | 影响 |
|---|---|---|---|
| `ofdrw-graphics2d/ResManager.java:171`、`ofdrw-layout/engine/ResManager.java:263,520` | `resObj.asXML().hashCode()`（Java String.hashCode）做资源去重 | 复刻 Java 算法（`s[0]*31^(n-1)+…`，约 10 行） | 仅去重命中率，不直接落盘；复刻后行为完全一致 |
| `OFDDoc.java:276`、`OFDGraphicsDocument.java:140` 等 | `UUID.randomUUID()` 生成 DocID | .NET `Guid.NewGuid()` 格式化 | 随机值，无复现要求 |
| `CommonUtil.java:92` | 临时文件名 UUID | 不落盘 | 无 |
| `ST_ID.java:85` | `Objects.hash` | equals/hashCode 合同 | 内部逻辑，无输出影响 |

未发现 HashMap 遍历顺序、Locale 相关输出泄漏进 OFD 字节的其他点（fmt/序列化已单列）。

---

## 10. 总体判定与建议

**判定：ofdrw（A/B/C 层：core/pkg/reader/sign/layout/font/graphics2d）可以自行实现移植到 .NET 10**，
三大"确定性核心"已有字节级/数值级实证；**风险收敛为两个决策项**：

1. **JBIG2**：推荐 P/Invoke jbig2dec（约 1-2 天）；或产品级取舍降级。
2. **PDF→OFD**：架构换 PDFium/MuPDF 提取式，是最大工时项；建议独立排期，且先做保真度分级
   （P0 文本+矢量+位图 → P1 渐变/混合 → P2 Type3 等）。

移植顺序建议（按风险消解优先）：
core（含 fmt/序列化，golden 已就绪）→ pkg/reader → sign（国密栈上次已实测）→ layout/font（度量 golden 已就绪）
→ graphics2d 复用 → converter（PDF→OFD 最后攻坚）→ archive。

**探针即回归资产**：`tools/probe/` 下 3 组 golden（3049 fmt 值、7 场景 XML HEX、3960 度量值）
直接作为正式移植的单元测试基准；实现层每完成一块跑一次对照即可。

### 与上版分析的差异摘要

- 上版"D 层整体高风险"→ 现细化为：fmt/XML/度量实证可复刻（降级），新增字体名解析与行高口径两个可控项；
- 上版 SixLabors"告警"→ 升级为 Release 构建 error，正式排除；
- 上版"本机无 Java 无法实测"→ 本版已完成 JDK 21 实测闭环，全部结论有 golden 数据支撑。
