# OFD R&W (Java) → .NET 10 移植分析与可行性报告

> 说明：迁移基线为上游 **ofdrw 2.5.3**；Java 参考源码不随本仓库分发，
> 文中 `ofdrwJava/...` 形式的链接表示**上游仓库内的相对路径**，仅用于定位对照代码。

- 分析对象：`ofdrwJava/`（OFD Reader & Writer 2.4.0，Apache-2.0，GB/T 33190-2016 实现）
- 目标：`ofdrwNet/`（当前为空目录），.NET 10
- 实测环境：Windows，.NET SDK 10.0.402（已安装），NuGet 可用
- 结论口径：本文所有"可移植/不可移植"判断都基于对源码的实际阅读；标 **实测** 的部分是在本机 .NET 10 上跑通的验证代码。

---

## 0. 结论摘要

**总体可行性：可行，但不是"翻译一遍就能跑"的工程。** 按风险从低到高可切成四层：

| 层次 | 内容 | 判断 | 说明 |
|---|---|---|---|
| A 数据层 | `ofdrw-core`（174 文件 / 22,242 行） | ✅ 高可行 | 纯 XML 数据模型，机械但量大；风险集中在 XML 语义保真与数字格式化 |
| B 容器/解析层 | `ofdrw-pkg`、`ofdrw-reader`（40 文件 / 7,952 行） | ✅ 高可行 | ZIP + 临时目录 + 路径解析，.NET 原生能力足够 |
| C 密码层 | `ofdrw-sign`、`ofdrw-gm`、`ofdrw-crypto`（104 文件 / 11,432 行） | ✅ 可行（实测通过） | BouncyCastle.Cryptography 2.7.0 在 net10.0 上 SM2/SM3/SM4/ASN.1/GM OID 全部可用；难点是 ASN.1 结构必须逐字节对齐 |
| D 表现层 | `ofdrw-layout`、`ofdrw-font`、`ofdrw-graphics2d`、`ofdrw-converter`（142 文件 / 33,764 行） | ⚠️ 中高风险 | 依赖 `java.awt` 的字体度量与 `Graphics2D`；PDF→OFD 依赖 PDFBox 的"渲染到自定义 Graphics2D"能力，.NET 无等价物 |

**工作量估算（含测试与回归）**：约 **565–790 人日（27–38 人月）**。4 人团队 7–10 个月；单人 2–3 年。
**建议策略**：分 6 期交付，先把 A+B+C 打通到"能读、能写、能签、能验"，把 D 层作为独立产品线逐块替换；PDF→OFD 单独决策（可能降级为位图嵌入或采购引擎）。

**最关键的两个"能否成立"的判据，本机已实证：**

1. 国密栈可替代 —— `BouncyCastle.Cryptography 2.7.0` 在 net10.0 上：SM3("abc") 与标准向量一致、SM4-CBC 往返正确、SM2 签名 72 字节 DER 且验签通过、SM2 C1C3C2 加解密通过、GM OID（1.2.156.10197.1.501/401/1.104.2）与 DER 编解码可用。**这意味着签名/加密模块不需要"造轮子"，只需要"改调用方式"。**
2. 字体度量可替代 —— `SixLabors.Fonts 3.2.0` 能取到 CJK 字形步进（实测微软雅黑汉字 1.0 em），但**Release 构建有许可证密钥强校验**（实测构建告警），且 TTC 必须用 `AddCollection`。**这一步决定了 layout 模块的移植质量上限。**

---

## 1. 项目概览

### 1.1 定位与标准依据

| 项 | 内容 |
|---|---|
| 版本 | 2.4.0（`ofdrwJava/pom.xml`） |
| 语言级别 | Java 8（`maven.compiler.source/target = 1.8`） |
| 许可 | Apache-2.0（移植后必须保留 LICENSE + NOTICE，并在文档中保留免责声明） |
| 核心标准 | GB/T 33190-2016《电子文件存储与交换格式 版式文档》（仓库内附 PDF 原文） |
| 扩展标准 | GB/T 38540-2020（安全电子签章，SES V4）、GM/T 0031-2014（电子签章）、GB/T 35275（SM2 签名数据）、GM/T 0099-2020（开放版式文档密码应用）、GB/T 42133-2022（OFD-A 档案） |
| 依赖风格 | Maven 多模块，模块间 `provided` 极少，几乎全是编译期强依赖 |

### 1.2 模块依赖图（按 `pom.xml` 实际声明还原）

```
ofdrw-gv  (全局常量, 15 行)
  ├── ofdrw-core        174 文件 22,242 行   dom4j / jaxen / bcprov
  │     └── ofdrw-pkg    14 文件  2,884 行   zip4j / commons-io
  │           └── ofdrw-reader  26 文件 5,068 行  commons-compress / jbig2-imageio
  │                 ├── ofdrw-font    3 文件    567 行   (仅依赖 gv; 但内部用 java.awt.Font)
  │                 ├── ofdrw-layout 76 文件 15,788 行  (pkg/reader/font + imageio-tiff)
  │                 │     ├── ofdrw-tool       6 文件 1,208 行  (合并/裁剪)
  │                 │     ├── ofdrw-archive   51 文件 3,811 行  (+crypto)
  │                 │     └── ofdrw-converter 56 文件 14,604 行 (+graphics2d, pdfbox, itext, batik, ujmp)
  │                 ├── ofdrw-sign    36 文件 3,562 行  (gm + bcprov)
  │                 └── ofdrw-crypto  17 文件 2,177 行  (gm + reader)
  ├── ofdrw-gm         51 文件  5,693 行   bcpkix / bcprov  (SES v1/v4/v5, GB/T 35275)
  └── ofdrw-graphics2d  7 文件  2,805 行   (pkg + core; 实现 java.awt.Graphics2D)
ofdrw-full            1 文件     11 行   (聚合依赖)
```

> 注：`ofdrw-reader` 依赖 `ofdrw-gm`（解析签名/印章），`ofdrw-crypto` 依赖 `ofdrw-reader`（先解压再解密）。移植时**.NET 工程的 assembly 划分可以照抄这张图**，环形依赖不存在，拓扑序干净。

### 1.3 代码规模

| 模块 | main 文件 | main 行 | test 文件 | 职责 |
|---|---:|---:|---:|---|
| ofdrw-core | 174 | 22,242 | 87 | OFD XML 元素类型系统（114 个元素名） |
| ofdrw-layout | 76 | 15,788 | 38 | 排版引擎 + Canvas + 文档编辑（水印/附件/注释） |
| ofdrw-converter | 56 | 14,604 | 29 | 7 个方向的格式转换与导出 |
| ofdrw-gm | 51 | 5,693 | 11 | 国密 ASN.1 结构与证书工具 |
| ofdrw-reader | 26 | 5,068 | 10 | OFD 反序列化、资源定位、文本/关键字抽取 |
| ofdrw-archive | 51 | 3,811 | 7 | OFD-A 合规检查（23 条规则）+ 去技术化 |
| ofdrw-sign | 36 | 3,562 | 23 | 数字签名/电子签章 |
| ofdrw-pkg | 14 | 2,884 | 15 | 虚拟容器（目录树、缓存、打包） |
| ofdrw-graphics2d | 7 | 2,805 | 4 | Graphics2D → OFD 适配器 |
| ofdrw-crypto | 17 | 2,177 | 5 | GM/T 0099 加密/完整性 |
| ofdrw-tool | 6 | 1,208 | 4 | 文档合并、页面混合 |
| ofdrw-font | 3 | 567 | 1 | 字体描述（名称、嵌入、宽度映射） |
| ofdrw-gv | 1 | 15 | 0 | 常量 |
| ofdrw-full | 1 | 11 | 0 | 聚合 |
| **合计** | **519** | **80,435** | **234** | 测试代码 17,162 行 |

其它量化事实（用于估工）：

- `public` 方法 **4,189** 个；`@Test` **585** 个，断言调用 **309** 处（测试多为"生成文件到 target/ 并肉眼检查"的 Demo，不是回归测试）。
- 107 个类继承 `OFDElement` / `DefaultElementProxy`；`ofdrw-core` 中 **130** 个类带 `(Element proxy)` 构造器 —— 这是可以**半自动翻译**的最大一块。
- 依赖分布：`org.dom4j` 出现在 **231** 个文件、`org.bouncycastle` **93** 个、`java.awt` **50** 个、`javax.imageio` **16** 个、`java.security` **72** 个。
- 前 10 大文件（迁移时需要人读一遍的"重活"）：`DrawContext` 1621、`OFDPageGraphics2D` 1393、`Div` 1141、`PdfboxMaker` 1101、`ItextMaker` 1055、`AWTMaker` 980、`OFDReader` 967、`FontLoader` 955、`KeywordExtractor` 855、`CellContentDrawer` 842。

---

## 2. 代码结构详解（自底向上）

### 2.1 `ofdrw-core`：不是 POCO，是"DOM 上的类型化惰性视图"

这是整个移植**最容易判断错**的地方。看 [OFDElement.java](ofdrwJava/ofdrw-core/src/main/java/org/ofdrw/core/OFDElement.java) 与 [DefaultElementProxy.java](ofdrwJava/ofdrw-core/src/main/java/org/ofdrw/core/DefaultElementProxy.java)：

```java
public abstract class DefaultElementProxy implements Element {   // 实现 dom4j 的 Element 接口
    protected Element proxy;                                     // 内部持有一个真实 DOM 节点
}
public class OFDElement extends DefaultElementProxy {
    protected OFDElement(String name) { super(name, Const.OFD_NAMESPACE); }
}
```

由此形成的模式，在 130 个元素类里反复出现：

```java
public TextObject(Element proxy) { super(proxy); }   // 包装已有节点（反序列化路径）
private TextObject() { super("TextObject"); }        // 新建节点（构造路径）
public TextObject(long id) { this(); this.setObjID(id); }
```

含义：

1. **元素对象 = DOM 节点的句柄**，不是值对象。同一个 XML 节点可以被 `Page`、`CT_PageBlock`、`TextObject` 三种视图依次包装，`getQualifiedName()` 负责运行期类型校验。
2. **属性/子元素读写全是即时 DOM 操作**（`attributeValue`、`element()`、`add()`），没有显式 `Load/Save` 生命周期。`setXxx` 直接改 DOM，`getXxx` 每次重新解析。
3. **`null` 语义极重**：找不到子元素返回 `null`，上层到处 `if (x == null)`。C# 移植时若改成 `nullable` 引用类型 + 抛异常，行为会变，必须保持 `null`。

命名空间上有三个非标准但必须保留的兼容行为（真实 OFD 文件经常不合规）：

- `OFDElement.NSStrictMode`（默认 `false`）：默认模式下 `element(name)` **只按本地名匹配、完全忽略命名空间**（兼容大量不带 `ofd:` 前缀的野文件）；开启严格模式后才用 `OFDCommonQName` 按命名空间 URI 前缀匹配。
- `OFDCommonQName.equals()`：只要**名称相同且命名空间 URI 以 `http://www.ofdspec.org` 开头**就算相等（不是严格相等）。
- `ElemCup.dumpUpNS()` 会遍历整棵树，把命名空间**统一改写**为 `http://www.ofdspec.org/2016` 并清掉多余声明（[OFDNameSpaceModifier.java](ofdrwJava/ofdrw-pkg/src/main/java/org/ofdrw/pkg/tool/OFDNameSpaceModifier.java)）。

> **移植含义**：.NET 的 `XName` 是"命名空间 + 本地名"严格相等的，`XElement.Elements("TextObject")` 在带命名空间时取不到。所以 **不能把模型直接改成 LINQ to XML + 强类型 POCO**，否则"读脏文件"能力会立刻退化。正确做法是保留代理模式：`OfdElement` 包装 `XElement`，自己实现宽松 QName 匹配。

基本类型（[basicType/](ofdrwJava/ofdrw-core/src/main/java/org/ofdrw/core/basicType/)，`ST_Loc`/`ST_ID`/`ST_Box`/`ST_Pos`/`ST_Array`/`ST_RefID`）里藏着**最阴的一个移植陷坑**：`STBase.fmt(double)`（[STBase.java](ofdrwJava/ofdrw-core/src/main/java/org/ofdrw/core/basicType/STBase.java)）：

```java
if (d == (long) d)               return String.format("%d", (long) d);      // 整数省略小数
else if (-1 < d && d < 1) {      // 小数：先 %.8f，再"从第一个非 0 位开始截断"到 3 位
    ...
    return str.substring(0, i + MAX_KEEP_DECIMAL);                          // 截断，不是四舍五入
} else                            return String.format("%.3f", d);           // 四舍五入（HALF_UP）
```

- 这是 **"<1 截断、≥1 四舍五入"的混合策略**，且 `MAX_KEEP_DECIMAL=3` 可被外部改。
- Java 的 `String.format("%.3f")` 明确使用 **HALF_UP**；而 .NET 侧 `Math.Round` 默认是 **ToEven（银行家舍入）**，`ToString("F3")` 在中点边界值上的行为又受二进制表示影响、不宜依赖。
- 一旦差一位，XML 文本就变，签名摘要就变，与 Java 产出的文档**互验失败**，且文件 diff 无穷无尽。
- **必须逐行复刻**，用 `decimal` + `MidpointRounding.AwayFromZero`，或干脆自己写定点格式化，并配 1000 组随机双精度对照测试。

### 2.2 `ofdrw-pkg`：文件系统即容器

[VirtualContainer.java](ofdrwJava/ofdrw-pkg/src/main/java/org/ofdrw/pkg/container/VirtualContainer.java)（758 行）是整个 I/O 的核心：

| 机制 | 行为 | 移植要点 |
|---|---|---|
| 存储 | OFD 先解压到**临时目录**，容器 = 一个目录 | .NET 用 `Directory`/`File` 即可；建议同时提供 `IFileSystem` 抽象，便于换成内存/云存储 |
| 元素缓存 | `fileCache: Map<String, Element>`；读取过的 XML 保留为 DOM | 直接用 `Dictionary<string, XElement>` |
| 改动检测 | 读入时算 **SM3(序列化字节)** 存 `fileSrcHash`；`flush()` 时重算，只有变了才回写 | 依赖序列化**稳定**；.NET 侧 `SHA` 换成 BC 的 `SM3Digest`，但注意 SM3 是国密算法，不能用 SHA-256 顶替（会改变缓存命中/文件不变性判断，虽不影响正确性但会带来无谓重写） |
| 路径解析 | `ST_Loc` 支持相对/绝对，`getObj(ST_Loc)` 做前缀裁剪 + 递归下钻 | 语义要照抄（含"绝对路径前缀不匹配就返回 null"这种宽松失败） |
| 打包 | `OFDDir.jar()` 用 **zip4j** | `System.IO.Compression.ZipArchive`；注意中文文件名与 UTF-8 标志位（见 3.4） |
| 命名空间 | `ElemCup.dumpUpNS()` 统一改写 | 自研 `XmlWriter` + 命名空间重建 |

`ElemCup`（[ElemCup.java](ofdrwJava/ofdrw-pkg/src/main/java/org/ofdrw/pkg/tool/ElemCup.java)）定义了序列化契约：

- 默认**紧凑输出**（无缩进、无换行），`ENABLE_DEBUG_PRINT=true` 才 pretty print。
- 若元素已属于某个 `Document`，**先 clone 再挂到新 Document**（否则 dom4j 会把它从原树移走）。.NET 的 `XElement` 同样有"一个节点只能有一个 parent"的约束，必须复刻 `new XElement(el)` 的深拷贝语义。
- XXE 防护：`SAXReader` 显式关闭 DOCTYPE / 外部实体（[SAXReaderFactory.java](ofdrwJava/ofdrw-pkg/src/main/java/org/ofdrw/pkg/tool/SAXReaderFactory.java)）。.NET 对应 `XmlReaderSettings { DtdProcessing = Prohibit, XmlResolver = null }`——**这一条不能省**，OFD 来自外部。

### 2.3 `ofdrw-reader`：解压 + 游标式资源定位

[OFDReader.java](ofdrwJava/ofdrw-reader/src/main/java/org/ofdrw/reader/OFDReader.java)（967 行）公共 API 约 30 个方法（含 4 个构造器），核心是：

1. **解压**：`ZipUtil` 用 commons-compress，`charset` 默认 UTF-8，非法路径时**回退 GBK 重新解码**，并**吞掉 EOFException**（"部分 OFD 压缩包会报此错误，忽略异常结尾以期望可以继续处理"）。这是真实世界兼容性代码，**必须保留**。
2. **`ResourceLocator`**：不是简单的"根目录 + 路径"，而是**带 cwd 栈的 shell 式游标**：`LinkedList<String> workDir` + `savedStack`，`cd()/save()/restore()/pwd()/toAbsolutePath()`。`get(ST_Loc, ctor)` 解析元素，`getFile()` 取文件。**所有上层 API 都靠 `save/restore` 保证可重入**，移植时若改成"纯函数式路径拼接"，几十处调用点行为会变。
3. **`ResourceManage`**：按 ID 加载资源（字体/图像/颜色空间/绘制参数/矢量图），并实现 `CT_DrawParam` 的**引用继承链**（`superDrawParam` 递归 + `visited` 防环）。
4. **文本抽取**：`ContentExtractor` 纯 XML 遍历（递归 `PageBlock` → `TextObject` → `TextCode`），带 `ExtractorFilter`（区域过滤）；`KeywordExtractor`（855 行）做关键字定位。
5. **图像**：`ImageUtils` 用 **PDFBox jbig2-imageio** 解 JBIG2；`ResourceManage.getImage` 返回 `BufferedImage`。

### 2.4 `ofdrw-layout`：盒模型 + 分段 + 渲染，全部围绕 AWT 字体度量

结构（[layout/](ofdrwJava/ofdrw-layout/src/main/java/org/ofdrw/layout/)）：

```
OFDDoc (772)           门面：new OFDDoc(path) / add(Div) / addVPage / addWatermark / close()
PageLayout (239)       A0..A10 纸张（mm）+ margin
element/Div (1141)     盒模型：width/height/margin/padding/border/float/clear/background/borderRadius
element/Paragraph(694) 段落：Span 列表、行内分割、首行缩进、对齐、行距
element/Span (486)     文本片段：字体、字号、颜色、下划线、上下标
engine/SegmentationEngine / StreamingLayoutAnalyzer / ElementSplit / VPageParseEngine
                       → 生成 TxtLineBlock / TxtGlyph（行与字形）
element/canvas/DrawContext (1621)   类 Canvas2D API：fillRect/drawImage/fillText/渐变/裁剪/变换
element/canvas/CellContentDrawer(842) 单元格内嵌套渲染
engine/render/*Render        把排版结果落成 OFD 的 TextObject/PathObject/ImageObject
engine/ResManager (714)      资源去重 + ID 分配（按"去掉 ID 后的 XML 字符串 hashCode"去重）
```

关键事实：

- **单位统一是毫米（mm）**，字号、页边距、坐标都是 mm，输出时 `STBase.fmt` 格式化。
- **文本断行依赖字体度量，但有两条路径**：`FontSetting.box(c)` 先看字体有没有 `printableAsciiWidthMap`（有则 `宽度比例 × fontSize`，纯查表）；没有才走 `java.awt.Font.getStringBounds(c, EnvFont.FRCtx())`，其中 `FontRenderContext(new AffineTransform(), true, true)` 表示**开抗锯齿 + fractional metrics**（不取整）。内置只有 TimesNewRoman 带宽度表，其余字体都要走 AWT。`TextMeasureTool`（[TextMeasureTool.java](ofdrwJava/ofdrw-layout/src/main/java/org/ofdrw/layout/element/canvas/TextMeasureTool.java)）在 mm 单位下算字形偏移，支持 0/90/180/270 阅读/字符方向（竖排）。
- **`FontSetting` 直接缓存 `java.awt.Font`**，每个字号重新 `Font.createFont`（[FontSetting.java](ofdrwJava/ofdrw-layout/src/main/java/org/ofdrw/layout/element/canvas/FontSetting.java)），并支持 `letterSpacing`、`charDirection`、`readDirection`。
- `Div` 的排版是**自己实现的子集**（不是浏览器引擎）：`float` 只有 left/right、`clear`、固定/百分比宽、边框、圆角、背景色/图。**这块代码是纯逻辑，无平台依赖，可 1:1 移植**，但它调用的"测量"是平台相关的。

**结论**：layout 的 15.8k 行里约 **85% 是纯逻辑可直接搬**，剩下 15% 是"度量 + 图像解码 + 渐变/裁剪几何"，需要抽象成 `ITextMeasurer` / `IImageDecoder` 两个接口，在 .NET 侧用新实现替换。

### 2.5 `ofdrw-font`

只有 3 个类、567 行，但它把 `java.awt` 泄漏到了整个 layout：

- `Font` 持有 `name`/`familyName`/`fontFile`/`printableAsciiWidthMap`/`java.awt.Font fontObj`/`embeddable`；`getCharWidthScale()` 在无宽度表时给出 **ASCII=0.5、其余=1.0** 的粗略估算（这是很多“看起来差不多”的排版差异的根源）。
- `FontName` 内置宋体/黑体/微软雅黑/楷体/仿宋/TimesNewRoman 的名称与 ASCII 宽度表（**仅 TimesNewRoman 有真值表**，其余走系统字体度量）。
- **默认字体是系统字体名**（`SimSun`），`fontFile` 可为 null（不嵌入），靠阅读器本地字体渲染。
- [EnvFont.java](ofdrwJava/ofdrw-font/src/main/java/org/ofdrw/font/EnvFont.java) 会 `GraphicsEnvironment.getAllFonts()` **枚举操作系统全部字体**建索引，并按 `宋体 → SimSun → Microsoft YaHei → STHeiti-Light → Times New Roman → Serif → 第一个字体` 的顺序选默认字体；找不到指定字体时**静默回退到默认字体**。

> 移植含义：.NET 侧需要重新实现“系统字体枚举 + 同名/别名匹配 + 默认字体优先级”，SkiaSharp `SKFontManager.Default` 或 SixLabors `SystemFonts` 可做前者，但**默认字体的优先级与回退行为必须照抄**，否则同一份代码在不同机器上排版不同（Java 版也如此，只是大家已经接受了它的行为）。

### 2.6 `ofdrw-sign` + `ofdrw-gm`

签名流程（[OFDSigner.java](ofdrwJava/ofdrw-sign/src/main/java/org/ofdrw/sign/OFDSigner.java)，665 行）：

1. 创建 `Signs/Sign_N/` 目录，写 `Signatures.xml`（签名列表）。
2. 遍历容器内**所有文件**（可过滤），逐个算摘要（默认 SM3），形成 `Signature.xml` 的 `<References>`。
3. 可选签章外观（`StampAppearance` → 生成 `StampAnnot` 注释）。
4. 把 `Signature.xml` 的**字节流**交给 `ExtendSignatureContainer.sign(in, propertyInfo)`，得到签名值写入 `SignedValue.dat`。
5. `close()` 重新打包为 OFD。

签名容器（策略模式，6 个实现）：

| 容器 | 标准 | 内容 |
|---|---|---|
| `DigitalSignContainer` | 裸签名 | 直接对 `Signature.xml` 签名（PKCS#1/裸 RSA 等由外部提供） |
| `SESV1Container` | GM/T 0031 | SES v1 印章，ASN.1 `SES_Signature` + `SES_SealInfo` |
| `SESV4Container` | GB/T 38540-2020 | `TBS_Sign{version, eseal, timeInfo, dataHash, propertyInfo}` + SM3WithSM2 + `SES_Signature` |
| `SESV5Container` | v5（2026-04 新增） | 印章签名 `Sign(eSealInfo)` + 签章签名 `Sign(TBS_Sign)` |
| `GBT35275DSContainer` | GB/T 35275 | SM2 `SignedData`（SignerInfo、证书、摘要算法 OID） |
| `GBT35275PKCS9DSContainer` | GB/T 35275 | 带 PKCS#9 signed attributes 变体 |

`ofdrw-gm`（5,693 行 / 51 文件）基本就是**这些 ASN.1 结构的 Java 映射**：`ses/v1|v4|v5/*`、`sm2strut/{ContentInfo,SignedData,SignerInfo,SM2Cipher,OIDs}`，加上 `cert/{CertTools,PEMLoader,PKCS12Tools,PKCGenerate}` 与 `support/KDF`。

- 这些类几乎全部是 `extends ASN1Object` + `getInstance(ASN1Sequence)` + `toASN1Primitive()` 的固定套路，**C# 侧 BouncyCastle 有同名同构 API**（`Asn1Object`/`DerSequence`/`DerObjectIdentifier`/`Asn1GeneralizedTime`/`DerBitString`），可机械翻译。
- 注意 Java 类名 `ASN1ObjectIdentifier` → C# 是 **`DerObjectIdentifier`**（不是 `Asn1ObjectIdentifier`）。
- `PKCS12Tools` 用 JCE `KeyStore.getInstance("PKCS12")` → .NET 用 `X509Certificate2`（含私钥的 pfx）或 BC 的 `Pkcs12Store`。**SM2 证书常见"签名算法 OID 是 SM3WithSM2"**，.NET 的 `X509Certificate2` 能加载但算法不可识别，取公钥/私钥需要走 BC 解析 —— 建议**统一用 BC 的 Pkcs12Store**，避免双栈差异。

### 2.7 `ofdrw-crypto`（GM/T 0099）

4 个能力：包加密、包解密、完整性保护、完整性校验。

- 文件级 **SM4-CBC**（每文件独立 IV），`FEK`（16 字节）与 `IV`（16 字节）。
- FEK 的两种保护：**口令**（SM3 + KDF 派生 KEK，再 SM4-CBC 解 `EncryptedWK`）与**证书**（SM2 `SM2Engine.Mode.C1C3C2` 解 `EncryptedWK`，ASN.1 `SM2Cipher` 封装）。
- `KDF.extend()` 是 GB/T 32918.3 的标准实现（`HA(Z||ct)` 链），可 1:1 搬。
- 完整性 = 对容器清单做 SM2 签名（`GMPProtectSigner` / `ProtectSigner`）。

> 这块与 `ofdrw-gm` 是**移植性价比最高**的部分：标准明确、无平台依赖、BC .NET 已实证可用、失败即报错（不会像排版那样"看起来对但其实差 0.3mm"）。

### 2.8 `ofdrw-converter`：14,604 行，但只有 9,314 行是"自己的"

| 文件 | 行数 | 作用 |
|---|---:|---|
| `AWTMaker` | 980 | **OFD → Graphics2D 渲染器**（页面块递归、路径、图像、文本逐字绘制、签章、裁剪、绘制参数继承） |
| `ImageMaker` + `export/ImageExporter` | 292 | OFD → PNG/JPG（ppm 控制 DPI） |
| `HtmlMaker` | 718 | OFD → HTML（绝对定位 div/span，图片转 PNG） |
| `ItextMaker` + `PDFExporterIText` | 1,220 | OFD → PDF（iText） |
| `PDFExporterPDFBox` | 168 | OFD → PDF（PDFBox，另一条实现） |
| `SVGMaker` + `SVGExporter` | 297 | OFD → SVG |
| `TextExporter` | 135 | OFD → 纯文本 |
| `PdfboxMaker` | 1,101 | **OFD → PDFBox 对象模型**（把 OFD 内容写成 PDF 内容流） |
| `ofdconverter/PDFConverter` | 492 | **PDF → OFD**：`PDFRenderer.renderPageToGraphics(pageIndex, ofdPageG2d, scale)` |
| `ofdconverter/ImageConverter` / `TextConverter` | — | 图片/文本 → OFD |
| `font/*` + `com/itextpdf/io/font/*` | **5,426** | 从 PDFBox/iText **拷贝进来**的 TTF/Type1 解析与字形渲染 |

必须点明的三件事：

1. **`PDFConverter` 的核心是"让 PDFBox 往一个自定义 `Graphics2D` 上画"**，这个 `Graphics2D` 就是 `OFDPageGraphics2D`（见 2.9）。这是**最不可移植的一处**：.NET 侧没有"把 PDF 页面的绘制指令流回调给我"的引擎（PDFium 只能出位图；MuPDF 有 `GetDrawings()` 但需评估自定义 device）。
2. **5,426 行内嵌字体/字形代码可以直接删掉**。它存在的原因只是 Java 端要拿到字形轮廓来绘制 CFF/TrueType；.NET 用 SkiaSharp 的 `SKFont.GetGlyphPath()` / HarfBuzzSharp 即可，**净减少约 5.4k 行移植量**（约占总量的 6.7%）。
3. OFD → PDF/SVG/HTML/图片这 5 个方向都是"遍历 OFD 模型 + 调后端"，逻辑与 `AWTMaker` 共用最多，**建议先做一套 `IPageRenderer` 抽象，再挂多个后端**，不要按 Java 那样每个方向重写一遍。

### 2.9 `ofdrw-graphics2d`

`OFDPageGraphics2D` 1,393 行，**implements `java.awt.Graphics2D`**（共 **71 个 `@Override`**，覆盖 `draw/fill/transform/clip/setPaint/setStroke/drawString/drawImage` 等），把它们翻译成 OFD 的 `PathObject`/`TextObject`/`ImageObject`，`OFDGraphicsDocument` 负责多页与打包。

- 价值：让"已有 AWT 绘图代码"或"第三方库（PDFBox/iText/Batik）"直接输出 OFD。
- **.NET 没有 `Graphics2D` 这种"抽象绘图上下文"基类**。SkiaSharp 的 `SKCanvas` 是**具体类**且大量方法 `sealed`/非虚，不能继承实现。
- 因此 **API 级兼容（`OFDPageGraphics2D : Graphics2D`）不可行**，只能做**语义级替代**：自定义 `IOfdCanvas`（`Save/Restore/Translate/Rotate/Scale/ClipPath/DrawPath/FillPath/DrawText/DrawImage/SetPaint/SetStroke`…），再写一个 `SkiaOfdCanvas` 以及（可选）`SkiaSharp` 互操作层。**这是设计工作，不是翻译工作**，必须单独立项。

### 2.10 `ofdrw-tool` 与 `ofdrw-archive`

- **合并**（`OFDMerger` 728 行）：跨文档合并页面，需要**重映射对象 ID、资源 ID、模板 ID、注释页 ID**，并用 **XPath 查询**（`AttrQueries` 缓存 `XPath` 对象）批量改写 `ID/RefID/ResourceID`，同名资源文件按 hash 去重。
  → XPath 在 .NET 用 `XDocument.XPathSelectElements`（需 `System.Xml.XPath`），语义基本一致；**但 Java 的 `XPath` 编译缓存要换成 `XPathExpression` 缓存**。
- **OFD-A 档案**（51 文件 / 3,811 行）：23 条 `check/rule/*`（图像格式白名单、字体子集、外部资源、加密、签名、页面块深度、单文档……）+ 23 个 `convert/handler/*`（去技术化：扁平化页面块、清理填充/描边属性、转换图像格式、删注释/附件/音视频/扩展）。
  → **纯业务规则 + 文件操作，移植风险最低**，很适合作为"练手模块"验证整条流水线。

---

## 3. 平台相关技术点盘点（移植风险清单）

按"文件数 × 影响面"排序：

### 3.1 `java.awt`（50 文件）—— 真风险

| Java 用法 | 出现位置 | .NET 方案 | 风险 |
|---|---|---|---|
| `java.awt.Font` + `FontRenderContext(fractionalMetrics=true)` 测宽 | `layout/*`（`FontSetting.box`、`TextMeasureTool`、`CellContentDrawer`、`Div/Span` 断行）、`font/Font`、`font/EnvFont` | SkiaSharp `SKFont.MeasureText`/`SKFontMetrics`；或 SixLabors.Fonts `TextMeasurer` | **高**：度量口径不同 → 断行不同 → 排版结果整体偏移 |
| `GraphicsEnvironment.getAllFonts()` 系统字体枚举 | `font/EnvFont` | `SKFontManager.Default` / `SystemFonts.Families` | 中：字体集合不同 → 回退不同 |
| `Graphics2D`（画路径/文本/图像/渐变/裁剪） | `graphics2d/*`、`converter/AWTMaker`、`converter/ofdconverter/PDFConverter` | SkiaSharp（`SKCanvas`/`SKPath`/`SKPaint`/`SKShader`） | **高**：需要新建抽象层 |
| `Path2D` + `AffineTransform` + `BasicStroke` | 13 / 23 文件 | `SKPath` + `SKMatrix` + `SKPaint.StrokeWidth/PathEffect` | 中 |
| `BufferedImage` + `ImageIO` | 22 / 17 文件 | SkiaSharp `SKBitmap`/`SKCodec`；TIFF 需 ImageSharp/LibTiff.Net | 中 |
| `java.awt.Rectangle/Rectangle2D/Point2D` | 11 文件 | 自建 `struct Rect/PointF`（**不要用 System.Drawing**，Linux 需 libgdiplus） | 低 |
| `GradientPaint`/`LinearGradientPaint`/`RadialGradientPaint`/`AlphaComposite` | 9 文件 | `SKShader.CreateLinearGradient/CreateRadialGradient` + `SKPaint.BlendMode` | 中 |
| CMYK JPEG 特殊解码 | `layout/element/Img.convertCMYK2RGB` | SkiaSharp 解码后判断 `SKColorType`；或 ImageSharp（内建 CMYK/YCCK 支持） | 中 |

**特别提醒：不要用 `System.Drawing.Common`。** 自 .NET 7 起它只在 Windows 受支持，Linux 上需要 libgdiplus 且行为不保证。任何"顺手用 `System.Drawing` 顶替 AWT"的决定都会在容器化部署时爆炸。

### 3.2 国密与 ASN.1（93 文件）—— 已实证可行，但调用方式不同

| Java | .NET（BouncyCastle.Cryptography 2.7.0） |
|---|---|
| `new SM3.Digest()` / `MessageDigest` | `new SM3Digest()`（`BlockUpdate` + `DoFinal`） |
| `Signature.getInstance("SM3WithSM2", new BouncyCastleProvider())` | `new SM2Signer(new SM3Digest())` + `Init/BlockUpdate/GenerateSignature/VerifySignature` |
| `SM4Engine` + `PaddedBufferedBlockCipher(CBCBlockCipher, PKCS7Padding)` | 同名类型，**完全一致** |
| `SM2Engine(SM2Engine.Mode.C1C3C2)` | 同名，`SM2Engine.Mode.C1C3C2`（实测可用） |
| `GMObjectIdentifiers.sm2sign_with_sm3` | 同名（注意 `sms4_cbc` 而不是 `sm4_cbc`） |
| `ASN1ObjectIdentifier` | **`DerObjectIdentifier`** |
| `java.security.cert.Certificate` | `X509Certificate2` 或 BC `X509Certificate`/`X509CertificateHolder` |
| `KeyStore.getInstance("PKCS12")` | BC `Pkcs12Store`（推荐，避免 SM2 算法 OID 不被识别） |

**没有 JCA Provider 机制**，所以 `ExtendSignatureContainer` 那类"传 `MessageDigest`/`PrivateKey`"的接口签名要重新设计（例如 `IDigest` + `AsymmetricKeyParameter`，或自定义 `ISignerFactory`）。

**实测结果（net10.0 / BouncyCastle.Cryptography 2.7.0）：**

```
SM3(abc)  = 66c7f0f462eeedd9d1f2d46bdc10e4e24167c4875cf2f7a2297da02b8f4ba8e0  ✅ 与标准向量一致
SM4-CBC   : 48 bytes, roundtrip ok = True                                        ✅
SM2 sign  : 72 bytes, verify = True        (DER SEQUENCE{r,s}，与 Java Signature 输出一致)  ✅
SM2 enc   : 134 bytes, decrypt ok = True   (Mode.C1C3C2)                          ✅
OID sm2sign_with_sm3 = 1.2.156.10197.1.501 / sm3 = .401 / sms4_cbc = 1.2.156.10197.1.104.2  ✅
ASN.1 DER : 147 bytes, reparse = 4 elems                                          ✅
```

### 3.3 XML 栈（231 文件）—— 工作量大但确定

| dom4j | .NET |
|---|---|
| `Element`/`Document`/`QName`/`Namespace` | `XElement`/`XDocument`/`XName`/`XNamespace` + 自建兼容层 |
| `element(name)` 宽松匹配（`NSStrictMode=false`） | 自写 `FindChild(name)`：默认按本地名匹配、完全忽略命名空间；严格模式才按 URI 前缀匹配 |
| `elements(name)` 保序 | `Elements()` 天然保序 |
| `asXML()` | `XElement.ToString(SaveOptions.DisableFormatting)`（注意自闭合/转义细节） |
| `XMLWriter`（紧凑、UTF-8、带声明） | `XmlWriter` + `XmlWriterSettings{Indent=false, Encoding=new UTF8Encoding(false)}` |
| `SAXReader` + XXE 关闭 | `XmlReaderSettings{DtdProcessing=Prohibit, XmlResolver=null}` |
| `XPath`（21 处，主要在 merger） | `System.Xml.XPath.Extensions` |

**必须自己控制的序列化细节**（因为签名是对序列化字节做摘要）：

1. XML 声明写不写、编码大小写（dom4j 输出 `<?xml version="1.0" encoding="UTF-8"?>`）。
2. 空元素是 `<X/>` 还是 `<X></X>`（dom4j 默认自闭合）。
3. 属性顺序（dom4j 保插入序；`XElement` 也保插入序，但**从文件读入后**要保持原顺序）。
4. 文本转义（`&<>"` 与换行、`\r`）、CDATA 是否使用。
5. 浮点文本格式（见 2.1 的 `fmt`）。
6. 文件末尾是否换行、BOM 有无。

建议：**写一个 `XmlByteGoldenTest`**，用 Java 版对同一份 DOM 输出字节，与 .NET 输出做逐字节 diff；这是后续所有签名兼容性的地基。

### 3.4 压缩与图像编解码

| 依赖 | 用途 | .NET 方案 | 备注 |
|---|---|---|---|
| zip4j | 打包 OFD | `ZipArchive`（Deflate） | 需固定条目顺序/时间戳策略，避免产物不可复现 |
| commons-compress | 解压（GBK 回退、EOF 容忍） | `ZipArchive` + `CodePagesEncodingProvider` | .NET 读 ZIP 用条目自带编码；GBK 文件名需手动 `Encoding.GetEncoding(936)` 解码 `FullName` 原始字节 → **建议用 `SharpZipLib`（MIT，可控编码）** |
| jbig2-imageio | JBIG2 图像 | **无托管等价物** | 选项：P/Invoke `jbig2dec`（AGPL，慎用）、PDFium、或声明"不支持 JBIG2 预览" |
| imageio-tiff（TwelveMonkeys） | TIFF | `ImageSharp`（Split License）/ `LibTiff.Net`（BSD）/ SkiaSharp（**不支持 TIFF**） | 依赖选择影响许可 |
| — | JPEG2000 | 无内建 | 需 OpenJPEG 绑定；OFD-A 白名单允许 JPEG2000，属边缘场景 |

### 3.5 PDF / 文档转换（最高风险）

| 需求 | Java 现状 | .NET 可行路径 | 结论 |
|---|---|---|---|
| OFD → PDF | iText（`ItextMaker`）与 PDFBox（`PDFExporterPDFBox`）双实现 | iText 9 .NET（AGPL/商业）；或 SkiaSharp `SKDocument.CreatePdf`（MIT）；或 QuestPDF（营收 100 万美元以下免费）；PDFsharp 6.5+ 已转 AGPL/商业 | 可行，**建议只保留一条实现**（SkiaSharp 或 iText），删掉双份 |
| PDF → OFD（矢量、可搜索文本） | PDFBox `PDFRenderer.renderPageToGraphics(idx, myGraphics2D, scale)` | **PDFium 只能光栅化，无绘制回调**；MuPDF.NET 有 `Page.GetDrawings()` / `Page.Run()`，自定义 device 能力需验证 | **不可 1:1 移植** |
| PDF → OFD（降级） | — | PDFium 渲染为图片 → 作为 `ImageObject` 嵌入 OFD（丢文本层、体积大） | 可交付但**功能降级**，需产品确认 |
| OFD → 图片 | `AWTMaker` + `BufferedImage` | 自研 `IPageRenderer` + SkiaSharp | 可行，**属于新开发（约 1.5–2.5k 行）** |
| OFD → HTML | 绝对定位 + 图片外链 | 直接移植字符串拼装 | 低风险 |
| OFD → SVG | `SVGMaker` | 直接生成 SVG 文本（或 SkiaSharp `SKSvgCanvas`） | 低风险 |
| SVG → OFD | Batik（`SVGMaker`） | `Svg.Skia`（MIT）→ `SKPicture` → 遍历/绘制 | 中 |
| 字体子集/字形轮廓 | 内嵌 PDFBox/iText 字体解析 5,426 行 | SkiaSharp/HarfBuzzSharp 现成 | **净减 5.4k 行** |

### 3.6 其它易踩坑

| # | 坑 | 说明 | 缓解 |
|---|---|---|---|
| 1 | `STBase.fmt` 舍入 | <1 截断、≥1 HALF_UP；.NET `Math.Round` 默认 ToEven，`F3` 在中点值上不可依赖 | 自写格式化（`decimal` + `AwayFromZero` + 截断分支复刻）+ 随机对照测试 |
| 2 | `String.format` 的 locale | Java 默认 locale 可能输出 `,` 小数点 | .NET 一律 `CultureInfo.InvariantCulture` |
| 3 | `Double.toString` 与 `double.Parse` | 指数写法、`NaN/Infinity` | 用 `double.Parse(s, NumberStyles.Float, Invariant)` + 容错剥离（Java `num()` 会剔除非法字符） |
| 4 | `HashMap` 迭代顺序 | 影响资源添加顺序 → 影响 `MaxUnitID` 分配 → 影响文件内容（不影响合法性） | 用 `Dictionary` 但**显式排序**关键遍历；ID 分配必须确定性 |
| 5 | `Files.walkFileTree` 顺序 | 影响签名 `References` 顺序 | 显式排序后再签，保证可复现 |
| 6 | `LocalDateTime` + `yyyy-MM-dd HH:mm:ss` | 时区/日历 | `DateTime.Now` + InvariantCulture，或 `TimeProvider` 便于测试 |
| 7 | `AtomicInteger` | ID 生成 | `Interlocked.Increment` |
| 8 | 线程安全 | `OFDElement.NSStrictMode` 是**静态可变全局**；`ResManager` 非线程安全 | 改为 `AsyncLocal`/DI 配置，或明确"单文档单线程" |
| 9 | 临时目录 | Reader 把整个 OFD 解压到磁盘（大文件 IO 放大 2 倍） | 保留语义，但加 `IFileSystem` 抽象，可选内存实现 |
| 10 | `Closeable`/`try-with-resources` | 大量资源释放语义 | `IDisposable` + `using`；注意 `OFDDoc.close()` 会打包（**close 不是幂等空操作**） |
| 11 | 异常类型 | `BadOFDException`/`DocReadException`/`SignatureTerminateException` 等用于流程控制 | 保留同名异常类型，不要"优化"成 `InvalidOperationException` |
| 12 | 方法名风格 | Java 大量 `getXxx/setXxx`、`isXxx`、`addXxx` | 建议 **PascalCase 属性**（`Id`/`BaseLoc`）以符合 .NET 习惯，但保留 `Add/Set` 链式返回 `this` 以对齐 Java 用法 |

---

## 4. .NET 10 目标工程结构建议

保持与 Java 模块一一对应（便于逐模块验收与回归对照）：

```
ofdrwNet/
├── Ofdrw.Net.Gv/              常量
├── Ofdrw.Net.Core/            XML 元素模型 + ST_* 基本类型 + XmlDom 兼容层
├── Ofdrw.Net.Pkg/             虚拟容器、序列化（ElemCup 等价）、打包
├── Ofdrw.Net.Font/            字体描述 + ITextMeasurer 抽象
├── Ofdrw.Net.Reader/          OFDReader、ResourceLocator、ResourceManage、抽取
├── Ofdrw.Net.Layout/          排版引擎 + Canvas + 编辑（水印/附件/注释）
├── Ofdrw.Net.Gm/              SES v1/v4/v5、GB/T 35275、证书工具、KDF
├── Ofdrw.Net.Sign/            签名/验签/外观
├── Ofdrw.Net.Crypto/          GM/T 0099
├── Ofdrw.Net.Graphics/        IOfdCanvas 抽象 + 绘制实现（替代 graphics2d）
├── Ofdrw.Net.Converter/       导出（PDF/HTML/SVG/图片/文本）+ 导入（PDF/图片/文本）
├── Ofdrw.Net.Tool/            合并/裁剪
├── Ofdrw.Net.Archive/         OFD-A
├── Ofdrw.Net.Full/            聚合包（MetaPackage）
└── tests/
    ├── Ofdrw.Net.Tests.Unit/
    ├── Ofdrw.Net.Tests.Golden/   Java 产物对照（字节级 XML、渲染位图、签名互验）
    └── Ofdrw.Net.Tests.Perf/     大文档性能基线
```

关键设计决策（建议）：

1. **保留代理模式与 `null` 语义**（不要用 `XElement` 直接当模型），否则脏文件兼容性下降。
2. **抽出 4 个平台接口**：`ITextMeasurer`、`IImageCodec`、`IPdfEngine`、`ICanvasBackend`。这样 Java 端"平台耦合点"在 .NET 侧就变成可替换实现，也方便单测打桩。
3. **公开 API 采用双轨**：`CT_*`/`ST_*` 这类"规范镜像类"保留原名（`CT_Text`、`ST_Box`）便于与标准文档/Java 文档对照；对外门面用 .NET 风格（`OfdDocument`、`Paragraph`、`PageLayout.A4()`），并配扩展方法。
4. **字符串/数值比较全部 `InvariantCulture`**，并在 CI 加 `CultureInfo.CurrentCulture = ar-SA` 的跑测（常见国际化隐藏 bug）。
5. **可复现输出**：固定时间戳来源（`TimeProvider`）、固定 ZIP 条目顺序、固定 ID 分配顺序。

---

## 5. 可行性评级与工作量

### 5.1 分模块评级

| 模块 | 移植难度 | 工作量（人日） | 主要风险 | 评级 |
|---|---|---:|---|---|
| `gv` | 极低 | 0.5 | 无 | A |
| `core` | 中（量大、机械） | 60–80 | XML/QName/数值格式保真 | A- |
| `pkg` | 中 | 20–25 | 序列化字节一致性、ZIP 中文 | A- |
| `reader` | 中 | 45–60 | GBK/EOF 兼容、游标语义、JBIG2 | B+ |
| `font` | 中 | 15–20 | 度量口径 | B |
| `layout` | 高 | 90–120 | 断行/字距/竖排与 Java 不完全一致 | B- |
| `graphics（原 graphics2d）` | 高 | 25–35 | 无 `Graphics2D` 等价物，需重新设计 | B- |
| `sign` | 中高 | 40–55 | ASN.1 逐字节对齐、外观渲染 | B+ |
| `gm` | 中 | 25–35 | SES v1/v4/v5 差异化字段 | B+ |
| `crypto` | 中 | 20–25 | KDF/SM4-CBC 细节 | A- |
| `converter（不含 PDF→OFD）` | 高 | 55–75 | 需自研 OFD 渲染器 | B- |
| `converter（PDF→OFD）` | 极高 | 30–70 | 无 vector callback，可能降级 | C |
| `tool` | 中 | 20–25 | XPath 重映射、ID 重排 | B+ |
| `archive` | 低 | 25–30 | 规则细节 | A |
| 测试/基准/回归（贯穿） | — | 70–100 | 无既有断言测试，需自建 | B |
| 基础设施/工程化 | — | 25–35 | DI/日志/CI/打包 | A |
| **合计** | | **~565–790** | | |

> 若只做 **"生成 + 读取 + 签名验签 + OFD-A"**（不做渲染与转换），可压到 **约 300–400 人日（14–19 人月）**，这是最务实的 MVP 边界。

### 5.2 风险 Top 8

| # | 风险 | 影响 | 概率 | 缓解 |
|---|---|---|---|---|
| 1 | 文本度量/断行与 Java 不一致 | 中（版式不同，但文档仍合法） | 高 | 建"排版黄金样本"：同一批输入，比较每个 `TextObject` 的 `Boundary`/`TextCode.X/Y`，允许阈值（如 0.01mm）+ 断行位置必须完全一致 |
| 2 | PDF→OFD 缺矢量回调 | 高（功能缺失） | 高 | 提前决策：位图降级 / 采购（MuPDF/Apryse）/ 维持 Java 微服务 |
| 3 | XML 序列化字节不一致 | 高（签名互验失败） | 中 | 字节级 golden test 先行；把"序列化"做成独立可测组件 |
| 4 | 数字格式化差异 | 高（同上） | 高 | 逐行复刻 `fmt` + 属性测试 |
| 5 | SixLabors 许可（Split License + Release 强校验） | 中（法务/构建） | 高 | **优先 SkiaSharp（MIT）**；如需 ImageSharp，采购许可或换 LibTiff.Net/SkiaSharp |
| 6 | JBIG2/JPEG2000 无托管解码 | 中 | 中 | 明确"预览不支持"或 P/Invoke（注意 AGPL） |
| 7 | 脏文件兼容（无命名空间、GBK 名、截断 ZIP） | 高（用户实际文件） | 中 | 保留宽松解析路径；用 126 个测试资源做回归 |
| 8 | 无 Java 环境 → 无基准产物 | 中（验证受阻） | 高（本机） | **立刻在 CI 上加 JDK 8/17 跑 `mvn install` 生成 golden**（本机 `java` 不存在，已确认） |

### 5.3 与既有 .NET 实现的关系

NuGet 上已有 `Ofdrw.Net.Core` / `Ofdrw.Net.Converter`（`0.1.0-preview.9`，元数据为 MIT），自称参考 `ofdrw` 设计但**不是直接移植**，且明确声明 preview、不保证标准符合性。建议：

1. **先花 2–3 天做技术尽调**：读源码、跑它的样例，判断"可直接复用 / 仅作参考 / 完全不用"。
2. 若其 `core` 模型设计接近，可省 30–60 人日；但**不要**把"标准符合性/签名互操作"托付给 preview 包。
3. 无论是否复用，**验收标准必须由你自己定义**（见第 6 节）。

---

## 6. 验收标准（移植"完成"的定义）

建议把这些写成自动化测试，作为每个里程碑的出口条件：

1. **读取**：`ofdrwJava/**/src/test/resources/*.ofd`（66 份真实样本）全部可打开；页数、页面尺寸、文本抽取结果与 Java 版**完全一致**（字符串逐字符相等）。
2. **写出**：同一份输入（同一 API 调用序列）生成的 OFD，与 Java 版对比：XML 结构等价（可用规范化 diff），`STBase.fmt` 输出**逐字节一致**。
3. **签名互操作（双向）**：
   - Java 签名 → .NET `OFDValidator` 验签通过；
   - .NET 签名 → Java `OFDValidator` 验签通过；
   - 篡改任一文件后验签必须失败。
4. **加密互操作**：Java `OFDEncryptor` 产物 → .NET `OFDDecryptor` 可解（口令 + 证书两种）；反向亦然。
5. **渲染**：OFD → PNG，与 Java `ImageExporter` 输出做 SSIM/像素差异（建议阈值 SSIM ≥ 0.98，矢量细节允许差异）。
6. **OFD-A**：`test-ofda.ofd` 的 23 条规则检查结果与 Java 一致。
7. **脏文件**：无 `ofd:` 前缀、GBK 文件名、截断 ZIP、缺 `Document.xml` 等异常样本不崩溃且给出明确错误。
8. **性能**：100 页文本 + 50 张图的 OFD：读取 < 2s、生成 < 5s、签名 < 3s（同机对比 Java 不超过 1.5×）。

---

## 7. 实施路线（建议 6 期）

| 期 | 目标 | 交付物 | 出口条件 | 估工 |
|---|---|---|---|---|
| P0 地基 | 工程骨架 + XML 兼容层 + 度量/编解码抽象 + **Java golden 生成 CI** | `Core.XmlDom`、`ITextMeasurer`、`IImageCodec`、`tests/Golden` | 能读一个 OFD 并 dump 出**与 Java 字节一致**的 XML | 25–35 |
| P1 读写 | `core` + `pkg` + `reader` | 可打开/修改/另存；文本抽取 | 66 份样本读取通过；抽取文本一致 | 110–145 |
| P2 排版 | `font` + `layout`（Div/Paragraph/Span/Canvas） | `OfdDocument`/`Paragraph`/`PageLayout` 可用 | 黄金样本断行/坐标一致（阈值内） | 105–140 |
| P3 安全 | `gm` + `sign` + `crypto` | 签名/验签/签章/加解密 | 双向互操作全绿；篡改检测正确 | 85–115 |
| P4 呈现 | `graphics` + 导出（图片/HTML/SVG/PDF/文本） | `IPageRenderer` 多后端 | 渲染 SSIM ≥ 0.98；PDF/HTML 可打开 | 80–110 |
| P5 生态 | `tool` + `archive` + PDF→OFD | 合并、OFD-A、PDF 导入 | 合并后内容/资源正确；23 条规则一致 | 75–120 |
| P6 打磨 | 性能、文档、NuGet 打包、Apache-2.0 NOTICE | 正式包 | 性能达标、文档完整 | 30–40 |

> 上表按关键路径估：**510–705 人日**；另计 10–15% 风险缓冲与项目管理后为 **~560–810 人日**，与第 5 节口径一致。

**建议的第一个动作（1 周内）**：不要从 `core` 开始翻译，而是先做 **P0 的两个"针尖验证"**：

1. **XML 字节一致性验证**：手工用 .NET 构造 5 个典型 OFD XML（`Document.xml`/`OFD.xml`/`Page content`/`PublicRes.xml`/`Signatures.xml`），与 Java 输出逐字节对比。这一步过不了，后面全是白干。
2. **字体度量对照**：把 Java 的 `Span.charWidth()` 结果导出成 CSV（几百个字符 × 3 种字体 × 4 个方向），在 .NET 用 SkiaSharp/SixLabors 复算，统计偏差。偏差 > 0.5% 就要考虑"自带度量表"方案（直接解析 `hmtx`，绕过任何测量库的 hinting/rounding）。

---

## 8. 附：关键文件索引（阅读顺序建议）

| 顺序 | 文件 | 为什么先读它 |
|---|---|---|
| 1 | [pom.xml](ofdrwJava/pom.xml) | 模块与依赖全貌 |
| 2 | [OFDElement.java](ofdrwJava/ofdrw-core/src/main/java/org/ofdrw/core/OFDElement.java) | 理解"元素 = DOM 代理"的设计 |
| 3 | [DefaultElementProxy.java](ofdrwJava/ofdrw-core/src/main/java/org/ofdrw/core/DefaultElementProxy.java) | 代理模式全貌（719 行样板，可直接忽略细节） |
| 4 | [STBase.java](ofdrwJava/ofdrw-core/src/main/java/org/ofdrw/core/basicType/STBase.java) | 数值格式化陷阱 |
| 5 | [VirtualContainer.java](ofdrwJava/ofdrw-pkg/src/main/java/org/ofdrw/pkg/container/VirtualContainer.java) | 容器/缓存/落盘契约 |
| 6 | [ElemCup.java](ofdrwJava/ofdrw-pkg/src/main/java/org/ofdrw/pkg/tool/ElemCup.java) | 序列化契约 |
| 7 | [OFDReader.java](ofdrwJava/ofdrw-reader/src/main/java/org/ofdrw/reader/OFDReader.java) | 公共读取 API 全貌 |
| 8 | [ResourceLocator.java](ofdrwJava/ofdrw-reader/src/main/java/org/ofdrw/reader/ResourceLocator.java) | 游标式路径解析 |
| 9 | [FontSetting.java](ofdrwJava/ofdrw-layout/src/main/java/org/ofdrw/layout/element/canvas/FontSetting.java) / [TextMeasureTool.java](ofdrwJava/ofdrw-layout/src/main/java/org/ofdrw/layout/element/canvas/TextMeasureTool.java) | AWT 度量耦合点 |
| 10 | [OFDSigner.java](ofdrwJava/ofdrw-sign/src/main/java/org/ofdrw/sign/OFDSigner.java) | 签名流程与摘要范围 |
| 11 | [SESV4Container.java](ofdrwJava/ofdrw-sign/src/main/java/org/ofdrw/sign/signContainer/SESV4Container.java) | 国密签章 ASN.1 组装 |
| 12 | [AWTMaker.java](ofdrwJava/ofdrw-converter/src/main/java/org/ofdrw/converter/AWTMaker.java) | OFD 渲染器覆盖面（导出功能的基准） |
| 13 | [PDFConverter.java](ofdrwJava/ofdrw-converter/src/main/java/org/ofdrw/converter/ofdconverter/PDFConverter.java) | 最高风险点（PDF→OFD） |
| 14 | [OFDMerger.java](ofdrwJava/ofdrw-tool/src/main/java/org/ofdrw/tool/merge/OFDMerger.java) | ID/资源重映射的复杂度标本 |

---

## 9. 最终建议

- **Go**，但**分层推进、分层交付**。A/B/C 三层（core/pkg/reader/sign/gm/crypto）在 .NET 10 上"照着标准写"是确定可行的，工作量主要是"耐心 + 回归测试"，不是技术不确定性；layout 的纯逻辑部分同样确定，只有"度量口径"需要额外对表。
- **D 层要单独决策**：
  - OFD → 图片/HTML/SVG/PDF：**做**（自研渲染器 + SkiaSharp，MIT 许可清爽）。
  - SVG/图片/文本 → OFD：**做**。
  - PDF → OFD（矢量保真）：**先不做**，或降级为位图。这是唯一可能"投入 70 人日仍达不到 Java 效果"的地方，建议用 **Java 微服务兜底**（内网 gRPC/HTTP）过渡。
- **许可证先定**：SkiaSharp（MIT）优先；避开 ImageSharp/SixLabors Fonts 的 Release 强校验（已实测告警），或直接采购；iText（AGPL）与 jbig2dec（AGPL）若要商用必须评估。
- **先建回归资产**：本机没有 JDK（已确认），**第一件事是搭一个带 JDK 的 CI，把 Java 版跑起来产出 golden**。没有 Java 基准，移植就没有"对/错"的定义，只有"看起来像"。
