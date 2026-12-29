namespace KisayolBot.Models;

/// <summary>
/// Kayıtlı bir tetikleyici -> yapıştırılacak metin/link kuralını tanımlar.
/// </summary>
public sealed class ShortcutItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public TriggerBinding Trigger { get; set; } = new();
    public string Text { get; set; } = string.Empty;
    public bool PressEnter { get; set; } = true;
    public bool Enabled { get; set; } = true;
    public bool RandomMode { get; set; } = false;
    public List<string> RandomSentences { get; set; } = new();
    public int RepeatCooldown { get; set; } = 10;
    public bool HumanTyposEnabled { get; set; } = true;

    public ShortcutItem Clone() => new()
    {
        Id = Id,
        Name = Name,
        Trigger = Trigger.Clone(),
        Text = Text,
        PressEnter = PressEnter,
        Enabled = Enabled,
        RandomMode = RandomMode,
        RandomSentences = new List<string>(RandomSentences ?? new List<string>()),
        RepeatCooldown = RepeatCooldown,
        HumanTyposEnabled = HumanTyposEnabled
    };
}
