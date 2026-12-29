using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using KisayolBot.Models;

namespace KisayolBot.Services;

/// <summary>
/// Sistem genelinde düşük seviyeli klavye ve mouse hook'larını yönetir.
/// Hook callback içinde asla bloklama yapmaz.
/// </summary>
public sealed class GlobalInputHookService : IDisposable
{
    private readonly TriggerMatcher _matcher;
    private readonly Dispatcher _dispatcher;
    private readonly BotLogger _logger;

    private readonly Win32Native.HookProc _keyboardProc;
    private readonly Win32Native.HookProc _mouseProc;

    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;

    private volatile bool _isCapturing;
    private readonly object _captureSync = new();
    private readonly HashSet<int> _captureSuppressedKeys = new();
    private readonly HashSet<MouseTriggerButton> _captureSuppressedMouse = new();

    public GlobalInputHookService(TriggerMatcher matcher, Dispatcher dispatcher, BotLogger logger)
    {
        _matcher = matcher;
        _dispatcher = dispatcher;
        _logger = logger;
        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
    }

    public bool IsInstalled => _keyboardHook != IntPtr.Zero && _mouseHook != IntPtr.Zero;
    public bool IsCapturing => _isCapturing;

    public event Action<ShortcutItem>? ShortcutTriggered;
    public event Action? ActiveTypingCancelRequested;
    public event Action<TriggerBinding>? CaptureCompleted;
    public event Action? CaptureCancelled;
    public event Action<string>? CaptureRejected;
    public event Action<string>? CapturePreviewChanged;

    public void Install()
    {
        if (IsInstalled)
        {
            return;
        }

        var moduleHandle = Win32Native.GetModuleHandleW(null);

        _keyboardHook = Win32Native.SetWindowsHookExW(
            Win32Native.WH_KEYBOARD_LL,
            _keyboardProc,
            moduleHandle,
            0);

        if (_keyboardHook == IntPtr.Zero)
        {
            var err = Marshal.GetLastWin32Error();
            throw new Win32Exception(err, $"Klavye hook kurulamadı (Win32 {err}).");
        }

        _mouseHook = Win32Native.SetWindowsHookExW(
            Win32Native.WH_MOUSE_LL,
            _mouseProc,
            moduleHandle,
            0);

        if (_mouseHook == IntPtr.Zero)
        {
            var err = Marshal.GetLastWin32Error();
            Uninstall();
            throw new Win32Exception(err, $"Mouse hook kurulamadı (Win32 {err}).");
        }
    }

    public void Uninstall()
    {
        if (_keyboardHook != IntPtr.Zero)
        {
            Win32Native.UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }

        if (_mouseHook != IntPtr.Zero)
        {
            Win32Native.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }

    public void BeginCapture()
    {
        lock (_captureSync)
        {
            _captureSuppressedKeys.Clear();
            _captureSuppressedMouse.Clear();
            _matcher.ResetSuppressed();
            _isCapturing = true;
        }
    }

    public void CancelCapture()
    {
        lock (_captureSync)
        {
            _isCapturing = false;
            _matcher.ResetSuppressed();
        }
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
        {
            return Win32Native.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        try
        {
            var info = Marshal.PtrToStructure<Win32Native.KBDLLHOOKSTRUCT>(lParam);
            if ((info.flags & Win32Native.LLKHF_INJECTED) != 0)
            {
                return Win32Native.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
            }

            var msg = (int)wParam;
            var vk = (int)info.vkCode;
            var isDown = msg is Win32Native.WM_KEYDOWN or Win32Native.WM_SYSKEYDOWN;
            var isUp = msg is Win32Native.WM_KEYUP or Win32Native.WM_SYSKEYUP;

            if (!isDown && !isUp)
            {
                return Win32Native.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
            }

            if (isUp)
            {
                lock (_captureSync)
                {
                    if (_captureSuppressedKeys.Remove(vk))
                    {
                        return (IntPtr)1;
                    }
                }

                if (_isCapturing && TriggerBinding.IsModifierVirtualKey(vk))
                {
                    var remaining = GetCurrentModifiers() & ~ModifierBitForVk(vk);
                    var preview = TriggerBinding.FormatModifiersPrefix(remaining);
                    Dispatch(() => CapturePreviewChanged?.Invoke(preview));
                    return Win32Native.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
                }

                if (!_isCapturing && _matcher.HandleKeyUp(vk) != MatchAction.PassThrough)
                {
                    return (IntPtr)1;
                }

                return Win32Native.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
            }

            // isDown
            if (_isCapturing)
            {
                var modifiers = GetCurrentModifiers();

                if (TriggerBinding.IsModifierVirtualKey(vk))
                {
                    var previewModifiers = modifiers | ModifierBitForVk(vk);
                    var preview = TriggerBinding.FormatModifiersPrefix(previewModifiers);
                    Dispatch(() => CapturePreviewChanged?.Invoke(preview));
                    return Win32Native.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
                }

                if (vk == 0x1B && modifiers == TriggerModifiers.None) // ESC iptal
                {
                    lock (_captureSync)
                    {
                        _captureSuppressedKeys.Add(vk);
                        _isCapturing = false;
                        _matcher.ResetSuppressed();
                    }

                    Dispatch(() => CaptureCancelled?.Invoke());
                    return (IntPtr)1;
                }

                var binding = TriggerBinding.FromKeyboard(vk, modifiers);
                if (!binding.IsValid())
                {
                    Dispatch(() => CaptureRejected?.Invoke("Bu tuş atanamaz. Lütfen başka bir tuş seçin."));
                    return (IntPtr)1;
                }

                lock (_captureSync)
                {
                    _captureSuppressedKeys.Add(vk);
                    _isCapturing = false;
                    _matcher.ResetSuppressed();
                }

                Dispatch(() => CaptureCompleted?.Invoke(binding));
                return (IntPtr)1;
            }

            // Normal çalışma modu
            if (vk == 0x1B) // Fiziksel ESC: aktif insan yazımı varsa iptal sinyali gönder (olayı engelleme)
            {
                ActiveTypingCancelRequested?.Invoke();
            }

            var match = _matcher.HandleKeyDown(vk, GetCurrentModifiers(), Environment.TickCount64);
            if (match.Action == MatchAction.TriggerAndSuppress && match.Shortcut is not null)
            {
                ShortcutTriggered?.Invoke(match.Shortcut);
                return (IntPtr)1;
            }

            if (match.Action == MatchAction.SuppressOnly)
            {
                return (IntPtr)1;
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Klavye hook işlem hatası", ex);
        }

        return Win32Native.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (int)wParam == Win32Native.WM_MOUSEMOVE)
        {
            return Win32Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        if (nCode < 0)
        {
            return Win32Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        try
        {
            var info = Marshal.PtrToStructure<Win32Native.MSLLHOOKSTRUCT>(lParam);
            if ((info.flags & Win32Native.LLMHF_INJECTED) != 0)
            {
                return Win32Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            }

            if (!TryParseMouseMessage((int)wParam, info.mouseData, out var button, out var isDown))
            {
                return Win32Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            }

            if (!isDown)
            {
                lock (_captureSync)
                {
                    if (_captureSuppressedMouse.Remove(button))
                    {
                        return (IntPtr)1;
                    }
                }

                if (!_isCapturing && _matcher.HandleMouseUp(button) != MatchAction.PassThrough)
                {
                    return (IntPtr)1;
                }

                return Win32Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            }

            // Mouse Down
            if (_isCapturing)
            {
                var modifiers = GetCurrentModifiers();

                // Yalın sol tık UI butonlarına (ör. İptal) tıklamaya izin vermelidir.
                if (button == MouseTriggerButton.Left && modifiers == TriggerModifiers.None)
                {
                    return Win32Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                }

                if (button == MouseTriggerButton.Right && modifiers == TriggerModifiers.None)
                {
                    lock (_captureSync)
                    {
                        _captureSuppressedMouse.Add(button);
                    }

                    Dispatch(() => CaptureRejected?.Invoke(
                        "Sol ve Sağ tık tek başına atanamaz. Ctrl, Alt veya Shift ile birlikte kullanın ya da Orta/Yan (Mouse 4-5) tuş seçin."));
                    return (IntPtr)1;
                }

                var binding = TriggerBinding.FromMouse(button, modifiers);
                lock (_captureSync)
                {
                    _captureSuppressedMouse.Add(button);
                    _isCapturing = false;
                    _matcher.ResetSuppressed();
                }

                Dispatch(() => CaptureCompleted?.Invoke(binding));
                return (IntPtr)1;
            }

            // Normal çalışma modu
            var match = _matcher.HandleMouseDown(button, GetCurrentModifiers(), Environment.TickCount64);
            if (match.Action == MatchAction.TriggerAndSuppress && match.Shortcut is not null)
            {
                ShortcutTriggered?.Invoke(match.Shortcut);
                return (IntPtr)1;
            }

            if (match.Action == MatchAction.SuppressOnly)
            {
                return (IntPtr)1;
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Mouse hook işlem hatası", ex);
        }

        return Win32Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private static bool TryParseMouseMessage(int msg, uint mouseData, out MouseTriggerButton button, out bool isDown)
    {
        switch (msg)
        {
            case Win32Native.WM_LBUTTONDOWN:
                button = MouseTriggerButton.Left;
                isDown = true;
                return true;
            case Win32Native.WM_LBUTTONUP:
                button = MouseTriggerButton.Left;
                isDown = false;
                return true;
            case Win32Native.WM_RBUTTONDOWN:
                button = MouseTriggerButton.Right;
                isDown = true;
                return true;
            case Win32Native.WM_RBUTTONUP:
                button = MouseTriggerButton.Right;
                isDown = false;
                return true;
            case Win32Native.WM_MBUTTONDOWN:
                button = MouseTriggerButton.Middle;
                isDown = true;
                return true;
            case Win32Native.WM_MBUTTONUP:
                button = MouseTriggerButton.Middle;
                isDown = false;
                return true;
            case Win32Native.WM_XBUTTONDOWN:
            case Win32Native.WM_XBUTTONUP:
                var xButton = (mouseData >> 16) & 0xFFFF;
                button = xButton switch
                {
                    1 => MouseTriggerButton.XButton1,
                    2 => MouseTriggerButton.XButton2,
                    _ => MouseTriggerButton.None
                };
                isDown = msg == Win32Native.WM_XBUTTONDOWN;
                return button != MouseTriggerButton.None;
            default:
                button = MouseTriggerButton.None;
                isDown = false;
                return false;
        }
    }

    private static TriggerModifiers GetCurrentModifiers()
    {
        var mods = TriggerModifiers.None;
        if ((Win32Native.GetAsyncKeyState(Win32Native.VK_CONTROL) & 0x8000) != 0) mods |= TriggerModifiers.Ctrl;
        if ((Win32Native.GetAsyncKeyState(0x12) & 0x8000) != 0) mods |= TriggerModifiers.Alt;
        if ((Win32Native.GetAsyncKeyState(0x10) & 0x8000) != 0) mods |= TriggerModifiers.Shift;
        return mods;
    }

    private static TriggerModifiers ModifierBitForVk(int vk) => vk switch
    {
        0x11 or 0xA2 or 0xA3 => TriggerModifiers.Ctrl,
        0x12 or 0xA4 or 0xA5 => TriggerModifiers.Alt,
        0x10 or 0xA0 or 0xA1 => TriggerModifiers.Shift,
        _ => TriggerModifiers.None
    };

    private void Dispatch(Action action)
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        _dispatcher.BeginInvoke(action);
    }

    public void Dispose()
    {
        Uninstall();
    }
}
