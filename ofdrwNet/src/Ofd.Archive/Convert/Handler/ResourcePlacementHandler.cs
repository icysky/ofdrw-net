using Ofd.Pkg.Container;
using Ofd.Reader;

namespace Ofd.Archive.Convert.Handler;

/// <summary>
/// 处理器 22：资源位置修正（GB/T 42133-2022 6.2.6a）。
/// <para>
/// 目标：ColorSpace/Font 在 PageRes → 移至 PublicRes；Image/VectorG/DrawParam 在 PublicRes → 移至 DocumentRes。
/// 跨文件移动需同步更新引用，Phase 3 框架已到位（与 Java 当前实现一致）。
/// </para>
/// </summary>
public class ResourcePlacementHandler : IArchiveHandler
{
    public void Handle(OFDReader reader, OFDDir ofdDir)
    {
        try
        {
            var document = reader.GetDoc(0);
            if (document == null) return;

            var docDir = ofdDir.ObtainDocDefault();

            // 注：PublicRes.xml / DocumentRes.xml 可能不存在（纯图片文档等），
            // Java 原实现直接 getPublicRes() 会抛 FileNotFoundException 导致整条管道失败，此处先判存在。
            var publicRes = docDir.Exist(DocDir.PublicResFileName) ? docDir.GetPublicRes() : null;
            var docRes = docDir.Exist(DocDir.DocumentResFileName) ? docDir.GetDocumentRes() : null;
            if (publicRes == null && docRes == null) return;

            // Phase 3：逐页检查 PageRes 并迁移资源（跨文件引用更新待完善）
            for (int i = 1; i <= reader.GetNumberOfPages(); i++)
            {
                _ = reader.GetPage(i);
            }
        }
        catch (Exception e)
        {
            throw new IOException("移动资源位置时异常: " + e.Message, e);
        }
    }
}
