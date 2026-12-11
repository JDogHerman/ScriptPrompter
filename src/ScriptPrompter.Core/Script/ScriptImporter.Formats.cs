using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;

namespace ScriptPrompter.Core.Script;

/// <summary>
/// PDF, HTML (including Google Docs' "Web page" download), and RTF import. Everything is read from
/// the local file; nothing is fetched. Formatting becomes script notation: bold or underlined words
/// become <c>**emphasis**</c> delivery marks, and paragraphs wholly in italics become stage directions.
/// </summary>
public static partial class ScriptImporter
{
    // ------------------------------------------------------------------ shared

    /// <summary>A piece of a paragraph with its formatting.</summary>
    private readonly record struct Span(string Text, bool Strong, bool Italic);

    /// <summary>Joins formatted spans into one script line: strong spans wrapped in **, italic paragraphs in [brackets].</summary>
    private static string Compose(IReadOnlyList<Span> spans)
    {
        var visible = spans.Where(s => s.Text.Length > 0).ToList();
        var plain = string.Concat(visible.Select(s => s.Text));
        var collapsed = Whitespace().Replace(plain, " ").Trim();
        if (collapsed.Length == 0) return "";

        var wordy = visible.Where(s => s.Text.Trim().Length > 0).ToList();
        bool allItalic = wordy.Count > 0 && wordy.All(s => s.Italic);
        bool bracketed = collapsed[0] is '[' or '(';
        if (allItalic && !bracketed) return $"[{collapsed}]";

        // Strong spans only become emphasis when the paragraph is not all strong (a bold heading
        // is just a heading, not a line to stress).
        bool allStrong = wordy.Count > 0 && wordy.All(s => s.Strong);
        var sb = new StringBuilder();
        bool inStrong = false;
        foreach (var span in visible)
        {
            bool strong = span.Strong && !allStrong && span.Text.Trim().Length > 0;
            if (strong != inStrong)
            {
                if (strong)
                {
                    // Keep the space outside the markers: "**word**" must touch its word.
                    var lead = span.Text.Length - span.Text.TrimStart().Length;
                    sb.Append(span.Text[..lead]).Append("**").Append(span.Text[lead..]);
                    inStrong = true;
                    continue;
                }
                CloseStrong(sb);
                inStrong = false;
            }
            sb.Append(span.Text);
        }
        if (inStrong) CloseStrong(sb);
        return Whitespace().Replace(sb.ToString(), " ").Trim();
    }

    /// <summary>Closes a ** run, moving any trailing spaces after the marker.</summary>
    private static void CloseStrong(StringBuilder sb)
    {
        int end = sb.Length;
        while (end > 0 && char.IsWhiteSpace(sb[end - 1])) end--;
        var trailing = sb.ToString(end, sb.Length - end);
        sb.Length = end;
        sb.Append("**").Append(trailing);
    }

    [GeneratedRegex(@"[ \t\u00A0]+")]
    private static partial Regex Whitespace();

    // ------------------------------------------------------------------ PDF

    /// <summary>
    /// One line per paragraph (text block) of a PDF, in reading order, top to bottom. Lines wrapped by
    /// the page width are joined back together. Bold fonts become emphasis, italic paragraphs directions.
    /// </summary>
    public static string FromPdf(string path)
    {
        try
        {
            return ReadPdf(path);
        }
        catch (Exception ex) when (ex is not (IOException or UnauthorizedAccessException or OutOfMemoryException))
        {
            // PdfPig reports damaged or unsupported files with its own exception types.
            throw new InvalidDataException($"This PDF could not be read ({ex.Message}). If it is a scan, it has no text to follow.", ex);
        }
    }

    private static string ReadPdf(string path)
    {
        using var pdf = PdfDocument.Open(path);
        var sb = new StringBuilder();
        foreach (var page in pdf.GetPages())
        {
            var words = NearestNeighbourWordExtractor.Instance.GetWords(page.Letters).ToList();
            if (words.Count == 0) continue;
            var blocks = DocstrumBoundingBoxes.Instance.GetBlocks(words)
                .OrderByDescending(b => Math.Round(b.BoundingBox.Top))
                .ThenBy(b => b.BoundingBox.Left);
            foreach (var block in blocks)
            {
                var spans = new List<Span>();
                foreach (var line in block.TextLines)
                {
                    foreach (var word in line.Words)
                    {
                        if (spans.Count > 0) spans.Add(new Span(" ", spans[^1].Strong, spans[^1].Italic));
                        spans.Add(new Span(word.Text, IsBoldFont(word), IsItalicFont(word)));
                    }
                }
                var text = Compose(Dehyphenate(spans));
                if (text.Length > 0)
                {
                    sb.AppendLine(text);
                    sb.AppendLine(); // keep paragraphs apart, as in the document
                }
            }
        }
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    private static bool IsBoldFont(Word word) =>
        word.Letters.Count > 0 && word.Letters.All(l => l.FontDetails?.IsBold == true || FontNameHas(l.FontName, "bold", "black", "heavy", "semibold", "demi"));

    private static bool IsItalicFont(Word word) =>
        word.Letters.Count > 0 && word.Letters.All(l => l.FontDetails?.IsItalic == true || FontNameHas(l.FontName, "italic", "oblique"));

    private static bool FontNameHas(string? name, params string[] parts) =>
        name is not null && parts.Any(p => name.Contains(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>"cele-" + "brate" at a wrapped line end becomes "celebrate".</summary>
    private static List<Span> Dehyphenate(List<Span> spans)
    {
        for (int i = 0; i + 2 < spans.Count; i++)
        {
            var t = spans[i].Text;
            if (t.Length > 2 && t[^1] == '-' && char.IsLower(t[^2]) && spans[i + 1].Text == " "
                && spans[i + 2].Text.Length > 0 && char.IsLower(spans[i + 2].Text[0]))
            {
                spans[i] = spans[i] with { Text = t[..^1] + spans[i + 2].Text };
                spans.RemoveRange(i + 1, 2);
            }
        }
        return spans;
    }

    // ------------------------------------------------------------------ HTML

    /// <summary>
    /// Text of an HTML file, one line per paragraph, heading or list item. Headings (&lt;h1&gt; to &lt;h6&gt;)
    /// become section headings in [brackets]. Understands &lt;b&gt;, &lt;strong&gt;,
    /// &lt;u&gt;, &lt;i&gt;, &lt;em&gt;, inline styles, and the CSS classes Google Docs uses for bold and italic.
    /// A .zip (Google Docs' "Web page (.html, zipped)") is opened and its first .html file read.
    /// </summary>
    public static string FromHtmlFile(string path)
    {
        if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                                                        || e.FullName.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException("The zip file has no .html page in it.");
            using var reader = new StreamReader(entry.Open());
            return FromHtml(reader.ReadToEnd());
        }
        return FromHtml(File.ReadAllText(path));
    }

    public static string FromHtml(string html)
    {
        var (boldClasses, italicClasses) = StyleClasses(html);
        html = Strip().Replace(html, "");

        var sb = new StringBuilder();
        var spans = new List<Span>();
        // Formatting stack: each open element records what it switched on.
        var stack = new List<(string Tag, bool Strong, bool Italic)>();
        bool Strong() => stack.Any(s => s.Strong);
        bool Italic() => stack.Any(s => s.Italic);

        void Flush()
        {
            var line = Compose(spans);
            if (stack.Any(s => s.Tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6")) line = AsHeading(line);
            spans.Clear();
            if (line.Length > 0) sb.AppendLine(line);
            else if (sb.Length > 0 && !sb.ToString().EndsWith("\n\n", StringComparison.Ordinal)) sb.AppendLine();
        }

        int pos = 0;
        foreach (Match m in Tag().Matches(html))
        {
            if (m.Index > pos)
            {
                var text = WebUtility.HtmlDecode(html[pos..m.Index]).Replace('\n', ' ').Replace('\r', ' ');
                spans.Add(new Span(text, Strong(), Italic()));
            }
            pos = m.Index + m.Length;

            bool closing = m.Groups[1].Value == "/";
            string tag = m.Groups[2].Value.ToLowerInvariant();
            string attrs = m.Groups[3].Value;

            if (tag is "p" or "div" or "li" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "tr" or "blockquote")
            {
                Flush();
                if (closing) PopTo(stack, tag);
                else stack.Add((tag, IsStrongTag(tag, attrs, boldClasses), IsItalicTag(tag, attrs, italicClasses)));
                continue;
            }
            if (tag == "br")
            {
                Flush();
                continue;
            }
            if (closing) PopTo(stack, tag);
            else if (!attrs.TrimEnd().EndsWith('/'))
                stack.Add((tag, IsStrongTag(tag, attrs, boldClasses), IsItalicTag(tag, attrs, italicClasses)));
        }
        if (pos < html.Length) spans.Add(new Span(WebUtility.HtmlDecode(html[pos..]).Replace('\n', ' '), Strong(), Italic()));
        Flush();
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    private static void PopTo(List<(string Tag, bool Strong, bool Italic)> stack, string tag)
    {
        int i = stack.FindLastIndex(s => s.Tag == tag);
        if (i >= 0) stack.RemoveRange(i, stack.Count - i);
    }

    private static bool IsStrongTag(string tag, string attrs, HashSet<string> boldClasses) =>
        tag is "b" or "strong" or "u"
        || BoldStyle().IsMatch(StyleOf(attrs)) || UnderlineStyle().IsMatch(StyleOf(attrs))
        || ClassesOf(attrs).Any(boldClasses.Contains);

    private static bool IsItalicTag(string tag, string attrs, HashSet<string> italicClasses) =>
        tag is "i" or "em" || ItalicStyle().IsMatch(StyleOf(attrs)) || ClassesOf(attrs).Any(italicClasses.Contains);

    private static string StyleOf(string attrs) => StyleAttr().Match(attrs) is { Success: true } m ? m.Groups[1].Value : "";

    private static IEnumerable<string> ClassesOf(string attrs) =>
        ClassAttr().Match(attrs) is { Success: true } m ? m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];

    /// <summary>Class names whose CSS rules make text bold (or underlined), and italic: how Google Docs exports formatting.</summary>
    private static (HashSet<string> Bold, HashSet<string> Italic) StyleClasses(string html)
    {
        var bold = new HashSet<string>(StringComparer.Ordinal);
        var italic = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match style in StyleBlock().Matches(html))
        {
            foreach (Match rule in CssRule().Matches(style.Groups[1].Value))
            {
                var body = rule.Groups[2].Value;
                foreach (var cls in Regex.Matches(rule.Groups[1].Value, @"\.([\w-]+)").Select(c => c.Groups[1].Value))
                {
                    if (BoldStyle().IsMatch(body) || UnderlineStyle().IsMatch(body)) bold.Add(cls);
                    if (ItalicStyle().IsMatch(body)) italic.Add(cls);
                }
            }
        }
        return (bold, italic);
    }

    [GeneratedRegex(@"<(script|style|head|title)[^>]*>.*?</\1\s*>|<!--.*?-->", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Strip();

    [GeneratedRegex(@"<(/?)([a-zA-Z][a-zA-Z0-9]*)([^>]*)>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"<style[^>]*>(.*?)</style>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex StyleBlock();

    [GeneratedRegex(@"([^{}]+)\{([^}]*)\}")]
    private static partial Regex CssRule();

    [GeneratedRegex(@"font-weight\s*:\s*(bold|[6-9]00)", RegexOptions.IgnoreCase)]
    private static partial Regex BoldStyle();

    [GeneratedRegex(@"text-decoration[^;]*underline", RegexOptions.IgnoreCase)]
    private static partial Regex UnderlineStyle();

    [GeneratedRegex(@"font-style\s*:\s*italic", RegexOptions.IgnoreCase)]
    private static partial Regex ItalicStyle();

    [GeneratedRegex(@"style\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex StyleAttr();

    [GeneratedRegex(@"class\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex ClassAttr();

    // ------------------------------------------------------------------ RTF

    /// <summary>
    /// Text of an RTF file, one line per paragraph, with \b and \ul as emphasis and \i paragraphs as
    /// directions. Font tables, pictures and other non-text groups are skipped.
    /// </summary>
    public static string FromRtf(string rtf)
    {
        var sb = new StringBuilder();
        var spans = new List<Span>();
        var text = new StringBuilder();
        var stack = new Stack<(bool Bold, bool Italic, bool Underline, bool Skip)>();
        bool bold = false, italic = false, underline = false, skip = false;
        int i = 0;

        void Emit()
        {
            if (text.Length == 0) return;
            spans.Add(new Span(text.ToString(), bold || underline, italic));
            text.Clear();
        }
        void Paragraph()
        {
            Emit();
            sb.AppendLine(Compose(spans));
            spans.Clear();
        }

        while (i < rtf.Length)
        {
            char c = rtf[i];
            if (c == '{')
            {
                Emit();
                stack.Push((bold, italic, underline, skip));
                i++;
                // "{\*\destination ...}" and known non-text groups are skipped whole.
                if (i + 1 < rtf.Length && rtf[i] == '\\' && rtf[i + 1] == '*') skip = true;
                else if (RtfSkipGroup().Match(rtf, i) is { Success: true, Index: var at } && at == i) skip = true;
                continue;
            }
            if (c == '}')
            {
                Emit();
                if (stack.Count > 0) (bold, italic, underline, skip) = stack.Pop();
                i++;
                continue;
            }
            if (c == '\\' && i + 1 < rtf.Length)
            {
                char n = rtf[i + 1];
                if (n is '\\' or '{' or '}')
                {
                    if (!skip) text.Append(n);
                    i += 2;
                    continue;
                }
                if (n == '\'' && i + 3 < rtf.Length)
                {
                    if (!skip && int.TryParse(rtf.AsSpan(i + 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                        text.Append(Encoding.Latin1.GetString([(byte)code]));
                    i += 4;
                    continue;
                }
                var word = RtfControl().Match(rtf, i);
                if (!word.Success || word.Index != i)
                {
                    i += 2; // a control symbol we do not need, such as \~ or \-
                    continue;
                }
                i += word.Length;
                string name = word.Groups[1].Value;
                bool hasArg = word.Groups[2].Success && word.Groups[2].Value.Length > 0;
                int arg = hasArg ? int.Parse(word.Groups[2].Value, CultureInfo.InvariantCulture) : 1;
                if (skip) continue;
                switch (name)
                {
                    case "par" or "line" or "sect" or "page":
                        Paragraph();
                        break;
                    case "tab":
                        text.Append(' ');
                        break;
                    case "b":
                        Emit();
                        bold = arg != 0;
                        break;
                    case "i":
                        Emit();
                        italic = arg != 0;
                        break;
                    case "ul":
                        Emit();
                        underline = arg != 0;
                        break;
                    case "ulnone":
                        Emit();
                        underline = false;
                        break;
                    case "plain":
                        Emit();
                        bold = italic = underline = false;
                        break;
                    case "u" when hasArg:
                        text.Append((char)(arg < 0 ? arg + 65536 : arg));
                        if (i < rtf.Length && rtf[i] == '?') i++; // the ANSI stand-in that follows
                        break;
                    case "fonttbl" or "colortbl" or "stylesheet" or "info" or "pict" or "header" or "footer" or "listtable" or "listoverridetable":
                        skip = true;
                        break;
                    case "lquote" or "rquote":
                        text.Append('\'');
                        break;
                    case "ldblquote" or "rdblquote":
                        text.Append('"');
                        break;
                    case "emdash" or "endash":
                        text.Append(" - ");
                        break;
                }
                continue;
            }
            if (c is '\r' or '\n')
            {
                i++;
                continue;
            }
            if (!skip) text.Append(c);
            i++;
        }
        Paragraph();
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    // A control word, its optional numeric argument, and the single space that ends it.
    [GeneratedRegex(@"\\([a-zA-Z]+)(-?\d+)? ?")]
    private static partial Regex RtfControl();

    [GeneratedRegex(@"\\(fonttbl|colortbl|stylesheet|info|pict|header|footer|listtable|listoverridetable)\b")]
    private static partial Regex RtfSkipGroup();
}
