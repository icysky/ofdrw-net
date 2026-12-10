# OFDRW 2.4.x → .NET 10 移植方案

> 依据：`docs/ofdrw-net10-porting-analysis.md`（全量源码分析）、`docs/ofdrw-net10-highrisk-recheck.md`（双侧探针实测）。
> 三大确定性核心均已实测通过，本方案为执行计划。

## 1. 范围

### 交付能力
OFD 生成、解析、内容编辑、签章/验签（SES v1 / v4 / v5、GB/T 35275）、加密容器（口令/证书）、拆分/合并/删页、OFD-A 归档检查与转换（GB/T 42133-2022）；转换能力按 P9 分阶段补充（当前完成 OFD→SVG / PNG / JPEG / PDF 与纯文本、图片、PDF→OFD）。

### 转换能力（2026-12-08 解除排除，分阶段实施）
- 原排除项 `ofdrw-converter`、`ofdrw-graphics2d` 与 PDF/SVG 转换已由用户解除限制，按 P9 路线分阶段推进。
- 不直接移植 Java converter/graphics2d；优先复用现有 `Ofd.Core/Pkg/Reader/Layout` 模型，新增能力默认不改变旧行为。
- 仍不包含 fontbox TTF 直译与 PDF 渲染引擎；JBIG2 已通过 `JBig2Decoder.NETStandard 1.5.2`（MIT/BSD-3-Clause）支持，后续如扩展其他格式单独立项并先做依赖与许可审查。
- 参考项目评估见 P8，阶段状态与验收见 P9。

### 包含模块（Java 行数 → .NET 工程）

| Java 模块 | 行数 | .NET 工程 | 说明 |
|---|---:|---|---|
| ofdrw-core | 17,541 | `Ofd.Core` | 基础类型 + CT 对象模型 + 序列化 |
| ofdrw-layout | 12,975 | `Ofd.Layout` | 版式排版引擎 |
| ofdrw-gm | 4,571 | `Ofd.Gm` | 国密 ASN.1 结构（SES/SM2/CMS/OID） |
| ofdrw-reader | 4,249 | `Ofd.Reader` | OFD 解析与资源定位 |
| ofdrw-archive | 3,393 | `Ofd.Archive` | OFD-A 检查（28 规则）与转换（20 处理器） |
| ofdrw-sign | 2,895 | `Ofd.Sign` | 签章引擎 |
| ofdrw-pkg | 2,388 | `Ofd.Pkg` | ZIP 容器 |
| ofdrw-crypto | 1,971 | `Ofd.Crypto` | 加密容器（KDF/SM4/SM2） |
| ofdrw-tool | 991 | `Ofd.Tool` | 合并/拆分/删页 |
| ofdrw-font | 462 | `Ofd.Font` | 字体枚举与别名表 |

合计约 5.2 万行，全部为低-中风险直译。

## 2. 技术选型

| 项 | 选择 | 理由 |
|---|---|---|
| 目标框架 | net10.0 | — |
| 国密/ASN.1 | BouncyCastle.Cryptography 2.7.0 | 已实测：SM3 向量/SM4-CBC/SM2 签验/C1C3C2/GM OID 全绿 |
| 字体度量 | SkiaSharp | 已实测 8 字体 × 360 字符 0 偏差；SixLabors.Fonts 已排除（Release 许可强校验 error） |
| XML | **自研 dom4j 兼容轻量 DOM**（解析用 `XmlReader`，默认禁 DTD） | 序列化字节与 dom4j 一致是签名互验硬前提；.NET `XmlWriter` 已证不可用（小写 `utf-8`、`\n`→`\r\n`、转义差异） |
| ZIP | `System.IO.Compression` | entry 名 UTF-8、固定时间戳策略 |
| P12/证书 | 全走 BC `Pkcs12Store` | SM2 证书算法 OID `X509Certificate2` 无法识别，避免双栈 |

第三方依赖为 BC、SkiaSharp 与 JBig2Decoder.NETStandard，均 MIT 类许可（后者含 BSD-3-Clause 原始实现）。

## 3. 关键架构决策

1. **轻量 DOM 是地基**：`Ofd.Core` 内置 `Element/Attribute/Document/QName/Namespace`，API 形状模仿 dom4j（`addElement/attributeValue/dump`），使 CT_* 类可机械直译；序列化器已验证 80 行核心 + 7 场景字节一致。
2. **`STBase.fmt` 精确复刻**：最短往返十进制 → decimal → AwayFromZero + 负零补号（约 25 行），golden 3049/3049。
3. **Java 行为泄漏点统一收口**：
   - `JavaHashCode` 工具（31 多项式）——`ResManager` 去重等 3 处；
   - `IIdGenerator` 接口注入 DocID/UUID；
   - HashMap 遍历序影响输出的点改为显式排序（`LinkedHashMap` 语义处用插入序字典）。
4. **`ResManager.fileSrcHash` 用 SM3**（与 Java 一致，不用 SHA-256，避免无谓重写）。
5. **度量层**：`SKFont` 缓存 + 字体名别名表（宋体↔SimSun 等中英文名、Java 逻辑字体 Serif/SansSerif 映射）+ 运行时可注入回退。

## 4. 阶段计划与验收

依赖方向：`Font/Core → Pkg → Reader → (Gm, Crypto) → Sign`；`Layout → Core+Font`；`Archive → Reader+Crypto+Sign`。

### P0 脚手架
- `ofdrwNet/src/` + `ofdrwNet/tests/` 解决方案骨架（`Ofd.sln`，统一 `Directory.Build.props`：net10.0/nullable）、golden 基准入库为测试资源（`tests/Ofd.Tests/TestData/`，源自 `tools/probe/`）。
- **已完成（2026-10-21）**：fmt 3049、XML 7 场景字节级、度量 2880 行（中文名/逻辑字体行按计划留给 P4 别名表验收）——`dotnet test` 10/10 全绿。

### P1 Ofd.Core（最大单项，机械直译为主）
- 轻量 DOM + 序列化器 → ST_* 基础类型 → CT_* 对象模型（174 文件）。
- **验收**：对象模型构造 → 序列化字节与 Java `dump` golden 一致（抽样自动对比）。

### P2 Ofd.Pkg + Ofd.Reader
- 容器读写（固定 entry 排序/时间戳）、`ResourceLocator`、`ResManager`、SAX→XmlReader 解析。
- **验收**：读 Java 版生成的 OFD → 全容器导出字节一致；.NET 改写后 Java ofdrw 可读。

### P3 Ofd.Gm + Ofd.Crypto + Ofd.Sign
- ASN.1 结构机械翻译（BC 同构 API：`Asn1Object/DerSequence/...`）、SES v1/v4/v5、GB/T 35275、KDF、加密容器、`OFDSigner`/`SGDriver`。
- **验收**：**双向互验**——Java 签名文件 .NET 验签通过；.NET 签名文件 Java ofdrw 验签通过；加密容器互通（口令 + 证书两种保护）。

### P4 Ofd.Layout + Ofd.Font
- 度量适配层、别名表、排版引擎直译。
- **验收**：度量 golden 0 偏差；同参数排版输出与 Java 版做结构级对照。

### P5 Ofd.Archive
- 28 条检查规则 + 20 步转换处理器直译（README 覆盖表即单测清单）。
- **验收**：golden OFD 集上 check 结果与 Java 一致；转换产物通过 Java checker。

### P6 Ofd.Tool + 集成回归
- 合并/拆分/删页；全链路：生成 → 编辑 → 签章 → 归档。
- **验收**：全链路 golden 回归 + Java 双向互验。

P3 与 P4 在 P2 完成后可并行。

### P7 生成侧增强（2026-12-03 起）

统一方向：新能力挂到 `GenerationOptions`，过程信息进入 `GenerationResult`；默认行为不变；安全优先、性能其次；每阶段独立验收与提交。

| 阶段 | 内容 | 状态 | 验收要点 |
|---|---|---|---|
| P0 | 生成选项、生成报告、确定性打包 | 已完成（466/466） | 同选项输出字节一致；`Generate()` 返回页数/耗时/大小 |
| P1-A | 字体回退与别名统一 | 已完成（469/469） | 默认度量结果不变；显式回退生效并写入警告 |
| P1-B | 字体子集前置到打包前 | 已完成（472/472） | 无二次 ZIP 重写；失败保留原字体并写入警告 |
| P1-C | 资源按内容哈希去重（可选） | 已完成（475/475） | 相同内容只入包一份；引用仍可解析 |
| P1-D | P1 文档收尾 | 已完成（475/475） | 移植计划 / PORTING-NOTES / README 同步 |
| P2-A | 生成后可选合规自检 | 已完成（479/479） | 默认不启用；启用后只报告或按配置失败 |
| P2-B | 大文档流式生成 | 已完成（482/482） | 保留旧路径；峰值内存随批量大小可控 |
| P2-C | Table / HeaderFooter / Template | 已完成（498/498） | 全部 opt-in；新组件生成结果可被 `OFDReader` 读回 |

P0/P1 统一验收命令：

```bash
cd /e/NewProjects/OFD
dotnet build ofdrwNet/Ofd.slnx -c Release --no-restore
dotnet test ofdrwNet/tests/Ofd.Tests/Ofd.Tests.csproj -c Release --no-restore
dotnet test ofdrwNet/tests/Ofd.Tests/Ofd.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~Font"
dotnet test ofdrwNet/tests/Ofd.Tests/Ofd.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~PutFileWithPath|FullyQualifiedName~Content_hash"
dotnet test ofdrwNet/tests/Ofd.Tests/Ofd.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~Validation"
dotnet test ofdrwNet/tests/Ofd.Tests/Ofd.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~Streaming_generation|FullyQualifiedName~StreamingLayout"
```

阶段遗留风险：P1-A 别名表覆盖不全（可显式注入回退）；P1-B CFF/OTF 与 TTC 不支持，生成时保留原字体并写入 `GenerationResult.Warnings`；P1-C 内容哈希命名仅用于新建生成，编辑已有 OFD 时不重命名资源；P2-A 流输出不可定位时跳过检查；P2-B 未提供固定基准脚本，内存收益由 `BatchSize`/`MaxBufferedPages` 限制同时驻留的虚拟页数保证，混合固定虚拟页或编辑页面时自动回退旧路径。

P2-C 子项进度：C1 Table 已完成（固定布局、续页重复表头、KeepTogether）；C2 HeaderFooter / 页码已完成；C3 TextTemplate 受限模板已完成（避免与 OFD 模板页 `Ofd.Core.BasicStructure.PageObj.Template` 撞名）。

P2-C 限制：Table 输出绝对定位虚拟页，需通过 `OFDDoc.AddVPage` 加入，不参与流式分段；行不跨页拆分，单行高于页面可用高度时会溢出，行高由调用方约束。

转换能力按 P9 分阶段实施；参考项目评估见下节 P8（仅作设计参考，不复制源码）。

### P8 转换能力参考评估（设计参考，已解除排除）

参考项目：<https://github.com/whynpc9/ofdrw.net>。依据其 README、LICENSE、THIRD-PARTY-NOTICES、[能力矩阵](https://raw.githubusercontent.com/whynpc9/ofdrw.net/main/docs/content/reference/feature-parity.md)与[转换约定](https://raw.githubusercontent.com/whynpc9/ofdrw.net/main/docs/content/reference/conversion-contracts.md)，调研时间 2026-12-08。

| 项目事实 | 结论 |
|---|---|
| 身份 | 独立 .NET 实现（GitHub API `fork: false`），仅与本项目共享 Java ofdrw 概念上游；本项目 `origin` 为 `icysky/ofdrw-net` |
| 许可 | 远程 MIT（`Copyright (c) 2026 whynpc9`），本项目 Apache-2.0；未复制其代码 |
| 版本 / 活跃度 | 创建 2026-02-15，最近推送 2026-12-04；11 star / 3 fork；最新 release v0.5.1（2026-11-24）；2026-12-04 两次 CI 失败，2026-12-07 NuGet advisories 成功 |

| 转换方向 | 远程自述状态 | 依赖 / 实现路线 |
|---|---|---|
| OFD→PDF | 部分支持（预览） | PdfSharpCore + SixLabors.Fonts/ImageSharp；CGTransform 仅接纳受限 profile |
| PDF→OFD | 部分支持 | 默认双层：Docnet.Core（PDFium）栅格视觉层 + PdfPig 文字语义层；另有受限矢量模式 |
| OFD→PNG/JPEG | 有限实现 | 经中间 PDF 由 PDFium 栅格化，再用 ImageSharp 编码 |
| 图片→OFD | 有限实现 | 一图一页，等比居中 |
| OFD→SVG/HTML | 部分支持（预览） | 纯 `XElement/XDocument` 输出自包含 SVG，字体/图片 data URI 内嵌 |
| DOCX→OFD | 已支持（预览） | DocumentFormat.OpenXml 原文直接写原生 OFD 图元，默认不经 PDF |
| 纯文本→OFD | 部分支持 | 严格 UTF-8 输入 + Flow 分页 |

可借鉴的设计约定（仅设计层，不复制代码）：

- 明确入口/出口与拒绝语义：无法可靠表达的图元显式拒绝或整页回退，不静默丢内容（CGTransform profile、复杂字体与 effects）。
- 资源与执行边界：输入、页数、像素、字节预算，取消与原子写出。
- 保真取舍：PDF→OFD 把“栅格视觉层 + 文字语义层”与受限矢量模式分开；SVG 走纯 XML 路线并提示字体内嵌权。

不可直接复用 / 风险：

- 其转换代码深度绑定自有的 `Ofdrw.Net.Core/Packaging/Reader/Layout` 模型，与本仓库 `Ofd.Core/Pkg/Reader/Layout` 的 API、命名空间、目标框架与包结构均不同。
- 新增依赖栈为 PdfPig（Apache-2.0）、Docnet.Core/PDFium（MIT）、PdfSharpCore（MIT）、ImageSharp 2.1.13（存在 `GHSA-wmxv-xphr-5c9g` 公告）、DocumentFormat.OpenXml（MIT）；引入前需做许可与安全审查并更新 `THIRD-PARTY-NOTICES.md`。
- 其 `OfdGraphics` 原语是自有绘图 API，不是 AWT `Graphics2D` 兼容层，不能据此撤销 `ofdrw-graphics2d` 未移植的结论。
- 远程能力矩阵自述为“部分/有限支持”，不构成 GB/T 33190 符合性或认证结论。

决策（2026-12-08）：先确认“仅评估”，同日用户决定解除转换限制。P8 保留为设计参考，不再是排除依据；实施按 P9 分阶段推进，不复制源码，新增依赖限 MIT/Apache 类并更新第三方声明。

### P9 转换能力实施路线（2026-12-08 起）

原则：先基础设施、再单向输出、最后双向转换；每阶段独立测试、文档与提交；未完成的阶段不对外宣称“支持转换”。

| 阶段 | 内容 | 状态 | 验收要点 |
|---|---|---|---|
| P9-A | Reader 通用图元遍历器 | 已完成（502/502） | `PageContentWalker` 覆盖 Text/Path/Image/嵌套页块/模板顺序与 CTM 累积；既有 498 项无回归 |
| P9-B | 转换契约与预算骨架 | 已完成（511/511） | 选项/结果、输入预算、取消、原子写出、明确拒绝；不产出转换文件 |
| P9-C | OFD→SVG | 已完成（541/541） | 单页自包含 SVG；字体/图片内嵌或明确拒绝；不静默丢图元 |
| P9-D | 纯文本 / 图片→OFD | 已完成（549/549） | 复用 `OFDDoc`；图片一图一页；JBIG2 解码支持 |
| P9-E | OFD→PNG/JPEG | 已完成（554/554） | SkiaSharp 直接栅格化；不新增原生 PDF 依赖 |
| P9-F | OFD→PDF | 已完成（565/565） | PDFsharp 6.2.4；文字/路径/图片/裁剪按矢量输出；字体优先内嵌 OFD 自带文件 |
| P9-G | PDF→OFD | 已完成（592/592） | PdfPig 0.1.15 解析；文字/路径/图片按矢量写入 OFD；页面尺寸、旋转、裁剪、旋转文字与字体族映射保留 |
| P9-H | OFD→HTML | 已完成（617/617） | 单文件 HTML；文字为可选中 span，路径/图片为内嵌 SVG 图层；字体/图片 data URI 内嵌 |
| P9-I | 多页批量导出 | 已完成（617/617） | SVG/图片 `ConvertPages`/`ConvertAll` 每页一文件；PDF `ConvertPages` 一个多页 PDF；页码 1 起、乱序/重复、命名模式与序号基准 |

阶段约束：

- 每阶段先跑定向测试，再跑全量；测试计数以实际运行结果为准，不预先写死。
- 新依赖仅限 MIT/Apache 类；ImageSharp 为 Six Labors Split License，需单独许可审查。
- 只借鉴参考项目的能力契约与失败语义，不复制源码；如引用，必须保留 MIT 版权声明并更新 `NOTICE`/`THIRD-PARTY-NOTICES.md`。
- P9-A 已提供 `PageContentWalker`/`PageGraphicItem`，`CompositeObject` 作为叶子返回，其 ResourceID 内容由后续阶段解析。
- 功能矩阵测试位于 `tests/Ofd.Tests/Integration/FeatureMatrix`：新增能力应同时补单功能隔离用例与混合流水线用例。

P9-C 限制：仅单页；`CompositeObject`、文字裁剪、TTC 字体、TIFF/JPEG2000 图片与不支持的路径操作符会记录警告并跳过，`FailOnUnsupported=true` 时中止；颜色目前支持灰度/RGB，索引色与 CMYK 明确警告；字体和图片默认内嵌为 data URI，JBIG2 会解码后转为 PNG 内嵌。

P9-D 限制：文本仅接受严格 UTF-8；图片一图一页，默认等比缩放到版心并居中；JBIG2 依赖 `JBig2Decoder.NETStandard 1.5.2`（MIT/BSD-3-Clause，无其他依赖），仅解码第一页二值图；不支持 JPEG2000/TIFF 等未接入的格式。

P9-E 限制：SkiaSharp 直接栅格化；`CompositeObject`、文字裁剪、HScale/CharDirection 会记录警告并跳过或忽略；颜色仅支持灰度/RGB；JPEG 无透明通道；默认白底，可设透明背景；`MaxPixels` 默认 5000 万，超出明确拒绝。

P9-F 限制：使用 PDFsharp 6.2.4（MIT，原生 net10.0）直接写矢量页，不做栅格化；文字/路径/图片保持可缩放，页面尺寸按毫米换算为点（A4=595.28×841.89pt）。字体优先内嵌 OFD 自带字体文件（TTF/OTF 子集），无可用文件时依次尝试调用方 `FontFileResolver`、系统字体、内置 Noto Serif SC（OFL），并记录 `PDF_FONT_SUBSTITUTED`；TTC 字体集合不内嵌。`CompositeObject`、文字裁剪、`CharDirection`、HScale 会记录警告并跳过或忽略；文字仅输出填充，描边文字记 `PDF_TEXT_STROKE_UNSUPPORTED`；透明度（`Alpha`）不输出，记 `PDF_ALPHA_UNSUPPORTED`；颜色仅支持灰度/RGB，索引色与 CMYK 明确警告。`FailOnUnsupported=true` 时先中止再写出，不产生半成品文件。

P9-G 限制：使用 PdfPig 0.1.15（Apache-2.0，纯托管）解析 PDF，矢量导入为 OFD 图元，不生成扫描图像层。文字按字母逐字写入 `TextCode` 坐标（保留精确字距），阅读方向由**基线向量在 OFD 页面空间中的方向**推导（自动包含页面 `/Rotate`），支持 0/90/180/270 四种方向；字体族按「去子集前缀/样式后缀 → 常见西文字体表 → 别名表 → 内置默认字体」映射，并记录 `PDF_IMPORT_FONT_SUBSTITUTED`；路径通过重放内容流算子（`m/l/c/v/y/re/h` + `f/f*/S/B/b` + `q/Q/cm` + 颜色/线型）生成，变换矩阵与 PdfPig 自身的路径包围盒一致；裁剪区（`W`/`W*`）转换为 OFD `Clips`，路径与图片都会带上当时的裁剪；图片按放置矩形换算为仿射 CTM，保留旋转；图片字节优先用 PdfPig 转好的 PNG，`DCTDecode` 等 `TryGetPng` 失败时改用原始字节（JPEG/PNG 原样保留，其他格式用 SkiaSharp 解码后转 PNG）。限制：不解析 Form XObject 内的路径、文字裁剪（`TextRenderingMode.*Clip`）未应用（记 `PDF_IMPORT_CLIP_UNSUPPORTED`）、路径与图片按内容流顺序输出、文字固定在最上层（文字与图形间的相对层叠未保留）、JPX/JPEG2000 等无法解码的图片记 `PDF_IMPORT_IMAGE_FAILED`、非灰度/RGB/CMYK 颜色记 `PDF_IMPORT_COLOR_UNSUPPORTED`、斜向（非 90° 整数倍）文字按最近的轴向输出。加密 PDF 需通过 `PdfToOfdOptions.Password` 提供口令，否则以 `PDF_IMPORT_ENCRYPTED` 拒绝。

P9-H 限制：输出单个 HTML 文件，每页一个绝对定位容器（尺寸用毫米），文字输出为逐字定位的 `<span>`（可选中、可检索），路径与图片输出为内嵌 `<svg>` 图层，图层按内容流顺序在文字前后切换以保持遮挡关系；字体以 `@font-face` + data URI 内嵌（可用 `EmbedFonts=false` 关闭以显著减小体积），图片以 data URI 内嵌（`EmbedImages=false` 时跳过并记 `HTML_IMAGE_NOT_EMBEDDED`）。文字基线用 `transform: translateY(-ratio em)` 近似（`TextBaselineRatio` 默认 0.8，可按字体调整），因此与位图/SVG 导出相比存在亚毫米级垂直偏差；文字裁剪、`CompositeObject`、TTC 字体、索引色/CMYK 等记 `HTML_*` 警告并跳过或使用默认值，`FailOnUnsupported=true` 时以 `HTML_UNSUPPORTED_ELEMENT` 拒绝。

P9-I 说明：批量入口只做页码选择与文件写出，不新增渲染能力。PDF 本身支持多页，
`ConvertPages` 仍输出**一个**多页 PDF；SVG/位图按页输出多个文件；HTML 已是一个文件多页。
页码统一 1 起，`null`/空 = 全部页，可乱序、可重复；`BatchOutputOptions.FilenamePattern`
默认 `page-{0}`（支持 `{0:D3}`），`IndexBase=Page` 时重复页码在写任何文件之前以
`BATCH_OUTPUT_CONFLICT` 拒绝。所有输出路径先统一预检（目录、同输入、覆盖、重名），
避免失败时产生半批文件。

## 5. 残余风险登记

| 风险 | 等级 | 对策 |
|---|---|---|
| 字体名别名表覆盖不全 | 中 | 回退链（别名→FamilyName→任一中文字体）+ 运行时注入；新字体先过度量单测 |
| AWT 行高/段落口径 | 低 | golden 已校准 8 字体；排版 P4 持续对照 |
| 容器字节可复现性（entry 顺序/时间戳/压缩级别） | 低 | P2 固定策略并与 Java Zip 输出比对 |
| SM2 P12/UKEY 真机兼容 | 中 | BC `Pkcs12Store` 统一处理；需真实签章证书样本回归 |
| 5 万行直译的漂移 | 中 | golden 回归兜底；每模块维护"Java 类 → C# 类"对照表 checklist |
