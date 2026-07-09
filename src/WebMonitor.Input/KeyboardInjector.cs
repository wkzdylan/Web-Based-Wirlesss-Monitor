using System.Runtime.InteropServices;

namespace WebMonitor.Input;

public sealed class KeyboardInjector
{
    public void SendText(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;
        foreach (var ch in text)
        {
            SendChar(ch);
        }
    }

    public void Backspace()
    {
        SendVirtualKey(0x08);
    }

    public void Enter()
    {
        SendVirtualKey(0x0D);
    }

    private static void SendVirtualKey(ushort vk)
    {
        var inputs = new INPUT[2];
        inputs[0] = BuildVirtualKey(vk, false);
        inputs[1] = BuildVirtualKey(vk, true);
        SendInputs(inputs);
    }

    private static void SendChar(char ch)
    {
        if (ch == '\r')
            return;
        if (ch == '\n')
        {
            SendVirtualKey(0x0D);
            return;
        }

        short vk = VkKeyScan(ch);
        if (vk != -1)
        {
            SendMappedVirtualKey(vk);
            return;
        }

        var inputs = new INPUT[2];
        inputs[0] = BuildUnicodeKey(ch, false);
        inputs[1] = BuildUnicodeKey(ch, true);
        SendInputs(inputs);
    }

    private static void SendMappedVirtualKey(short mapping)
    {
        var vk = (ushort)(mapping & 0xff);
        var shiftState = (mapping >> 8) & 0xff;
        var inputs = new List<INPUT>(8);

        // Only use Shift/Ctrl/Alt modifiers that Windows reports for the mapped key.
        if ((shiftState & 1) != 0)
            inputs.Add(BuildVirtualKey(0x10, false)); // Shift down
        if ((shiftState & 2) != 0)
            inputs.Add(BuildVirtualKey(0x11, false)); // Ctrl down
        if ((shiftState & 4) != 0)
            inputs.Add(BuildVirtualKey(0x12, false)); // Alt down

        inputs.Add(BuildVirtualKey(vk, false));
        inputs.Add(BuildVirtualKey(vk, true));

        if ((shiftState & 4) != 0)
            inputs.Add(BuildVirtualKey(0x12, true)); // Alt up
        if ((shiftState & 2) != 0)
            inputs.Add(BuildVirtualKey(0x11, true)); // Ctrl up
        if ((shiftState & 1) != 0)
            inputs.Add(BuildVirtualKey(0x10, true)); // Shift up

        SendInputs(inputs.ToArray());
    }

    private static INPUT BuildUnicodeKey(char ch, bool keyUp)
    {
        return new INPUT
        {
            type = 1,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = 0,
                    wScan = ch,
                    dwFlags = keyUp ? 0x0004u | 0x0002u : 0x0004u,
                    time = 0,
                    dwExtraInfo = IntPtr.Zero
                }
            }
        };
    }

    private static INPUT BuildVirtualKey(ushort vk, bool keyUp)
    {
        return new INPUT
        {
            type = 1,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    wScan = 0,
                    dwFlags = keyUp ? 0x0002u : 0u,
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

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern short VkKeyScan(char ch);
}
