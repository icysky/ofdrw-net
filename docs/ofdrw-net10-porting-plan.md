# OFDRW 2.4.x → .NET 10 移植方案

> 依据：`docs/ofdrw-net10-porting-analysis.md`（全量源码分析）、`docs/ofdrw-net10-highrisk-recheck.md`（双侧探针实测）。
> 三大确定性核心均已实测通过，本方案为执行计划。

## 1. 范围

### 交付能力
OFD 生成、解析、内容编辑、签章/验签（SES v1 / v4 / v5、GB/T 35275）、加密容器（口令/证书）、拆分/合并/删页、OFD-A 归档检查与转换（GB/T 42133-2022）。

### 明确排除（已决策）
- `ofdrw-converter`（PDF→OFD、OFD→PDF、OFD→IMG）
- `ofdrw-graphics2d`（converter 专用支撑）
- 连带消除：fontbox TTF 解析器直译、JBIG2 解码、PDF 渲染引擎选型——约 15,000 行。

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

第三方依赖仅 BC 与 SkiaSharp，均 MIT 类许可。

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

明确不做：`ofdrw-converter`、`ofdrw-graphics2d`、PDF/SVG 转换。

## 5. 残余风险登记

| 风险 | 等级 | 对策 |
|---|---|---|
| 字体名别名表覆盖不全 | 中 | 回退链（别名→FamilyName→任一中文字体）+ 运行时注入；新字体先过度量单测 |
| AWT 行高/段落口径 | 低 | golden 已校准 8 字体；排版 P4 持续对照 |
| 容器字节可复现性（entry 顺序/时间戳/压缩级别） | 低 | P2 固定策略并与 Java Zip 输出比对 |
| SM2 P12/UKEY 真机兼容 | 中 | BC `Pkcs12Store` 统一处理；需真实签章证书样本回归 |
| 5 万行直译的漂移 | 中 | golden 回归兜底；每模块维护"Java 类 → C# 类"对照表 checklist |
