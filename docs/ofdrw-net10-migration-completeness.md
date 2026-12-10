# OFDRW 2.5.3 → .NET 10 迁移完成度复核

复核日期：2026-12-10
复核对象：`ofdrwJava/`（上游 2.5.3 参考源码）与 `ofdrwNet/`（.NET 10 实现）
复核方式：模块/类/代码行对照 + 关键源码抽查 + 构建与转换测试。**未做逐功能黑盒对拍。**

## 1. 结论摘要

| 范围 | 完成度（判断） | 依据 |
|---|---|---|
| OFD 核心能力（读取、生成、排版、签名/签章、加密、归档、合并、字体） | **≈100%** | 9 个主模块类级对照一一对应，差异只来自接口 `I` 前缀重命名与工具类合并 |
| 格式转换（`ofdrw-converter`） | **≈55%–65%** | 主要导出/导入路径已实现；缺 OFD→TXT、PDF→OFD 图形化、批量页码、若干保真能力 |
| `ofdrw-graphics2d` | **0%** | 未移植，`ofdrwNet/src` 中无任何 `Graphics2D` 实现或引用 |
| **总体（功能加权判断）** | **≈85%** | 核心能力接近完成，剩余集中在转换与渲染保真 |

> 说明：按 Java 代码量直接计算会得到约 54%，因为转换模块是**重写**（Java 44,901 行 → C# 5,482 行），不是逐行直译。因此这里以“功能项”而不是代码行作为完成度口径。

已验证的客观事实：

- `dotnet build ofdrwNet/Ofd.slnx -c Release`：**0 错误，80 警告**。
- 转换相关测试：`FullyQualifiedName~Ofd.Tests.Conversion` **75/75 通过**。
- 全量测试未重跑（`[Fact]`/`[Theory]` 共 579 个），测试通过数不在本次结论内。

## 2. 模块对照

| Java 模块 | Java 文件/行数 | .NET 工程 | .NET 文件数 | 状态 |
|---|---:|---|---:|---|
| `ofdrw-core` | 174 / 22,389 | `Ofd.Core` | 177 | 完成（接口改名/类合并） |
| `ofdrw-layout` | 76 / 15,834 | `Ofd.Layout` | 82 | 完成 |
| `ofdrw-reader` | 27 / 5,860 | `Ofd.Reader` | 27 | 完成 |
| `ofdrw-gm` | 51 / 5,693 | `Ofd.Gm` | 51 | 完成 |
| `ofdrw-archive` | 51 / 3,811 | `Ofd.Archive` | 52 | 完成（规则与处理器齐全） |
| `ofdrw-sign` | 36 / 3,562 | `Ofd.Sign` | 37 | 完成（SES V1/V4/V5、GB/T 35275） |
| `ofdrw-crypto` | 17 / 2,177 | `Ofd.Crypto` | 17 | 完成（GM/T 0099） |
| `ofdrw-pkg` | 14 / 2,944 | `Ofd.Pkg` | 13 | 完成（DOM 工具类合并） |
| `ofdrw-tool` | 6 / 1,208 | `Ofd.Tool` | 6 | 完成 |
| `ofdrw-font` | 30 / 8,309 | `Ofd.Font` | 13 | **部分完成**：通用字体 849 行已移植；`converter.font` 7,460 行（PDF 字体嵌入）未移植 |
| `ofdrw-converter` | 196 / 44,901 | `Ofd.Conversion` | 18 | **部分完成**，见第 3 节 |
| `ofdrw-graphics2d` | 7 / 2,898 | 无 | 0 | **未移植** |
| `ofdrw-gv` | 1 / 15 | 并入 `Ofd.Pkg` | — | 完成 |
| `ofdrw-full` | 1 / 11 | 无 | — | 仅聚合 POM，无代码，无需移植 |

### 2.1 核心模块“Java 独有类名”已逐个确认

类级对比中出现的 Java 独有名称都属于以下三类，不是功能缺失：

1. **接口加 `I` 前缀**：`Drawer`→`IDrawer`、`Processor`→`IProcessor`、`ElementSplit`→`IElementSplit`、`RenderPrepare`→`IRenderPrepare`、`RenderFinishHandler`→`IRenderFinishHandler`、`ArchiveRule`→`IArchiveRule`、`ArchiveHandler`→`IArchiveHandler`、`ExtendSignatureContainer`→`IExtendSignatureContainer`、`SignIDProvider`→`ISignIdProvider`、`ContainerFileFilter`→`IContainerFileFilter`、`ExtractorFilter`→`IExtractorFilter`、`PageBlockType`→`IPageBlockType`、`Clipable`→`IClipAble`。
2. **合并实现**：`DefaultElementProxy`、`OFDCommonQName` 并入 `OFDElement`/自研 DOM；`SAXReaderFactory`→`DomParser`；`OFDNameSpaceModifier`→`NameSpaceModifier`。
3. **内部辅助折叠进调用方**：`TemplatePageLocator`（包内可见）由 `OFDReader.GetTemplate()` 承接。

## 3. 转换模块：已实现与未实现

### 3.1 已实现（有对应公开 API 和测试）

| 能力 | .NET 入口 | 说明 |
|---|---|---|
| OFD→SVG（单页） | `OfdToSvgConverter.ConvertPage/RenderPage` | 文本、路径、图片、CTM、透明度、裁剪 |
| OFD→PNG/JPEG（单页） | `OfdToImageConverter.ConvertPage/RenderPage` | SkiaSharp 栅格化 |
| OFD→PDF（整份/单页） | `OfdToPdfConverter.Convert/ConvertPage` | PDFsharp 矢量输出 |
| OFD→HTML（整份） | `OfdToHtmlConverter.Convert/Render` | 单文件、文字可选中 |
| 纯文本→OFD | `TextToOfdConverter.Convert` | 严格 UTF-8、按行分段 |
| 图片→OFD | `ImageToOfdConverter.Convert` | 一图一页、等比居中、JBIG2 |
| PDF→OFD（文字对象化） | `PdfToOfdConverter.Convert` | PdfPig，文字/路径/图片 |
| JBIG2 解码 | `Ofd.Reader.Tools.ImageUtils.ReadJb2` | 仅首页二值图 |

### 3.2 明确未迁移的功能

| # | 未实现项 | Java 对应 | 影响 |
|---|---|---|---|
| 1 | **OFD→TXT 导出** | `TextExporter` | 无“整份 OFD 导出 txt”的公开 API。`Ofd.Reader.ContentExtractor` 可提取文字列表，但无文件导出、页码与顺序语义 |
| 2 | **PDF→OFD 图形化模式** | `PDFGraphicsConverter` | 无法把文字展开为路径做“视觉保真、不可检索”的归档，依赖 `ofdrw-graphics2d` |
| 3 | **Graphics2D 兼容层** | `ofdrw-graphics2d`（7 类 / 2,898 行） | 见第 4 节 |
| 4 | **多页批量导出与任意页序** | `export(int...)` / `convert(int...)` | 已支持：SVG/图片 `ConvertPages`/`ConvertAll` 每页一个文件，PDF `ConvertPages` 输出一个多页 PDF；页码 1 起、可乱序重复 |
| 5 | **OFD→图片的 BMP 格式** | `ImageExporter`/`CanvasImageExporter` 支持 PNG/JPG/BMP | .NET 只有 `Png`、`Jpeg` |
| 6 | **图片导出旋转与文件名规则** | `setRotation`、`setFilenamePattern`、`setFilenameIndexBase` | 旋转仍缺；文件名模式与序号基准已支持（`BatchOutputOptions`） |
| 7 | **CompositeObject 渲染** | `AWTMaker` 解析 `ResourceID` 并绘制 | SVG/PNG/JPEG/PDF/HTML 全部跳过并记警告；含复合对象的 OFD 会缺内容 |
| 8 | **渐变 / 底纹 / 图案填充** | `AWTMaker` 处理 `CT_AxialShd`/`CT_RadialShd`/`Pattern` | .NET 转换代码中没有任何 shading/pattern 实现，渐变填充会退化为默认色或丢失 |
| 9 | **CMYK / 索引色** | Java 渲染器支持 CMYK 与调色板 | .NET 仅灰度/RGB；CMYK 与索引色回退默认色并警告 |
| 10 | **PDF 导出结构映射** | 书签、附件、注释/外观、`Goto`/`URI` 动作、文档属性、数字签名外观 | .NET 只写页面内容；PDF 中文档级信息全部缺失 |
| 11 | **PDF 透明度、文字描边、HScale、CharDirection、ImageMask** | Java `PDFExporter` 支持 | .NET 记警告后忽略或跳过 |
| 12 | **PDF 字体嵌入完整性** | `FontDescriptor`、`EmbeddedFontData`、`ToUnicodeCMap`、`TrueTypeFont`、`TrueTypeCollection`、Type1 解析 | .NET 交给 PDFsharp：TTC 不嵌入，CFF/OTF 子集受限，Type1 不支持；无显式 ToUnicode 控制 |
| 13 | **PDF→OFD 的 Form XObject、文字裁剪、斜向文字、字体子集** | `PDFConverter` 支持部分 | .NET 明确记 `PDF_IMPORT_*_UNSUPPORTED` 并降级；字体按字体族替换 |
| 14 | **PDF→OFD 图层顺序** | Java 保留内容流层叠 | .NET 固定“路径/图片在下、文字在最上层” |
| 15 | **旧版导出器** | `PDFExporterIText`、`PDFExporterPDFBox`、`ItextMaker`、`PdfboxMaker`、`LegacyPdfPageWriter` | 上游已标 `@Deprecated` 并委托 `PDFExporter`；不移植属合理取舍，不算功能缺口 |

### 3.3 能力差异（两边都有，但行为不同）

- **SVG 文字**：Java 把文字转成矢量路径；.NET 保留文字并内嵌字体。两者都能显示，但 .NET 更利于检索，Java 更接近“纯图形”。
- **SVG 尺寸**：Java 用 `ppm`（每毫米像素）缩放；.NET 直接使用毫米坐标。输出尺寸口径不同。
- **文本→OFD**：Java 有增量 `append(String)`；.NET 只有一次性 `Convert`。
- **图片→OFD**：Java 有 `append(path, width, height)` 显式尺寸与 `ppm`；.NET 只有 `FitToPage`/`Dpi` 两种模式，不支持同一文档增量追加。
- **PDF 文字**：.NET 用 `DrawString` 逐字绘制；Java 用字形 GID + ToUnicode。文本可提取性与字形一致性未做对拍。

## 4. `ofdrw-graphics2d`

- Java 侧 7 个类：`OFDGraphics2DDrawParam`、`OFDGraphicsDocument`、`OFDPageGraphics2D`、`OFDPageGraphicsConfiguration`、`OFDPageGraphicsDevice`、`OFDShapes`、`ResManager`。
- .NET 侧没有任何对应实现，`ofdrwNet/src` 中检索不到 `Graphics2D`。
- 用途集中在 `PDFGraphicsConverter`（把 PDF 页面直接渲染到 OFD 的 `Graphics2D`）。因此第 3.2 节第 2、3 项是同一个缺口的两面。
- 其余转换路径使用 SkiaSharp/PDFsharp 重写，不依赖 AWT `Graphics2D`，所以核心 OFD 能力不受影响。

## 5. 文档与代码注释的过时点

这些不是功能缺口，但会误导完成度判断：

1. `README.md` / `ofdrwNet/README.md` 的测试计数已统一为 **617/617**（原两处分别为 603 与 554）。
2. `ofdrwNet/README.md` 写“Java 侧 454 个类全部对应实现”，与 `converter`（196 类）和 `graphics2d`（7 类）未完成的事实矛盾。
3. `PORTING-NOTES.md` §2 模块表把 `ofdrw-converter` 标为“未移植”，但 §5.1 和 P9 又写已按阶段完成 OFD→SVG/PNG/PDF/HTML 等；同一文件内前后不一致。
4. `PORTING-NOTES.md` 写归档“23 条规则 / 23 个处理器”，`docs/ofdrw-net10-porting-plan.md` 写“28 规则 / 20 处理器”；实际 Java 侧 check 目录 26 个文件、convert 目录 24 个处理器文件（均含接口），.NET 侧处理器目录 23 个文件。三个数字口径不一致。
5. `Ofd.Gm/Ses/Parse/SESVersionHolder.cs` 注释写“v5 TODO(P3-ses-v5)”，但 v5 已实现并有 `SesV5Tests`。
6. `Ofd.Reader/ResourceManage.cs` 留有 `TODO(P4-render): GetImage(...)`；实际图像读取在转换代码中由 `ImageUtils`/`GetImageByteArray` 完成，注释不代表功能缺失。

建议把上述数字与状态在文档中统一，避免后续复核再次得出矛盾结论。

## 6. 剩余工作优先级建议

按“影响面 / 实现成本”排序：

1. **多页导出与页码选择**（SVG/图片/PDF 共用一套 `pages` 参数）：API 缺口明显，成本低。
2. **OFD→TXT 导出**：复用 `ContentExtractor`，成本低。
3. **CompositeObject 解析**：影响所有导出器的内容完整性，成本中。
4. **渐变/底纹/图案与 CMYK/索引色**：影响视觉保真，成本中高。
5. **PDF 导出结构映射（书签/附件/注释/动作）**：面向归档交换，成本中高。
6. **PDF→OFD 图形化模式 + Graphics2D 兼容层**：成本最高，仅为特定场景。
7. **TTC/CFF/Type1 字体嵌入**：依赖字体库能力，成本高，按需再做。

## 7. 复核边界

- 本报告是**静态对照 + 构建 + 转换测试**的结论，不是逐功能黑盒对拍。
- 未重跑全量 579 个测试；未对 Java 与 .NET 的转换产物做像素/文本级对比。
- “完成度 ≈85%”是功能加权判断，不是精确度量；模块级结论（核心≈100%、转换≈55%–65%、graphics2d 0%）有文件与代码证据支撑。
