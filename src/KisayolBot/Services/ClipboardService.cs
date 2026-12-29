using System.Runtime.InteropServices;

namespace KisayolBot.Services;

public sealed record ClipboardSnapshot(string Text);

public interface IClipboardService
{
    ClipboardSnapshot? TryReadText();
    bool TryWriteText(string text, out uint sequenceAfterWrite);
    uint GetSequenceNumber();
}

/// <summary>
/// Win32 pano API'lerini yeniden deneme mekanizması ile güvenli biçimde sarar.
/// </summary>
public sealed class Win32ClipboardService : IClipboardService
{
    private const int MaxOpenAttempts = 8;
    private const int RetryDelayMs = 15;

    public uint GetSequenceNumber() => Win32Native.GetClipboardSequenceNumber();

    public ClipboardSnapshot? TryReadText()
    {
        if (!TryOpenClipboard())
        {
            return null;
        }

        try
        {
            if (!Win32Native.IsClipboardFormatAvailable(Win32Native.CF_UNICODETEXT))
            {
                return null;
            }

            var handle = Win32Native.GetClipboardData(Win32Native.CF_UNICODETEXT);
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            var ptr = Win32Native.GlobalLock(handle);
            if (ptr == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var text = Marshal.PtrToStringUni(ptr);
                return text is null ? null : new ClipboardSnapshot(text);
            }
            finally
            {
                Win32Native.GlobalUnlock(handle);
            }
        }
        finally
        {
            Win32Native.CloseClipboard();
        }
    }

    public bool TryWriteText(string text, out uint sequenceAfterWrite)
    {
        sequenceAfterWrite = 0;
        var chars = text.ToCharArray();
        var byteCount = (chars.Length + 1) * sizeof(char);

        var hGlobal = Win32Native.GlobalAlloc(Win32Native.GMEM_MOVEABLE, (UIntPtr)byteCount);
        if (hGlobal == IntPtr.Zero)
        {
            return false;
        }

        var locked = Win32Native.GlobalLock(hGlobal);
        if (locked == IntPtr.Zero)
        {
            Win32Native.GlobalFree(hGlobal);
            return false;
        }

        try
        {
            if (chars.Length > 0)
            {
                Marshal.Copy(chars, 0, locked, chars.Length);
            }

            Marshal.WriteInt16(locked, chars.Length * sizeof(char), 0);
        }
        finally
        {
            Win32Native.GlobalUnlock(hGlobal);
        }

        if (!TryOpenClipboard())
        {
            Win32Native.GlobalFree(hGlobal);
            return false;
        }

        try
        {
            if (!Win32Native.EmptyClipboard())
            {
                Win32Native.GlobalFree(hGlobal);
                return false;
            }

            var result = Win32Native.SetClipboardData(Win32Native.CF_UNICODETEXT, hGlobal);
            if (result == IntPtr.Zero)
            {
                Win32Native.GlobalFree(hGlobal);
                return false;
            }

            // SetClipboardData başarılı olduğunda hGlobal sahipliği Windows'a geçer; serbest bırakılmaz.
            hGlobal = IntPtr.Zero;
            sequenceAfterWrite = Win32Native.GetClipboardSequenceNumber();
            return true;
        }
        finally
        {
            Win32Native.CloseClipboard();
            if (hGlobal != IntPtr.Zero)
            {
                Win32Native.GlobalFree(hGlobal);
            }
        }
    }

    private static bool TryOpenClipboard()
    {
        for (var i = 0; i < MaxOpenAttempts; i++)
        {
            if (Win32Native.OpenClipboard(IntPtr.Zero))
            {
                return true;
            }

            Thread.Sleep(RetryDelayMs);
        }

        return false;
    }
}
