using System.Text;
using WebMonitor.Capture;

namespace WebMonitor.Server;

public static class Mjpeg
{
    public static async Task WriteFrameAsync(HttpContext ctx, EncodedFrame frame, CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.Append("--frame\r\n");
        sb.Append("Content-Type: image/jpeg\r\n");
        sb.Append("Content-Length: ").Append(frame.Jpeg.Length).Append("\r\n");
        sb.Append("X-Sequence: ").Append(frame.Sequence).Append("\r\n");
        sb.Append("\r\n");

        var header = Encoding.ASCII.GetBytes(sb.ToString());
        await ctx.Response.Body.WriteAsync(header, ct);
        await ctx.Response.Body.WriteAsync(frame.Jpeg, ct);
        await ctx.Response.Body.WriteAsync(Encoding.ASCII.GetBytes("\r\n"), ct);
        await ctx.Response.Body.FlushAsync(ct);
    }
}

