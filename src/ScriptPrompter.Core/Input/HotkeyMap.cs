using System.Text;

namespace ScriptPrompter.Core.Input;

/// <summary>Things a key, foot pedal or Stream Deck button can do. Saved by name in settings.</summary>
public enum PrompterAction
{
    StartPause,
    NextLine,
    PreviousLine,
    /// <summary>Forward several lines (like Page Down).</summary>
    ForwardLines,
    /// <summary>Back several lines (like Page Up).</summary>
    BackLines,
    NextSection,
    PreviousSection,
    BackToTop,
    ToggleSections,
    LeadMore,
    LeadLess,
    TextBigger,
    TextSmaller,
    /// <summary>Start or stop a selfie-mode recording.</summary>
    ToggleRecording,
}

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>
/// A key with modifiers, such as <c>F13</c>, <c>Ctrl+Shift+P</c> or <c>MediaPlayPause</c>. The key is a
/// name the window understands (a WPF <c>Key</c> name); this type only parses, normalises and compares.
/// </summary>
public readonly record struct Hotkey(HotkeyModifiers Modifiers, string Key)
{
    public bool Equals(Hotkey other) =>
        Modifiers == other.Modifiers && string.Equals(Key, other.Key, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(Modifiers, StringComparer.OrdinalIgnoreCase.GetHashCode(Key ?? ""));

    /// <summary>"Ctrl+Alt+Shift+Win+Key", modifiers always in that order.</summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        if (Modifiers.HasFlag(HotkeyModifiers.Ctrl)) sb.Append("Ctrl+");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) sb.Append("Alt+");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) sb.Append("Shift+");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) sb.Append("Win+");
        return sb.Append(Key).ToString();
    }

    /// <summary>Reads "ctrl + shift + f13", "Control+P", "Win+F5", "PageDown". Needs exactly one non-modifier key.</summary>
    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = HotkeyModifiers.None;
        string? key = null;
        foreach (var part in parts)
        {
            if (part.Length == 0) return false;
            var modifier = part.ToLowerInvariant() switch
            {
                "ctrl" or "control" => HotkeyModifiers.Ctrl,
                "alt" => HotkeyModifiers.Alt,
                "shift" => HotkeyModifiers.Shift,
                "win" or "windows" or "meta" => HotkeyModifiers.Win,
                _ => HotkeyModifiers.None,
            };
            if (modifier != HotkeyModifiers.None)
            {
                if (key is not null) return false; // modifiers come first
                modifiers |= modifier;
                continue;
            }
            if (key is not null || !part.All(char.IsAsciiLetterOrDigit)) return false;
            key = part;
        }
        if (key is null) return false;
        hotkey = new Hotkey(modifiers, char.ToUpperInvariant(key[0]) + key[1..]);
        return true;
    }
}

/// <summary>One saved binding: an action and the key that triggers it.</summary>
public sealed record HotkeyBinding(PrompterAction Action, string Key);

/// <summary>
/// The speaker's own key bindings, for foot pedals, presentation clickers and Stream Deck buttons (all of
/// which send ordinary key presses), on top of the built-in keys. A key does one action; an action can
/// have several keys. Bindings that do not parse are dropped, so a hand-edited settings file can't break startup.
/// </summary>
public sealed class HotkeyMap
{
    private readonly List<(Hotkey Key, PrompterAction Action)> _bindings = [];

    public HotkeyMap(IEnumerable<HotkeyBinding>? bindings = null)
    {
        foreach (var binding in bindings ?? Defaults)
        {
            if (Enum.IsDefined(binding.Action) && Hotkey.TryParse(binding.Key, out var key)) Bind(binding.Action, key);
        }
    }

    /// <summary>
    /// Media keys out of the box: many Bluetooth pedals and remotes send play/pause and next/previous track.
    /// Page Up/Down and the arrow keys, which most pedals and clickers send, are built in already.
    /// </summary>
    public static IReadOnlyList<HotkeyBinding> Defaults { get; } =
    [
        new(PrompterAction.StartPause, "MediaPlayPause"),
        new(PrompterAction.NextSection, "MediaNextTrack"),
        new(PrompterAction.PreviousSection, "MediaPreviousTrack"),
    ];

    public PrompterAction? Find(Hotkey key)
    {
        foreach (var b in _bindings)
        {
            if (b.Key.Equals(key)) return b.Action;
        }
        return null;
    }

    public IReadOnlyList<Hotkey> KeysFor(PrompterAction action) => [.. _bindings.Where(b => b.Action == action).Select(b => b.Key)];

    public IEnumerable<(Hotkey Key, PrompterAction Action)> All => _bindings;

    /// <summary>Binds a key to an action. A key already bound to another action moves here; returns that action.</summary>
    public PrompterAction? Bind(PrompterAction action, Hotkey key)
    {
        int existing = _bindings.FindIndex(b => b.Key.Equals(key));
        PrompterAction? moved = null;
        if (existing >= 0)
        {
            if (_bindings[existing].Action == action) return null;
            moved = _bindings[existing].Action;
            _bindings.RemoveAt(existing);
        }
        _bindings.Add((key, action));
        return moved;
    }

    public void Clear(PrompterAction action) => _bindings.RemoveAll(b => b.Action == action);

    public List<HotkeyBinding> ToBindings() => [.. _bindings.Select(b => new HotkeyBinding(b.Action, b.Key.ToString()))];

    /// <summary>Whether an action makes sense to repeat while a key or pedal is held down.</summary>
    public static bool Repeats(PrompterAction action) => action is PrompterAction.NextLine or PrompterAction.PreviousLine
        or PrompterAction.ForwardLines or PrompterAction.BackLines or PrompterAction.TextBigger or PrompterAction.TextSmaller;

    /// <summary>Wording for the settings dialog.</summary>
    public static string Describe(PrompterAction action) => action switch
    {
        PrompterAction.StartPause => "Start or pause",
        PrompterAction.NextLine => "Next line",
        PrompterAction.PreviousLine => "Previous line",
        PrompterAction.ForwardLines => "Forward five lines",
        PrompterAction.BackLines => "Back five lines",
        PrompterAction.NextSection => "Next section",
        PrompterAction.PreviousSection => "Previous section (or start of this one)",
        PrompterAction.BackToTop => "Back to the top",
        PrompterAction.ToggleSections => "Show or hide the sections list",
        PrompterAction.LeadMore => "Scroll further ahead",
        PrompterAction.LeadLess => "Scroll less far ahead",
        PrompterAction.TextBigger => "Bigger text",
        PrompterAction.TextSmaller => "Smaller text",
        PrompterAction.ToggleRecording => "Start or stop recording (selfie mode)",
        _ => action.ToString(),
    };
}
