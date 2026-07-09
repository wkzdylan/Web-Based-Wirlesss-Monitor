using System.Drawing;
using WebMonitor.Capture;

namespace WebMonitor.Tests;

public class StreamingPipelineTests
{
    [Fact]
    public void JpegEncoder_ProducesValidJpeg()
    {
        var width = 64;
        var height = 48;
        var stride = width * 4;
        var bgra = new byte[stride * height];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var i = (y * stride) + (x * 4);
            bgra[i + 0] = (byte)(x * 4);
            bgra[i + 1] = (byte)(y * 4);
            bgra[i + 2] = 0x80;
            bgra[i + 3] = 0xFF;
        }

        var raw = new RawFrame(width, height, stride, DateTime.UtcNow.Ticks, bgra);
        var jpeg = JpegEncoder.EncodeBgra32ToJpeg(raw, quality: 70);

        Assert.NotNull(jpeg);
        Assert.True(jpeg.Length > 100);

        using var ms = new MemoryStream(jpeg);
        using var img = Image.FromStream(ms);
        Assert.Equal(width, img.Width);
        Assert.Equal(height, img.Height);
    }

    [Fact]
    public async Task LatestFrameHub_NotifiesSubscribersInOrder()
    {
        var hub = new LatestFrameHub();
        var reader = hub.Subscribe();

        var raw = new RawFrame(10, 10, 40, DateTime.UtcNow.Ticks, new byte[400]);
        hub.Publish(raw, new byte[] { 1, 2, 3 });
        hub.Publish(raw, new byte[] { 4, 5, 6 });

        var first = await reader.ReadAsync();
        var second = await reader.ReadAsync();

        Assert.True(second > first);
        var latest = hub.GetLatest();
        Assert.NotNull(latest);
        Assert.Equal(second, latest.Value.Sequence);
    }
}
