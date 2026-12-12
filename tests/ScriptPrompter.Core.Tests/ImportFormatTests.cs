using System.IO.Compression;
using DocumentFormat.OpenXml.Packaging;
using ScriptPrompter.Core.Script;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace ScriptPrompter.Core.Tests;

public class ImportFormatTests
{
    private static string Temp(string ext) => Path.Combine(Path.GetTempPath(), $"sp-{Guid.NewGuid():N}{ext}");

    private static string[] Lines(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Where(l => l.Trim().Length > 0).ToArray();

    [Fact]
    public void Pdf_paragraphs_bold_words_and_italic_directions()
    {
        var path = Temp(".pdf");
        try
        {
            var builder = new PdfDocumentBuilder();
            var regular = builder.AddStandard14Font(Standard14Font.Helvetica);
            var bold = builder.AddStandard14Font(Standard14Font.HelveticaBold);
            var italic = builder.AddStandard14Font(Standard14Font.HelveticaOblique);
            var page = builder.AddPage(612, 792);
            // A paragraph wrapped over two lines, with one bold word.
            var after = page.AddText("Good evening and ", 14, new PdfPoint(72, 700), regular);
            var boldEnd = page.AddText("welcome", 14, new PdfPoint(after.Max(l => l.EndBaseLine.X), 700), bold);
            page.AddText(" to the", 14, new PdfPoint(boldEnd.Max(l => l.EndBaseLine.X), 700), regular);
            page.AddText("annual gala tonight.", 14, new PdfPoint(72, 683), regular);
            // A stage direction in italics, well below.
            page.AddText("Walks to the podium", 14, new PdfPoint(72, 600), italic);
            page.AddText("Thank you all for coming.", 14, new PdfPoint(72, 500), regular);
            File.WriteAllBytes(path, builder.Build());

            var lines = Lines(ScriptImporter.LoadText(path));
            Assert.Equal("Good evening and **welcome** to the annual gala tonight.", lines[0]);
            Assert.Equal("[Walks to the podium]", lines[1]);
            Assert.Equal("Thank you all for coming.", lines[2]);

            var doc = ScriptImporter.Load(path);
            Assert.Equal("good evening and welcome to the annual gala tonight thank you all for coming",
                string.Join(' ', doc.Tokens.Select(t => t.Text)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Shaped like Google Docs' File > Download > Web page: formatting lives in CSS classes.
    private const string GoogleHtml = """
        <html><head><meta charset="utf-8"><style type="text/css">.c1{font-weight:700}.c2{font-style:italic}.c3{color:#000000;font-weight:400}</style></head>
        <body class="doc-content">
        <p class="c0"><span class="c3">Good evening and </span><span class="c1">welcome</span><span class="c3">&nbsp;to the gala.</span></p>
        <p class="c0"><span class="c2">Walks to the podium</span></p>
        <p class="c0 c4"><span class="c3"></span></p>
        <ul><li><span class="c3">Thank you &amp; goodnight.</span></li></ul>
        <h1><span class="c1">Part two</span></h1>
        </body></html>
        """;

    [Fact]
    public void Google_docs_web_page_keeps_bold_and_italic()
    {
        var lines = Lines(ScriptImporter.FromHtml(GoogleHtml));
        Assert.Equal(["Good evening and **welcome** to the gala.", "[Walks to the podium]", "Thank you & goodnight.", "[Part two]"], lines);
    }

    [Fact]
    public void Zipped_web_page_download_is_read()
    {
        var path = Temp(".zip");
        try
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(zip.CreateEntry("MyScript.html").Open());
                writer.Write(GoogleHtml);
            }
            Assert.StartsWith("Good evening and **welcome**", ScriptImporter.LoadText(path), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Plain_html_tags_and_breaks()
    {
        var lines = Lines(ScriptImporter.FromHtml("<p>Say <strong>this</strong> and <u>that</u><br>then <em>this</em> quietly</p><script>var x = '<p>no</p>';</script>"));
        Assert.Equal(["Say **this** and **that**", "then this quietly"], lines);
    }

    [Fact]
    public void Rtf_paragraphs_bold_and_italic()
    {
        const string rtf = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}{\colortbl;\red0\green0\blue0;}
{\*\generator Riched20;}\pard Good evening and \b welcome\b0  to the gala.\par
{\i Walks to the podium}\par
Caf\'e9 \u8220?quotes\u8221? and \{braces\}\par
}";
        var lines = Lines(ScriptImporter.FromRtf(rtf));
        Assert.Equal(["Good evening and **welcome** to the gala.", "[Walks to the podium]", "Café “quotes” and {braces}"], lines);
    }

    [Fact]
    public void Docx_bold_and_underline_become_emphasis_but_bold_headings_do_not()
    {
        var path = Temp(".docx");
        try
        {
            using (var doc = WordprocessingDocument.Create(path, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
            {
                var main = doc.AddMainDocumentPart();
                main.Document = new W.Document(new W.Body(
                    new W.Paragraph(new W.Run(new W.RunProperties(new W.Bold()), new W.Text("Opening"))),
                    new W.Paragraph(
                        new W.Run(new W.Text("This is ") { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve }),
                        new W.Run(new W.RunProperties(new W.Bold()), new W.Text("really")),
                        new W.Run(new W.Text(" and ") { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve }),
                        new W.Run(new W.RunProperties(new W.Underline { Val = W.UnderlineValues.Single }), new W.Text("truly")),
                        new W.Run(new W.Text(" big.")))));
            }
            var lines = Lines(ScriptImporter.LoadText(path));
            Assert.Equal(["Opening", "This is **really** and **truly** big."], lines);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Docx_heading_styles_become_section_headings()
    {
        var path = Temp(".docx");
        try
        {
            using (var doc = WordprocessingDocument.Create(path, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
            {
                var main = doc.AddMainDocumentPart();
                main.Document = new W.Document(new W.Body(
                    new W.Paragraph(new W.ParagraphProperties(new W.ParagraphStyleId { Val = "Title" }), new W.Run(new W.Text("Gala night"))),
                    new W.Paragraph(new W.ParagraphProperties(new W.ParagraphStyleId { Val = "Heading1" }), new W.Run(new W.RunProperties(new W.Bold()), new W.Text("Welcome"))),
                    new W.Paragraph(new W.Run(new W.Text("Good evening everyone.")))));
            }
            var lines = Lines(ScriptImporter.LoadText(path));
            Assert.Equal(["[Gala night]", "[Welcome]", "Good evening everyone."], lines);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
