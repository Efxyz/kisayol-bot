namespace KisayolBot.Models;

/// <summary>
/// Uygulamanın kalıcı yapılandırma modeli.
/// </summary>
public sealed class AppConfig
{
    public bool StartWithWindows { get; set; } = true;
    public bool PreserveClipboard { get; set; } = true;
    public bool Paused { get; set; } = false;
    public int PasteDelayMs { get; set; } = 35;
    public int EnterDelayMs { get; set; } = 50;
    public int ClipboardRestoreDelayMs { get; set; } = 160;
    public List<ShortcutItem> Shortcuts { get; set; } = new();
}
