using WebMonitor.Capture;
using WebMonitor.Core;

namespace WebMonitor.Server;

public sealed class CaptureEncodeHostedService : BackgroundService
{
    private readonly AppConfigProvider _cfg;
    private readonly LatestFrameHub _hub;

    public CaptureEncodeHostedService(AppConfigProvider cfg, LatestFrameHub hub)
    {
        _cfg = cfg;
        _hub = hub;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var snap = _cfg.Current;
        IFrameSource source = new GdiFrameSource(snap.MonitorIndex, snap.TargetWidth, snap.TargetHeight);

        var targetPeriod = TimeSpan.FromSeconds(1.0 / Math.Max(1, snap.TargetFps));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var next = sw.Elapsed;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var cfg = _cfg.Current;
                if (cfg.MonitorIndex != snap.MonitorIndex || cfg.TargetWidth != snap.TargetWidth || cfg.TargetHeight != snap.TargetHeight)
                {
                    snap = cfg;
                    await source.DisposeAsync();
                    source = new GdiFrameSource(snap.MonitorIndex, snap.TargetWidth, snap.TargetHeight);
                    targetPeriod = TimeSpan.FromSeconds(1.0 / Math.Max(1, snap.TargetFps));
                    next = sw.Elapsed;
                }
                else if (cfg.TargetFps != snap.TargetFps)
                {
                    snap = cfg;
                    targetPeriod = TimeSpan.FromSeconds(1.0 / Math.Max(1, snap.TargetFps));
                }

                var raw = await source.CaptureAsync(stoppingToken);
                var jpeg = JpegEncoder.EncodeBgra32ToJpeg(raw, cfg.JpegQuality);
                _hub.Publish(raw, jpeg);

                next += targetPeriod;
                var delay = next - sw.Elapsed;
                if (delay > TimeSpan.Zero)
                    await Task.Delay(delay, stoppingToken);
                else
                    next = sw.Elapsed;
            }
        }
        finally
        {
            await source.DisposeAsync();
        }
    }
}
