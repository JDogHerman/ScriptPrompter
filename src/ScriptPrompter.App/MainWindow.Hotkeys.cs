using System.Windows;
using System.Windows.Input;
using ScriptPrompter.Core.Input;

namespace ScriptPrompter.App;

/// <summary>
/// The speaker's own keys for foot pedals, clickers and Stream Deck buttons (Keys &amp; pedals in the
/// toolbar). They are checked before the built-in keys, and optionally registered system-wide so they
/// work while another app is in front. The map itself is in Core (<see cref="HotkeyMap"/>).
/// </summary>
public partial class MainWindow
{
    private HotkeyMap _hotkeys = new();
    private GlobalHotkeys? _globalHotkeys;

    private void InitHotkeys()
    {
        _hotkeys = new HotkeyMap(_settings.Hotkeys);
        // The window handle exists only once the window is shown.
        SourceInitialized += (_, _) => ApplyGlobalHotkeys(showErrors: false);
    }

    private void OnHotkeys(object sender, RoutedEventArgs e) => ShowHotkeys();

    private void ShowHotkeys()
    {
        var dialog = new HotkeysWindow(_hotkeys.ToBindings(), _settings.GlobalHotkeys) { Owner = this };
        // Registered keys would be swallowed before the dialog could record them.
        _globalHotkeys?.UnregisterAll();
        bool saved = dialog.ShowDialog() == true;
        if (saved)
        {
            _hotkeys = new HotkeyMap(dialog.Bindings);
            _settings.Hotkeys = [.. dialog.Bindings];
            _settings.GlobalHotkeys = dialog.Global;
            _settings.Save();
        }
        ApplyGlobalHotkeys(showErrors: saved);
    }

    private void ApplyGlobalHotkeys(bool showErrors)
    {
        if (!_settings.GlobalHotkeys)
        {
            _globalHotkeys?.Dispose();
            _globalHotkeys = null;
            return;
        }
        if (_globalHotkeys is null)
        {
            _globalHotkeys = new GlobalHotkeys(this);
            _globalHotkeys.Pressed += hotkey =>
            {
                // While this window is in front its own key handling already ran (WM_HOTKEY comes instead
                // of the key press), so this is the only path for these keys either way.
                if (_hotkeys.Find(hotkey) is PrompterAction action) RunAction(action);
            };
        }
        var refused = _globalHotkeys.Register(_hotkeys.All.Select(b => b.Key));
        if (refused.Count > 0 && showErrors)
        {
            MessageBox.Show(this, $"Windows would not let ScriptPrompter use {string.Join(", ", refused)} while it is not in front. "
                + "Another app is probably using it. Those keys still work while ScriptPrompter is in front.",
                "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    /// <summary>The speaker's own keys, checked before the built-in ones. True when the key was used.</summary>
    private bool HandleCustomKey(KeyEventArgs e)
    {
        if (KeyNames.FromEvent(e) is not Hotkey hotkey || _hotkeys.Find(hotkey) is not PrompterAction action) return false;
        if (!e.IsRepeat || HotkeyMap.Repeats(action)) RunAction(action);
        return true;
    }

    /// <summary>One action, whichever key, pedal or button asked for it; does what the built-in key does.</summary>
    private void RunAction(PrompterAction action)
    {
        switch (action)
        {
            case PrompterAction.StartPause:
                ToggleListening();
                break;
            case PrompterAction.NextLine:
                MoveLines(1);
                break;
            case PrompterAction.PreviousLine:
                MoveLines(-1);
                break;
            case PrompterAction.ForwardLines:
                MoveLines(5);
                break;
            case PrompterAction.BackLines:
                MoveLines(-5);
                break;
            case PrompterAction.NextSection:
                MoveSections(1);
                break;
            case PrompterAction.PreviousSection:
                MoveSections(-1);
                break;
            case PrompterAction.BackToTop:
                BackToTop();
                break;
            case PrompterAction.ToggleSections:
                ToggleSections();
                break;
            case PrompterAction.LeadMore:
                ChangeLookAhead(+0.5);
                break;
            case PrompterAction.LeadLess:
                ChangeLookAhead(-0.5);
                break;
            case PrompterAction.TextBigger:
                FontSlider.Value = Math.Min(FontSlider.Maximum, FontSlider.Value + 4);
                break;
            case PrompterAction.TextSmaller:
                FontSlider.Value = Math.Max(FontSlider.Minimum, FontSlider.Value - 4);
                break;
            case PrompterAction.ToggleRecording:
                ToggleRecording();
                break;
        }
    }
}
