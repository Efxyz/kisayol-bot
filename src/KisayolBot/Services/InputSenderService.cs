using System.Runtime.InteropServices;

namespace KisayolBot.Services;

public interface IInputSender
{
    void ReleaseModifiers();
    void SendCtrlV();
    void SendEnter();
    void SendUnicodeChar(char ch);
    void SendBackspace();
}

/// <summary>
/// SendInput ile fiziksel basılı modifier tuşlarını serbest bırakır, Ctrl+V ve Enter gönderir.
/// </summary>
public sealed class Win32InputSender : IInputSender
{
    private static readonly (ushort Vk, bool Extended)[] ModifierKeys =
    [
        (Win32Native.VK_LSHIFT, false),
        (Win32Native.VK_RSHIFT, false),
        (Win32Native.VK_LCONTROL, false),
        (Win32Native.VK_RCONTROL, true),
        (Win32Native.VK_LMENU, false),
        (Win32Native.VK_RMENU, true),
        (Win32Native.VK_LWIN, true),
        (Win32Native.VK_RWIN, true)
    ];

    public void ReleaseModifiers()
    {
        var inputs = new List<Win32Native.INPUT>(ModifierKeys.Length);

        foreach (var (vk, extended) in ModifierKeys)
        {
            if ((Win32Native.GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                inputs.Add(CreateKeyInput(vk, isKeyUp: true, extended: extended));
            }
        }

        if (inputs.Count > 0)
        {
            Send(inputs.ToArray());
        }
    }

    public void SendCtrlV()
    {
        var inputs = new[]
        {
            CreateKeyInput(Win32Native.VK_CONTROL, isKeyUp: false),
            CreateKeyInput(Win32Native.VK_V, isKeyUp: false),
            CreateKeyInput(Win32Native.VK_V, isKeyUp: true),
            CreateKeyInput(Win32Native.VK_CONTROL, isKeyUp: true)
        };

        Send(inputs);
    }

    public void SendEnter()
    {
        var inputs = new[]
        {
            CreateKeyInput(Win32Native.VK_RETURN, isKeyUp: false),
            CreateKeyInput(Win32Native.VK_RETURN, isKeyUp: true)
        };

        Send(inputs);
    }

    public void SendUnicodeChar(char ch)
    {
        var inputs = new[]
        {
            new Win32Native.INPUT
            {
                type = Win32Native.INPUT_KEYBOARD,
                U = new Win32Native.INPUTUNION
                {
                    ki = new Win32Native.KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = ch,
                        dwFlags = Win32Native.KEYEVENTF_UNICODE,
                        time = 0,
                        dwExtraInfo = UIntPtr.Zero
                    }
                }
            },
            new Win32Native.INPUT
            {
                type = Win32Native.INPUT_KEYBOARD,
                U = new Win32Native.INPUTUNION
                {
                    ki = new Win32Native.KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = ch,
                        dwFlags = Win32Native.KEYEVENTF_UNICODE | Win32Native.KEYEVENTF_KEYUP,
                        time = 0,
                        dwExtraInfo = UIntPtr.Zero
                    }
                }
            }
        };

        Send(inputs);
    }

    public void SendBackspace()
    {
        var inputs = new[]
        {
            CreateKeyInput(Win32Native.VK_BACK, isKeyUp: false),
            CreateKeyInput(Win32Native.VK_BACK, isKeyUp: true)
        };

        Send(inputs);
    }

    private static Win32Native.INPUT CreateKeyInput(ushort vk, bool isKeyUp, bool extended = false)
    {
        var flags = isKeyUp ? Win32Native.KEYEVENTF_KEYUP : 0u;
        if (extended)
        {
            flags |= Win32Native.KEYEVENTF_EXTENDEDKEY;
        }

        var scanCode = (ushort)Win32Native.MapVirtualKeyW(vk, Win32Native.MAPVK_VK_TO_VSC);

        return new Win32Native.INPUT
        {
            type = Win32Native.INPUT_KEYBOARD,
            U = new Win32Native.INPUTUNION
            {
                ki = new Win32Native.KEYBDINPUT
                {
                    wVk = vk,
                    wScan = scanCode,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = UIntPtr.Zero
                }
            }
        };
    }

    private static void Send(Win32Native.INPUT[] inputs)
    {
        Win32Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Win32Native.INPUT>());
    }
}
