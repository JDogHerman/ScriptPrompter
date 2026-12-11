namespace ScriptPrompter.Core.Alignment;

/// <summary>
/// Fuzzy word comparison so that mis-heard words still match the script:
/// edit distance for spelling slips plus a Soundex key for sound-alikes.
/// </summary>
public static class WordSimilarity
{
    /// <summary>Similarity at or above which two words count as a match.</summary>
    public const double MatchThreshold = 0.75;

    /// <summary>Returns 0 (unrelated) to 1 (identical).</summary>
    public static double Score(string a, string b)
    {
        if (a == b) return 1.0;
        if (a.Length == 0 || b.Length == 0) return 0.0;

        int maxLen = Math.Max(a.Length, b.Length);
        double ratio = 1.0 - (double)Levenshtein(a, b) / maxLen;

        // Sound-alikes of similar length only: Soundex keys only the first four consonant groups,
        // so "riverside" and "riversidearts" would otherwise match.
        if (a.Length >= 4 && b.Length >= 4 && Math.Min(a.Length, b.Length) * 4 >= maxLen * 3 && Soundex(a) == Soundex(b))
        {
            ratio = Math.Max(ratio, 0.85);
        }
        return ratio;
    }

    public static bool IsMatch(string a, string b) => Score(a, b) >= MatchThreshold;

    /// <summary>Spelling-only similarity (edit distance, no sound-alike boost), 0 to 1.</summary>
    public static double SpellingScore(string a, string b)
    {
        if (a == b) return 1.0;
        int maxLen = Math.Max(a.Length, b.Length);
        return maxLen == 0 ? 0 : 1.0 - (double)Levenshtein(a, b) / maxLen;
    }

    public static int Levenshtein(string a, string b)
    {
        Span<int> prev = stackalloc int[b.Length + 1];
        Span<int> cur = stackalloc int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            cur.CopyTo(prev);
        }
        return prev[b.Length];
    }

    /// <summary>Classic American Soundex (letter plus three digits).</summary>
    public static string Soundex(string word)
    {
        if (word.Length == 0) return "";
        Span<char> key = stackalloc char[4];
        key[0] = char.ToUpperInvariant(word[0]);
        int n = 1;
        char last = Code(word[0]);
        for (int i = 1; i < word.Length && n < 4; i++)
        {
            char c = word[i];
            char code = Code(c);
            if (code != '0' && code != last) key[n++] = code;
            if (c is not ('h' or 'w')) last = code;
        }
        while (n < 4) key[n++] = '0';
        return new string(key);
    }

    private static char Code(char c) => c switch
    {
        'b' or 'f' or 'p' or 'v' => '1',
        'c' or 'g' or 'j' or 'k' or 'q' or 's' or 'x' or 'z' => '2',
        'd' or 't' => '3',
        'l' => '4',
        'm' or 'n' => '5',
        'r' => '6',
        _ => '0',
    };
}
