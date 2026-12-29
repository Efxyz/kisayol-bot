using System.Text.Json.Serialization;

namespace KisayolBot.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TriggerKind
{
    Keyboard,
    Mouse
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MouseTriggerButton
{
    None = 0,
    Left = 1,
    Right = 2,
    Middle = 3,
    XButton1 = 4,
    XButton2 = 5
}

[Flags]
public enum TriggerModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4
}

/// <summary>
/// Bir kısayol için klavye veya mouse tetikleyicisini temsil eder.
/// </summary>
public sealed class TriggerBinding : IEquatable<TriggerBinding>
{
    private const int VkBackspace = 0x08;
    private const int VkTab = 0x09;
    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;
    private const int VkSpace = 0x20;

    public TriggerKind Kind { get; set; } = TriggerKind.Keyboard;
    public int VirtualKey { get; set; }
    public MouseTriggerButton MouseButton { get; set; } = MouseTriggerButton.None;
    public TriggerModifiers Modifiers { get; set; } = TriggerModifiers.None;

    public static TriggerBinding FromKeyboard(int virtualKey, TriggerModifiers modifiers = TriggerModifiers.None) =>
        new()
        {
            Kind = TriggerKind.Keyboard,
            VirtualKey = virtualKey,
            MouseButton = MouseTriggerButton.None,
            Modifiers = modifiers
        };

    public static TriggerBinding FromMouse(MouseTriggerButton button, TriggerModifiers modifiers = TriggerModifiers.None) =>
        new()
        {
            Kind = TriggerKind.Mouse,
            VirtualKey = 0,
            MouseButton = button,
            Modifiers = modifiers
        };

    public TriggerBinding Clone() => new()
    {
        Kind = Kind,
        VirtualKey = VirtualKey,
        MouseButton = MouseButton,
        Modifiers = Modifiers
    };

    public static bool IsModifierVirtualKey(int vk) => vk switch
    {
        0x10 or 0x11 or 0x12 => true, // SHIFT, CONTROL, MENU
        0xA0 or 0xA1 => true,         // LSHIFT, RSHIFT
        0xA2 or 0xA3 => true,         // LCONTROL, RCONTROL
        0xA4 or 0xA5 => true,         // LMENU, RMENU
        0x5B or 0x5C => true,         // LWIN, RWIN
        _ => false
    };

    public bool IsBareLeftOrRightClick() =>
        Kind == TriggerKind.Mouse &&
        Modifiers == TriggerModifiers.None &&
        MouseButton is MouseTriggerButton.Left or MouseTriggerButton.Right;

    public bool IsBareTypingKey()
    {
        if (Kind != TriggerKind.Keyboard || Modifiers != TriggerModifiers.None)
        {
            return false;
        }

        return VirtualKey is (>= 'A' and <= 'Z')
            or (>= '0' and <= '9')
            or VkSpace
            or VkReturn
            or VkBackspace
            or VkTab;
    }

    public bool IsValid()
    {
        if (Kind == TriggerKind.Keyboard)
        {
            return VirtualKey > 0 && VirtualKey != VkEscape && !IsModifierVirtualKey(VirtualKey);
        }

        if (MouseButton == MouseTriggerButton.None)
        {
            return false;
        }

        if (MouseButton is MouseTriggerButton.Left or MouseTriggerButton.Right)
        {
            return Modifiers != TriggerModifiers.None;
        }

        return true;
    }

    public string ToDisplayString()
    {
        var parts = new List<string>(4);
        if (Modifiers.HasFlag(TriggerModifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(TriggerModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(TriggerModifiers.Shift)) parts.Add("Shift");

        if (Kind == TriggerKind.Mouse)
        {
            parts.Add(FormatMouseButton(MouseButton));
        }
        else
        {
            parts.Add(FormatVirtualKey(VirtualKey));
        }

        return string.Join(" + ", parts);
    }

    public static string FormatModifiersPrefix(TriggerModifiers modifiers)
    {
        var parts = new List<string>(3);
        if (modifiers.HasFlag(TriggerModifiers.Ctrl)) parts.Add("Ctrl");
        if (modifiers.HasFlag(TriggerModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(TriggerModifiers.Shift)) parts.Add("Shift");
        return string.Join(" + ", parts);
    }

    public static string FormatMouseButton(MouseTriggerButton button) => button switch
    {
        MouseTriggerButton.Left => "Sol Tık",
        MouseTriggerButton.Right => "Sağ Tık",
        MouseTriggerButton.Middle => "Orta Tık",
        MouseTriggerButton.XButton1 => "Mouse 4 (Geri)",
        MouseTriggerButton.XButton2 => "Mouse 5 (İleri)",
        _ => "Bilinmeyen Mouse"
    };

    public static string FormatVirtualKey(int vk)
    {
        if (vk is >= 0x70 and <= 0x87)
        {
            return $"F{vk - 0x70 + 1}";
        }

        if (vk is >= 'A' and <= 'Z')
        {
            return ((char)vk).ToString();
        }

        if (vk is >= '0' and <= '9')
        {
            return ((char)vk).ToString();
        }

        if (vk is >= 0x60 and <= 0x69)
        {
            return $"Numpad {vk - 0x60}";
        }

        return vk switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x13 => "Pause",
            0x14 => "Caps Lock",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "Page Up",
            0x22 => "Page Down",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "Sol Ok",
            0x26 => "Yukarı Ok",
            0x27 => "Sağ Ok",
            0x28 => "Aşağı Ok",
            0x2C => "Print Screen",
            0x2D => "Insert",
            0x2E => "Delete",
            0x6A => "Numpad *",
            0x6B => "Numpad +",
            0x6D => "Numpad -",
            0x6E => "Numpad .",
            0x6F => "Numpad /",
            0x90 => "Num Lock",
            0x91 => "Scroll Lock",
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            0xE2 => "<",
            _ => $"Tuş 0x{vk:X2}"
        };
    }

    public bool Equals(TriggerBinding? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;

        if (Kind != other.Kind || Modifiers != other.Modifiers)
        {
            return false;
        }

        return Kind == TriggerKind.Keyboard
            ? VirtualKey == other.VirtualKey
            : MouseButton == other.MouseButton;
    }

    public override bool Equals(object? obj) => Equals(obj as TriggerBinding);

    public override int GetHashCode() =>
        Kind == TriggerKind.Keyboard
            ? HashCode.Combine(Kind, VirtualKey, Modifiers)
            : HashCode.Combine(Kind, MouseButton, Modifiers);

    public override string ToString() => ToDisplayString();
}
