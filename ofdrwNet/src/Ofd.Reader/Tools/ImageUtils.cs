using JBig2Decoder.NETStandard;
using SkiaSharp;

namespace Ofd.Reader.Tools;

/// <summary>
/// 图片处理工具（Java ImageUtils）：编解码、蒙版抠图、白底清除。
/// <para>
/// JBIG2 解码使用 JBig2Decoder.NETStandard 1.5.2（MIT/BSD-3-Clause，见 THIRD-PARTY-NOTICES）。
/// </para>
/// </summary>
public static class ImageUtils
{
    /// <summary>把位图编码为指定格式的字节数组。</summary>
    public static byte[] ToBytes(SKBitmap bitmap, SKEncodedImageFormat type, int quality = 100)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(type, quality);
        return data.ToArray();
    }

    /// <summary>
    /// 读取 JBIG2 图片（支持标准文件头与 PDF 内嵌裸流，仅解码第一页、二值图）。
    /// </summary>
    /// <exception cref="InvalidDataException">数据为空、页面段缺失或解码失败</exception>
    public static SKBitmap ReadJb2(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);

        using var buffer = new MemoryStream();
        input.CopyTo(buffer);
        byte[] data = buffer.ToArray();

        if (data.Length == 0) throw new InvalidDataException("JBIG2 数据为空");

        byte[] rgb;
        int width;
        int height;
        try
        {
            var decoder = new JBIG2StreamDecoder();
            rgb = decoder.DecodeJBIG2(data, out width, out height);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidDataException("JBIG2 解码失败：" + ex.Message, ex);
        }

        if (width <= 0 || height <= 0 || rgb.Length < width * height * 3)
            throw new InvalidDataException($"JBIG2 解码结果无效：{width}×{height}，像素字节 {rgb.Length}");

        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        byte[] rgba = new byte[width * height * 4];

        for (int source = 0, target = 0; target < rgba.Length; source += 3, target += 4)
        {
            rgba[target] = rgb[source];
            rgba[target + 1] = rgb[source + 1];
            rgba[target + 2] = rgb[source + 2];
            rgba[target + 3] = 255;
        }

        using var image = SKImage.FromPixelCopy(info, rgba)
                          ?? throw new InvalidDataException("JBIG2 解码结果无法转换为位图");
        return SKBitmap.FromImage(image);
    }

    /// <summary>
    /// 蒙版抠图：蒙版中接近白色的像素（RGB 均值 &gt; 244）在原图中被抠成透明。
    /// <para>尺寸不一致时原样返回。</para>
    /// </summary>
    public static SKBitmap RenderMask(SKBitmap image, SKBitmap mask)
    {
        if (image.Width != mask.Width || image.Height != mask.Height) return image;

        return RenderMask(image, mask, (r, g, b) => (r + g + b) / 3 > 244);
    }

    /// <summary>
    /// 按像素过滤器做蒙版抠图。
    /// <para>过滤器返回 true 的像素保留原图内容，返回 false 的位置为透明（与 Java 语义一致）。</para>
    /// </summary>
    private static SKBitmap RenderMask(SKBitmap image, SKBitmap mask, Func<int, int, int, bool> filter)
    {
        var output = new SKBitmap(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);

        for (int x = 0; x < image.Width; x++)
        {
            for (int y = 0; y < image.Height; y++)
            {
                var m = mask.GetPixel(x, y);
                if (filter(m.Red, m.Green, m.Blue))
                {
                    output.SetPixel(x, y, image.GetPixel(x, y)); // 保留
                }
                else
                {
                    output.SetPixel(x, y, SKColors.Transparent); // 抠掉
                }
            }
        }

        return output;
    }

    /// <summary>灰度值（ITU-R BT.601 定点权重）。</summary>
    public static int Gray(int r, int g, int b) => (r * 19595 + g * 38469 + b * 7472) >> 16;

    /// <summary>创建图片（透明填充或白色填充）。</summary>
    public static SKBitmap CreateImage(int width, int height, bool isTransparent)
    {
        var image = new SKBitmap(width, height, SKColorType.Bgra8888,
            isTransparent ? SKAlphaType.Premul : SKAlphaType.Opaque);

        using (var canvas = new SKCanvas(image))
        {
            canvas.Clear(isTransparent ? SKColors.Transparent : SKColors.White);
        }

        return image;
    }

    /// <summary>清除白色背景：灰度值大于阈值的像素变为透明。</summary>
    public static SKBitmap ClearWhiteBackground(SKBitmap input, int gray) =>
        RenderMask(input, input, (r, g, b) => Gray(r, g, b) > gray);
}
