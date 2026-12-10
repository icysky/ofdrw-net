# 移植说明（ofdrw → ofdrwNet）

本文说明 ofdrwNet 的来源、与上游 [ofdrw](https://gitee.com/ofdrw/ofdrw) 的差异
（新增 / 修改 / 移除），同时作为 Apache License 2.0 第 4(b) 条「标注修改」的说明。

上游归属与版权声明见 [NOTICE](NOTICE)，许可证全文见 [LICENSE](LICENSE)，
第三方组件与字体许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

## 1. 来源与版本

| 项 | 内容 |
|---|---|
| 上游项目 | OFD Reader & Writer (ofdrw) |
| 上游地址 | https://gitee.com/ofdrw/ofdrw（作者 Gitee 同步仓库，优先）<br>https://github.com/ofdrw/ofdrw（原始仓库） |
| 迁移基线 | **2.5.3**（本移植的对照版本；Java 源码不随本仓库分发） |
| 上游许可证 | 2.4.0 为 Apache License 2.0；2.5.0 起改为 MIT License |
| 本项目 | ofdrwNet，C# / .NET 10 |
| 本项目许可证 | Apache License 2.0 |
| 移植方式 | 按模块与类结构对照移植；平台相关能力以 .NET 生态重写 |

移植覆盖 OFD 读取、编辑、排版生成、数字签名/签章、加密容器、OFD-A 归档转换与文档合并，
不依赖 Java 运行时。2.5.x 中尚未纳入 `ofdrwNet` 的部分留作后续移植参考。

## 2. 模块映射

| 上游 Java 模块 | 上游代码量（约） | .NET 工程 | 状态 |
|---|---:|---|---|
| `ofdrw-core` | 17,541 行 | `Ofd.Core` | 已移植 |
| `ofdrw-layout` | 12,975 行 | `Ofd.Layout` | 已移植 |
| `ofdrw-gm` | 4,571 行 | `Ofd.Gm` | 已移植 |
| `ofdrw-reader` | 4,249 行 | `Ofd.Reader` | 已移植 |
| `ofdrw-archive` | 3,393 行 | `Ofd.Archive` | 已移植（23 条规则 / 23 个处理器） |
| `ofdrw-sign` | 2,895 行 | `Ofd.Sign` | 已移植（SES V1/V4/V5、GB/T 35275） |
| `ofdrw-pkg` | 2,388 行 | `Ofd.Pkg` | 已移植 |
| `ofdrw-crypto` | 1,971 行 | `Ofd.Crypto` | 已移植（GM/T 0099） |
| `ofdrw-tool` | 991 行 | `Ofd.Tool` | 已移植 |
| `ofdrw-font` | 462 行 | `Ofd.Font` | 已移植（字体度量为重写，见 §4） |
| `ofdrw-converter` | — | 无 | **未移植** |
| `ofdrw-graphics2d` | — | 无 | **未移植** |
| `ofdrw-full` | — | 无 | 聚合 POM，无代码 |
| `ofdrw-gv` | — | 并入 `Ofd.Pkg` | 仅一个 `GlobalVar` |

## 3. 新增（上游没有、由本移植补充）

### 3.1 自研 XML DOM（替代 dom4j）

- 新增 `DomNode` / `DomElement` / `DomParser` / `DomSerializer`（`Ofd.Core/Dom`）与
  通用元素 `OFDElement`。
- 目标不是"随便一个 XML 库"：OFD 签名对字节敏感，序列化必须保留 dom4j 的输出契约
  （属性顺序、命名空间前缀、空元素写法、数字/时间格式）。这部分由 XML golden 测试
  与 Java 输出逐字节比对。
- 上游依赖的 `SAXReaderFactory`、`OFDNameSpaceModifier`、`DefaultElementProxy`、
  `OFDCommonQName` 等 dom4j 适配代码不再需要，其能力分别由自研 DOM、`NameSpaceModifier`、
  `OFDElement` 承接。

### 3.2 字体度量与内置字体

- 新增 `BuiltinFonts`、`FontMetrics`、`TextBounds`，提供"不依赖系统已安装字体"的
  字体加载与度量路径。
- `EnvFont` 重写为 .NET 侧跨平台字体目录探测（Windows / Linux）。
- 可选随包字体：Noto Serif SC（SIL OFL 1.1，可自由再分发）；仿宋需使用者自备
  （原因见 §7）。

### 3.3 签名辅助

- 新增 `Sm2SignUtil`：统一 SM2 签名（DER 编码 r,s）、流式 SM3 摘要与流读取，
  供 SES V1/V4/V5 与 GB/T 35275 容器复用；上游各容器为内联实现。

### 3.4 上游缺陷修复（OFD-A 转换）

`ofdrw-archive` 的上游实现在特定文档上不可用，本移植已修复：

1. 缺少 `DocumentRes.xml` / `PublicRes.xml` 时，`ResourcePlacementHandler` 抛
   `FileNotFoundException`；
2. 白名单 DFS 只匹配带引号的属性值，而 `DocRoot` 是元素文本，导致转换产物只剩
   `OFD.xml`（不可读）。

因此 **OFD-A 转换环节的行为以本移植为准**，与上游 2.4.0 不一致。

### 3.5 测试、对拍与工具

- xUnit 测试 400+ 个测试方法：单元、集成、端到端、结构签名 golden、Java 对拍。
- golden 基线覆盖：`STBase.fmt` 数字格式、XML 序列化字节、排版/注释/加密/签章/签名/水印结构。
- 双向互操作验证：Java 签名 → C# 验证，C# 签名 → Java 验证。
- 功能矩阵：`tests/Ofd.Tests/Integration/FeatureMatrix`；`FeatureIsolationTests` 覆盖单项能力，
  `FeatureCombinationTests` 覆盖生成组件/选项组合与签名、加密、归档、合并、删页流水线；
  `FeatureWorkspace` 统一临时目录与读回/签名/加密/归档/合并助手。
- 工具：`tools/Smoke`（最小控制台验证）；Java 对拍探针 `tools/javaprobe`、
  `tools/SignProbe` 位于开发仓库根目录（与 Java 参考源码同仓）。

### 3.6 工程化

- SDK 风格工程 + `Ofd.slnx` / `Directory.Build.props`（`net10.0`、nullable、implicit usings）。
- JUnit → xUnit；Maven → `dotnet` CLI。

### 3.7 生成选项与生成报告（P0/P1）

- 新增 `GenerationOptions` / `GenerationResult`：确定性打包、字体解析、资源命名均作为
  生成期选项；页数、耗时、输出大小、子集化与去重统计、警告进入结果对象。
  默认选项保持旧行为，不启用任何新语义。
- 新增 `FontAliases` / `FontResolver`：统一生成侧字体解析与回退，作用范围由
  `AsyncLocal` 限定在单次 `Generate()`，不污染 `EnvFont` 的全局状态。
- 新增 `OfdFontSubsetter.SubsetInContainer`：生成时在布局完成、`Flush()` 之后、
  `Jar()` 之前按页面文本裁剪字体，避免打包后的二次 ZIP 重写；文件输出与流输出均支持。
  CFF/OTF、TTC 等不支持字体保留原字节并写入警告，签名/加密条目的安全拒绝语义不变。
- 新增 `ResourceNamingOptions`：`Source`（默认）、`ContentHash`、`DeterministicCounter`。
  内容哈希模式在资源对象生成前确定规范路径，相同内容跨来源只入包一份；
  编辑已有 OFD 时不启用重命名。
- 新增 `GenerationValidationOptions`：生成后可复用 `OFDArchiveChecker` 做 OFD-A 检查，
  默认关闭；违规同时进入 `GenerationResult.ValidationViolations` 与警告列表，
  `FailOnError=true` 时仅对 Error 级违规抛异常。流输出需可定位才能检查，否则写警告跳过。
- 新增 `GenerationStreamingOptions` 与 `StreamingLayoutAnalyzer.Analyze(..., Action<VirtualPage>)`：
  `BatchSize>0` 时逐页完成即交给 `VPageParseEngine` 分批解析并释放，不再保留完整
  `VirtualPage` 列表；`BatchSize=0` 仍走旧路径。仅用于新建且无混合固定页/编辑页的场景，
  页序与 `OnPage` 回调顺序保持不变。
- 新增 `HeaderFooter`（`IVPageHandler`）：在页面解析前向前景层加入绝对定位页眉/页脚，
  页码取解析后的实际页序；可串联 `next` 处理器，不侵入正文流。
- 新增 `TextTemplate`：仅替换 `${name}` 占位符，名称限定字母/数字/下划线/点/短横线，
  `$$` 转义为字面量 `$`，数据值不做二次解析；不读取文件、不联网、不求值表达式。
  `CreateParagraphs` 产出相对流段落可直接 `OFDDoc.Add`；`CreateFixedParagraphs` 产出
  绝对定位段落，需配合 `AddVPage`/虚拟页，放入流式队列会被布局引擎忽略。
- 新增 `Table` / `TableRow`：固定布局表格，按列宽与行高生成绝对定位虚拟页，
  支持续页重复表头、`KeepTogether`（整表能放进一页时另起新页）与逐列对齐。
  行不跨页拆分，需通过 `OFDDoc.AddVPage` 加入；单行高于页面可用高度时会溢出页面，
  行高与内边距需满足 `行高 > 2 × 内边距`，否则抛出明确异常。

### 3.8 转换基础设施（P9-A）

- 新增 `PageContentWalker` / `PageGraphicItem`（`Ofd.Reader`）：按 ZOrder 与图层顺序递归遍历
  正文页与模板页，覆盖 `TextObject` / `PathObject` / `ImageObject` / `CompositeObject` 与嵌套
  `PageBlock`，输出元素、页码、图层、模板来源、嵌套深度及累积 CTM。
- 仅做结构遍历，不解析图片字节、字体或绘制参数；`CompositeObject` 作为叶子返回，
  其 `ResourceID` 指向的矢量内容留待后续阶段解析。
- 自身 CTM 缺失或不是 6 元素时沿用父级矩阵，避免单条脏数据中断遍历。

### 3.9 转换契约与预算骨架（P9-B）

- 新增 `Ofd.Conversion` 工程：`ConversionOptions`（输入/页数/输出预算、覆盖策略、临时目录）、
  `ConversionContext`（预算校验、取消、临时目录、诊断收集与结果汇总）、
  `ConversionResult` / `ConversionDiagnostic`（稳定错误码与级别）、
  `ConversionRejectedException`（策略拒绝）与 `AtomicFileWriter`（同目录临时文件写完后替换）。
- 只提供基础设施，不包含任何格式转换实现；取消使用标准 `OperationCanceledException`，
  预算拒绝使用 `ConversionRejectedException`，错误码见 `ConversionDiagnosticCodes`。
- 原子写出失败时保留原文件并清理临时文件；`Overwrite=false` 时目标存在直接拒绝。

### 3.10 OFD→SVG（P9-C）

- 新增 `OfdToSvgConverter` / `OfdToSvgOptions` / `SvgPageResult`（`Ofd.Conversion.Svg`）：
  `ConvertPage` 校验预算并原子写出单页 SVG；`RenderPage` 直接返回 SVG 字符串与诊断。
  另有 `ConvertPages` / `ConvertAll`：页码 1 起、可乱序重复、null/空=全部页，每页一个 SVG 文件。
- 批量公共层在 `PageBatch.cs`：`PageSelection.Normalize` 校验页码，`BatchOutputOptions`
  提供 `FilenamePattern`（默认 `page-{0}`，支持 `{0:D3}`）与 `IndexBase`
  （`Sequence` 按导出顺序 / `Page` 按源页码）；`PageBatch.PreparePaths` 先算全部路径并
  统一校验目录、同输入、覆盖与重名，避免半批输出。新增 `BATCH_PATTERN_INVALID` /
  `BATCH_OUTPUT_CONFLICT` 两个稳定诊断码。
- 支持文本、路径、图片、CTM、透明度与裁剪；字体/图片默认以 data URI 内嵌（`@font-face` / `<image>`），
  文本保留 DeltaX/DeltaY 逐字定位与阅读方向旋转。
- 无法可靠表达时记录 `SVG_*` 诊断并跳过：`CompositeObject`、文字裁剪、TTC 字体、未知图片格式、
  不支持的路径操作符；`FailOnUnsupported=true` 时以 `ConversionRejectedException` 中止。
- 颜色支持灰度与 RGB；索引色、CMYK 及其他通道数记录警告并使用默认颜色。

### 3.11 文本 / 图片→OFD 与 JBIG2（P9-D）

- 新增 `TextToOfdConverter` / `TextToOfdOptions`：严格 UTF-8 输入，按行生成段落，
  复用 `OFDDoc`、默认字体与可选嵌入字体；空文本、非法编码与字体缺失均明确拒绝。
- 新增 `ImageToOfdConverter` / `ImageToOfdOptions`：一图一页，等比缩放并居中；
  支持 SkiaSharp 可解码格式，以及 JBIG2（标准文件头或 `.jb2`/`.jbig2` 扩展名）。
- JBIG2 解码使用 `JBig2Decoder.NETStandard` **1.5.2**（MIT/BSD-3-Clause，无其他依赖），
  由 `Ofd.Reader.Tools.ImageUtils.ReadJb2` 统一封装；OFD→SVG 也会把包内 JBIG2 解码后
  以 PNG data URI 内嵌。版本与许可见 `THIRD-PARTY-NOTICES.md`。

### 3.12 OFD→PNG/JPEG（P9-E）

- 新增 `OfdToImageConverter` / `OfdToImageOptions` / `RasterPageResult`：使用 SkiaSharp
  直接栅格化单页，支持 PNG/JPEG、DPI、背景色、JPEG 质量与像素上限。
  `ConvertPages` / `ConvertAll` 按页输出多个文件，扩展名由 `Format` 决定（`.png`/`.jpg`），
  命名与预检复用 `PageBatch.cs`（与 SVG 批量一致）。
- 路径、文本、图片、CTM、透明度与裁剪与 SVG 导出共用同一遍历器；包内 JBIG2 图像会先解码
  再绘制。`CompositeObject`、文字裁剪、HScale/CharDirection 等限制与 SVG 一致。
- `MaxPixels` 默认 5000 万，超出以 `RASTER_PAGE_TOO_LARGE` 拒绝；`FailOnUnsupported=true`
  时对无法可靠表达的图元中止。

### 3.13 OFD→PDF（P9-F）

- 新增 `OfdToPdfConverter` / `OfdToPdfOptions`（`Ofd.Conversion.Pdf`）：`Convert` 输出整份
  文档的单个 PDF，`ConvertPage` 输出指定单页，`ConvertPages(input, output, pageNumbers, ...)`
  按页码列表输出**一个多页 PDF**（1 起、可乱序重复、null/空=全部页，复用 `Render` 与
  `PdfDocumentBuilder.Build(int[])`）；三者都走 `ConversionContext` 的预算校验、
  `FailOnUnsupported` 判定与 `AtomicFileWriter` 原子替换。
- 使用 **PDFsharp 6.2.4**（MIT，原生 net10.0）直接写矢量页，不经栅格化：页面尺寸按毫米换算
  为点（`page.Width/Height = XUnit.FromMillimeter`），图元 CTM 先乘 72/25.4 再交给
  `XGraphics.MultiplyTransform`，因此页内坐标可以直接沿用 OFD 的毫米值。
- 文字按 `TextCode` 逐字绘制（保留 DeltaX/DeltaY 与阅读方向旋转），字体解析顺序为：
  OFD 自带字体文件（TTF/OTF，`XFontSource` + `XGlyphTypeface` + `TryComputeSubset`）→
  调用方 `FontFileResolver` 回调 → 系统字体（Windows 下开启 PDFsharp 内置解析器）→
  内置 Noto Serif SC（OFL，记 `PDF_FONT_SUBSTITUTED`）。TTC 字体集合不内嵌。
- 路径通过 `OfdPathGeometry.TryBuildPdf` 生成 `XGraphicsPath`（PDFsharp 无 `MoveTo`，
  统一用 `StartFigure` + `AddLine`，二次曲线按 2/3 控制点转三次贝塞尔）；裁剪区的 CTM 只能
  预乘到路径点上，因为 `XGraphicsPath` 没有变换接口。
- 包内 JBIG2 图像先解码为 PNG 再交给 `XImage.FromStream`；图片、字体程序等非托管资源在
  `PdfDocumentBuilder.Dispose` 中统一释放。
- 限制：`CompositeObject`、文字裁剪、`CharDirection`/HScale 记录警告并跳过或忽略；
  文字仅输出填充（描边记 `PDF_TEXT_STROKE_UNSUPPORTED`）；透明度不输出
  （`PDF_ALPHA_UNSUPPORTED`）；颜色仅灰度/RGB，索引色与 CMYK 记 `PDF_COLOR_UNSUPPORTED`。

### 3.14 PDF→OFD（P9-G）

- 新增 `PdfToOfdConverter` / `PdfToOfdOptions`（`Ofd.Conversion.Pdf`）：使用
  **PdfPig 0.1.15**（Apache-2.0，纯托管）解析 PDF，再用 `BareOFDDoc` 直接构造
  `PageObj`/`Content`/`CT_Layer` 写入 OFD，不经过排版引擎（PDF 已完成排版，不需要重排）。
- 页面尺寸取 `MediaBox` 并换算为毫米；`/Rotate 90/180/270` 会交换页面宽高、把坐标映射到
  旋转后的页面空间，并给文字设置对应的 `ReadDirection`。
- 文字：取 `Page.Letters`，按字体名/字号/颜色/书写方向把相邻字母合成一个 `TextObject`，
  每个字母写一个带精确 X/Y 的 `TextCode`（不依赖 DeltaX 语义，跨阅读器位置一致）；
  阅读方向由基线向量映射到 OFD 页面空间后的方向推导（自动包含 `/Rotate`），
  输出 `ReadDirection` 0/90/180/270；同一行判定在水平文字上看 y、垂直文字上看 x。
  不可见文字（`TextRenderingMode.Neither`）跳过。字体族按「去子集前缀 `ABCDEF+` →
  去 `-Bold`/`,Italic` 样式后缀 → 常见西文字体表 → `Ofd.Font.FontAliases` → 内置默认字体」
  解析，PDF 内嵌字体子集无法直接复用，仍记 `PDF_IMPORT_FONT_SUBSTITUTED`。
- 路径：重放 `Page.Operations` 中的路径算子（`m/l/c/v/y/re/h` 与 `f/f*/S/s/B/B*/b/b*`），
  维护 `q/Q` 图形状态栈、`cm` 变换矩阵（`CTM_new = cm × CTM_old`）、线宽/线帽/线接/虚线
  与灰度/RGB/CMYK 颜色，输出 `PathObject`；PdfPig 的 `PdfPath` 几何不公开，故走内容流。
- 裁剪：`W`/`W*` 把当前路径记入图形状态，后续路径按 `Clips`（多个 Clip 取交集）附加；
  图片在 `Do` 处记录包围盒与当时的裁剪，导入时按包围盒匹配回图片并附加同一裁剪。
- 图片：`Page.GetImages()` 的 `BoundingBox` 换算为「单位边界 + 仿射 CTM」，保留旋转；
  字节优先取 PdfPig 转好的 PNG，`DCTDecode`（JPEG）等 `TryGetPng` 失败时改用
  `RawMemory`：JPEG/PNG 原样写入资源（OFD 支持 JPEG，扫描件不必重编码），
  其他格式用 SkiaSharp 解码后转 PNG；JPX/JPEG2000 等无法解码的记 `PDF_IMPORT_IMAGE_FAILED`。
- 限制：不解析 Form XObject 内的路径；文字裁剪（`TextRenderingMode.*Clip`）未应用
  （记 `PDF_IMPORT_CLIP_UNSUPPORTED`）；路径与图片按内容流顺序输出、文字固定在最上层（文字与图形间的相对层叠未保留）；
  斜向（非 90° 整数倍）文字按最近的轴向输出（记 `PDF_IMPORT_TEXT_ORIENTATION_UNSUPPORTED`）；
  加密 PDF 需提供 `Password`，否则以 `PDF_IMPORT_ENCRYPTED` 拒绝。

### 3.15 OFD→HTML（P9-H）

- 新增 `OfdToHtmlConverter` / `OfdToHtmlOptions`（`Ofd.Conversion.Html`）：`Convert` 写出单文件
  HTML，`Render` 直接返回 HTML 字符串；复用 `PageContentWalker`、`OfdPathGeometry.TryBuildSvg`
  与 `ImageUtils.ReadJb2`。
- 版面：每页一个 `.ofd-page` 绝对定位容器，尺寸按毫米设置；文字输出为逐字定位的
  `<span class="ofd-text">`（可选中、可检索），路径与图片输出为内嵌 `<svg class="ofd-graphics">`
  图层。遍历时遇到文字就收尾当前 SVG 图层、文字之后再开新图层，从而保持「图形→文字→图形」的
  内容流顺序与遮挡关系。
- 文字：`font-size`/`left`/`top` 全部用毫米，图元 CTM 的线性部分输出为 CSS `matrix()`，
  位移折进 `left`/`top`；阅读方向输出 `rotate(Ndeg)`；基线用
  `transform: translateY(-ratio em)` 近似（`TextBaselineRatio` 默认 0.8）。
  描边文字输出 `-webkit-text-stroke`（不支持该属性的浏览器忽略）。
- 字体：`@font-face` + data URI 内嵌 TTF/OTF（`EmbedFonts` 默认 true）；TTC、缺失文件或
  关闭内嵌时回退字体族名并记 `HTML_FONT_NOT_EMBEDDED`。图片：data URI 内嵌（PNG/JPEG/GIF/BMP，
  JBIG2 先转 PNG），`EmbedImages=false` 时跳过并记 `HTML_IMAGE_NOT_EMBEDDED`。
- 裁剪：`Clips` 输出为 `<clipPath clipPathUnits="userSpaceOnUse">`，按 `TransFlag` 决定放在
  `transform` 内层还是外层；文字裁剪未实现（记 `HTML_UNSUPPORTED_CLIP`）。
- 限制：`CompositeObject` 记 `HTML_UNSUPPORTED_ELEMENT`；索引色/CMYK 记
  `HTML_COLOR_UNSUPPORTED` 并使用默认颜色；基线为近似值，与位图/SVG 相比有亚毫米级垂直偏差。

## 4. 修改 / 替换（能力对应，实现不同）
| 上游实现 | 本项目实现 | 说明 |
|---|---|---|
| dom4j（解析/序列化） | 自研 DOM（`DomParser`/`DomSerializer`） | 保留 dom4j 序列化契约，golden 逐字节比对 |
| `java.awt.Font` + `FontMetrics` | SkiaSharp 读取物理字体度量 | 物理字体 advance 宽度实测与 AWT 0 偏差；字体名解析/行高口径需适配 |
| BouncyCastle Java（bcprov/bcpkix） | BouncyCastle.Cryptography 2.7.0 | SM2/SM3/SM4、X.509、PKCS#10/#12、CMS/GB/T 35275；ASN.1 结构逐字段移植 |
| `java.util.zip` / commons-compress | `System.IO.Compression`（ZipArchive） | 容器读写 |
| `javax.imageio` / AWT 图像 | SkiaSharp；JBIG2 使用 JBig2Decoder.NETStandard 1.5.2 | PNG/JPEG/BMP 等由 SkiaSharp 解码；JBIG2 解码为二值 RGB 位图 |
| `java.time` / `BigDecimal` / `DecimalFormat` | `DateTime`/`DateTimeOffset`、`decimal` + 自定义格式化 | `STBase.fmt` 等格式逐字节复刻（含 Java 的"怪"行为） |
| Java 集合/迭代器/异常体系 | .NET 集合、LINQ、异常类型 | 语义对齐，不做逐方法照搬 |
| Java 命名（camelCase） | C# 命名（PascalCase） | 公共 API 全量重命名 |
| Java 接口（无前缀） | C# 接口（`I` 前缀） | 如 `ExtendSignatureContainer`→`IExtendSignatureContainer`、`SignIDProvider`→`ISignIdProvider`、`Drawer`→`IDrawer`、`Processor`→`IProcessor`、`ElementSplit`→`IElementSplit`、`RenderPrepare`→`IRenderPrepare`、`ContainerFileFilter`→`IContainerFileFilter` |
| `ofdrw-gv` 的 `GlobalVar` | 移入 `Ofd.Pkg` | 上游独立模块只含此类 |
| `ofdrw-pkg` 中 3 个 DOM 工具类 | 合并为等价的 .NET 工具 | 行为一致，文件组织不同 |
| `SignedDataValidateContainer` 等验证容器 | 统一为 `IValidateContainer` 实现 | 类组织调整，验证语义不变 |
| `DefaultElementProxy` / `OFDCommonQName` | 合并进 `OFDElement` | 自研 DOM 后不再需要代理层 |

## 5. 移除 / 未实现

### 5.1 未移植与分阶段实施模块

- **`ofdrw-converter`**：PDF→OFD、OFD→PDF/图片/HTML/SVG、字体解析与子集化。
  原“未纳入移植”的排除决策已于 2026-12-08 解除，按 `docs/ofdrw-net10-porting-plan.md` 的
  P9 路线分阶段实施；截至 P9-H 已完成 Reader 通用图元遍历器、转换契约、OFD→SVG、
  OFD→PNG/JPEG、OFD→PDF、OFD→HTML、纯文本/图片/PDF→OFD 与 JBIG2 解码。
  参考项目 `whynpc9/ofdrw.net`（MIT）仅用于能力契约与失败语义参考，不复制源码。
- **`ofdrw-graphics2d`**：converter 专用的 `Graphics2D` 支撑；仍不移植。
  参考项目的 `OfdGraphics` 是自有绘图 API，不是 AWT `Graphics2D` 兼容层。
- **`ofdrw-full`**：仅聚合依赖，无代码。
- **`ofdrw-gv`**：仅 `GlobalVar`，已并入 `Ofd.Pkg`。

连带不包含：fontbox TTF 解析器（5.4k 行）、PDF 渲染引擎。

### 5.2 功能级移除

- **早期 Python 子集实验**：因数科等阅读器对未保留 glyph id 的 Noto 子集渲染异常，
  已回退为完整字体/系统字体；该结论不适用于当前 `Ofd.Font.Subset`（保留 GID 及
  `cmap/hmtx` 等表）。生成侧可通过 `EnableFontSubsetting()` 显式启用，失败保留原字体。
  `tools/fonts/make_subsets.py` 仅作实验保留。
- **Java 专有依赖**：AWT/ImageIO/dom4j/commons-io/Maven/SLF4J 等不再引入。

### 5.3 随包商业字体

`FangSong_GB2312.ttf`（Copyright GreatWall Computer Co. 1994）**不再随仓库分发**。
使用者需自行获取并放到 `src/Ofd.Font/Assets/FangSong/`，说明见
[该目录 README](src/Ofd.Font/Assets/FangSong/README.md)。

## 6. 已知行为差异

| 项 | 说明 |
|---|---|
| JBIG2 解码 | 支持（`JBig2Decoder.NETStandard` 1.5.2），仅解码首页二值图；未接入的格式仍抛 `NotSupportedException` |
| 旧版读取器 | `DLOFDReader`（已标注过时）不解析 STAMP 结构，签章注释返回空 |
| 默认字体度量 | 未放置仿宋时回退系统宋体；Noto Serif SC 可作为替代 |
| 仿宋 ASCII 字宽 | 等宽 0.5em，数字后紧跟字母时视觉偏挤；可用 Noto 或开启 `OpticalKerning` |
| 归并文档 DocType | `OFDMerger` 产出为 `DocType=OFD`，需再转换一次才符合 OFD-A |
| 示例印章自签名 | 上游测试资源 `SESealData.DER` 自签名无效，仅用于结构对拍 |
| OFD-A 转换 | 本移植修复了上游两处缺陷，行为优于上游 |

## 7. 字体与再分发

- **Noto Serif SC**：SIL OFL 1.1，版权 © 2017-2023 Adobe，许可证随字体位于
  `src/Ofd.Font/Assets/NotoSerif/OFL.txt`，允许随软件分发。
- **仿宋 `FangSong_GB2312.ttf`**：商业字体，无再分发许可，**本仓库不提供**；
  请自行获取已授权副本。详见
  [Assets/FangSong/README.md](src/Ofd.Font/Assets/FangSong/README.md)。
- 其他第三方组件见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
- OFD→PDF 导出时，PDF 内嵌的是**源 OFD 自带**的字体子集（或调用方指定的字体文件）；
  源文档未嵌入字体且无法解析时回退内置 Noto Serif SC（OFL），并在诊断中记录
  `PDF_FONT_SUBSTITUTED`。字体嵌入到输出文档属于文档嵌入，不改变字体本身的再分发许可。

## 8. 验证方式

```bash
dotnet build Ofd.slnx -c Release
dotnet test tests/Ofd.Tests/Ofd.Tests.csproj -c Release
```

关键回归点：结构签名 golden、C#↔Java 双向签名/验签互操作、OFD-A 转换后的页数与可读性。
