namespace WebMonitor.Core;

public sealed record AppConfig
{
    public int Port { get; init; } = 8080;
    public int TargetFps { get; init; } = 30;
    public int JpegQuality { get; init; } = 70;
    public int MonitorIndex { get; init; } = 0;
    public bool UseClientNativeResolution { get; init; } = true;
    public int? TargetWidth { get; init; }
    public int? TargetHeight { get; init; }
    public string MdnsInstanceName { get; init; } = "WebMonitor";
    public bool EnableMdns { get; init; } = true;
    public bool EnableMjpegs { get; init; } = true;
    public bool EnableWebSocketFrames { get; init; } = true;
    public bool EnableInput { get; init; } = true;
    public bool ToggleVirtualDisplayDevice { get; init; } = false;
    public string? VirtualDisplayDeviceInstanceId { get; init; }
}

public static class Defaults
{
    public const string AppName = "WebMonitor";
}
