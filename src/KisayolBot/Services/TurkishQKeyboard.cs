using System.Globalization;

namespace KisayolBot.Services;

/// <summary>
/// Gerçek Türkçe Q klavye fiziksel tuş koordinatları üzerinden yakın komşu tuş haritası sağlar.
/// </summary>
public static class TurkishQKeyboard
{
    private const double MaxNeighborDistance = 1.38;
    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly Dictionary<char, char[]> Neighbors = BuildNeighborMap();

    public static IReadOnlyList<char> GetNeighbors(char ch)
    {
        var lower = char.ToLower(ch, TurkishCulture);
        return Neighbors.TryGetValue(lower, out var list) ? list : Array.Empty<char>();
    }

    public static char? GetRandomNeighbor(char target, Random rng)
    {
        var lower = char.ToLower(target, TurkishCulture);
        if (!Neighbors.TryGetValue(lower, out var allNeighbors) || allNeighbors.Length == 0)
        {
            return null;
        }

        char chosen;
        if (char.IsLetter(target))
        {
            var letterNeighbors = allNeighbors.Where(char.IsLetter).ToArray();
            var pool = letterNeighbors.Length > 0 ? letterNeighbors : allNeighbors;
            chosen = pool[rng.Next(pool.Length)];
        }
        else
        {
            chosen = allNeighbors[rng.Next(allNeighbors.Length)];
        }

        return char.IsUpper(target)
            ? char.ToUpper(chosen, TurkishCulture)
            : chosen;
    }

    private static Dictionary<char, char[]> BuildNeighborMap()
    {
        (string Keys, double Y, double XOffset)[] rows =
        [
            ("1234567890*-", 0.0, 0.0),
            ("qwertyuıopğü", 1.0, 0.5),
            ("asdfghjklşi,", 2.0, 0.75),
            ("zxcvbnmöç.",   3.0, 1.25)
        ];

        var positions = new List<(char Key, double X, double Y)>(48);
        foreach (var (keys, y, xOffset) in rows)
        {
            for (var i = 0; i < keys.Length; i++)
            {
                positions.Add((keys[i], xOffset + i, y));
            }
        }

        var map = new Dictionary<char, char[]>(positions.Count);
        foreach (var current in positions)
        {
            var list = new List<char>(8);
            foreach (var candidate in positions)
            {
                if (candidate.Key == current.Key)
                {
                    continue;
                }

                var dx = candidate.X - current.X;
                var dy = candidate.Y - current.Y;
                var dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist <= MaxNeighborDistance)
                {
                    list.Add(candidate.Key);
                }
            }

            map[current.Key] = list.ToArray();
        }

        return map;
    }
}
