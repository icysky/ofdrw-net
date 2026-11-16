namespace Ofd.Font.Subset;

/// <summary>
/// 字体子集化选项。
/// <para>
/// 当前实现保留 glyph id 和主要字体表，只清空未使用字形轮廓；
/// 这种方式对 OFD 阅读器兼容性最好，也避免改写字形编号导致 <c>DeltaX</c> 错位。
/// </para>
/// </summary>
public sealed class FontSubsetOptions
{
    /// <summary>
    /// 是否删除 DSIG 表。字体被修改后原数字签名必然失效，默认删除。
    /// </summary>
    public bool DropDigitalSignature { get; init; } = true;
}
