using System.Runtime.InteropServices;

namespace WebMonitor.Input;

public static class VirtualDesktopMapper
{
    public static (int left, int top, int width, int height) GetVirtualDesktopBounds()
    {
        var x = GetSystemMetrics(SystemMetric.SM_XVIRTUALSCREEN);
        var y = GetSystemMetrics(SystemMetric.SM_YVIRTUALSCREEN);
        var w = GetSystemMetrics(SystemMetric.SM_CXVIRTUALSCREEN);
        var h = GetSystemMetrics(SystemMetric.SM_CYVIRTUALSCREEN);
        return (x, y, w, h);
    }

    public static (int absX, int absY) ToAbsolute(int screenX, int screenY)
    {
        var (left, top, width, height) = GetVirtualDesktopBounds();
        var relX = screenX - left;
        var relY = screenY - top;
        relX = Math.Clamp(relX, 0, Math.Max(1, width) - 1);
        relY = Math.Clamp(relY, 0, Math.Max(1, height) - 1);

        var absX = (int)Math.Round(relX * 65535.0 / Math.Max(1, width - 1));
        var absY = (int)Math.Round(relY * 65535.0 / Math.Max(1, height - 1));
        absX = Math.Clamp(absX, 0, 65535);
        absY = Math.Clamp(absY, 0, 65535);
        return (absX, absY);
    }

    private enum SystemMetric
    {
        SM_XVIRTUALSCREEN = 76,
        SM_YVIRTUALSCREEN = 77,
        SM_CXVIRTUALSCREEN = 78,
        SM_CYVIRTUALSCREEN = 79
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(SystemMetric nIndex);
}

