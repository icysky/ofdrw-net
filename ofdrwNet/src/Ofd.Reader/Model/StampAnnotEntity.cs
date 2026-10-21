using Ofd.Core.Signatures.Appearance;
using Ofd.Core.Signatures.Sig;

namespace Ofd.Reader.Model;

/// <summary>
/// OFD 中的签章信息（Java StampAnnotEntity）：签名保护信息 + 印章图片。
/// </summary>
/// <remarks>
/// TODO(P3-ses)：印章图片来自电子签章 SES（v1/v4/v5）解析，随 P3 签名链路补齐
/// （届时增加 SESVersionHolder 构造器与 GetHolder()，并由 OFDReader.GetStampAnnots 填充图片字节）。
/// </remarks>
public class StampAnnotEntity
{
    /// <summary>签名要保护的原文及本次签名相关的信息。</summary>
    private readonly SignedInfo _signedInfo;

    /// <summary>印章图片（可能是 OFD/PNG/GIF/SVG，按 ImgType 判断）。</summary>
    private byte[] _imageByte = Array.Empty<byte>();

    /// <summary>印章图片类型。</summary>
    private string? _imgType;

    /// <summary>创建签章实体（P2 阶段暂无印章图片，P3 解析 SES 后填充）。</summary>
    public StampAnnotEntity(SignedInfo signedInfo) => _signedInfo = signedInfo;

    /// <summary>签名的外观序列。</summary>
    public List<StampAnnot> GetStampAnnots() => _signedInfo.GetStampAnnots();

    /// <summary>图片数据。</summary>
    public byte[] GetImageByte() => _imageByte;

    /// <summary>印章图片类型。</summary>
    public string? GetImgType() => _imgType;

    /// <summary>获取图片字节流。</summary>
    public Stream GetImageStream() => new MemoryStream(_imageByte);

    /// <summary>获取签名要保护的原文及本次签名相关的信息。</summary>
    public SignedInfo GetSignedInfo() => _signedInfo;
}
