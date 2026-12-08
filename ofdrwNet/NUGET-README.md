# OfdNet

[ofdrw](https://gitee.com/ofdrw/ofdrw) 的 **.NET 10** 移植，提供 OFD 文档的读取、编辑、排版生成、
数字签名、加密、OFD-A 归档转换、OFD→SVG/PNG/JPEG/PDF、纯文本/图片→OFD 与文档合并。

> 本项目是社区移植，不是 ofdrw 官方发布，不代表上游背书。

## 安装

推荐直接安装元包，它会带上全部模块：

```bash
dotnet add package OfdNet
```

也可以按需安装单个模块：

```bash
dotnet add package OfdNet.Core       # 数据模型
dotnet add package OfdNet.Pkg        # 虚拟容器 / 打包解包
dotnet add package OfdNet.Reader     # 读取、资源定位、关键字检索
dotnet add package OfdNet.Layout     # 排版生成
dotnet add package OfdNet.Sign       # 数字签名 / 签章
dotnet add package OfdNet.Crypto     # 加密 / 解密
dotnet add package OfdNet.Gm         # SM2 / SM3 / SES 国密结构
dotnet add package OfdNet.Font       # 字体度量 / 字体子集化
dotnet add package OfdNet.Archive    # OFD-A 检查与转换
dotnet add package OfdNet.Tool       # 合并、页面删除等工具
dotnet add package OfdNet.Conversion # 转换契约、OFD→SVG/PNG/JPEG/PDF 与文本/图片→OFD
```

目标框架：**.NET 10**。

## 快速开始

### 排版生成 OFD

```csharp
using Ofd.Layout;
using Ofd.Layout.Element;

using var doc = new OFDDoc("out.ofd");
doc.Add(new Paragraph("Hello OFD", 5));
doc.Add(new Div(100, 40).SetBackgroundColor(230, 240, 255));
// Dispose / Close 时完成布局并打包
```

### 读取内容

```csharp
using Ofd.Reader;

using var reader = new OFDReader("out.ofd");
int pages = reader.GetNumberOfPages();
var page = reader.GetPage(1);
```

### 关键字检索

```csharp
using Ofd.Reader.Keyword;

var hits = KeywordExtractor.GetKeyWordPositionList(reader, "关键词");
```

### 字体子集化

`OfdNet.Font` 提供纯 C# 的 TrueType 字体子集化，不依赖 Python/fontTools：

```csharp
using Ofd.Font.Subset;
using Ofd.Layout;

// 方式一：生成时自动按页面文本裁剪字体
using var doc = new OFDDoc("out.ofd");
doc.EnableFontSubsetting();
doc.Add(new Paragraph("通讯费发票……", 5));

// 方式二：对已有 OFD 原地/另存子集化
var result = OfdFontSubsetter.SubsetFile("in.ofd", "out-subset.ofd");

// 方式三：内存中处理，不产生磁盘临时文件
byte[] ofdBytes = File.ReadAllBytes("in.ofd");
byte[] subsetBytes = OfdFontSubsetter.Subset(ofdBytes);

// 方式四：只处理字体文件
var fontResult = FontSubsetter.SubsetToFile("font.ttf", "实际文本", "font.subset.ttf");
```

限制：

- 仅支持 **TrueType `glyf` 字体（TTF）**；CFF/OTF、TTC 暂不支持；
- 生成时在打包前裁剪容器字体，文件输出与流输出均支持；已有 OFD 仍可用 `SubsetFile` / `SubsetInPlace` 后处理；
- 签名或加密的 OFD 拒绝处理，避免破坏签名；
- 字体子集只覆盖实际出现的字符，新增字符需重新生成或使用完整字体。

### OFD-A 检查与转换

```csharp
using Ofd.Archive.Check;
using Ofd.Archive.Convert;

var violations = new OFDArchiveChecker().Check("in.ofd");
new OFDArchiveConverter().Convert("in.ofd", "out-ofda.ofd");
```

## 字体说明

- 随包提供 **Noto Serif SC**（SIL OFL 1.1），用于跨平台确定性排版；许可证随包附在
  `Assets/NotoSerif/OFL.txt`。
- **不提供** `FangSong_GB2312.ttf`。该字体版权归 GreatWall Computer Co.，没有再分发许可；
  需要时请自行获取已授权副本，文件缺失时字体会回退到系统宋体。
- 字体随文档嵌入时，请自行确认目标字体的再分发授权。

## 许可证与归属

- 本项目以 **Apache License 2.0** 发布，全文见包内 `LICENSE`。
- 上游归属、修改说明与第三方组件声明见包内 `NOTICE`、`THIRD-PARTY-NOTICES.md`。
- 依赖：BouncyCastle.Cryptography（MIT）、SkiaSharp（MIT）、JBig2Decoder.NETStandard 1.5.2（MIT/BSD-3-Clause）。

源码与问题反馈：<https://github.com/icysky/ofdrw-net>
