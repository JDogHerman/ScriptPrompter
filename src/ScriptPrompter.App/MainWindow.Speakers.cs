using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.App;

/// <summary>
/// Several speakers taking turns on one microphone: each speaker's label is drawn as a name tag in
/// their colour, their lines carry a stripe of it at the left edge, and the status bar says who is
/// speaking and who is next. "My part" shows the other speakers' lines smaller and dimmer, as cues.
/// Tracking itself is unchanged: it follows the words, whoever says them.
/// </summary>
public partial class MainWindow
{
    private ScriptSpeakers? _speakers;
    private bool _loadingParts;

    private const string Everyone = "Everyone";

    /// <summary>Re-reads the speaker parts after a script is loaded or edited.</summary>
    private void RefreshSpeakers()
    {
        _speakers = _doc is null ? null : ScriptSpeakers.For(_doc);
        _loadingParts = true;
        var names = _speakers?.Speakers ?? [];
        PartBox.ItemsSource = new[] { Everyone }.Concat(names).ToList();
        int chosen = MyPart() is { } part ? names.ToList().FindIndex(n => string.Equals(n, part, StringComparison.OrdinalIgnoreCase)) : -1;
        PartBox.SelectedIndex = chosen + 1;
        PartBox.IsEnabled = names.Count > 0;
        _loadingParts = false;
    }

    /// <summary>The chosen part if this script has it; otherwise null (everyone's lines shown alike).</summary>
    private string? MyPart()
    {
        var part = _settings.MyPart;
        if (string.IsNullOrEmpty(part) || _speakers is null) return null;
        return _speakers.Speakers.Any(n => string.Equals(n, part, StringComparison.OrdinalIgnoreCase)) ? part : null;
    }

    private void OnPartChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingParts || PartBox.SelectedItem is not string name) return;
        _settings.MyPart = name == Everyone ? null : name;
        if (_doc is null) return;
        ApplyStyle();
        UpdateStatus(MyPart() is { } part
            ? $"My part: {part}. Other speakers' lines are shown smaller, as cues."
            : "My part: everyone. All lines are shown alike.");
    }

    /// <summary>True for a line read by another speaker when a part is chosen.</summary>
    private bool IsOthersLine(int lineIndex) => _speakers?.IsOthers(lineIndex, MyPart()) == true;

    /// <summary>Distinct speaker colours that read on each theme's background, in order of first appearance.</summary>
    private Color SpeakerColour(int index)
    {
        Color[] colours = _settings.Theme switch
        {
            PrompterTheme.Light =>
            [
                Color.FromRgb(0x1F, 0x6F, 0xC8), Color.FromRgb(0xC2, 0x4E, 0x12), Color.FromRgb(0x2E, 0x8B, 0x3E),
                Color.FromRgb(0x8E, 0x3F, 0xB5), Color.FromRgb(0xB0, 0x2A, 0x5B), Color.FromRgb(0x0F, 0x82, 0x86),
            ],
            _ =>
            [
                Color.FromRgb(0x5C, 0xA8, 0xFF), Color.FromRgb(0xFF, 0x9F, 0x5A), Color.FromRgb(0x7F, 0xD8, 0x7F),
                Color.FromRgb(0xC9, 0x8B, 0xF2), Color.FromRgb(0xFF, 0x7E, 0xB0), Color.FromRgb(0x4F, 0xD6, 0xD6),
            ],
        };
        return colours[index % colours.Length];
    }

    /// <summary>The colour of the speaker who owns a line, or null when the script has fewer than two speakers.</summary>
    private Brush? SpeakerBrush(int lineIndex)
    {
        if (_speakers is not { IsMultiSpeaker: true }) return null;
        int index = _speakers.ColourIndexOf(_speakers.SpeakerOf(lineIndex));
        return index < 0 ? null : Frozen(SpeakerColour(index));
    }

    /// <summary>
    /// Draws a line's speaker label as a name tag and returns where the rest of the line starts
    /// (0 when the line has no label, so the whole line is drawn as usual).
    /// </summary>
    private int AddSpeakerLabel(TextBlock block, int lineIndex, string text)
    {
        if (_speakers is null) return 0;
        var (start, length) = _speakers.LabelOf(lineIndex);
        if (length == 0) return 0;
        var name = text.Substring(start, length).TrimEnd(':').Trim();
        var colour = SpeakerBrush(lineIndex);
        var tag = new Run(colour is null ? $"{name}:" : $" {name} ")
        {
            FontSize = Math.Max(12, block.FontSize * 0.55),
            FontWeight = FontWeights.Bold,
            FontStyle = FontStyles.Normal,
            BaselineAlignment = BaselineAlignment.Center,
        };
        if (colour is null)
        {
            tag.Foreground = Frozen(Palette().Direction);
        }
        else
        {
            tag.Foreground = CueText;
            tag.Background = colour;
        }
        block.Inlines.Add(tag);
        // Keep the space after the colon so the first word does not touch the tag.
        int end = start + length;
        if (end < text.Length) block.Inlines.Add(new Run(" "));
        while (end < text.Length && char.IsWhiteSpace(text[end])) end++;
        return end;
    }

    /// <summary>"ALEX speaking · next: SAM in 2 lines" for the status bar; empty for a one-speaker script.</summary>
    private string SpeakerStatus()
    {
        if (_speakers is not { IsMultiSpeaker: true }) return "";
        var turn = _speakers.TurnAt(_position);
        var part = MyPart();
        string Name(string? s) => part is not null && string.Equals(s, part, StringComparison.OrdinalIgnoreCase) ? "you" : s ?? "";
        string now = turn.Speaker is null ? "" : $"{Name(turn.Speaker)} speaking";
        if (turn.Next is null) return now;
        string when = turn.SpokenLinesUntilNext switch
        {
            0 => "",
            1 => " after 1 more line",
            int n => $" after {n} more lines",
        };
        string next = $"next: {Name(turn.Next)}{when}";
        return now.Length == 0 ? next : $"{now}  ·  {next}";
    }
}
