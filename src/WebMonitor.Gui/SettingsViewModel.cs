using System.Globalization;
using System.Windows.Forms;
using WebMonitor.Core;

namespace WebMonitor.Gui;

public sealed class SettingsViewModel
{
    public string Port { get; set; } = "8080";
    public string TargetFps { get; set; } = "30";
    public string JpegQuality { get; set; } = "70";
    public int MonitorIndex { get; set; } = 0;
    public bool UseClientNativeResolution { get; set; } = true;
    public string TargetWidth { get; set; } = "";
    public string TargetHeight { get; set; } = "";
    public string MdnsInstanceName { get; set; } = "WebMonitor";
    public bool EnableMdns { get; set; } = true;
    public bool EnableInput { get; set; } = true;
    public bool ToggleVirtualDisplayDevice { get; set; } = false;
    public string VirtualDisplayDeviceInstanceId { get; set; } = "";
    public bool ShowAllDisplayDrivers { get; set; } = false;
    public string ConfigPath { get; set; } = "";
    public string StreamUrl { get; set; } = "";
    public List<ScreenItem> Screens { get; set; } = new();
    public List<DisplayDeviceItem> DisplayDevices { get; set; } = new();

    public static SettingsViewModel From(AppConfig cfg) => new()
    {
        Port = cfg.Port.ToString(CultureInfo.InvariantCulture),
        TargetFps = cfg.TargetFps.ToString(CultureInfo.InvariantCulture),
        JpegQuality = cfg.JpegQuality.ToString(CultureInfo.InvariantCulture),
        MonitorIndex = cfg.MonitorIndex,
        UseClientNativeResolution = cfg.UseClientNativeResolution,
        TargetWidth = cfg.TargetWidth?.ToString(CultureInfo.InvariantCulture) ?? "",
        TargetHeight = cfg.TargetHeight?.ToString(CultureInfo.InvariantCulture) ?? "",
        MdnsInstanceName = cfg.MdnsInstanceName,
        EnableMdns = cfg.EnableMdns,
        EnableInput = cfg.EnableInput,
        ToggleVirtualDisplayDevice = cfg.ToggleVirtualDisplayDevice,
        VirtualDisplayDeviceInstanceId = cfg.VirtualDisplayDeviceInstanceId ?? ""
    };

    public AppConfig ToConfig()
    {
        return new AppConfig
        {
            Port = ParseInt(Port, 8080),
            TargetFps = ParseInt(TargetFps, 30),
            JpegQuality = ParseInt(JpegQuality, 70),
            MonitorIndex = MonitorIndex,
            UseClientNativeResolution = UseClientNativeResolution,
            TargetWidth = ParseNullableInt(TargetWidth),
            TargetHeight = ParseNullableInt(TargetHeight),
            MdnsInstanceName = string.IsNullOrWhiteSpace(MdnsInstanceName) ? "WebMonitor" : MdnsInstanceName.Trim(),
            EnableMdns = EnableMdns,
            EnableInput = EnableInput,
            ToggleVirtualDisplayDevice = ToggleVirtualDisplayDevice,
            VirtualDisplayDeviceInstanceId = string.IsNullOrWhiteSpace(VirtualDisplayDeviceInstanceId) ? null : VirtualDisplayDeviceInstanceId.Trim()
        };
    }

    private static int ParseInt(string s, int fallback)
        => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static int? ParseNullableInt(string s)
        => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
}

public sealed class DisplayDeviceItem
{
    public string InstanceId { get; init; } = "";
    public string Name { get; init; } = "";
    public bool Enabled { get; init; }

    public string Display => $"{Name} {(Enabled ? "(Enabled)" : "(Disabled)")}";
}

public sealed class ScreenItem
{
    public int Index { get; init; }
    public string DeviceName { get; init; } = "";
    public bool Primary { get; init; }
    public int Left { get; init; }
    public int Top { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    public string Display =>
        $"{Index}: {DeviceName} {(Primary ? "(Primary) " : "")}{Width}x{Height} @ ({Left},{Top})";

    public static List<ScreenItem> GetAll()
    {
        var screens = Screen.AllScreens;
        var list = new List<ScreenItem>(screens.Length);
        for (var i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            list.Add(new ScreenItem
            {
                Index = i,
                DeviceName = s.DeviceName,
                Primary = s.Primary,
                Left = s.Bounds.Left,
                Top = s.Bounds.Top,
                Width = s.Bounds.Width,
                Height = s.Bounds.Height
            });
        }
        return list;
    }
}
