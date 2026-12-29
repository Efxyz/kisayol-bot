using KisayolBot.Models;

namespace KisayolBot.Services;

public enum MatchAction
{
    PassThrough,
    SuppressOnly,
    TriggerAndSuppress
}

public readonly record struct MatchResult(MatchAction Action, ShortcutItem? Shortcut);

/// <summary>
/// Klavye ve mouse olaylarını etkin kısayollarla eşleştiren saf durum makinesi.
/// Tekrar tetiklemeyi (key auto-repeat) ve debounce süresini yönetir.
/// </summary>
public sealed class TriggerMatcher
{
    public const long DefaultDebounceMs = 150;

    private readonly object _sync = new();
    private readonly long _debounceMs;
    private readonly HashSet<int> _suppressedKeys = new();
    private readonly HashSet<MouseTriggerButton> _suppressedMouseButtons = new();
    private readonly Dictionary<string, long> _lastTriggeredAtMs = new();

    private List<ShortcutItem> _shortcuts = new();
    private bool _isPaused;

    public TriggerMatcher(long debounceMs = DefaultDebounceMs)
    {
        _debounceMs = debounceMs;
    }

    public bool IsPaused
    {
        get
        {
            lock (_sync)
            {
                return _isPaused;
            }
        }
        set
        {
            lock (_sync)
            {
                _isPaused = value;
                if (value)
                {
                    _suppressedKeys.Clear();
                    _suppressedMouseButtons.Clear();
                }
            }
        }
    }

    public void UpdateShortcuts(IEnumerable<ShortcutItem> shortcuts)
    {
        lock (_sync)
        {
            _shortcuts = shortcuts.Select(s => s.Clone()).ToList();
        }
    }

    public void ResetSuppressed()
    {
        lock (_sync)
        {
            _suppressedKeys.Clear();
            _suppressedMouseButtons.Clear();
        }
    }

    public MatchResult HandleKeyDown(int vk, TriggerModifiers modifiers, long nowMs)
    {
        if (TriggerBinding.IsModifierVirtualKey(vk))
        {
            return new MatchResult(MatchAction.PassThrough, null);
        }

        lock (_sync)
        {
            if (_suppressedKeys.Contains(vk))
            {
                return new MatchResult(MatchAction.SuppressOnly, null);
            }

            if (_isPaused)
            {
                return new MatchResult(MatchAction.PassThrough, null);
            }

            var matched = FindEnabledKeyboardShortcut(vk, modifiers);
            if (matched is null)
            {
                return new MatchResult(MatchAction.PassThrough, null);
            }

            _suppressedKeys.Add(vk);

            if (IsDebounced(matched.Id, nowMs))
            {
                return new MatchResult(MatchAction.SuppressOnly, null);
            }

            _lastTriggeredAtMs[matched.Id] = nowMs;
            return new MatchResult(MatchAction.TriggerAndSuppress, matched.Clone());
        }
    }

    public MatchAction HandleKeyUp(int vk)
    {
        lock (_sync)
        {
            return _suppressedKeys.Remove(vk)
                ? MatchAction.SuppressOnly
                : MatchAction.PassThrough;
        }
    }

    public MatchResult HandleMouseDown(MouseTriggerButton button, TriggerModifiers modifiers, long nowMs)
    {
        if (button == MouseTriggerButton.None)
        {
            return new MatchResult(MatchAction.PassThrough, null);
        }

        lock (_sync)
        {
            if (_suppressedMouseButtons.Contains(button))
            {
                return new MatchResult(MatchAction.SuppressOnly, null);
            }

            if (_isPaused)
            {
                return new MatchResult(MatchAction.PassThrough, null);
            }

            var matched = FindEnabledMouseShortcut(button, modifiers);
            if (matched is null)
            {
                return new MatchResult(MatchAction.PassThrough, null);
            }

            _suppressedMouseButtons.Add(button);

            if (IsDebounced(matched.Id, nowMs))
            {
                return new MatchResult(MatchAction.SuppressOnly, null);
            }

            _lastTriggeredAtMs[matched.Id] = nowMs;
            return new MatchResult(MatchAction.TriggerAndSuppress, matched.Clone());
        }
    }

    public MatchAction HandleMouseUp(MouseTriggerButton button)
    {
        lock (_sync)
        {
            return _suppressedMouseButtons.Remove(button)
                ? MatchAction.SuppressOnly
                : MatchAction.PassThrough;
        }
    }

    private ShortcutItem? FindEnabledKeyboardShortcut(int vk, TriggerModifiers modifiers)
    {
        foreach (var item in _shortcuts)
        {
            if (!item.Enabled)
            {
                continue;
            }

            if (item.Trigger.Kind == TriggerKind.Keyboard &&
                item.Trigger.VirtualKey == vk &&
                item.Trigger.Modifiers == modifiers)
            {
                return item;
            }
        }

        return null;
    }

    private ShortcutItem? FindEnabledMouseShortcut(MouseTriggerButton button, TriggerModifiers modifiers)
    {
        foreach (var item in _shortcuts)
        {
            if (!item.Enabled)
            {
                continue;
            }

            if (item.Trigger.Kind == TriggerKind.Mouse &&
                item.Trigger.MouseButton == button &&
                item.Trigger.Modifiers == modifiers)
            {
                return item;
            }
        }

        return null;
    }

    private bool IsDebounced(string shortcutId, long nowMs)
    {
        if (!_lastTriggeredAtMs.TryGetValue(shortcutId, out var lastMs))
        {
            return false;
        }

        return nowMs - lastMs < _debounceMs;
    }
}
