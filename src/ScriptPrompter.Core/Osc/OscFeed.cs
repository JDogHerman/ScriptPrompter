using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Script;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.Core.Osc;

/// <summary>
/// Turns what the prompter is doing into OSC messages for show control (QLab, consoles, etc.).
/// Feed it the window's state after every change; it returns only what changed, so calling it
/// often is cheap and sends nothing twice. Addresses, with the default prefix:
/// <list type="bullet">
/// <item><c>/scriptprompter/running 1|0</c> when the speaker starts or pauses.</item>
/// <item><c>/scriptprompter/state "paused"|"following"|"holding"|"searching"</c>, the reading-zone marker's colour.</item>
/// <item><c>/scriptprompter/line N "text"</c> when the current line changes (N counts from 1, as numbered in the file).</item>
/// <item><c>/scriptprompter/word N "word"</c> and <c>/scriptprompter/progress 0..1</c> when the position moves.</item>
/// <item><c>/scriptprompter/cue "label"</c> plus the cue's own message when a <c>[CUE …]</c> or <c>[OSC …]</c> marker is reached.</item>
/// </list>
/// Cues fire only from tracking, never from a manual move: once the speaker says the word before the
/// marker (or, for a marker with no word before it, as soon as they press start there). Each fires
/// once per pass; moving back before a marker arms it again. A tracking jump of more than
/// <see cref="MaxCueJumpWords"/> words (the tracker finding its place again after being lost) passes
/// the cues in between without firing them, so a recovery never sets off a burst of cues.
/// </summary>
public sealed class OscFeed
{
    public const string DefaultPrefix = "/scriptprompter";

    /// <summary>Longest forward move, in words, that still fires the cues it crosses.</summary>
    public const int MaxCueJumpWords = 40;

    private readonly string _prefix;
    private ScriptDocument? _doc;
    private IReadOnlyList<OscCue> _cues = [];
    private bool[] _fired = [];
    private int _position = int.MinValue;
    private int _line = int.MinValue;
    private bool? _running;
    private string? _state;

    public OscFeed(string? prefix = DefaultPrefix)
    {
        _prefix = NormalizePrefix(prefix);
    }

    public string Prefix => _prefix;

    /// <summary>Cue markers in the current script.</summary>
    public IReadOnlyList<OscCue> Cues => _cues;

    /// <summary>"/scriptprompter", "/show/", "show" and "" become "/scriptprompter", "/show", "/show" and "".</summary>
    public static string NormalizePrefix(string? prefix)
    {
        var p = (prefix ?? "").Trim().TrimEnd('/');
        if (p.Length == 0) return "";
        return p.StartsWith('/') ? p : "/" + p;
    }

    /// <summary>Forgets what was sent, so the next <see cref="Update"/> sends the full state (after turning output on).</summary>
    public void Resend()
    {
        _position = int.MinValue;
        _line = int.MinValue;
        _running = null;
        _state = null;
    }

    /// <summary>
    /// The messages to send for the prompter's current state.
    /// </summary>
    /// <param name="doc">The script shown, or null before one is opened.</param>
    /// <param name="position">Last script word said (-1 before the first).</param>
    /// <param name="running">Listening (the speaker pressed start).</param>
    /// <param name="state">The tracker's state.</param>
    /// <param name="fromTracking">True when the position came from the speaker's voice; false for clicks, keys, the phone remote and edits.</param>
    public IReadOnlyList<OscMessage> Update(ScriptDocument? doc, int position, bool running, TrackingState state, bool fromTracking)
    {
        var messages = new List<OscMessage>();
        if (doc is null)
        {
            _doc = null;
            _cues = [];
            _fired = [];
        }
        else if (!ReferenceEquals(doc, _doc))
        {
            // A new or edited script: nothing behind the speaker fires, everything ahead is armed.
            _doc = doc;
            _cues = OscCues.Find(doc);
            _fired = _cues.Select(c => c.AfterPosition < position).ToArray();
            _position = int.MinValue;
            _line = int.MinValue;
            fromTracking = false;
        }

        bool started = running && _running != true;
        if (_running != running)
        {
            _running = running;
            messages.Add(new OscMessage(Address("/running"), running ? 1 : 0));
        }

        string stateName = StateName(running, state);
        if (stateName != _state)
        {
            _state = stateName;
            messages.Add(new OscMessage(Address("/state"), stateName));
        }

        if (doc is null) return messages;

        int before = _position;
        if (position != _position)
        {
            _position = position;
            int line = doc.LineOf(position);
            if (line != _line)
            {
                _line = line;
                messages.Add(new OscMessage(Address("/line"), line + 1, doc.Lines.Count > line ? doc.Lines[line].Text : ""));
            }
            messages.Add(new OscMessage(Address("/word"), position + 1, WordText(doc, position)));
            float progress = doc.Tokens.Count == 0 ? 0f : (float)Math.Round((position + 1) / (double)doc.Tokens.Count, 4);
            messages.Add(new OscMessage(Address("/progress"), progress));
        }

        // Re-arm cues the speaker is now before; fire cues reached by voice or by starting there.
        bool byVoice = running && fromTracking && before != int.MinValue
            && position > before && position - before <= MaxCueJumpWords;
        for (int i = 0; i < _cues.Count; i++)
        {
            var cue = _cues[i];
            if (cue.AfterPosition > position)
            {
                _fired[i] = false;
                continue;
            }
            if (_fired[i]) continue;
            if (byVoice || started)
            {
                _fired[i] = true;
                messages.Add(new OscMessage(Address("/cue"), cue.Label));
                messages.Add(cue.Message);
            }
            else if (cue.AfterPosition < position || fromTracking)
            {
                _fired[i] = true; // passed by a manual move or a long jump: skipped, not fired
            }
            // else: a manual move to just before the marker keeps it armed, so it fires on start.
        }

        return messages;
    }

    private string Address(string suffix) => _prefix + suffix;

    private static string StateName(bool running, TrackingState state) =>
        TrackingIndicator.Level(running, state) switch
        {
            IndicatorLevel.Following => "following",
            IndicatorLevel.Holding => "holding",
            IndicatorLevel.Searching => "searching",
            _ => "paused",
        };

    /// <summary>The word as written in the script (with its capitals and punctuation), or "" before the first.</summary>
    private static string WordText(ScriptDocument doc, int position)
    {
        if (position < 0 || position >= doc.Tokens.Count) return "";
        var token = doc.Tokens[position];
        var text = doc.Lines[token.LineIndex].Text;
        return token.CharStart + token.CharLength <= text.Length ? text.Substring(token.CharStart, token.CharLength) : token.Text;
    }
}
