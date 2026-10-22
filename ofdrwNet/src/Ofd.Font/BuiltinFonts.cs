namespace Ofd.Font;

/// <summary>
/// 随包分发的内置字体（位于 <c>Assets/FangSong</c>，构建时复制到输出目录）。
/// <para>
/// 目的：让生成端**不依赖运行环境是否安装中文字体**（Linux 容器通常没有宋体/仿宋），
/// 保证跨平台排版结果一致。
/// </para>
/// <para>
/// 当前内置：<c>FangSong_GB2312.ttf</c>（仿宋）。该字体覆盖 GB2312 常用字，
/// 若遇到扩展区生僻字显示为空，请换用覆盖更全的字体（如 Noto Sans SC 完整包）。
/// </para>
/// <para>
/// 注意：字体版权归原厂商所有，随包分发前请确认已获得授权。
/// </para>
/// </summary>
public static class BuiltinFonts
{
    /// <summary>字体所在子目录（相对输出目录）。</summary>
    public const string RelativeDir = "Assets/FangSong";

    /// <summary>仿宋字体文件名。</summary>
    public const string FangSongFileName = "FangSong_GB2312.ttf";

    /// <summary>仿宋字体族名（写入 OFD 的 FontName）。</summary>
    public const string FangSongFamily = "仿宋";

    private static Font? _fangSong;
    private static readonly object Sync = new();

    /// <summary>仿宋字体文件绝对路径；文件缺失返回 null。</summary>
    public static string? FangSongPath
    {
        get
        {
            string path = Path.Combine(AppContext.BaseDirectory, RelativeDir, FangSongFileName);
            return File.Exists(path) ? path : null;
        }
    }

    /// <summary>
    /// 加载仿宋字体（缓存单例）；内置文件缺失返回 null。
    /// </summary>
    public static Font? FangSong()
    {
        if (_fangSong != null) return _fangSong;

        lock (Sync)
        {
            if (_fangSong != null) return _fangSong;

            string? path = FangSongPath;
            if (path == null) return null;

            _fangSong = Font.FromFile(FangSongFamily, path);
            return _fangSong;
        }
    }
}
