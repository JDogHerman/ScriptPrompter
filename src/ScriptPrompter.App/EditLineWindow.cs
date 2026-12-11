using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ScriptPrompter.App;

/// <summary>A small box to fix one line mid-run. Enter saves, Shift+Enter adds a line, Esc cancels.</summary>
public sealed class EditLineWindow : Window
{
    private readonly TextBox _box;

    public EditLineWindow(string text, int lineNumber)
    {
        Title = $"Edit line {lineNumber}";
        Width = 720;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));

        _box = new TextBox
        {
            Text = text,
            FontSize = 20,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = false,
            MinHeight = 80,
            Padding = new Thickness(6),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        _box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                int caret = _box.CaretIndex;
                _box.Text = _box.Text.Insert(caret, "\n");
                _box.CaretIndex = caret + 1;
                e.Handled = true;
            }
        };

        var hint = new TextBlock
        {
            Text = "Tracking carries on from the same place. Enter saves, Shift+Enter starts a new line, Esc cancels. Cues like [pause] and *emphasis* work here too.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99)),
            Margin = new Thickness(0, 8, 0, 8),
        };

        var ok = new Button { Content = "Save line", IsDefault = true, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 4, 12, 4) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } };

        Content = new StackPanel { Margin = new Thickness(16), Children = { _box, hint, buttons } };
        Loaded += (_, _) =>
        {
            _box.Focus();
            _box.SelectAll();
        };
    }

    public string Text => _box.Text;
}
