using Ofd.Pkg.Container;
using Ofd.Reader;

namespace Ofd.Archive.Convert.Handler;

/// <summary>
/// 处理器：把多页共用的栅格图像从 PageRes 移至 DocumentRes（GB/T 42133-2022 6.5a）。
/// <para>Phase 3 预留：需要统计引用、移动资源定义与物理文件并更新页面引用。</para>
/// </summary>
public class ImageResourceRegHandler : IArchiveHandler
{
    public void Handle(OFDReader reader, OFDDir ofdDir)
    {
        var resMgt = reader.GetResMgt();
        if (resMgt == null) return;

        // Phase 3：框架到位，具体迁移逻辑待实现（与 Java 当前实现一致）
    }
}
