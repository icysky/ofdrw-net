using Ofd.Font;
using Ofd.Layout.Element;
using FontType = Ofd.Font.Font;

namespace Ofd.Layout.Element.Canvas;

/// <summary>
/// 字体设置（Java FontSetting）：字体、字号(mm)、粗细、斜体、字间距、字符方向、阅读方向、对齐方式。
/// </summary>
public class FontSetting : ITextFontInfo
{
    /// <summary>字体对象。</summary>
    private FontType _fontObj;

    /// <summary>字号（mm）。</summary>
    private double _fontSize;

    /// <summary>是否斜体。</summary>
    private bool _italic;

    /// <summary>字体粗细（100~900，默认 400，加粗为 800）。</summary>
    private int _fontWeight = 400;

    /// <summary>字间距（mm）。</summary>
    private double _letterSpacing;

    /// <summary>字符方向（0/90/180/270）。</summary>
    private int _charDirection;

    /// <summary>阅读方向（0/90/180/270）。</summary>
    private int _readDirection;

    /// <summary>文本对齐方式（默认 start）。</summary>
    private CanvasTextAlign _textAlign = CanvasTextAlign.Start;

    /// <summary>默认字体配置（宋体，5mm）。</summary>
    public static FontSetting GetInstance() => new(5, Ofd.Font.FontName.SimSun.Font());

    /// <summary>指定字号的字体配置（宋体）。</summary>
    public static FontSetting GetInstance(double fontSize) => new(fontSize, Ofd.Font.FontName.SimSun.Font());

    public FontSetting(double fontSize, FontType fontObj)
    {
        _fontObj = fontObj ?? throw new ArgumentException("字体对象(fontObj)为空");
        _fontSize = fontSize;
    }

    public CanvasTextAlign GetTextAlign() => _textAlign;

    public FontSetting SetTextAlign(CanvasTextAlign? textAlign)
    {
        if (textAlign == null) return this;
        _textAlign = textAlign.Value;
        return this;
    }

    public FontType GetFont() => _fontObj;

    public FontSetting SetFont(FontType fontObj)
    {
        _fontObj = fontObj ?? throw new ArgumentException("字体对象(fontObj)为空");
        return this;
    }

    public double? GetFontSize() => _fontSize;

    /// <summary>设置字号（mm）。</summary>
    public FontSetting SetFontSize(double fontSize)
    {
        _fontSize = fontSize;
        return this;
    }

    public bool IsItalic() => _italic;

    public FontSetting SetItalic(bool italic)
    {
        _italic = italic;
        return this;
    }

    /// <summary>设为加粗（粗细 800）。</summary>
    public FontSetting SetBold() => SetFontWeight(800);

    public int? GetFontWeight() => _fontWeight;

    public int GetCharDirection() => _charDirection;

    /// <summary>设置字符方向（仅允许 0/90/180/270）。</summary>
    public FontSetting SetCharDirection(int charDirection)
    {
        if (charDirection is not (0 or 90 or 180 or 270))
            throw new ArgumentException("字符方向(charDirection) 允许值：0、90、180、270，错误值：" + charDirection);

        _charDirection = charDirection;
        return this;
    }

    public int GetReadDirection() => _readDirection;

    /// <summary>设置阅读方向（仅允许 0/90/180/270）。</summary>
    public FontSetting SetReadDirection(int readDirection)
    {
        if (readDirection is not (0 or 90 or 180 or 270))
            throw new ArgumentException("阅读方向(readDirection) 允许值：0、90、180、270，错误值：" + readDirection);

        _readDirection = readDirection;
        return this;
    }

    public double? GetLetterSpacing() => _letterSpacing;

    /// <summary>设置字间距（小于 0 自动修正为 0）。</summary>
    public FontSetting SetLetterSpacing(double letterSpacing)
    {
        _letterSpacing = letterSpacing < 0 ? 0 : letterSpacing;
        return this;
    }

    /// <summary>设置字体粗细（仅允许 100~900 的百位值）。</summary>
    public FontSetting SetFontWeight(int? fontWeight)
    {
        int w = fontWeight ?? 400;
        if (w % 100 != 0 || w < 100 || w > 900)
            throw new FormatException("字体宽度(fontWeight)可选值： 100、200、300、400、500、600、700、800、900");

        _fontWeight = w;
        return this;
    }

    /// <summary>字符宽度（mm）。</summary>
    public double CharWidth(char c) => Box(c).Width;

    /// <summary>字符所占空间（mm）。</summary>
    public TextBounds Box(char c)
    {
        // 有预设宽度映射表 → 查表
        if (_fontObj.HasWidthMath())
            return new TextBounds(_fontObj.GetCharWidthScale(c) * _fontSize, _fontSize);

        // 否则按字体度量（Skia）
        return EnvFont.StrBounds(_fontObj.GetName(), _fontObj.GetFamilyName(), c.ToString(), _fontSize);
    }

    /// <summary>
    /// 克隆。
    /// <para>注：Java 原实现未复制 letterSpacing，会导致克隆后字间距丢失，此处补齐。</para>
    /// </summary>
    public FontSetting Clone() => new FontSetting(_fontSize, _fontObj)
        .SetFont(_fontObj)
        .SetItalic(_italic)
        .SetFontSize(_fontSize)
        .SetFontWeight(_fontWeight)
        .SetCharDirection(_charDirection)
        .SetReadDirection(_readDirection)
        .SetTextAlign(_textAlign)
        .SetLetterSpacing(_letterSpacing);
}
