using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Core.Script;
using ScriptPrompter.Core.Tracking;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace ScriptPrompter.Core.Tests;

public class TrackingSessionTests
{
    /// <summary>Emits one queued recogniser event per audio chunk it receives.</summary>
    private sealed class ScriptedRecognizer(params string[] utterances) : IRecognizer
    {
        private readonly Queue<string> _queue = new(utterances);
        private double _time;

        public event EventHandler<RecognitionEvent>? Recognized;

        public void AcceptSamples(ReadOnlySpan<float> samples)
        {
            _time += 0.1;
            if (_queue.Count == 0) return;
            var words = TextNormalizer.Tokenize(_queue.Dequeue()).Select(w => new RecognizedWord(w, _time, _time)).ToList();
            Recognized?.Invoke(this, new RecognitionEvent(_time, words, IsFinal: true));
        }

        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static readonly ScriptDocument Doc = ScriptParser.Parse("one two three four\nfive six seven eight\nnine ten eleven twelve");

    private static async Task<int> WaitForPosition(TrackingSession s, int expected)
    {
        for (int i = 0; i < 200 && s.Position != expected; i++) await Task.Delay(10);
        return s.Position;
    }

    [Fact]
    public async Task Audio_drives_the_position_through_the_recogniser()
    {
        await using var session = new TrackingSession(Doc, new ScriptedRecognizer("one two", "three four five"));
        var updates = new List<AlignmentUpdate>();
        session.PositionChanged += (_, u) => { lock (updates) updates.Add(u); };
        session.IsListening = true;

        session.AddSamples(new float[1600]);
        session.AddSamples(new float[1600]);

        Assert.Equal(4, await WaitForPosition(session, 4));
        lock (updates) Assert.Contains(updates, u => u.Position == 4 && u.State == TrackingState.Locked);
    }

    [Fact]
    public async Task Paused_session_ignores_audio()
    {
        await using var session = new TrackingSession(Doc, new ScriptedRecognizer("one two"));
        session.AddSamples(new float[1600]);
        await Task.Delay(100);
        Assert.Equal(-1, session.Position);
    }

    [Fact]
    public async Task An_edited_script_is_followed_from_the_mapped_place()
    {
        await using var session = new TrackingSession(Doc, new ScriptedRecognizer("one two three four", "five six alpha beta"));
        session.IsListening = true;
        session.AddSamples(new float[1600]);
        Assert.Equal(3, await WaitForPosition(session, 3));

        var edited = ScriptEditor.ReplaceLine(Doc, 1, "five six alpha beta");
        session.ReplaceScript(edited, ScriptEditor.MapPosition(Doc, edited, session.Position));
        Assert.Same(edited, session.Script);
        session.AddSamples(new float[1600]);
        Assert.Equal(7, await WaitForPosition(session, 7)); // "beta", a word only the new script has
    }

    [Fact]
    public async Task Seek_to_a_line_then_tracking_continues_from_there()
    {
        await using var session = new TrackingSession(Doc, new ScriptedRecognizer("nine ten"));
        session.SeekToLine(2);
        Assert.Equal(7, session.Position);

        session.IsListening = true;
        session.AddSamples(new float[1600]);
        Assert.Equal(9, await WaitForPosition(session, 9));
    }
}

public class ScriptImporterTests
{
    [Fact]
    public void Markdown_markup_is_removed_and_emphasis_kept_as_delivery_marks()
    {
        var text = ScriptImporter.FromMarkdown("# Welcome\n\n- **Good** evening, _everyone_.\n1. See [our site](https://example.com)");
        Assert.Equal("[Welcome]\n\n**Good** evening, *everyone*.\nSee our site", text);
    }

    [Fact]
    public void Markdown_headings_become_untracked_sections()
    {
        var text = ScriptImporter.FromMarkdown("# Part **one** ##\nHello there\n## [Already bracketed]\n### Part #3\n#hashtag is not a heading");
        Assert.Equal("[Part one]\nHello there\n[Already bracketed]\n[Part #3]\n#hashtag is not a heading", text);
        var doc = ScriptParser.Parse(text);
        Assert.Equal(["hello", "there", "hashtag", "is", "not", "a", "heading"], doc.Tokens.Select(t => t.Text));
        Assert.Equal(["Part one", "Already bracketed", "Part #3"], Tracking.ScriptNavigator.Sections(doc).Select(s => s.Title));
    }

    [Fact]
    public void Docx_paragraphs_become_lines_and_italic_paragraphs_become_directions()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sp-{Guid.NewGuid():N}.docx");
        try
        {
            using (var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document))
            {
                var main = doc.AddMainDocumentPart();
                main.Document = new W.Document(new W.Body(
                    new W.Paragraph(new W.Run(new W.Text("Good evening,") { Space = SpaceProcessingModeValues.Preserve }), new W.Run(new W.Text(" everyone."))),
                    new W.Paragraph(new W.Run(new W.RunProperties(new W.Italic()), new W.Text("Walks to centre"))),
                    new W.Paragraph(new W.Run(new W.Text("Welcome.")))));
            }

            var script = ScriptParser.Parse(ScriptImporter.LoadText(path));
            Assert.Equal("Good evening, everyone.", script.Lines[0].Text);
            Assert.Equal("[Walks to centre]", script.Lines[1].Text);
            Assert.False(script.Lines[1].IsSpoken);
            Assert.Equal(["good", "evening", "everyone", "welcome"], script.Tokens.Select(t => t.Text));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class TrackingIndicatorTests
{
    [Theory]
    [InlineData(false, ScriptPrompter.Core.Alignment.TrackingState.Locked, ScriptPrompter.Core.Tracking.IndicatorLevel.Idle)]
    [InlineData(true, ScriptPrompter.Core.Alignment.TrackingState.Waiting, ScriptPrompter.Core.Tracking.IndicatorLevel.Following)]
    [InlineData(true, ScriptPrompter.Core.Alignment.TrackingState.Locked, ScriptPrompter.Core.Tracking.IndicatorLevel.Following)]
    [InlineData(true, ScriptPrompter.Core.Alignment.TrackingState.OffScript, ScriptPrompter.Core.Tracking.IndicatorLevel.Holding)]
    [InlineData(true, ScriptPrompter.Core.Alignment.TrackingState.Searching, ScriptPrompter.Core.Tracking.IndicatorLevel.Searching)]
    public void Level_follows_tracker_state(bool listening, ScriptPrompter.Core.Alignment.TrackingState state, ScriptPrompter.Core.Tracking.IndicatorLevel expected) =>
        Assert.Equal(expected, ScriptPrompter.Core.Tracking.TrackingIndicator.Level(listening, state));

    [Fact]
    public void Describe_explains_paused_states() =>
        Assert.Equal("Speech model not loaded",
            ScriptPrompter.Core.Tracking.TrackingIndicator.Describe(false, false, ScriptPrompter.Core.Alignment.TrackingState.Locked));
}
