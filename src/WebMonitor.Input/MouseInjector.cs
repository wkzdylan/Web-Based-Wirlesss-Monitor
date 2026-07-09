using System.Runtime.InteropServices;

namespace WebMonitor.Input;

public sealed class MouseInjector
{
    public void MoveAbsolute(int screenX, int screenY)
    {
        var (absX, absY) = VirtualDesktopMapper.ToAbsolute(screenX, screenY);
        SendMouse(absX, absY, MouseEventFlags.MOVE | MouseEventFlags.ABSOLUTE);
    }

    public void MoveRelative(int deltaX, int deltaY)
    {
        SendMouse(deltaX, deltaY, MouseEventFlags.MOVE);
    }

    public void MoveAndLeftDown(int screenX, int screenY)
    {
        var (absX, absY) = VirtualDesktopMapper.ToAbsolute(screenX, screenY);
        var inputs = new INPUT[2];
        inputs[0] = BuildMouse(absX, absY, MouseEventFlags.MOVE | MouseEventFlags.ABSOLUTE);
        inputs[1] = BuildMouse(0, 0, MouseEventFlags.LEFTDOWN);
        SendInputs(inputs);
    }

    public void MoveAndLeftUp(int screenX, int screenY)
    {
        var (absX, absY) = VirtualDesktopMapper.ToAbsolute(screenX, screenY);
        var inputs = new INPUT[2];
        inputs[0] = BuildMouse(absX, absY, MouseEventFlags.MOVE | MouseEventFlags.ABSOLUTE);
        inputs[1] = BuildMouse(0, 0, MouseEventFlags.LEFTUP);
        SendInputs(inputs);
    }

    public void LeftDown() => SendMouse(0, 0, MouseEventFlags.LEFTDOWN);
    public void LeftUp() => SendMouse(0, 0, MouseEventFlags.LEFTUP);
    public void LeftClick()
    {
        var inputs = new INPUT[2];
        inputs[0] = BuildMouse(0, 0, MouseEventFlags.LEFTDOWN);
        inputs[1] = BuildMouse(0, 0, MouseEventFlags.LEFTUP);
        SendInputs(inputs);
    }
    public void RightClick()
    {
        var inputs = new INPUT[2];
        inputs[0] = BuildMouse(0, 0, MouseEventFlags.RIGHTDOWN);
        inputs[1] = BuildMouse(0, 0, MouseEventFlags.RIGHTUP);
        SendInputs(inputs);
    }

    private static void SendMouse(int absX, int absY, MouseEventFlags flags)
    {
        SendInputs([BuildMouse(absX, absY, flags)]);
    }

    private static INPUT BuildMouse(int absX, int absY, MouseEventFlags flags)
    {
        return new INPUT
        {
            type = 0,
            U = new InputUnion
            {
                mi = new MOUSEINPUT
                {
                    dx = absX,
                    dy = absY,
                    mouseData = 0,
                    dwFlags = (uint)flags,
                    time = 0,
                    dwExtraInfo = IntPtr.Zero
                }
            }
        };
    }

    private static void SendInputs(INPUT[] inputs)
    {
        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    [Flags]
    private enum MouseEventFlags : uint
    {
        MOVE = 0x0001,
        LEFTDOWN = 0x0002,
        LEFTUP = 0x0004,
        RIGHTDOWN = 0x0008,
        RIGHTUP = 0x0010,
        ABSOLUTE = 0x8000
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
}
