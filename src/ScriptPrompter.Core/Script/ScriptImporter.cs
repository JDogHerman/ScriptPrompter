using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace ScriptPrompter.Core.Script;

/// <summary>Loads script text from files the speaker is likely to have: .txt, .md and .docx.</summary>
public static partial class ScriptImporter
{
    public static readonly string[] SupportedExtensions = [".txt", ".md", ".docx"];

    /// <summary>File dialog filter string for the supported types.</summary>
    public const string FileFilter = "Scripts (*.txt;*.md;*.docx)|*.txt;*.md;*.docx|All files (*.*)|*.*";

    public static string LoadText(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".docx" => FromDocx(path),
        ".md" => FromMarkdown(File.ReadAllText(path)),
        _ => File.ReadAllText(path),
    };

    public static ScriptDocument Load(string path) => ScriptParser.Parse(LoadText(path));

    /// <summary>One line per Word paragraph. Italic-only paragraphs become stage directions in [brackets].</summary>
    public static string FromDocx(string path)
    {
        using var doc = WordprocessingDocument.Open(path, isEditable: false);
        var body = doc.MainDocumentPart?.Document?.Body;
        if (body is null) return "";

        var sb = new StringBuilder();
        foreach (var p in body.Descendants<W.Paragraph>())
        {
            var runs = p.Descendants<W.Run>().Where(r => r.InnerText.Length > 0).ToList();
            var text = string.Concat(runs.Select(r => r.InnerText)).TrimEnd();
            bool allItalic = runs.Count > 0 && runs.All(r => r.RunProperties?.Italic is not null && r.RunProperties.Italic.Val?.Value != false);
            bool bracketed = text.Length > 1 && (text[0] is '[' or '(');
            sb.AppendLine(allItalic && !bracketed && text.Trim().Length > 0 ? $"[{text.Trim()}]" : text);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Strips Markdown markup (headings, links, list markers, code), keeping the words. Emphasis is kept
    /// as delivery-mark notation: <c>**strong**</c> and <c>*em*</c> stay, <c>__x__</c> and <c>_x_</c> become them.
    /// </summary>
    public static string FromMarkdown(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n').Select(line =>
        {
            line = Heading().Replace(line, "");
            line = ListMarker().Replace(line, "");
            line = Link().Replace(line, "$1");
            line = line.Replace("__", "**").Replace("`", "");
            line = Underscore().Replace(line, "*$1*");
            return line;
        });
        return string.Join('\n', lines);
    }

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s*([-*+]|\d+\.)\s+")]
    private static partial Regex ListMarker();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"(?<![\w*])_([^_]+)_(?![\w*])")]
    private static partial Regex Underscore();
}
