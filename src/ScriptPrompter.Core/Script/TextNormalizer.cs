using System.Globalization;
using System.Text;

namespace ScriptPrompter.Core.Script;

/// <summary>
/// Turns raw text (from a script or a recogniser) into comparable word tokens:
/// lower case, no punctuation, apostrophes dropped, numbers spelled out.
/// Script text and recogniser output must go through the same normaliser.
/// </summary>
public static class TextNormalizer
{
    /// <summary>A raw word span found in the source text, before normalisation.</summary>
    public readonly record struct RawWord(string Text, int Start, int Length);

    /// <summary>Normalises free text into a list of tokens.</summary>
    public static IReadOnlyList<string> Tokenize(string text)
    {
        var result = new List<string>();
        foreach (var raw in SplitWords(text))
        {
            result.AddRange(NormalizeWord(raw.Text));
        }
        return result;
    }

    /// <summary>
    /// Splits text into word spans, keeping character offsets so tokens can be mapped
    /// back to what is shown on screen. Hyphens and slashes split words.
    /// </summary>
    public static IEnumerable<RawWord> SplitWords(string text)
    {
        int i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && !IsWordChar(text[i])) i++;
            if (i >= text.Length) yield break;
            int start = i;
            while (i < text.Length && (IsWordChar(text[i]) || IsInnerJoiner(text, i))) i++;
            yield return new RawWord(text[start..i], start, i - start);
        }
    }

    /// <summary>
    /// Normalises one raw word. May return zero tokens (pure punctuation) or several
    /// ("42" becomes "forty two", "&amp;" becomes "and").
    /// </summary>
    public static IReadOnlyList<string> NormalizeWord(string raw)
    {
        var lowered = raw.ToLowerInvariant();
        switch (lowered)
        {
            case "&": return ["and"];
            case "%": return ["percent"];
            case "+": return ["plus"];
            case "@": return ["at"];
        }

        // Numbers, optionally with thousands separators, currency or percent.
        var trimmed = lowered.Trim('$', '£', '€');
        bool percent = trimmed.EndsWith('%');
        if (percent) trimmed = trimmed[..^1];
        var digits = trimmed.Replace(",", "");
        if (digits.Length > 0 && digits.All(char.IsAsciiDigit) && digits.Length <= 9)
        {
            var words = NumberToWords(long.Parse(digits, CultureInfo.InvariantCulture));
            var list = words.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (percent) list.Add("percent");
            return list;
        }

        // Ordinals: "25th" becomes "twenty fifth".
        if (digits.Length > 2 && digits.Length <= 11 && digits[..^2].All(char.IsAsciiDigit)
            && digits[^2..] is "st" or "nd" or "rd" or "th")
        {
            var list = NumberToWords(long.Parse(digits[..^2], CultureInfo.InvariantCulture))
                .Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            list[^1] = ToOrdinal(list[^1]);
            return list;
        }

        // Decimals: "3.5" becomes "three point five".
        var dot = digits.IndexOf('.');
        if (dot > 0 && dot < digits.Length - 1 && digits.Count(c => c == '.') == 1
            && digits.Replace(".", "").All(char.IsAsciiDigit) && dot <= 9)
        {
            var list = NumberToWords(long.Parse(digits[..dot], CultureInfo.InvariantCulture))
                .Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            list.Add("point");
            list.AddRange(digits[(dot + 1)..].Select(d => Ones[d - '0']));
            if (percent) list.Add("percent");
            return list;
        }

        var sb = new StringBuilder(lowered.Length);
        foreach (var c in lowered.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }
        return sb.Length == 0 ? [] : [sb.ToString()];
    }

    /// <summary>Spells out a whole number in English, for example 1984 becomes "one thousand nine hundred eighty four".</summary>
    public static string NumberToWords(long n)
    {
        if (n == 0) return "zero";
        var parts = new List<string>();
        (long value, string name)[] scales = [(1_000_000_000, "billion"), (1_000_000, "million"), (1_000, "thousand")];
        foreach (var (value, name) in scales)
        {
            if (n >= value)
            {
                parts.Add(BelowThousand((int)(n / value)) + " " + name);
                n %= value;
            }
        }
        if (n > 0) parts.Add(BelowThousand((int)n));
        return string.Join(' ', parts);
    }

    /// <summary>"five" becomes "fifth", "twenty" becomes "twentieth".</summary>
    public static string ToOrdinal(string cardinal) => cardinal switch
    {
        "one" => "first",
        "two" => "second",
        "three" => "third",
        "five" => "fifth",
        "eight" => "eighth",
        "nine" => "ninth",
        "twelve" => "twelfth",
        _ when cardinal.EndsWith('y') => cardinal[..^1] + "ieth",
        _ => cardinal + "th",
    };

    private static readonly string[] Ones =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
        "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
    ];

    private static readonly string[] Tens =
        ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    private static string BelowThousand(int n)
    {
        var parts = new List<string>();
        if (n >= 100)
        {
            parts.Add(Ones[n / 100] + " hundred");
            n %= 100;
        }
        if (n >= 20)
        {
            parts.Add(Tens[n / 10]);
            n %= 10;
        }
        if (n > 0) parts.Add(Ones[n]);
        return string.Join(' ', parts);
    }

    private static bool IsWordChar(char c) =>
        char.IsLetterOrDigit(c) || c is '&' or '%' or '$' or '£' or '€' or '+' or '@';

    // Apostrophes, commas and dots inside a word ("don't", "1,000", "3.5") keep it together.
    private static bool IsInnerJoiner(string text, int i) =>
        text[i] is '\'' or '’' or ',' or '.'
        && i > 0 && i + 1 < text.Length
        && char.IsLetterOrDigit(text[i - 1]) && char.IsLetterOrDigit(text[i + 1])
        && (text[i] is '\'' or '’' || (char.IsAsciiDigit(text[i - 1]) && char.IsAsciiDigit(text[i + 1])));
}
