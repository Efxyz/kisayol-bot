using System.Text;

namespace KisayolBot.Services;

public enum TypingStepKind
{
    TypeChar,
    Backspace,
    Pause
}

public readonly record struct TypingStep(TypingStepKind Kind, char Character, int DelayBeforeMs);

/// <summary>
/// Bir cümleyi insan hızında ve isteğe bağlı Türkçe Q klavye hataları/düzeltmeleri ile
/// deterministik (tohumlanabilir) yazım adımlarına dönüştürür.
/// </summary>
public sealed class HumanTypingPlanner
{
    private const int MaxLastingTyposPerSentence = 2;
    private const double WordStumbleChance = 0.06;
    private const double CharTypoChance = 0.045;
    private const double WordPauseChance = 0.08;

    public IReadOnlyList<TypingStep> BuildPlan(string sentence, bool enableTypos, Random? rng = null)
    {
        rng ??= Random.Shared;
        var steps = new List<TypingStep>(sentence.Length * 2);
        var lastingTyposInSentence = 0;

        var segments = SplitWhitespaceSegments(sentence);
        foreach (var (text, isWhitespace) in segments)
        {
            if (isWhitespace)
            {
                for (var i = 0; i < text.Length; i++)
                {
                    var ch = text[i];
                    var delay = ch == ' '
                        ? NextCharDelayMs(rng) + rng.Next(25, 70)
                        : NextCharDelayMs(rng) + rng.Next(50, 120);

                    if (ch == ' ' && rng.NextDouble() < WordPauseChance)
                    {
                        delay += rng.Next(150, 300);
                    }

                    steps.Add(new TypingStep(TypingStepKind.TypeChar, ch, delay));
                }

                continue;
            }

            if (IsUrlSegment(text))
            {
                AppendSegment(steps, text, isUrl: true, enableTypos, rng, ref lastingTyposInSentence);
                continue;
            }

            // Kelime ile kenarındaki noktalama işaretlerini ayır
            var start = 0;
            while (start < text.Length && !char.IsLetterOrDigit(text[start]))
            {
                steps.Add(new TypingStep(TypingStepKind.TypeChar, text[start], NextCharDelayMs(rng)));
                start++;
            }

            var end = text.Length;
            while (end > start && !char.IsLetterOrDigit(text[end - 1]))
            {
                end--;
            }

            if (end > start)
            {
                var word = text[start..end];
                AppendSegment(steps, word, isUrl: false, enableTypos, rng, ref lastingTyposInSentence);
            }

            for (var i = end; i < text.Length; i++)
            {
                var extraPause = IsSentenceEndingPunctuation(text[i]) ? rng.Next(45, 130) : rng.Next(15, 55);
                steps.Add(new TypingStep(TypingStepKind.TypeChar, text[i], NextCharDelayMs(rng) + extraPause));
            }
        }

        return steps;
    }

    public static string SimulateSteps(IEnumerable<TypingStep> steps)
    {
        var sb = new StringBuilder();
        foreach (var step in steps)
        {
            switch (step.Kind)
            {
                case TypingStepKind.TypeChar:
                    sb.Append(step.Character);
                    break;
                case TypingStepKind.Backspace:
                    if (sb.Length > 0)
                    {
                        sb.Length--;
                    }
                    break;
                case TypingStepKind.Pause:
                    break;
            }
        }

        return sb.ToString();
    }

    private static void AppendSegment(
        List<TypingStep> steps,
        string word,
        bool isUrl,
        bool enableTypos,
        Random rng,
        ref int lastingTyposInSentence)
    {
        if (!enableTypos || word.Length < 3 || ContainsSurrogate(word))
        {
            AppendCleanWord(steps, word, rng);
            return;
        }

        // URL olmayan >= 4 harfli kelimelerde çoklu hata tökezlemesi: silip baştan yaz
        if (!isUrl && word.Length >= 4 && rng.NextDouble() < WordStumbleChance)
        {
            AppendStumbleAndRetype(steps, word, rng);
            return;
        }

        var typosInWord = 0;
        var charsTypedInWord = 0;

        for (var i = 0; i < word.Length; i++)
        {
            var target = word[i];
            var neighbor = char.IsLetter(target) ? TurkishQKeyboard.GetRandomNeighbor(target, rng) : null;

            if (neighbor is null || rng.NextDouble() >= CharTypoChance)
            {
                steps.Add(new TypingStep(TypingStepKind.TypeChar, target, NextCharDelayMs(rng)));
                charsTypedInWord++;
                continue;
            }

            var wrongChar = neighbor.Value;
            var roll = rng.NextDouble();

            // %20 ufak kalıcı yanlışlık (URL değilse, cümlede <2 ise, bu kelimede henüz hata yoksa)
            if (roll >= 0.65 && roll < 0.85 &&
                !isUrl &&
                lastingTyposInSentence < MaxLastingTyposPerSentence &&
                typosInWord == 0)
            {
                steps.Add(new TypingStep(TypingStepKind.TypeChar, wrongChar, NextCharDelayMs(rng)));
                charsTypedInWord++;
                typosInWord++;
                lastingTyposInSentence++;
                continue;
            }

            // %15 veya kelimede 2. hata birikimi: çoklu hata -> tüm kelimeyi sil ve baştan temiz yaz
            if (roll >= 0.85 || typosInWord >= 1)
            {
                steps.Add(new TypingStep(TypingStepKind.TypeChar, wrongChar, NextCharDelayMs(rng)));
                charsTypedInWord++;

                var extraWrongCount = rng.Next(1, 3);
                for (var e = 0; e < extraWrongCount; e++)
                {
                    var refIndex = Math.Min(i + 1 + e, word.Length - 1);
                    var extraWrong = TurkishQKeyboard.GetRandomNeighbor(word[refIndex], rng) ?? wrongChar;
                    steps.Add(new TypingStep(TypingStepKind.TypeChar, extraWrong, NextCharDelayMs(rng)));
                    charsTypedInWord++;
                }

                AppendEraseWordAndRetype(steps, charsTypedInWord, word, rng);
                return;
            }

            // %65 hızlı düzeltme: yanlış tuşa bas, 0-1 karakter sonra fark edip sil ve doğrusunu yaz
            steps.Add(new TypingStep(TypingStepKind.TypeChar, wrongChar, NextCharDelayMs(rng)));
            var typedLookahead = false;
            if (i + 1 < word.Length && rng.NextDouble() < 0.4)
            {
                steps.Add(new TypingStep(TypingStepKind.TypeChar, word[i + 1], NextCharDelayMs(rng)));
                typedLookahead = true;
            }

            steps.Add(new TypingStep(TypingStepKind.Pause, '\0', rng.Next(150, 300)));
            if (typedLookahead)
            {
                steps.Add(new TypingStep(TypingStepKind.Backspace, '\0', rng.Next(45, 75)));
            }

            steps.Add(new TypingStep(TypingStepKind.Backspace, '\0', rng.Next(45, 75)));
            steps.Add(new TypingStep(TypingStepKind.TypeChar, target, NextCharDelayMs(rng) + rng.Next(20, 60)));
            charsTypedInWord++;

            if (typedLookahead)
            {
                steps.Add(new TypingStep(TypingStepKind.TypeChar, word[i + 1], NextCharDelayMs(rng)));
                charsTypedInWord++;
                i++;
            }
        }
    }

    private static void AppendStumbleAndRetype(List<TypingStep> steps, string word, Random rng)
    {
        var splitAt = rng.Next(1, Math.Max(2, word.Length - 1));
        var typed = 0;

        for (var i = 0; i < splitAt; i++)
        {
            steps.Add(new TypingStep(TypingStepKind.TypeChar, word[i], NextCharDelayMs(rng)));
            typed++;
        }

        var wrongCount = rng.Next(2, 4);
        for (var i = 0; i < wrongCount; i++)
        {
            var refChar = word[Math.Min(splitAt + i, word.Length - 1)];
            var wrong = TurkishQKeyboard.GetRandomNeighbor(refChar, rng)
                        ?? TurkishQKeyboard.GetRandomNeighbor('e', rng)
                        ?? refChar;
            steps.Add(new TypingStep(TypingStepKind.TypeChar, wrong, NextCharDelayMs(rng)));
            typed++;
        }

        AppendEraseWordAndRetype(steps, typed, word, rng);
    }

    private static void AppendEraseWordAndRetype(List<TypingStep> steps, int charsToErase, string word, Random rng)
    {
        // Hatayı fark etme duraksaması
        steps.Add(new TypingStep(TypingStepKind.Pause, '\0', rng.Next(240, 440)));

        for (var b = 0; b < charsToErase; b++)
        {
            steps.Add(new TypingStep(TypingStepKind.Backspace, '\0', rng.Next(45, 75)));
        }

        // Yeniden yazmadan önce kısa nefes payı
        steps.Add(new TypingStep(TypingStepKind.Pause, '\0', rng.Next(130, 230)));
        AppendCleanWord(steps, word, rng);
    }

    private static void AppendCleanWord(List<TypingStep> steps, string word, Random rng)
    {
        for (var i = 0; i < word.Length; i++)
        {
            var ch = word[i];
            var isLowSurrogate = char.IsLowSurrogate(ch) && i > 0 && char.IsHighSurrogate(word[i - 1]);
            var delay = isLowSurrogate ? 0 : NextCharDelayMs(rng);
            steps.Add(new TypingStep(TypingStepKind.TypeChar, ch, delay));
        }
    }

    private static int NextCharDelayMs(Random rng)
    {
        // Üçgen dağılım ile doğal insan hızı: çoğu vuruş ~55–125 ms arası, nadiren biraz daha yavaş
        var sample = (rng.Next(40, 125) + rng.Next(45, 145)) / 2;
        if (rng.NextDouble() < 0.12)
        {
            sample += rng.Next(30, 65);
        }

        return Math.Clamp(sample, 35, 220);
    }

    private static bool ContainsSurrogate(string text)
    {
        foreach (var ch in text)
        {
            if (char.IsSurrogate(ch))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUrlSegment(string segment) =>
        segment.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        segment.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
        segment.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ||
        segment.Contains("://", StringComparison.Ordinal);

    private static bool IsSentenceEndingPunctuation(char ch) =>
        ch is '.' or '!' or '?' or ':' or ';';

    private static List<(string Text, bool IsWhitespace)> SplitWhitespaceSegments(string text)
    {
        var list = new List<(string, bool)>();
        if (string.IsNullOrEmpty(text))
        {
            return list;
        }

        var start = 0;
        var currentIsWs = char.IsWhiteSpace(text[0]);

        for (var i = 1; i < text.Length; i++)
        {
            var isWs = char.IsWhiteSpace(text[i]);
            if (isWs != currentIsWs)
            {
                list.Add((text[start..i], currentIsWs));
                start = i;
                currentIsWs = isWs;
            }
        }

        list.Add((text[start..], currentIsWs));
        return list;
    }
}
