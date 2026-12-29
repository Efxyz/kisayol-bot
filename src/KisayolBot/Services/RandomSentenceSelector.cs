using KisayolBot.Models;

namespace KisayolBot.Services;

/// <summary>
/// Kısayol bazında bekleme (cooldown) kuralına uyarak rastgele cümle seçer.
/// Seçilen cümle, belirlenen sayıda (varsayılan 10) farklı yazı geçmeden tekrar seçilmez;
/// bekleme süresi dolduğunda diğer uygun cümlelerle birlikte tekrar eşit rastgele şans kazanır.
/// </summary>
public sealed class RandomSentenceSelector
{
    private readonly object _sync = new();
    private readonly Random _random;
    private readonly Dictionary<string, Queue<string>> _historyByShortcut = new();

    public RandomSentenceSelector(Random? random = null)
    {
        _random = random ?? Random.Shared;
    }

    public string? SelectNext(ShortcutItem item)
    {
        var sentences = GetCleanSentences(item);
        if (sentences.Count == 0)
        {
            return null;
        }

        if (sentences.Count == 1)
        {
            return sentences[0];
        }

        var effectiveCooldown = Math.Clamp(item.RepeatCooldown, 0, sentences.Count - 1);

        lock (_sync)
        {
            if (!_historyByShortcut.TryGetValue(item.Id, out var history))
            {
                history = new Queue<string>();
                _historyByShortcut[item.Id] = history;
            }

            while (history.Count > effectiveCooldown)
            {
                history.Dequeue();
            }

            List<string> eligible;
            if (effectiveCooldown == 0 || history.Count == 0)
            {
                eligible = sentences;
            }
            else
            {
                var excluded = new HashSet<string>(history, StringComparer.Ordinal);
                eligible = sentences.Where(s => !excluded.Contains(s)).ToList();
                if (eligible.Count == 0)
                {
                    eligible = sentences;
                }
            }

            var selected = eligible[_random.Next(eligible.Count)];

            if (effectiveCooldown > 0)
            {
                history.Enqueue(selected);
                while (history.Count > effectiveCooldown)
                {
                    history.Dequeue();
                }
            }

            return selected;
        }
    }

    public void ClearHistory(string shortcutId)
    {
        if (string.IsNullOrWhiteSpace(shortcutId))
        {
            return;
        }

        lock (_sync)
        {
            _historyByShortcut.Remove(shortcutId);
        }
    }

    public static List<string> GetCleanSentences(ShortcutItem item)
    {
        if (item.RandomSentences is null || item.RandomSentences.Count == 0)
        {
            return new List<string>();
        }

        return item.RandomSentences
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .ToList();
    }
}
