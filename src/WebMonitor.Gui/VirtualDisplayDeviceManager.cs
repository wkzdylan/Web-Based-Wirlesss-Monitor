using System.Diagnostics;
using System.Management;
using System.Security.Principal;

namespace WebMonitor.Gui;

public static class VirtualDisplayDeviceManager
{
    public sealed record DisplayDevice(string Name, string InstanceId, bool Enabled);

    public static bool LooksLikeVirtualDisplayAdapter(string name, string instanceId)
    {
        var hay = (name + " " + instanceId).ToLowerInvariant();
        return hay.Contains("idd") ||
               hay.Contains("iddsample") ||
               hay.Contains("indirect display") ||
               hay.Contains("virtual") ||
               hay.Contains("peacepenguin");
    }

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static List<DisplayDevice> ListDisplayAdapters()
    {
        var list = new List<DisplayDevice>();

        using var searcher = new ManagementObjectSearcher("SELECT Name, DeviceID, Status, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPClass='Display'");
        foreach (var o in searcher.Get())
        {
            using var mo = (ManagementObject)o;
            var name = (mo["Name"] as string) ?? "";
            var id = (mo["DeviceID"] as string) ?? "";
            var status = (mo["Status"] as string) ?? "";
            var cm = mo["ConfigManagerErrorCode"] is null ? 0 : Convert.ToInt32(mo["ConfigManagerErrorCode"]);

            if (string.IsNullOrWhiteSpace(id))
                continue;

            var enabled = cm == 0 && string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase);
            list.Add(new DisplayDevice(name, id, enabled));
        }

        return list
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.InstanceId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static List<DisplayDevice> ListLikelyVirtualDisplayAdapters()
        => ListDisplayAdapters().Where(d => LooksLikeVirtualDisplayAdapter(d.Name, d.InstanceId)).ToList();

    public static int Enable(string instanceId)
        => RunPnPUtil($" /enable-device \"{instanceId}\"");

    public static int Disable(string instanceId)
        => RunPnPUtil($" /disable-device \"{instanceId}\"");

    private static int RunPnPUtil(string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "pnputil.exe",
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var p = Process.Start(psi);
        if (p is null)
            return -1;

        p.WaitForExit(15000);
        return p.HasExited ? p.ExitCode : -2;
    }
}
