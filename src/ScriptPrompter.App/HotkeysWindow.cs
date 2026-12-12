using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ScriptPrompter.Core.Input;

namespace ScriptPrompter.App;

/// <summary>
/// Keys &amp; pedals: set the keys a foot pedal, presentation clicker or Stream Deck button sends for each
/// action. Press "Set key…", then press the pedal or button: whatever key it sends is recorded.
/// </summary>
public sealed class HotkeysWindow : Window
{
    private static readonly Brush Text = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD));
    private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99));
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0xE8, 0xB3, 0x3C));

    private HotkeyMap _map;
    private readonly Dictionary<PrompterAction, TextBlock> _keyTexts = [];
    private readonly CheckBox _global;
    private readonly TextBlock _message;
    private PrompterAction? _recording;

    public HotkeysWindow(IEnumerable<HotkeyBinding> bindings, bool global)
    {
        Title = "Keys & pedals";
        Width = 640;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));
        _map = new HotkeyMap(bindings);

        var intro = new TextBlock
        {
            Text = "Foot pedals, presentation clickers and Stream Deck buttons send ordinary key presses. Press Set key…, then press "
                + "the pedal or button, and that key does the action. For a Stream Deck, give the button a Hotkey action with a key "
                + "nothing else uses, such as F13 to F24. The built-in keys (Space, arrows, Page Up/Down, Home) keep working unless you "
                + "give one of them a new job here.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Dim,
            Margin = new Thickness(0, 0, 0, 12),
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int row = 0;
        foreach (var action in Enum.GetValues<PrompterAction>())
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = HotkeyMap.Describe(action), Foreground = Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
            var keys = new TextBlock { Foreground = Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var set = new Button { Content = "Set key…", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 3, 0, 3) };
            var clear = new Button { Content = "Clear", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 3, 0, 3) };
            var a = action;
            set.Click += (_, _) => StartRecording(a);
            clear.Click += (_, _) =>
            {
                _map.Clear(a);
                _recording = null;
                Refresh();
            };
            Grid.SetRow(label, row);
            Grid.SetRow(keys, row);
            Grid.SetColumn(keys, 1);
            Grid.SetRow(set, row);
            Grid.SetColumn(set, 2);
            Grid.SetRow(clear, row);
            Grid.SetColumn(clear, 3);
            grid.Children.Add(label);
            grid.Children.Add(keys);
            grid.Children.Add(set);
            grid.Children.Add(clear);
            _keyTexts[action] = keys;
            row++;
        }

        _global = new CheckBox
        {
            Content = "Also work when ScriptPrompter is not the window in front (for example while showing slides)",
            IsChecked = global,
            Foreground = Text,
            Margin = new Thickness(0, 14, 0, 0),
        };
        var globalHint = new TextBlock
        {
            Text = "While this is on, these keys are taken from every other app, so pick keys you don't use elsewhere.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Dim,
            Margin = new Thickness(20, 2, 0, 0),
        };
        _message = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Accent, Margin = new Thickness(0, 10, 0, 0), MinHeight = 18 };

        var defaults = new Button { Content = "Reset to defaults", Padding = new Thickness(12, 4, 12, 4) };
        defaults.Click += (_, _) =>
        {
            _map = new HotkeyMap(HotkeyMap.Defaults);
            _recording = null;
            Refresh();
        };
        var ok = new Button { Content = "Save", IsDefault = true, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 4, 12, 4) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Children = { ok, cancel } };
        var buttons = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right);
        buttons.Children.Add(defaults);

        Content = new StackPanel { Margin = new Thickness(16), Children = { intro, grid, _global, globalHint, _message, buttons } };
        PreviewKeyDown += OnPreviewKeyDown;
        Refresh();
    }

    public IReadOnlyList<HotkeyBinding> Bindings => _map.ToBindings();

    public bool Global => _global.IsChecked == true;

    private void StartRecording(PrompterAction action)
    {
        _recording = action;
        Refresh();
        _message.Text = $"Press the key, pedal or button for \"{HotkeyMap.Describe(action)}\" now (Esc to cancel).";
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_recording is not PrompterAction action) return;
        var key = KeyNames.RealKey(e);
        if (KeyNames.IsModifier(key)) return; // wait for the key that goes with the modifiers
        e.Handled = true;
        _recording = null;
        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            Refresh();
            return;
        }
        if (KeyNames.FromEvent(e) is not Hotkey hotkey) return;
        var moved = _map.Bind(action, hotkey);
        Refresh();
        _message.Text = moved is PrompterAction from
            ? $"{hotkey} now does \"{HotkeyMap.Describe(action)}\" (it was \"{HotkeyMap.Describe(from)}\")."
            : $"{hotkey} now does \"{HotkeyMap.Describe(action)}\".";
    }

    private void Refresh()
    {
        foreach (var (action, text) in _keyTexts)
        {
            var keys = _map.KeysFor(action);
            text.Text = _recording == action ? "press a key…" : keys.Count == 0 ? "—" : string.Join(", ", keys);
            text.Foreground = _recording == action ? Accent : keys.Count == 0 ? Dim : Text;
        }
        if (_recording is null) _message.Text = "";
    }
}
