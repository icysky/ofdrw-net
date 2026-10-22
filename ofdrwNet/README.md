# Ofd.Net

[ofdrw](https://github.com/ofdrw/ofdrw)（Java）的 **.NET 10** 移植：OFD 文件的读取、编辑、排版生成、数字签名、加密、OFD-A 归档转换与文档合并。

- **类级 1:1 移植**：Java 侧 454 个类全部对应实现（`pkg` 中 3 个 DOM 工具类按等价能力合并）
- **测试**：441 个测试，全绿（单元 + 端到端 + 结构签名 golden + Java 对拍）
- **无 Java 运行时依赖**：加解密、签名、字体度量、图像处理均使用 .NET 生态（BouncyCastle / SkiaSharp）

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

## 构建与测试

```powershell
# 构建（单进程，避免多进程 Roslyn 占用大量内存）
dotnet build tests\Ofd.Tests\Ofd.Tests.csproj -c Release -m:1 -p:UseSharedCompilation=false

# 分批测试（测试已串行化：xunit.runner.json 关闭并行）
dotnet test -c Release --no-build --filter "FullyQualifiedName~Ofd.Tests.Layout"
dotnet test -c Release --no-build --filter "FullyQualifiedName~Ofd.Tests.Archive|FullyQualifiedName~Ofd.Tests.Integration"
```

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
- `invoice-plain.ofd`：排版结果（仿宋正文 + 方正小标宋标题，字体随文嵌入）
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

### 字体选型与子集化

**默认字体（库级）**：`Font.GetDefault()` 返回随包分发的 **Noto Sans SC 子集（GBK 档，Medium）**，
即所有排版元素在未显式指定字体时都会使用它并**内嵌字体文件**——跨机器排版确定性，且满足
OFD-A 的「字体必须嵌入」要求。仅当内置字体文件缺失时才回退到系统宋体。

```csharp
// 想换成更小的 GB2312 档（缺 龘/犇/垚 等），在应用启动时设置一次
Ofd.Font.BundledFonts.DefaultTier = Ofd.Font.BundledFontTier.Gb2312;
```

**全程不依赖 Python**：内置字体随 NuGet/输出目录分发（`Assets/Noto`），动态子集化（`--subset`）
只是可选的体积优化，生产与开发都可以不用。

选 Noto 的理由（`tools/fonts/inspect_font.py` 实测）：

| 字体 | 字形数 | 关键字符缺失（`¥ € ㎡ ㎥ ℉ 𠮷 龘 犇 垚` 等） |
|---|---:|---|
| **NotoSansSC-Medium** | 57,571 | **0** |
| **NotoSansSC-Bold** | 50,230 | **0** |
| 仿宋_GB2312 | 7,541 | 9 |
| 方正小标宋简体 | 7,701 | 9 |

**体积问题与解法**：Noto 整包 12.7 MB / 15.8 MB，直接内嵌会让单份发票接近 28 MB。
`tools/InvoiceDemo` 默认启用**两遍排版 + 字体子集化**：

1. 第一遍用原字体排版，从产物 `Content.xml` 收集**实际用到的字符**（并叠加水印文本与常用符号）
2. 调 `python -m fontTools.subset`（需 `pip install fonttools`）生成子集字体
3. 第二遍用子集字体重排并嵌入

实测（发票演示）：

| 项 | 整包嵌入 | 子集化后 |
|---|---|---|
| body 字体 | 12.7 MB | **25 KB** |
| title 字体 | 15.8 MB | **30 KB** |
| `invoice-plain.ofd` | ~28 MB（估算） | **44 KB** |

相关参数：`--body-font <ttf>`、`--title-font <ttf>`、`--no-subset`（关闭子集化）；
字体检查：`python tools\fonts\inspect_font.py <字体.ttf> [...]`。

**随包子集（免 Python 兜底）**：`src/Ofd.Font/Assets/Noto/` 内置两档 Noto 子集，构建时复制到
输出目录 `Assets/Noto`，通过 `BundledFonts` 使用：

| 档位 | 汉字数 | 字体体积（Medium/Bold） | 缺失示例 | 单份发票 `invoice-plain.ofd` |
|---|---:|---:|---|---:|
| `Gb2312` | 6,763 | 1.93 / 2.20 MB | `龘 犇 垚 𠮷` | 2.8 MB |
| `Gbk` | 21,003 | 5.87 / 6.71 MB | `𠮷`（扩展 B 区） | 8.6 MB |
| `Cjk`（按需生成） | BMP 全部 | 7.88 / 11.23 MB | `𠮷` | — |
| `CjkExt`（按需生成） | BMP + 扩展 B | 8.51 / 13.48 MB | 无 | — |
| **动态子集（默认）** | 仅实际用到的字 | 25 / 30 KB | 无 | **44 KB** |

> **GB2312 不够用**：`龘`（U+9F98）、`犇`（U+7287）、`垚`（U+579A）都在 GBK 里但**不在 GB2312**；
> `𠮷`（U+20BB7）连 GBK 都没有，只有 `CjkExt` 或完整 Noto 才覆盖。人名/地名用字多时请选 `Gbk` 及以上。

```csharp
// 代码中使用内置字体
var font = BundledFonts.Load(BundledFontWeight.Medium, BundledFontTier.Gbk);
// 或只取路径
string? path = BundledFonts.ResolvePath(BundledFontWeight.Bold, BundledFontTier.Gb2312);
```

```powershell
# 命令行：使用内置子集（无需 Python）
dotnet run --project tools\InvoiceDemo -c Release -- --bundled gbk
# 重新生成全部档位（含体积较大的 cjk / cjk-ext）
python tools\fonts\make_subsets.py
```

> 生产环境注意：子集化依赖 Python + fonttools；若不可用会自动回退到整包嵌入并打印警告，
> 此时请改用体积较小的字体（如仿宋）或预先生成子集字体文件。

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
| **JBIG2 解码** | SkiaSharp 不内置 JBIG2 解码器，`ImageUtils.ReadJb2` 抛 `NotSupportedException` |
| **SES 电子签章深度解析** | `DLOFDReader`（旧版、已标注过时）不解析 STAMP 结构，签章注释返回空列表 |
| **字体度量** | 与 Java 一致依赖运行环境字体；需要确定性排版时使用带宽度映射表的字体（Times New Roman / Noto） |
| **归并文档的 DocType** | `OFDMerger` 产出为新建文档（`DocType=OFD`），需再转换一次才符合 OFD-A |
| **示例印章的自签名** | ofdrw 测试资源 `SESealData.DER`（证书 2018~2019、名称「测试单位名称 合同专用章」）**印章自签名无效**，数科版式会提示「签章无效」；该印章仅用于结构对拍。C# 侧 `SignProbe`/`SignTests` 自建印章自签名有效（证书为自签，阅读器可能提示「证书不受信」） |

## 目录结构

```
src/
  Ofd.Core/  Ofd.Pkg/  Ofd.Reader/  Ofd.Crypto/  Ofd.Sign/
  Ofd.Gm/    Ofd.Font/ Ofd.Layout/  Ofd.Archive/ Ofd.Tool/
tests/Ofd.Tests/           单元 / 集成 / golden 测试
tools/Smoke/               最小控制台验证程序（不启动 testhost）
```
