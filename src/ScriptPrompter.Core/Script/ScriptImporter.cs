using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace ScriptPrompter.Core.Script;

/// <summary>
/// Loads script text from files the speaker is likely to have: .txt, .md, .docx, .pdf, .rtf, .html
/// and Google Docs downloads (Word, PDF, rich text or zipped web page). Always from the local file.
/// </summary>
public static partial class ScriptImporter
{
    public static readonly string[] SupportedExtensions = [".txt", ".md", ".docx", ".pdf", ".rtf", ".html", ".htm", ".zip"];

    /// <summary>File dialog filter string for the supported types.</summary>
    public const string FileFilter =
        "Scripts (*.txt;*.md;*.docx;*.pdf;*.rtf;*.html)|*.txt;*.md;*.docx;*.pdf;*.rtf;*.html;*.htm;*.zip|" +
        "Google Docs download (Word, PDF, rich text, web page zip)|*.docx;*.pdf;*.rtf;*.zip|All files (*.*)|*.*";

    public static string LoadText(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".docx" => FromDocx(path),
        ".pdf" => FromPdf(path),
        ".rtf" => FromRtf(File.ReadAllText(path, System.Text.Encoding.Latin1)),
        ".html" or ".htm" or ".zip" => FromHtmlFile(path),
        ".md" => FromMarkdown(File.ReadAllText(path)),
        _ => File.ReadAllText(path),
    };

    public static ScriptDocument Load(string path, DirectionMarkers markers = DirectionMarkers.Default) => ScriptParser.Parse(LoadText(path), markers);

    /// <summary>
    /// One line per Word paragraph. Italic-only paragraphs become stage directions in [brackets]; bold
    /// or underlined words become <c>**emphasis**</c> delivery marks (unless the whole paragraph is bold).
    /// </summary>
    public static string FromDocx(string path)
    {
        using var doc = WordprocessingDocument.Open(path, isEditable: false);
        var body = doc.MainDocumentPart?.Document?.Body;
        if (body is null) return "";

        var sb = new StringBuilder();
        foreach (var p in body.Descendants<W.Paragraph>())
        {
            var spans = p.Descendants<W.Run>().Where(r => r.InnerText.Length > 0)
                .Select(r => new Span(r.InnerText, IsOn(r.RunProperties?.Bold) || IsUnderlined(r.RunProperties?.Underline), IsOn(r.RunProperties?.Italic)))
                .ToList();
            sb.AppendLine(Compose(spans));
        }
        return sb.ToString();
    }

    private static bool IsOn(DocumentFormat.OpenXml.Wordprocessing.OnOffType? flag) => flag is not null && flag.Val?.Value != false;

    private static bool IsUnderlined(W.Underline? underline) =>
        underline?.Val is { } v && v.Value != W.UnderlineValues.None;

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
