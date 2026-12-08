# ofdrw-net

`ofdrw-net` 是 [OFD Reader & Writer（ofdrw）](https://gitee.com/ofdrw/ofdrw) 的 **.NET 10** 移植实现，用于 OFD 文件的读取、编辑、排版生成、数字签名/签章、加密、OFD-A 归档转换与文档合并。

本仓库同时保留 Java 参考源码，便于逐类对照与后续继续移植：

| 目录 | 说明 |
|---|---|
| [`ofdrwNet/`](ofdrwNet/) | C# / .NET 10 实现，主工程 |
| [`ofdrwJava/`](ofdrwJava/) | Java 上游参考源码，已同步至 2.5.3 |
| [`docs/`](docs/) | 移植分析、高风险复检与实施计划 |
| [`tools/`](tools/) | 探针、示例与辅助工具 |

## 当前状态

- .NET 实现基线：上游 **ofdrw 2.4.0**
- 本地 Java 参考源码：上游 **2.5.3**（仅作后续对照，尚未全部移植）
- 已覆盖模块：`Core`、`Pkg`、`Reader`、`Layout`、`Font`、`Sign`、`Gm`、`Crypto`、`Archive`、`Tool`、`Conversion`
- 转换能力：按 P9 分阶段推进，已完成 Reader 通用图元遍历器、转换契约、单页 OFD→SVG、纯文本/图片→OFD、OFD→PNG/JPEG、OFD→PDF、PDF→OFD、OFD→HTML 与 JBIG2 解码
- 转换参考评估见 `docs/ofdrw-net10-porting-plan.md` 的 P8 小节，阶段路线见 P9
- 测试状态：`603/603` 通过

## 快速开始

```bash
# 构建
dotnet build ofdrwNet/Ofd.slnx -c Release

# 测试
dotnet test ofdrwNet/tests/Ofd.Tests/Ofd.Tests.csproj -c Release
```

更详细的构建命令、字体准备和示例见 [`ofdrwNet/README.md`](ofdrwNet/README.md)。

## 功能概览

- 读取/解析 OFD、资源定位、内容抽取与关键字检索
- Div/Canvas 排版生成 OFD
- 数字签名、签章、验签，支持 SES V1/V4/V5 与 GB/T 35275
- GM/T 0099 加密/解密，口令与证书 FEK
- OFD-A 合规检查与去技术化转换
- 多文档合并、页面删除与裸文档构造
- 字体度量、资源路径与 ZIP 兼容处理

## 文档

- [ofdrwNet README](ofdrwNet/README.md) — API 示例、模块说明与构建测试
- [移植说明](ofdrwNet/PORTING-NOTES.md) — 来源版本、模块映射、新增/修改/移除项
- [移植分析](docs/ofdrw-net10-porting-analysis.md) — Java → .NET 可行性分析
- [高风险复检](docs/ofdrw-net10-highrisk-recheck.md) — fmt/XML/字体度量/golden 实证
- [Java 上游 README](ofdrwJava/README.md) — 2.5.3 上游说明

## 许可与声明

- 本项目 C# 实现的许可与第三方声明见 [`ofdrwNet/LICENSE`](ofdrwNet/LICENSE)、[`ofdrwNet/NOTICE`](ofdrwNet/NOTICE) 与 [`ofdrwNet/THIRD-PARTY-NOTICES.md`](ofdrwNet/THIRD-PARTY-NOTICES.md)。
- `ofdrwJava/` 中的上游源码为 OFDRW 项目所有；2.5.0 起上游采用 MIT License，详见 [`ofdrwJava/LICENSE`](ofdrwJava/LICENSE)。
