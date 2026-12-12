namespace ScriptPrompter.Core.Script;

/// <summary>
/// A script on the quick start screen. <see cref="Pasted"/> scripts are copies the app saved itself
/// (so a last-minute paste is not lost); the app deletes those files when they leave the list.
/// </summary>
public sealed record RecentScript(string Path, string Title, DateTime OpenedUtc, int Words, bool Pasted = false);

/// <summary>Most recently opened scripts, newest first, one entry per file.</summary>
public sealed class RecentScriptList
{
    public const int DefaultCapacity = 12;

    private readonly List<RecentScript> _items = [];

    public RecentScriptList(IEnumerable<RecentScript>? items = null, int capacity = DefaultCapacity)
    {
        Capacity = Math.Max(1, capacity);
        foreach (var item in items ?? [])
        {
            // Settings may have been edited by hand or written by an older version: keep it tidy.
            if (string.IsNullOrWhiteSpace(item.Path) || IndexOf(item.Path) >= 0) continue;
            if (_items.Count < Capacity) _items.Add(item);
        }
    }

    public int Capacity { get; }

    public IReadOnlyList<RecentScript> Items => _items;

    /// <summary>
    /// Puts <paramref name="entry"/> at the top, replacing any entry for the same file.
    /// Returns the entries that fell off the end, so their pasted copies can be deleted.
    /// </summary>
    public IReadOnlyList<RecentScript> Touch(RecentScript entry)
    {
        int existing = IndexOf(entry.Path);
        if (existing >= 0) _items.RemoveAt(existing);
        _items.Insert(0, entry);
        if (_items.Count <= Capacity) return [];
        var evicted = _items.GetRange(Capacity, _items.Count - Capacity);
        _items.RemoveRange(Capacity, _items.Count - Capacity);
        return evicted;
    }

    /// <summary>Removes the entry for <paramref name="path"/>; returns it, or null if it was not listed.</summary>
    public RecentScript? Remove(string path)
    {
        int index = IndexOf(path);
        if (index < 0) return null;
        var removed = _items[index];
        _items.RemoveAt(index);
        return removed;
    }

    /// <summary>Drops entries whose file is gone (moved, deleted, or on a drive that is not attached).</summary>
    public IReadOnlyList<RecentScript> Prune(Func<string, bool> exists)
    {
        var gone = _items.Where(i => !exists(i.Path)).ToList();
        _items.RemoveAll(gone.Contains);
        return gone;
    }

    // Windows paths are case-insensitive, and the same file can be reached as C:\a\..\b.txt or C:\b.txt.
    private int IndexOf(string path) =>
        _items.FindIndex(i => string.Equals(Normalize(i.Path), Normalize(path), StringComparison.OrdinalIgnoreCase));

    private static string Normalize(string path)
    {
        try
        {
            return System.IO.Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.IO.PathTooLongException)
        {
            return path;
        }
    }
}

/// <summary>Wording for the quick start screen.</summary>
public static class RecentScriptText
{
    /// <summary>Speaking rate used for the "about N min" estimate before the speaker has been timed.</summary>
    public const double TypicalWordsPerMinute = 150;

    /// <summary>
    /// A short name for pasted text: its first line with words in it, cut at a word near
    /// <paramref name="maxLength"/>. Whole-line [directions] are skipped, since they are not what the speaker reads.
    /// </summary>
    public static string TitleOf(string text, int maxLength = 60)
    {
        string? line = null;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            string candidate = string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (!candidate.Any(char.IsLetterOrDigit)) continue;
            if (IsDirection(candidate)) continue;
            line = candidate;
            break;
        }
        if (line is null) return "Pasted script";
        if (line.Length <= maxLength) return line;
        int cut = line.LastIndexOf(' ', maxLength);
        if (cut < maxLength / 2) cut = maxLength;
        return line[..cut].TrimEnd(',', ';', ':', '-', ' ') + "…";
    }

    private static bool IsDirection(string line) =>
        (line.StartsWith('[') && line.EndsWith(']')) || (line.StartsWith('(') && line.EndsWith(')'));

    /// <summary>"214 words · about 1½ min", using a typical speaking rate.</summary>
    public static string Length(int words)
    {
        string count = words == 1 ? "1 word" : $"{words:N0} words";
        double minutes = words / TypicalWordsPerMinute;
        string time = minutes < 0.75 ? "under a minute"
            : minutes < 10 ? $"about {FormatHalves(minutes)} min"
            : $"about {Math.Round(minutes):0} min";
        return $"{count} · {time}";
    }

    private static string FormatHalves(double minutes)
    {
        double halves = Math.Round(minutes * 2) / 2;
        int whole = (int)halves;
        return halves - whole >= 0.5 ? $"{whole}½" : $"{whole}";
    }

    /// <summary>When it was last opened, in the speaker's own time: "just now", "today 3:40 PM", "yesterday", "Tue", "3 Mar".</summary>
    public static string When(DateTime openedLocal, DateTime nowLocal, IFormatProvider? culture = null)
    {
        culture ??= System.Globalization.CultureInfo.CurrentCulture;
        var age = nowLocal - openedLocal;
        if (age < TimeSpan.Zero) age = TimeSpan.Zero; // clock changed; don't say "in 5 minutes"
        if (age < TimeSpan.FromMinutes(1)) return "just now";
        if (age < TimeSpan.FromHours(1)) return $"{(int)age.TotalMinutes} min ago";
        int days = (nowLocal.Date - openedLocal.Date).Days;
        if (days <= 0) return "today " + openedLocal.ToString("t", culture);
        if (days == 1) return "yesterday";
        if (days < 7) return openedLocal.ToString("dddd", culture);
        if (openedLocal.Year == nowLocal.Year) return openedLocal.ToString("d MMM", culture);
        return openedLocal.ToString("d MMM yyyy", culture);
    }

    /// <summary>File name for a saved copy of pasted text; sorts by time and never needs escaping.</summary>
    public static string PastedFileName(DateTime local) => $"pasted-{local:yyyyMMdd-HHmmss}.txt";
}
