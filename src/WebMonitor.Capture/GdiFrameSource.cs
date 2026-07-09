using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WebMonitor.Capture;

public sealed class GdiFrameSource : IFrameSource
{
    private readonly int _monitorIndex;
    private readonly int? _targetWidth;
    private readonly int? _targetHeight;

    private Bitmap? _srcBitmap;
    private Graphics? _srcGraphics;
    private Bitmap? _dstBitmap;
    private Graphics? _dstGraphics;

    public GdiFrameSource(int monitorIndex, int? targetWidth, int? targetHeight)
    {
        _monitorIndex = monitorIndex;
        _targetWidth = targetWidth;
        _targetHeight = targetHeight;
    }

    public (int width, int height) GetCurrentSize()
    {
        var screen = GetScreen();
        var bounds = screen.Bounds;
        return NormalizeOutputSize(bounds.Width, bounds.Height, _targetWidth, _targetHeight);
    }

    public ValueTask<RawFrame> CaptureAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var screen = GetScreen();
        var bounds = screen.Bounds;
        var nativeW = bounds.Width;
        var nativeH = bounds.Height;
        var (w, h) = NormalizeOutputSize(nativeW, nativeH, _targetWidth, _targetHeight);

        EnsureBitmaps(nativeW, nativeH, w, h);
        _srcGraphics!.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, new Size(nativeW, nativeH), CopyPixelOperation.SourceCopy);

        var (dstRect, scale, dx, dy) = FitContain(nativeW, nativeH, w, h);
        _dstGraphics!.DrawImage(_srcBitmap!, dstRect);
        DrawCursor(_dstGraphics!, bounds.Left, bounds.Top, nativeW, nativeH, scale, dx, dy);

        var rect = new Rectangle(0, 0, w, h);
        var data = _dstBitmap!.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var bytes = new byte[data.Stride * data.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            return ValueTask.FromResult(new RawFrame(
                w,
                h,
                data.Stride,
                DateTime.UtcNow.Ticks,
                bytes));
        }
        finally
        {
            _dstBitmap.UnlockBits(data);
        }
    }

    private Screen GetScreen()
    {
        var screens = Screen.AllScreens;
        if (screens.Length == 0)
            throw new InvalidOperationException("No monitors detected.");

        if (_monitorIndex < 0 || _monitorIndex >= screens.Length)
            return screens[0];

        return screens[_monitorIndex];
    }

    private void EnsureBitmaps(int nativeWidth, int nativeHeight, int outWidth, int outHeight)
    {
        if (_srcBitmap is null || _srcBitmap.Width != nativeWidth || _srcBitmap.Height != nativeHeight)
        {
            _srcGraphics?.Dispose();
            _srcBitmap?.Dispose();

            _srcBitmap = new Bitmap(nativeWidth, nativeHeight, PixelFormat.Format32bppPArgb);
            _srcGraphics = Graphics.FromImage(_srcBitmap);
            ConfigureGraphics(_srcGraphics);
        }

        if (_dstBitmap is null || _dstBitmap.Width != outWidth || _dstBitmap.Height != outHeight)
        {
            _dstGraphics?.Dispose();
            _dstBitmap?.Dispose();

            _dstBitmap = new Bitmap(outWidth, outHeight, PixelFormat.Format32bppPArgb);
            _dstGraphics = Graphics.FromImage(_dstBitmap);
            ConfigureGraphics(_dstGraphics);
        }

        _dstGraphics!.Clear(Color.Black);
    }

    private static void ConfigureGraphics(Graphics g)
    {
        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
        g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighSpeed;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Low;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighSpeed;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
    }

    public ValueTask DisposeAsync()
    {
        _srcGraphics?.Dispose();
        _srcBitmap?.Dispose();
        _dstGraphics?.Dispose();
        _dstBitmap?.Dispose();

        _srcGraphics = null;
        _srcBitmap = null;
        _dstGraphics = null;
        _dstBitmap = null;
        return ValueTask.CompletedTask;
    }

    private static (Rectangle rect, double scale, int dx, int dy) FitContain(int srcW, int srcH, int dstW, int dstH)
    {
        if (srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0)
            return (new Rectangle(0, 0, dstW, dstH), 1.0, 0, 0);

        var scale = Math.Min(dstW / (double)srcW, dstH / (double)srcH);
        var w = (int)Math.Round(srcW * scale);
        var h = (int)Math.Round(srcH * scale);
        w = Math.Clamp(w, 1, dstW);
        h = Math.Clamp(h, 1, dstH);
        var dx = (dstW - w) / 2;
        var dy = (dstH - h) / 2;
        return (new Rectangle(dx, dy, w, h), scale, dx, dy);
    }

    private static (int width, int height) NormalizeOutputSize(int nativeW, int nativeH, int? targetW, int? targetH)
    {
        var requestedW = Math.Max(1, targetW ?? nativeW);
        var requestedH = Math.Max(1, targetH ?? nativeH);

        var maxDim = Math.Max(nativeW, nativeH);
        var maxPixels = Math.Max(1L, (long)nativeW * nativeH);

        double scale = 1.0;
        if (requestedW > maxDim || requestedH > maxDim)
        {
            scale = Math.Min(scale, maxDim / (double)Math.Max(requestedW, requestedH));
        }

        var requestedPixels = (long)requestedW * requestedH;
        if (requestedPixels > maxPixels)
        {
            scale = Math.Min(scale, Math.Sqrt(maxPixels / (double)requestedPixels));
        }

        if (scale >= 0.999)
            return (requestedW, requestedH);

        var w = Math.Max(1, (int)Math.Round(requestedW * scale));
        var h = Math.Max(1, (int)Math.Round(requestedH * scale));
        return (w, h);
    }

    private static void DrawCursor(Graphics g, int screenLeft, int screenTop, int nativeW, int nativeH, double scale, int dx, int dy)
    {
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref ci))
            return;
        if (ci.hCursor == IntPtr.Zero)
            return;
        if ((ci.flags & 0x00000001) == 0)
            return;

        if (!GetCursorPos(out var p))
            return;

        var relX = p.X - screenLeft;
        var relY = p.Y - screenTop;

        if (relX < 0 || relY < 0 || relX >= nativeW || relY >= nativeH)
            return;

        var icon = CopyIcon(ci.hCursor);
        if (icon == IntPtr.Zero)
            return;

        try
        {
            var x = dx + (int)Math.Round(relX * scale);
            var y = dy + (int)Math.Round(relY * scale);

            if (GetIconInfo(icon, out var info))
            {
                try
                {
                    var hx = (int)Math.Round(info.xHotspot * scale);
                    var hy = (int)Math.Round(info.yHotspot * scale);
                    x -= hx;
                    y -= hy;
                }
                finally
                {
                    if (info.hbmMask != IntPtr.Zero) DeleteObject(info.hbmMask);
                    if (info.hbmColor != IntPtr.Zero) DeleteObject(info.hbmColor);
                }
            }

            var hdc = g.GetHdc();
            try
            {
                _ = DrawIconEx(hdc, x, y, icon, 0, 0, 0, IntPtr.Zero, 0x0003);
            }
            finally
            {
                g.ReleaseHdc(hdc);
            }
        }
        finally
        {
            DestroyIcon(icon);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr CopyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(
        IntPtr hdc,
        int xLeft,
        int yTop,
        IntPtr hIcon,
        int cxWidth,
        int cyWidth,
        int istepIfAniCur,
        IntPtr hbrFlickerFreeDraw,
        int diFlags);
}
