using Org.BouncyCastle.Asn1;

namespace Ofd.Gm.Ses.Parse;

/// <summary>版本持有器（Java SESVersionHolder）：版本号 + 原始 ASN.1 序列，按需解出对应版本对象。</summary>
public class SESVersionHolder
{
    private readonly SESVersion _version;
    private readonly Asn1Sequence _objSeq;

    public SESVersionHolder(SESVersion version, Asn1Sequence objSeq)
    {
        _version = version;
        _objSeq = objSeq;
    }

    public SESVersion GetVersion() => _version;

    public Asn1Sequence GetObjSeq() => _objSeq;

    /// <summary>获取版本对应的电子签章值对象（v4 已实现；v1/v5 TODO(P3-ses-v1v5)）。</summary>
    public Asn1Encodable? SesObject()
    {
        switch (_version)
        {
            case SESVersion.V4:
                if (_objSeq.Count >= 4) return new V4.SES_Signature(_objSeq);
                break;
            case SESVersion.V1:
            case SESVersion.V5:
                // TODO(P3-ses-v1v5): 随 v1/v5 结构批次实现
                throw new NotSupportedException($"SES {_version} 签章结构尚未移植（TODO(P3-ses-v1v5)）");
        }
        return null;
    }

    /// <summary>获取版本对应的电子印章对象（v4 已实现；v1/v5 TODO(P3-ses-v1v5)）。</summary>
    public Asn1Encodable? SealObject()
    {
        switch (_version)
        {
            case SESVersion.V4:
                if (_objSeq.Count == 4) return new V4.SESeal(_objSeq);
                break;
            case SESVersion.V1:
            case SESVersion.V5:
                // TODO(P3-ses-v1v5): 随 v1/v5 结构批次实现
                throw new NotSupportedException($"SES {_version} 印章结构尚未移植（TODO(P3-ses-v1v5)）");
        }
        return null;
    }

    /// <summary>强制获取 v1 版本电子签章数据。</summary>
    public Asn1Encodable? GetInstanceV1() => SesObject();

    /// <summary>强制获取 v4 版本电子签章数据。</summary>
    public V4.SES_Signature? GetInstanceV4() => SesObject() as V4.SES_Signature;

    /// <summary>强制获取 v5 版本电子签章数据。</summary>
    public Asn1Encodable? GetInstanceV5() => SesObject();

    /// <summary>强制获取 v1 版本电子印章数据。</summary>
    public Asn1Encodable? GetInstanceV1Seal() => SealObject();

    /// <summary>强制获取 v4 版本电子印章数据。</summary>
    public V4.SESeal? GetInstanceV4Seal() => SealObject() as V4.SESeal;

    /// <summary>强制获取 v5 版本电子印章数据。</summary>
    public Asn1Encodable? GetInstanceV5Seal() => SealObject();
}
