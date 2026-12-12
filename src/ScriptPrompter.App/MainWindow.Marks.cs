using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ScriptPrompter.Core.Display;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.App;

/// <summary>Draws delivery marks: emphasis in bold underline, cues as small coloured markers.</summary>
public partial class MainWindow
{
    private static readonly Brush CueText = Frozen(Color.FromRgb(0x10, 0x10, 0x10));

    private Brush CueBackground() => Frozen(_settings.Theme == PrompterTheme.Light
        ? Color.FromRgb(0x6F, 0xC8, 0xB8)
        : Color.FromRgb(0x4F, 0xC3, 0xB0));

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>A line with no words to say: a cue marker for "[pause]" and the like, otherwise a direction.</summary>
    private void AddDirectionLine(TextBlock block, string text, Brush directionBrush)
    {
        if (DeliveryMarks.WholeLineCue(text, _settings.DirectionMarkers) is { } label) block.Inlines.Add(CueRun(label, block.FontSize));
        else block.Inlines.Add(new Run(text) { Foreground = directionBrush });
    }

    /// <summary>
    /// A spoken line, split into marked segments and drawn as past (dimmed), the current word (accent
    /// colour on its own background) and future, following <paramref name="spans"/>.
    /// </summary>
    /// <param name="from">Characters before this are already drawn (a speaker's name tag).</param>
    private void AddMarkedLine(TextBlock block, ScriptLine line, ReadingSpans spans,
        Brush said, Brush word, Brush wordBack, Brush future, Brush direction, int from = 0)
    {
        var text = line.Text;
        var segments = line.Directions.Count > 0 || DeliveryMarks.HasMarks(text)
            ? DeliveryMarks.Segment(text, line.Directions)
            : [new Core.Script.LineSegment(0, text.Length, SegmentKind.Plain)];

        foreach (var whole in segments)
        {
            if (whole.End <= from) continue;
            var seg = whole.Start >= from ? whole : whole with { Start = from, Length = whole.End - from };
            switch (seg.Kind)
            {
                case SegmentKind.Hidden:
                    break;
                case SegmentKind.Cue:
                    block.Inlines.Add(CueRun(seg.Label ?? text.Substring(seg.Start, seg.Length), block.FontSize));
                    break;
                case SegmentKind.Direction:
                    block.Inlines.Add(new Run(text.Substring(seg.Start, seg.Length)) { Foreground = direction, FontStyle = FontStyles.Italic });
                    break;
                default:
                    bool emphasis = seg.Kind == SegmentKind.Emphasis;
                    // Cut the segment where past ends, where the current word starts and where it ends.
                    int a = Math.Clamp(spans.PastEnd, seg.Start, seg.End);
                    int b = Math.Clamp(spans.CurrentStart, a, seg.End);
                    int c = Math.Clamp(spans.CurrentEnd, b, seg.End);
                    if (a > seg.Start) block.Inlines.Add(Styled(text[seg.Start..a], said, emphasis));
                    if (b > a) block.Inlines.Add(Styled(text[a..b], said, emphasis));
                    if (c > b)
                    {
                        var run = Styled(text[b..c], word, emphasis);
                        run.Background = wordBack;
                        block.Inlines.Add(run);
                    }
                    if (seg.End > c) block.Inlines.Add(Styled(text[c..seg.End], future, emphasis));
                    break;
            }
        }
    }

    private static Run Styled(string text, Brush brush, bool emphasis)
    {
        var run = new Run(text) { Foreground = brush };
        if (emphasis)
        {
            run.FontWeight = FontWeights.Bold;
            run.TextDecorations = TextDecorations.Underline;
        }
        return run;
    }

    /// <summary>A cue drawn as a small label on a coloured band, so it reads as an instruction, not a word to say.</summary>
    private Run CueRun(string label, double fontSize) => new($" {label} ")
    {
        FontSize = Math.Max(12, fontSize * 0.45),
        FontWeight = FontWeights.Bold,
        FontStyle = FontStyles.Normal,
        Foreground = CueText,
        Background = CueBackground(),
        BaselineAlignment = BaselineAlignment.Center,
    };
}
