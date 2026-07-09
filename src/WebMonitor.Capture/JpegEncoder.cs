using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WebMonitor.Capture;

public static class JpegEncoder
{
    public static byte[] EncodeBgra32ToJpeg(RawFrame frame, int quality)
    {
        quality = Math.Clamp(quality, 1, 100);

        using var bmp = new Bitmap(frame.Width, frame.Height, PixelFormat.Format32bppPArgb);
        var rect = new Rectangle(0, 0, frame.Width, frame.Height);
        var data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            if (data.Stride == frame.Stride)
            {
                Marshal.Copy(frame.Bgra32, 0, data.Scan0, frame.Bgra32.Length);
            }
            else
            {
                var srcStride = frame.Stride;
                var dstStride = data.Stride;
                var rows = frame.Height;
                for (var y = 0; y < rows; y++)
                {
                    var srcOffset = y * srcStride;
                    var dstPtr = data.Scan0 + (y * dstStride);
                    Marshal.Copy(frame.Bgra32, srcOffset, dstPtr, Math.Min(srcStride, dstStride));
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        using var ms = new MemoryStream();
        var codec = GetJpegCodec();
        using var encParams = new EncoderParameters(1);
        encParams.Param[0] = new EncoderParameter(Encoder.Quality, quality);
        bmp.Save(ms, codec, encParams);
        return ms.ToArray();
    }

    private static ImageCodecInfo GetJpegCodec()
    {
        var codecs = ImageCodecInfo.GetImageEncoders();
        foreach (var c in codecs)
        {
            if (c.FormatID == ImageFormat.Jpeg.Guid)
                return c;
        }

        throw new InvalidOperationException("JPEG codec not available.");
    }
}

