using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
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
        if (DeliveryMarks.WholeLineCue(text) is { } label) block.Inlines.Add(CueRun(label, block.FontSize));
        else block.Inlines.Add(new Run(text) { Foreground = directionBrush });
    }

    /// <summary>A spoken line, split into marked segments, dimmed up to <paramref name="saidChars"/>.</summary>
    private void AddMarkedLine(TextBlock block, string text, int saidChars, Brush said, Brush upcoming, Brush direction)
    {
        if (!DeliveryMarks.HasMarks(text))
        {
            if (saidChars > 0) block.Inlines.Add(new Run(text[..saidChars]) { Foreground = said });
            if (saidChars < text.Length) block.Inlines.Add(new Run(text[saidChars..]) { Foreground = upcoming });
            return;
        }

        foreach (var seg in DeliveryMarks.Segment(text))
        {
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
                    int split = Math.Clamp(saidChars, seg.Start, seg.End);
                    if (split > seg.Start) block.Inlines.Add(Styled(text[seg.Start..split], said, emphasis));
                    if (split < seg.End) block.Inlines.Add(Styled(text[split..seg.End], upcoming, emphasis));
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
