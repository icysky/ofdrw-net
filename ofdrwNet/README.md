# Ofd.Net

[ofdrw](https://gitee.com/ofdrw/ofdrw)（Java）的 **.NET 10** 移植：OFD 文件的读取、编辑、排版生成、数字签名、加密、OFD-A 归档转换与文档合并。

> 与上游的详细差异（来源版本、模块映射、新增 / 修改 / 移除）见
> [PORTING-NOTES.md](PORTING-NOTES.md)；许可与第三方声明见 [LICENSE](LICENSE)、[NOTICE](NOTICE)。

- **类级 1:1 移植**：Java 侧 454 个类全部对应实现（`pkg` 中 3 个 DOM 工具类按等价能力合并）
- **测试**：617 个测试（单元 + 端到端 + 功能矩阵 + 结构签名 golden + Java 对拍）
  > 其中 2 个排版测试（`OpticalKerningTests`、`CanvasFontParsingTests`）需要自备仿宋字体；
  > 公开仓库不包含该字体，未放置字体时这两个测试会失败，见
  > [src/Ofd.Font/Assets/FangSong/README.md](src/Ofd.Font/Assets/FangSong/README.md)。
- **无 Java 运行时依赖**：加解密、签名、字体度量、图像处理均使用 .NET 生态（BouncyCastle / SkiaSharp / JBig2Decoder.NETStandard）

## 模块

| 工程 | 对应 Java 模块 | 职责 |
|---|---|---|
| `Ofd.Core` | `ofdrw-core` | OFD 数据模型（文档结构、页面、图元、字体、签名、注释、动作） |
| `Ofd.Pkg` | `ofdrw-pkg` | 虚拟容器（`OFDDir`/`DocDir`/`PagesDir`/`ResDir`）、打包与解包 |
| `Ofd.Reader` | `ofdrw-reader` | `OFDReader`、资源定位、内容抽取、关键字检索、旧版读取器 |
| `Ofd.Crypto` | `ofdrw-crypto` | 加密/解密（口令、证书、FEK） |
| `Ofd.Sign` | `ofdrw-sign` | 数字签名/签章与验签（GB/T 35275、SES V1/V4/V5） |
| `Ofd.Gm` | `ofdrw-gm` | 国密结构（SM2/SM3、证书、SES 结构） |
| `Ofd.Font` | `ofdrw-font` | 字体度量（SkiaSharp）、宽度映射表 |
| `Ofd.Layout` | `ofdrw-layout` | 排版引擎：Div 树 → 分段 → 虚拟页面 → 页面图元 |
| `Ofd.Archive` | `ofdrw-archive` | OFD-A 合规检查（23 条规则）与转换（23 个处理器） |
| `Ofd.Tool` | `ofdrw-tool` | 文档合并、页面删除、裸文档构造 |
| `Ofd.Conversion` | —（P9 新增） | 格式转换：OFD→SVG/PNG/JPEG/PDF/HTML、纯文本/图片/PDF→OFD，含预算、取消、诊断与原子写出 |

## 快速上手

### 1. 排版生成 OFD

```csharp
using Ofd.Layout;
using Ofd.Layout.Element;

using var doc = new OFDDoc("out.ofd");
doc.Add(new Paragraph("Hello OFD", 5));
doc.Add(new Div(100, 40).SetBackgroundColor(230, 240, 255));
// Dispose / Close 时完成布局并打包
```

需要可复现输出或生成汇总时：

```csharp
var options = GenerationOptions.Deterministic(Guid.Parse("11111111-1111-1111-1111-111111111111"));
using var doc = new OFDDoc("out.ofd", options);
doc.Add(new Paragraph("Hello OFD", 5));
var result = doc.Generate();
Console.WriteLine($"{result.PageCount} 页，{result.Elapsed.TotalMilliseconds:F0} ms");
```

确定性模式固定 DocID、元数据日期、ZIP 条目时间与条目顺序；资源同名冲突仍由容器层按写入顺序处理。

字体解析默认保持旧行为；需要别名或显式回退时可配置：

```csharp
using Ofd.Font;

var options = new GenerationOptions
{
    FontResolution = new FontResolutionOptions
    {
        EnableAliases = true,
        FallbackFontPath = BuiltinFonts.NotoSerifPath()
    }
};
using var doc = new OFDDoc("out.ofd", options);
doc.Add(new Paragraph("中文字体回退", 5));
var result = doc.Generate(); // 回退警告进入 result.Warnings
```

需要跨来源复用相同图片/字体时，启用内容哈希命名（默认仍按源文件名处理）：

```csharp
using Ofd.Pkg.Container;

var options = new GenerationOptions
{
    ResourceNaming = new ResourceNamingOptions { Mode = ResourceNamingMode.ContentHash }
};
using var doc = new OFDDoc("out.ofd", options);
doc.Add(new Paragraph("资源去重", 5));
doc.GetResManager().AddImage("a.png");
doc.GetResManager().AddImage("copy-of-a.png"); // 内容相同则只入包一份
var result = doc.Generate();                    // result.ResourceDedupCount = 1
```

`DeterministicCounter` 可生成 `res000001.png` 这类稳定文件名，但不按内容合并；仅影响新建生成。

生成后可按需复用 OFD-A 检查器（默认不检查，不增加常规生成开销）：

```csharp
var options = new GenerationOptions
{
    Validation = new GenerationValidationOptions { RunArchiveCheck = true }
};
using var doc = new OFDDoc("out.ofd", options);
doc.Add(new Paragraph("合规检查", 5));
var result = doc.Generate(); // result.ValidationViolations / result.Warnings
```

设置 `FailOnError = true` 时，Error 级违规会抛出 `InvalidOperationException`；流输出需可定位才能检查。

数百页文档可限制同时驻留的虚拟页数（默认仍是整表生成）：

```csharp
var options = new GenerationOptions
{
    Streaming = new GenerationStreamingOptions { BatchSize = 32, MaxBufferedPages = 64 }
};
using var doc = new OFDDoc("large.ofd", options);
// 按原有方式 Add(...)，Close()/Generate() 会分批解析虚拟页
var result = doc.Generate(); // PageCount 为实际页数
```

`BatchSize=0` 保持旧行为；混合固定虚拟页或编辑已有文档时自动回退旧路径，页序不变。

需要页眉页脚和页码时，用页面处理器在正文之外添加装饰：

```csharp
using Ofd.Layout.Element;

var layout = PageLayout.A4();
using var doc = new OFDDoc("out.ofd");
doc.OnPage(new HeaderFooter(layout, header: "合同标题", footer: "机密", includePageNumber: true));
doc.Add(new Paragraph("正文", 5));
var result = doc.Generate();
```

页眉页脚以绝对定位写入前景层，页码取解析后的实际页序；处理器可串联，`next` 参数用于继续原有回调。

需要按数据填充固定文案时，用受限文本模板（只做 `${name}` 字符串替换）：

```csharp
using var doc = new OFDDoc("contract.ofd");
var data = new Dictionary<string, string>
{
    ["no"] = "HT-2026-001",
    ["party"] = "甲方公司"
};

foreach (var p in TextTemplate.CreateParagraphs(
             "合同编号：${no}\n甲方：${party}", data, fontSize: 4))
{
    doc.Add(p);
}
var result = doc.Generate();
```

模板不读取文件、不联网、不求值表达式；未知占位符原样保留，`$$` 表示字面量 `$`。
`CreateFixedParagraphs` 生成绝对定位段落，需配合 `AddVPage` 使用。

需要生成表格时，用固定布局 `Table` 计算分页并加入虚拟页：

```csharp
var layout = PageLayout.A4();
var table = new Table(45, 45)
    .SetRowHeight(20)
    .SetHeader("序号", "内容")
    .SetColumnAlign(0, TextAlign.Center);

for (int i = 1; i <= 30; i++) table.AddRow(i.ToString(), $"数据{i}");

using var doc = new OFDDoc("table.ofd");
foreach (var page in table.BuildPages(layout)) doc.AddVPage(page);
var result = doc.Generate(); // 续页自动重复表头
```

表格生成的是绝对定位页面，不参与正文流式分段；行不会跨页拆分，单行高于页面可用高度时会溢出，
行高需大于两倍内边距。

### 2. 读取内容

```csharp
using var reader = new OFDReader("out.ofd");
int pages = reader.GetNumberOfPages();
var page  = reader.GetPage(1);          // 页面对象（图层 → 图元）
```

### 3. 关键字检索

```csharp
using Ofd.Reader.Keyword;

var hits = KeywordExtractor.GetKeyWordPositionList(reader, "关键词");
// hits[i].GetPage() / GetBox()（单位 mm，含跨行断字匹配）
```

### 4. OFD-A 检查与转换

```csharp
using Ofd.Archive.Check;
using Ofd.Archive.Convert;

var violations = new OFDArchiveChecker().Check("in.ofd");   // 23 条规则

new OFDArchiveConverter().Convert("in.ofd", "out-ofda.ofd"); // 23 个去技术化处理器
```

加密文档需先配置解密器：

```csharp
new OFDArchiveConverter()
    .AddDecryptor(new Ofd.Crypto.Decryptor.UserPasswordDecryptor("张三", "12345678"))
    .Convert("encrypted.ofd", "out-ofda.ofd");
```

### 5. 签名与验签

```csharp
using Ofd.Sign;
using Ofd.Sign.SignContainer;
using Ofd.Sign.Verify;
using Ofd.Sign.Verify.Container;

using (var reader = new OFDReader("in.ofd"))
using (var signer = new OFDSigner(reader, "signed.ofd"))
    signer.SetSignContainer(new GBT35275DSContainer(cert, privateKey)).ExeSign();

using (var reader = new OFDReader("signed.ofd"))
using (var validator = new OFDValidator(reader))
{
    validator.SetValidator(new GBT35275ValidateContainer());
    validator.ExeValidate();
}
```

### 6. 合并与页面删除

```csharp
using Ofd.Tool.Merge;

using (var merger = new OFDMerger("merged.ofd"))
{
    merger.Add("a.ofd");            // 全部页面
    merger.Add("b.ofd", 2, 3);      // 指定页面
}

using (var deleter = new OFDPageDeleter("merged.ofd", "trimmed.ofd"))
    deleter.Delete(0);              // 索引从 0 起
```

### 7. OFD→SVG

```csharp
using Ofd.Conversion;
using Ofd.Conversion.Svg;

// 单页导出为文件（校验预算、原子写出）
var result = new OfdToSvgConverter().ConvertPage("in.ofd", 1, "page-1.svg",
    new ConversionOptions { Overwrite = true });
Console.WriteLine($"{result.OutputBytes} 字节，警告 {result.Warnings.Count} 条");

// 只取 SVG 字符串（预览/测试）
using var reader = new OFDReader("in.ofd");
var page = new OfdToSvgConverter().RenderPage(reader, 1,
    new OfdToSvgOptions { BackgroundColor = "#FFFFFF" });
File.WriteAllText("page-1.svg", page.Svg);

// 多页批量：每页一个 SVG 文件；页码 1 起，可乱序、可重复
var pages = new OfdToSvgConverter().ConvertPages("in.ofd",
    new[] { 3, 1, 1 }, "out-svg",
    batchOptions: new BatchOutputOptions { FilenamePattern = "page-{0:D3}" });
new OfdToSvgConverter().ConvertAll("in.ofd", "out-svg"); // 等价于全部页
```

单页自包含：字体与图片默认内嵌为 data URI；文本保留 DeltaX/DeltaY 与阅读方向。
`CompositeObject`、文字裁剪、TTC 字体、TIFF/JPEG2000 图片会记录警告并跳过；
`FailOnUnsupported = true` 时改为抛出 `ConversionRejectedException`。颜色仅支持灰度/RGB。

批量导出的公共约定：`pageNumbers` 为 `null` 或空表示全部页；页码 1 起，允许乱序与重复；
`BatchOutputOptions.FilenamePattern` 默认 `page-{0}`（支持 `{0:D3}`），
`IndexBase = Sequence`（按导出顺序，允许重复页）或 `Page`（按源页码，重复页码会在写出前报
`BATCH_OUTPUT_CONFLICT`）。所有输出路径在写第一个文件之前统一校验（目录、同输入、覆盖策略、重名），
`IReadOnlyList<ConversionResult>` 的顺序与传入页码一致。

### 8. 纯文本 / 图片→OFD

```csharp
using Ofd.Conversion;

// 严格 UTF-8，按行生成段落
new TextToOfdConverter().Convert("input.txt", "text.ofd");

// 图片一图一页，等比缩放到版心并居中
new ImageToOfdConverter().Convert("scan.png", "image.ofd",
    imageOptions: new ImageToOfdOptions { FitToPage = true });
```

支持 PNG/JPEG/BMP/GIF/WebP 等 SkiaSharp 可解码格式；JBIG2 通过
`JBig2Decoder.NETStandard 1.5.2`（MIT/BSD-3-Clause）解码，仅第一页二值图。
空文本、非法 UTF-8、无法解码图片会抛出 `ConversionRejectedException`。

### 9. OFD→PNG/JPEG

```csharp
using Ofd.Conversion;

// PNG（默认 96 DPI，白底）
new OfdToImageConverter().ConvertPage("in.ofd", 1, "page.png");

// JPEG
new OfdToImageConverter().ConvertPage("in.ofd", 1, "page.jpg",
    imageOptions: new OfdToImageOptions
    {
        Format = OfdRasterFormat.Jpeg,
        JpegQuality = 85
    });

// 多页批量：每页一个文件，扩展名按 Format 决定（.png / .jpg）
new OfdToImageConverter().ConvertPages("in.ofd", new[] { 3, 1, 1 }, "out-img");
new OfdToImageConverter().ConvertAll("in.ofd", "out-img");
```

使用 SkiaSharp 直接栅格化，不依赖 PDF 引擎；包内 JBIG2 会先解码再绘制。
PNG 可设 `BackgroundColor = SKColors.Transparent`；JPEG 无透明通道。
`MaxPixels` 默认 5000 万，超出抛出 `RASTER_PAGE_TOO_LARGE`。

### 10. OFD→PDF

```csharp
using Ofd.Conversion;
using Ofd.Conversion.Pdf;

// 整份文档 → 单个 PDF
var result = new OfdToPdfConverter().Convert("in.ofd", "out.pdf",
    new ConversionOptions { Overwrite = true },
    new OfdToPdfOptions { Title = "合同" });

// 只导出指定页 → 单页 PDF
new OfdToPdfConverter().ConvertPage("in.ofd", 1, "page-1.pdf");

// 指定页序 → 仍然是一个多页 PDF（可乱序、重复，null/空 = 全部页）
new OfdToPdfConverter().ConvertPages("in.ofd", "selected.pdf", new[] { 3, 1 });
```

PDF 本身支持多页，因此页码选择只产生**一个文件**；SVG 与位图则按页拆成多个文件（见 §7/§9）。


基于 **PDFsharp 6.2.4**（MIT）直接写矢量页，文字、路径、图片都保持矢量、可缩放。
页面尺寸按毫米换算为点（A4 = 595.28 × 841.89 pt），图元 CTM 与裁剪区一并映射。
字体优先内嵌 OFD 自带的 TTF/OTF 子集；没有可用文件时依次尝试 `FontFileResolver`
回调、系统字体、内置 Noto Serif SC（OFL），并记录 `PDF_FONT_SUBSTITUTED`。
`CompositeObject`、文字裁剪、描边文字与透明度会记录警告并跳过或忽略，
`FailOnUnsupported = true` 时抛出 `ConversionRejectedException`。

### 11. PDF→OFD

```csharp
using Ofd.Conversion;
using Ofd.Conversion.Pdf;

// 整份 PDF → 单个 OFD（文字/路径/图片保持矢量）
var result = new PdfToOfdConverter().Convert("in.pdf", "out.ofd");

// 加密 PDF
new PdfToOfdConverter().Convert("locked.pdf", "out.ofd",
    pdfOptions: new PdfToOfdOptions { Password = "secret" });
```

基于 **PdfPig 0.1.15**（Apache-2.0，纯托管）解析：页面尺寸与 `/Rotate` 保留，文字按字母
逐字写入精确坐标并按基线方向输出 0/90/180/270 阅读方向，路径由内容流算子重放
（含 `cm` 变换、线型、灰度/RGB/CMYK 颜色与裁剪区），图片按放置矩形换算为仿射矩阵并继承裁剪。
字体族按字体名映射到系统字族并记录 `PDF_IMPORT_FONT_SUBSTITUTED`；Form XObject 内路径、
文字裁剪与斜向文字尚未实现，`FailOnUnsupported = true` 时对无法可靠表达的图元抛出
`ConversionRejectedException`。

### 12. OFD→HTML

```csharp
using Ofd.Conversion;
using Ofd.Conversion.Html;

// 整份文档 → 单个 HTML 文件（可直接用浏览器打开）
var result = new OfdToHtmlConverter().Convert("in.ofd", "out.html",
    htmlOptions: new OfdToHtmlOptions { Title = "合同" });

// 只取 HTML 字符串（预览/测试）
using var reader = new OFDReader("in.ofd");
string html = new OfdToHtmlConverter().Render(reader);
```

每页输出一个绝对定位的毫米尺寸容器：文字是逐字定位的 `<span>`（可选中、可检索），
路径与图片是内嵌 `<svg>` 图层，图层在文字前后切换以保持遮挡关系。字体以 `@font-face`
内嵌（`EmbedFonts = false` 可显著减小体积），图片以 data URI 内嵌。
文字基线用 `transform: translateY(-ratio em)` 近似（`TextBaselineRatio` 默认 0.8），
与位图/SVG 导出相比存在亚毫米级垂直偏差；文字裁剪与 `CompositeObject` 会记录警告并跳过。

## 构建与测试

```powershell
# 构建（单进程，避免多进程 Roslyn 占用大量内存）
dotnet build tests\Ofd.Tests\Ofd.Tests.csproj -c Release -m:1 -p:UseSharedCompilation=false

# 分批测试（测试已串行化：xunit.runner.json 关闭并行）
dotnet test -c Release --no-build --filter "FullyQualifiedName~Ofd.Tests.Layout"
dotnet test -c Release --no-build --filter "FullyQualifiedName~Ofd.Tests.Archive|FullyQualifiedName~Ofd.Tests.Integration"

# 功能矩阵：单功能隔离 / 混合流水线
dotnet test -c Release --no-build --filter "FullyQualifiedName~FeatureIsolationTests"
dotnet test -c Release --no-build --filter "FullyQualifiedName~FeatureCombinationTests"

# 单项功能（示例：表格续页与表头重复）
dotnet test -c Release --no-build --filter "FullyQualifiedName~FeatureIsolationTests.Table_generates_pages_and_repeats_header"
```

> 功能矩阵位于 `tests/Ofd.Tests/Integration/FeatureMatrix`：`FeatureIsolationTests` 每项能力独立构造与断言，
> `FeatureCombinationTests` 覆盖生成组件组合、选项组合与签名/归档/合并/删页流水线；
> 共享 `FeatureWorkspace` 提供临时目录、文档构造、读回、签名、加密、归档、合并与删页助手。

> **内存提示**：测试集包含 SkiaSharp 图像/字体用例，一次性跑全量在低内存机器上可能吃紧。
> 建议按命名空间分批执行；仓库内的 `tools/Smoke` 提供不启动 testhost 的最小验证（约 60 MB）。

### 结构签名 golden

`tests/Ofd.Tests/Golden/LayoutArchiveGoldenTests.cs` 把产物压成稳定文本与
`tests/Ofd.Tests/TestData/layout-archive-golden.txt` 比对（页面图层、图元边界、路径算子、转换后条目）。

修改产物结构后重建基线：

```powershell
$env:OFDNET_UPDATE_GOLDEN="1"
dotnet test -c Release --no-build --filter "FullyQualifiedName~LayoutArchiveGoldenTests"
```

### 一键 CI（推荐）

```powershell
pwsh tools\ci.ps1              # 单进程构建 + 5 批测试 + 1.5GB 内存看门狗
pwsh tools\ci.ps1 -SkipBuild   # 已构建过，只跑分批测试
```

> 测试集含 SkiaSharp 图像/字体用例，历史上并行跑全量曾导致系统内存耗尽。
> `tools/ci.ps1` 把「单进程构建 + 分批 + 看门狗杀进程」固化下来，避免复现事故。

### 压力测试

```powershell
dotnet run --project tools\Stress -c Release -- 500 --convert
```

实测（含每 3 页一张图片 + OFD-A 转换）：

| 页数 | 峰值内存 | 打包耗时 | 转换结果 |
|---:|---:|---:|---|
| 120 | 82 MB | 295 ms | 120 页，OFD-A |
| 500 | 91 MB | 704 ms | 500 页，OFD-A |

内存基本不随页数增长（排版阶段恒定约 31 MB）。

### 真实样本转换

`TestData/real-*.ofd` 来自 ofdrw 测试资源（`helloworld`/`namespace_no_std`/`signedFile`/`allprotected`），
`RealSampleConversionTests` 验证：转换后页数不变、`DocType=OFD-A`、签名类违规消失、文档可正常读取。

### 发票演示（自定义字体 + 双行水印 + 印章图片 + 转换）

```powershell
dotnet run --project tools\InvoiceDemo -c Release -- --out out\invoice
```

依赖本机资源（可用参数覆盖）：
- 字体：`--font-dir`（默认 `E:\NewProjects\大庆\backend\bin\ManualRun\fonts`）
- 印章图：`--seal`（默认 `...\印章\stamp.png`）

产物（`out\invoice\`）：
- `invoice-plain.ofd`：排版结果（默认仿宋，字体随文嵌入；仿宋需自备，缺失时回退系统宋体）
- `invoice-watermark.ofd`：45° 全屏双行水印
- `invoice-sealed.ofd`：SES V4 电子签章（印章图片来自本机）
- `invoice-ofda.ofd`：转换为 OFD-A（签章被移除）

> 水印文本支持 `\n` 分行：`WatermarkDrawer` 会按行高逐行绘制，平铺点数 × 行数 = TextCode 数。

**电子签章可见的三个必要条件**（缺一不可）：

1. 调用 `signer.AddApPos(new NormalStampPos(页, x, y, w, h))` —— 否则产物只有 `Seal.esl`，
   没有 `<ofd:StampAnnot>`，阅读器不知道画在哪里
2. `Seal.esl` 内图片声明尺寸（mm）与 `StampAnnot.Boundary` 一致（物理印章通常 40×40mm）
3. 印章图片能被阅读器解码：**PNG 带 alpha 可用**（实测数科正常显示），
   若目标阅读器不认 alpha，再用 `--flatten` 转成不透明 RGB 兜底

### 字体策略（内置 Noto Serif SC + 可选自备仿宋）

**库级默认字体**：`Font.GetDefault()` 优先使用 `src/Ofd.Font/Assets/FangSong/FangSong_GB2312.ttf`
（构建时复制到输出 `Assets/FangSong`）。该字体为商业字体，**不随仓库分发**，需自行获取
（见 [该目录 README](src/Ofd.Font/Assets/FangSong/README.md)）；文件缺失时回退系统宋体。
字体随文内嵌：

```csharp
var font = Ofd.Font.BuiltinFonts.FangSong();          // 缓存单例；缺失返回 null
var serif = Ofd.Font.BuiltinFonts.NotoSerif();        // Noto Serif SC Regular
var bold = Ofd.Font.BuiltinFonts.NotoSerif(bold: true);
```

| 字体 | 文件 | 体积 | 字形 | 适用 |
|---|---|---:|---:|---|
| 仿宋 | `Assets/FangSong/FangSong_GB2312.ttf` | 3.8 MB | 7,541 | 中文正文，体积小（需自备，默认优先） |
| **Noto Serif SC** | `Assets/NotoSerif/NotoSerifSC-{Regular,Bold}.ttf` | 14.16 MB ×2 | 30,928 | **数字+字母混排**（税号、编号、金额），拉丁为比例字宽 |

> Noto Serif SC 由 Windows 的 `NotoSerifSC-VF.ttf`（可变字体）固化出的静态实例（wght 400/700），
> 避免阅读器对可变字体兼容性差；仅缺扩展 B 区 `𠮷`。
>
> 仓库仅内置可自由再分发的 Noto Serif SC（SIL OFL 1.1）；仿宋为商业字体，需使用者自备。

**体积与兼容性的取舍（已决策）**：本库默认**内嵌完整字体**，单份文档因此比"只写字体名"的实现大得多
（仿宋 2.4 MB / Noto Serif SC 18 MB）。这是有意的取舍：

| | 只写字体名（如部分真实发票） | 内嵌字体（本库默认） |
|---|---|---|
| 体积 | 几十 KB | 2.4 ~ 18 MB |
| 跨平台显示 | 依赖阅读器所在机器装有该字体，Linux 无字体→方框 | 处处一致 |
| OFD-A 合规 | 检查器报 `FONT_SUBSET`（要求嵌入） | 通过 |
| 排版确定性 | 差（字体版本不同则宽度不同） | 强 |

> 需要更小体积时使用字体子集化。`InvoiceDemo` 默认开启（`--no-subset` 可关闭），
> 子集化失败会自动回退完整字体。
>
> 子集化必须保留 glyph id（`--retain-gids`），并保留完整的 `cmap/hmtx/GSUB/GPOS/name`；
> 早期不带 `--retain-gids` 的方案会导致数科等阅读器字符叠加，已废弃。
> 子集只包含实际用到的字符，出现新字符时需要重新生成子集，或改用完整字体。

**光学字距（可选，默认关闭）**：`DrawContext.OpticalKerning = true`（演示：`--optical-kerning`）
让 ASCII 按「字形墨迹宽 + 字号 12% 间隙」推进，修正等宽字体中数字/字母间隙不均：

| 仿宋 4mm | 默认 | 光学字距 |
|---|---|---|
| 数字 `0/1` | 2.000 | 1.61 ~ 1.81 |
| 字母 `M/A/X` | 2.000 | 2.17 ~ 2.40 |
| 字间间隙 | 0.26 ~ 0.77（不均） | **统一 0.48** |

> 目前仅作用于画布文本（`DrawContext.FillText`），段落文本尚未覆盖。
> **实测观感**：Noto Serif SC（比例字宽）> 仿宋默认 > 光学字距；光学字距仅作为可选手段保留。

> **踩坑记录**：字体族含空格时（如 `4mm Noto Serif SC`），旧解析器从右取 token 导致字号回退为 1，
> 表现为「字体非常小」。已改为从左扫描并支持带空格的字体族（`CanvasFontParsingTests` 锁定）。

**为什么发票演示默认用 Noto Serif SC**：仿宋的 ASCII 是等宽 0.5em 设计（`advance=2.000mm`@4mm），
而 `M` 的墨迹宽达 1.922mm → 紧跟数字时只剩 0.26mm 间隙，视觉上「字母挤在数字后面」。
Noto Serif SC 的拉丁为比例字宽（`M`=3.9mm、`1`=1.88mm），间隙分布均匀。

**体积**（完整字体模式，实测 4mm 字号、14MB 字体）：

| 文档 | 页数 | 产物体积 |
|---|---:|---:|
| 1 页 | 1 | 8,371 KB |
| 200 页 | 200 | 8,481 KB |

→ 多 199 页仅增加 **110 KB**（约 0.55 KB/页）；字体文件每份文档只嵌入一次。
同一字体被多个 `Font` 定义引用时也只嵌入一次（按文件去重）。

> **子集模式**（`InvoiceDemo` 默认）：只嵌入实际字符，正文 + 标题各约 **367 KB**；
> 同一份发票 `invoice-plain.ofd` 约 **88 KB**。带 1.5MB 扫描印章的签章版约 **1.5 MB**。

- **跨平台确定性**：Linux 容器通常没装中文字体，内置/自备字体保证生成结果一致（不依赖 `fc-list`）
- **回退链**：`Font.GetDefault()` = 自备仿宋 → 系统宋体；Noto Serif SC 通过 `BuiltinFonts.NotoSerif()` 显式指定
- **生僻字预案**：仿宋覆盖 GB2312（6763 汉字），`¥ ㎡ ℉ 𠮷 龘 犇 垚` 等不在其中；
  子集只覆盖实际字符，出现新字符需重新生成子集，或改用完整字体。

```powershell
# 指定任意字体文件（默认子集嵌入；加 --no-subset 可整包嵌入）
dotnet run --project tools\InvoiceDemo -c Release -- `
  --body-font "E:\...\某字体.ttf" --title-font "E:\...\某字体.ttf"
```

> 字体版权归原厂商所有，随包分发（尤其对外发布 NuGet）前请确认已获授权。

**子集化结论（2026-11 复测）**：

| 方案 | 结果 |
|---|---|
| 早期不下 `--retain-gids` 的子集 | ❌ 字符叠加 |
| `--retain-gids` + 保留 `cmap/hmtx/GSUB/GPOS/name` | ✅ 通过复杂表格、印章、通讯发票样本 |
| 完整字体 | ✅ 正常 |

早期“子集必然字符叠加”的结论不完整，原因有两个：

1. 测试样本的 `DeltaX` 按 `FontName` 回落到系统字体，度量不是嵌入字体的；
2. 子集字符集只包含简单样本，复杂文本缺字后按 `.notdef` 宽度推进。

修正测试后，保留 glyph id 的子集在数科等阅读器中正常。`tools/fonts/inspect_font.py`（字符覆盖检查）
与 `make_subsets.py`（实验脚本）保留；`tools/FontSubsetTest` 用于复杂表格、印章、发票样本回归。

**纯 C# 子集 API**（`Ofd.Font.Subset`，不依赖 Python）：

```csharp
using Ofd.Font.Subset;
using Ofd.Layout;

// 生成时自动裁剪
using var doc = new OFDDoc("out.ofd");
doc.EnableFontSubsetting();
doc.Add(new Paragraph("通讯费发票……", 5));

// 已有 OFD 后处理
var result = OfdFontSubsetter.SubsetFile("in.ofd", "out-subset.ofd");

// 内存中处理，不产生磁盘临时文件
byte[] subsetBytes = OfdFontSubsetter.Subset(File.ReadAllBytes("in.ofd"));

// 只处理字体文件
var fontResult = FontSubsetter.SubsetToFile("font.ttf", "实际字符", "font.subset.ttf");
```

- 仅支持 TrueType `glyf` 字体；CFF/OTF、TTC 暂不支持；
- 生成时在打包前裁剪容器字体，文件输出与流输出均支持；结果见 `GenerationResult.FontSubsetResult` 与 `Warnings`；
- 签名/加密 OFD 会拒绝处理，避免破坏签名；
- 子集只覆盖实际字符，新增字符需重新生成或使用完整字体。

字体覆盖检查（选字体时用）：

```powershell
python tools\fonts\inspect_font.py "字体.ttf" [...]
```

### 印章类型（`SES_ESPropertyInfo.type`）取值与用法

`Seal.esl` 中的 `eSealInfo.property.type` 是 ASN.1 INTEGER，**只声明印章用途**：
不参与摘要计算、不影响验签结果，阅读器「印章属性」面板里显示的「类型」就是它。

| 值 | 含义 | 依据 / 实测 |
|---:|---|---|
| 1 | 单位印章（公章） | GM/T 0031 系列定义 |
| 2 | 个人印章（私章） | GM/T 0031 系列定义 |
| 3 | 行业/厂商扩展 | ofdrw 官方样本 `V4RideRight.ofd` 实测为 **3** |
| 4 | 合同专用章（常见约定） | ofdrw 测试印章 `SESealData` 实测为 **4**，名称为「测试单位名称 合同专用章」 |

> 3、4 属行业实践中的扩展值，具体语义由**发章系统**约定，不同厂商可能不一致；
> 1、2 有规范定义，可放心使用。

**C# 设置方式**：

```csharp
var property = new V4.SES_ESPropertyInfo()
    .SetType(new DerInteger(4))                      // ← 印章类型
    .SetName(new DerUtf8String("合同专用章"))         // 名称最好与类型呼应
    .SetCertListType(V4.SES_ESPropertyInfo.CertListType)
    .SetCertList(new V4.SES_CertList(...))
    .SetCreateDate(new DerGeneralizedTime("20260101000000Z"))
    .SetValidStart(new DerGeneralizedTime("20260101000000Z"))
    .SetValidEnd(new DerGeneralizedTime("20270101000000Z"));
```

**命令行（发票演示）**：

```powershell
dotnet run --project tools\InvoiceDemo -c Release -- --seal-type 4   # 合同专用章
dotnet run --project tools\InvoiceDemo -c Release -- --seal-type 1   # 单位公章
```

**与既有系统对齐**：先取一份对方能正常显示的 OFD，用
`dotnet run --project tools\SignProbe -- inspect <文件.ofd>` 查看其
`印章类型`，照该值设置即可；同时保证印章名称与类型语义一致（名称含「合同专用章」就用 4）。

**改这个值的影响范围**：印章自签名、文档签名值、验签结果**都不变**，
唯一变化是阅读器属性面板里的类型展示。因此不必为了让验签通过而调整它。

可选参数：`--seal <图片>`、`--font-dir <目录>`、`--body-font/--title-font <ttf>`、`--no-subset`、
`--out <目录>`、`--seal-alpha <0~1>`（按比例调淡印章 alpha）、
`--flatten`（铺白底输出 RGB）、`--wm-font-size <mm>`、`--wm-interval-x/y <mm>`、
`--seal-type <n>`（印章类型，默认 4）、`--ride`（3 页合同骑缝章）。
默认：印章 alpha 0.70、水印 4.5mm、间距 62×40mm（45 个平铺点/页）。

> OFD 签章本身**没有**透明度字段（`StampAnnot`/`Seal.esl` 均无 alpha 属性），
> 要控制浓淡只能预先把印章 PNG 的 alpha 通道调低；`--seal-alpha 0.70` 是当前默认值。

工具链已内置处理：`tools/InvoiceDemo` 用 `PrepareSealPng` 统一 40mm 并按需缩放 alpha；
`tools/SignProbe inspect` 可查看印章证书、类型、图片格式/尺寸与自签名有效性。

## 与 Java 版本的对拍

> **仓库范围说明**：`tools/javaprobe`、`tools/SignProbe`、`tools/InvoiceDemo`、`tools/fonts`
> 属于开发仓库（Java 参考源码只在本地保留，不入库），**不在 `ofdrwNet` 独立发布包内**；
> 本目录只自带 `tools/Smoke`。独立发布时，Java 对拍基线已随
> `tests/Ofd.Tests/TestData/java-*-golden.txt` 提供，可直接复核。

仓库内置 `tools/javaprobe/Probe.java`：用 Maven 构建的 ofdrw（JDK 21）生成同场景产物，导出结构签名作为基线
（`tests/Ofd.Tests/TestData/java-*-golden.txt`），由 `LayoutArchiveGoldenTests` 中的对拍测试逐字段比对。

| 场景 | 结论 |
|---|---|
| 排版（Times 字体、5mm/4mm 文本） | ✅ 完全一致：边界 `31.7,25.4,24.719,7` / `31.7,32.4,18.105,6`、字号、图层结构 |
| 注释（`addAnnotation`） | ✅ 完全一致：`Annots/Annotations.xml`、分页注释条目、`type/visible/readOnly/Boundary` |
| 水印（`addWatermark`） | ✅ 完全一致：平铺块数 `63`（7×9）、外观边界 `0,0,260,347` |
| SES V4 签章 | ✅ 完全一致：`Seal.esl` + `Signature.xml`/`SignedValue.dat`、`type=Seal`、`references=6`、`ProviderName=ofdrw-sign` |
| **互操作（双向）** | ✅ Java 签 → C# 验（GB/T 35275 与 SES V4，夹具 `TestData/java-signed.ofd`、`java-seal.ofd`）；✅ C# 签 → Java 验（`tools/SignProbe` 生成样本，Java 侧 `Probe validate` 返回 `VALIDATE-OK`） |
| 加密（口令） | ✅ 完全一致：`.dat` 条目命名、`EncryptScope=All`、`Provider=ofdrw-crypto`、`Company=ofdrw.org`、`DecryptSeedLoc`/`EntriesMapLoc` |
| 数字签名（GB/T 35275） | ✅ 完全一致：`Signs/` 三件套、`type=Sign`、`ProviderName=ofdrw-sign`、`SignatureMethod`、`references=5`、`MaxSignId=s001` **← 对拍发现并修正了 `MaxSignId` 被错写成属性** |
| OFD-A 归档转换 | ⚠️ **Java 侧不可用**（两处缺陷）：① 缺 `DocumentRes.xml`/`PublicRes.xml` 时 `ResourcePlacementHandler` 抛 `FileNotFoundException`；② 白名单 DFS 只匹配带引号的属性值，而 `DocRoot` 是元素文本 → 转换产物**只剩 `OFD.xml`（1 个条目，不可读）**。C# 版两者均已修复，此环节以 C# 行为为准 |

一键重建全部 Java 基线（Maven 构建 + 编译探针 + 拆分写回）：

```powershell
pwsh tools\javaprobe\run.ps1
```

手动复现（分步）：

```powershell
mvn -B -ntp -DskipTests -Dmaven.test.skip=true -Dgpg.skip=true -pl ofdrw-layout,ofdrw-archive -am install
mvn -B -ntp -q -pl ofdrw-archive dependency:build-classpath -Dmdep.outputFile=cp.txt
javac -encoding UTF-8 -cp "<cp>;ofdrw-archive/target/classes" -d classes tools\javaprobe\Probe.java
java -cp "<cp>;ofdrw-archive/target/classes;classes" Probe out
```

### 双向互操作验证

```powershell
# 1) C# 生成签名/签章样本
dotnet run --project tools\SignProbe -c Release -- sign tools\javaprobe\out\cs-signed.ofd
dotnet run --project tools\SignProbe -c Release -- seal tools\javaprobe\out\cs-seal.ofd

# 2) Java 侧验签（自动按 Type 选择 GBT35275 / SESV4 验签器）
java -cp "<cp>;tools\javaprobe\classes" Probe validate tools\javaprobe\out\cs-signed.ofd
java -cp "<cp>;tools\javaprobe\classes" Probe validate tools\javaprobe\out\cs-seal.ofd
```

## 已知差异与限制

| 项 | 说明 |
|---|---|
| **JBIG2 解码** | 通过 `JBig2Decoder.NETStandard 1.5.2` 解码；仅第一页二值图，TIFF/JPEG2000 未接入 |
| **SES 电子签章深度解析** | `DLOFDReader`（旧版、已标注过时）不解析 STAMP 结构，签章注释返回空列表 |
| **字体度量** | 默认优先自备仿宋；缺失时回退系统宋体。Noto Serif SC（OFL）随仓库分发；仿宋需自备 |
| **仿宋的 ASCII 字宽** | 等宽 0.5em，字母（如 `M`）墨迹接近满格 → 数字后紧跟字母时视觉偏挤；可改用 Noto Serif SC，或开 `OpticalKerning`（仅画布文本） |
| **字体子集化** | 早期 Python 子集未保留 GID，曾被数科等阅读器渲染异常，故回退为完整字体；当前 `Ofd.Font.Subset` 保留 GID，生成侧可显式 `EnableFontSubsetting()`，失败保留原字体并报警告；`tools/fonts/make_subsets.py` 仅供实验 |
| **归并文档的 DocType** | `OFDMerger` 产出为新建文档（`DocType=OFD`），需再转换一次才符合 OFD-A |
| **示例印章的自签名** | ofdrw 测试资源 `SESealData.DER`（证书 2018~2019、名称「测试单位名称 合同专用章」）**印章自签名无效**，数科版式会提示「签章无效」；该印章仅用于结构对拍。C# 侧 `SignProbe`/`SignTests` 自建印章自签名有效（证书为自签，阅读器可能提示「证书不受信」） |

## 目录结构

```
src/
  Ofd.Core/  Ofd.Pkg/  Ofd.Reader/  Ofd.Crypto/  Ofd.Sign/
  Ofd.Gm/    Ofd.Font/ Ofd.Layout/  Ofd.Archive/ Ofd.Tool/
  Ofd.Conversion/            格式转换（SVG/PNG/JPEG/PDF 与文本/图片→OFD，P9）
tests/Ofd.Tests/           单元 / 集成 / golden 测试
tools/Smoke/               最小控制台验证程序（不启动 testhost）
```

## 许可与第三方声明

- 本项目以 **Apache License 2.0** 发布，全文见 [LICENSE](LICENSE)。
- 本项目是 [ofdrw](https://gitee.com/ofdrw/ofdrw)（Apache License 2.0）的 .NET 移植
  （原始仓库：[GitHub](https://github.com/ofdrw/ofdrw)）。
  上游归属声明、修改说明（Apache-2.0 第 4 条）见 [NOTICE](NOTICE)。
- 依赖组件与内置字体的许可证、版权声明见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)：
  - BouncyCastle.Cryptography（MIT）、SkiaSharp（MIT）、
    JBig2Decoder.NETStandard 1.5.2（MIT；原始 JPedal 实现为 BSD-3-Clause）；
  - Noto Serif SC（SIL OFL 1.1），许可证随字体存放于
    `src/Ofd.Font/Assets/NotoSerif/OFL.txt` 并复制到输出目录。
- **商业字体提示**：`FangSong_GB2312.ttf`（Copyright GreatWall Computer Co. 1994）
  不附带再分发许可，不得提交到公开仓库或随产品分发，仓库已移除该文件。
  需要时请自行获取并放到 `src/Ofd.Font/Assets/FangSong/`，
  说明见 [该目录 README](src/Ofd.Font/Assets/FangSong/README.md)。
- `ofdrw` / `OFDRW` 为上游项目名称，本项目不使用其名称暗示官方认可或背书。
