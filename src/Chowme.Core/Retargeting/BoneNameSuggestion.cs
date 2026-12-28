namespace Chowme.Core;

/// <summary>Suggests model bones for a humanoid slot by approximate name matching against the rig aliases.</summary>
public static class BoneNameSuggestion
{
    /// <summary>Minimum edit distance between any alias of the bone and any substring of the node name (case, spaces and separators are ignored).
    /// Aliases only accept a small number of errors for their length, so short aliases (for example one Japanese character) do not match unrelated names.</summary>
    public static int NameDistance(HumanBoneId bone, string nodeName)
    {
        string name = Normalize(nodeName);
        if (name.Length == 0) return int.MaxValue;
        int best = int.MaxValue;
        foreach (string alias in HumanoidRigDetector.AliasesFor(bone))
        {
            string normalized = Normalize(alias);
            if (normalized.Length == 0) continue;
            int tolerance = Math.Min(2, normalized.Length / 3);
            int distance = SubstringDistance(normalized, name);
            if (distance > tolerance) continue;
            if (distance < best) best = distance;
        }
        return best;
    }

    /// <summary>Orders the items so that names similar to the bone aliases come first, closest first; the other items keep their order.</summary>
    public static List<T> OrderBySuggestion<T>(HumanBoneId bone, IEnumerable<T> items, Func<T, string> displayName, int maxDistance = 4)
    {
        var list = items.ToList();
        var close = new List<(T Item, int Distance, int Order)>();
        for (int i = 0; i < list.Count; i++)
        {
            int distance = NameDistance(bone, displayName(list[i]));
            if (distance <= maxDistance) close.Add((list[i], distance, i));
        }
        close.Sort((x, y) => x.Distance != y.Distance ? x.Distance.CompareTo(y.Distance) : x.Order.CompareTo(y.Order));
        var result = new List<T>(list.Count);
        var chosen = new HashSet<int>();
        foreach (var c in close)
        {
            chosen.Add(c.Order);
            result.Add(c.Item);
        }
        for (int i = 0; i < list.Count; i++)
            if (!chosen.Contains(i)) result.Add(list[i]);
        return result;
    }

    /// <summary>Lower-case text with only letters and digits, so separators and rig prefixes do not hide a match.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var builder = new System.Text.StringBuilder(text.Length);
        foreach (char c in text)
            if (char.IsLetterOrDigit(c)) builder.Append(char.ToLowerInvariant(c));
        return builder.ToString();
    }

    /// <summary>Minimum Levenshtein distance between the pattern and any substring of the text.</summary>
    public static int SubstringDistance(string pattern, string text)
    {
        int m = pattern.Length, n = text.Length;
        if (m == 0) return 0;
        if (n == 0) return m;
        var previous = new int[n + 1];
        var current = new int[n + 1];
        // The pattern can start at any position of the text, so the first row is zero.
        for (int i = 1; i <= m; i++)
        {
            current[0] = i;
            for (int j = 1; j <= n; j++)
            {
                int cost = pattern[i - 1] == text[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        int best = int.MaxValue;
        for (int j = 0; j <= n; j++)
            if (previous[j] < best) best = previous[j];
        return best;
    }
}
