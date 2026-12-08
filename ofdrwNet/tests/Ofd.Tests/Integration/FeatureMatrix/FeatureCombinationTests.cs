using Ofd.Font;
using Ofd.Layout;
using Ofd.Layout.Element;
using Ofd.Pkg.Container;
using Xunit;

namespace Ofd.Tests.Integration.FeatureMatrix;

/// <summary>
/// 多功能混合流水线：生成组件组合、选项组合、签名/归档/合并/删页、加密后签名。
/// </summary>
public class FeatureCombinationTests
{
    [Fact]
    public void Rich_flow_and_table_merge_keeps_all_features()
    {
        using var workspace = new FeatureWorkspace();
        string flow = workspace.BuildFlowDocument("combo-flow.ofd");
        string table = workspace.BuildTableDocument("combo-table.ofd", rows: 20);

        string merged = workspace.Merge("combo-merged.ofd", flow, table);

        var texts = FeatureWorkspace.ReadTexts(merged);
        Assert.Contains("正文第一段", texts);
        Assert.Contains(texts, text => text.Contains("合同：HT-001"));
        Assert.Contains(texts, text => text.Contains("综合页眉"));
        Assert.Contains("序号", texts);
        Assert.Contains("数据20", texts);

        Assert.NotEmpty(FeatureWorkspace.ReadPaths(merged));
        Assert.NotEmpty(FeatureWorkspace.ReadImages(merged));
        Assert.True(FeatureWorkspace.PageCount(merged) >= 2);
    }

    [Fact]
    public void Deterministic_subset_dedup_streaming_pipeline_is_stable()
    {
        using var workspace = new FeatureWorkspace();
        string? fontPath = BuiltinFonts.NotoSerifPath();
        Assert.NotNull(fontPath);

        var (firstResult, firstPath) = BuildPipeline(workspace, "pipe-a.ofd", fontPath!);
        var (secondResult, secondPath) = BuildPipeline(workspace, "pipe-b.ofd", fontPath!);

        Assert.Equal(File.ReadAllBytes(firstPath), File.ReadAllBytes(secondPath));
        Assert.Equal(1, firstResult.ResourceDedupCount);
        Assert.NotNull(firstResult.FontSubsetResult);
        Assert.True(firstResult.PageCount >= 1);
        Assert.Equal(firstResult.PageCount, secondResult.PageCount);
    }

    [Fact]
    public void Sign_archive_merge_delete_pipeline_keeps_table_content()
    {
        using var workspace = new FeatureWorkspace();
        string flow = workspace.BuildFlowDocument("chain-flow.ofd", includeHeaderFooter: false);
        string signed = workspace.Sign(flow);
        workspace.VerifySignature(signed);

        string archived = workspace.Archive(signed);
        string table = workspace.BuildTableDocument("chain-table.ofd", rows: 20);
        string merged = workspace.Merge("chain-merged.ofd", archived, table);

        int before = FeatureWorkspace.PageCount(merged);
        Assert.True(before > 1);

        string trimmed = workspace.DeletePage(merged, "chain-trimmed.ofd", 0);
        Assert.Equal(before - 1, FeatureWorkspace.PageCount(trimmed));

        var texts = FeatureWorkspace.ReadTexts(trimmed);
        Assert.Contains("序号", texts);
        Assert.Contains("数据20", texts);
    }

    [Fact]
    public void Encrypt_decrypt_then_sign_and_verify()
    {
        using var workspace = new FeatureWorkspace();
        string flow = workspace.BuildFlowDocument("crypto-flow.ofd", includeHeaderFooter: false);

        string encrypted = workspace.Encrypt(flow, "crypto-encrypted.ofd", "张三", "12345678");
        string decrypted = workspace.Decrypt(encrypted, "crypto-decrypted.ofd", "张三", "12345678");
        string signed = workspace.Sign(decrypted, "crypto-signed.ofd");

        workspace.VerifySignature(signed);
        Assert.Contains("正文第一段", FeatureWorkspace.ReadTexts(signed));
    }

    [Fact]
    public void Walker_after_merge_covers_all_pages()
    {
        using var workspace = new FeatureWorkspace();
        string flow = workspace.BuildFlowDocument("walk-flow.ofd");
        string table = workspace.BuildTableDocument("walk-table.ofd", rows: 10);
        string merged = workspace.Merge("walk-merged.ofd", flow, table);

        var graphics = FeatureWorkspace.ReadGraphics(merged);
        var pageIndexes = graphics.Select(item => item.PageIndex).Distinct().ToList();

        Assert.True(pageIndexes.Count >= 2);
        Assert.Contains(graphics, item => item.Element is Ofd.Core.BasicStructure.PageObj.Layer.Block.TextObject);
        Assert.Contains(graphics, item => item.Element is Ofd.Core.BasicStructure.PageObj.Layer.Block.PathObject);
        Assert.Contains(graphics, item => item.Element is Ofd.Core.BasicStructure.PageObj.Layer.Block.ImageObject);
    }

    private static (GenerationResult Result, string Path) BuildPipeline(
        FeatureWorkspace workspace,
        string name,
        string fontPath)
    {
        string firstImage = workspace.CreatePng("pipeline-a.png");
        string secondImage = workspace.CreatePng("pipeline-b.png");
        var font = Ofd.Font.Font.FromFile("Noto Serif SC", fontPath);

        var deterministic = GenerationOptions.Deterministic(Guid.Parse("bbbbbbbb-cccc-dddd-eeee-ffffffffffff"));
        var options = new GenerationOptions
        {
            DocId = deterministic.DocId,
            CreationDate = deterministic.CreationDate,
            ModificationDate = deterministic.ModificationDate,
            AttachmentCreationDate = deterministic.AttachmentCreationDate,
            ZipEntryTime = deterministic.ZipEntryTime,
            StableZipEntryOrder = true,
            ResourceNaming = new ResourceNamingOptions { Mode = ResourceNamingMode.ContentHash },
            Streaming = new GenerationStreamingOptions { BatchSize = 2, MaxBufferedPages = 4 },
            Validation = new GenerationValidationOptions { RunArchiveCheck = true }
        };

        string path = workspace.PathOf(name);
        using var doc = new OFDDoc(path, options);
        doc.EnableFontSubsetting();
        doc.Add(new Paragraph("综合流水线 ABC 123", 5).SetDefaultFont(font, true));
        doc.GetResManager().AddImage(firstImage);
        doc.GetResManager().AddImage(secondImage);

        var result = doc.Generate();
        return (result, path);
    }
}
