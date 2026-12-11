using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using ScriptPrompter.Core.Script;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.App;

/// <summary>
/// The rehearsal report: headline numbers, then each skipped line, ad-lib and pace change.
/// Clicking an entry moves the prompter there. Built in code; it only shows what Core produced.
/// </summary>
public sealed class ReportWindow : Window
{
    private readonly string _text;

    public ReportWindow(RehearsalReport report, ScriptDocument script, string scriptName, Action<int> jumpToLine)
    {
        Title = $"Rehearsal report: {scriptName}";
        Width = 720;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));
        _text = RehearsalReportText.ToText(report, script, scriptName, DateTime.Now);

        var root = new DockPanel { Margin = new Thickness(16) };

        var summary = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var line in RehearsalReportText.Summary(report))
        {
            summary.Children.Add(new TextBlock { Text = line, FontSize = 18, Foreground = Brushes.White, Margin = new Thickness(0, 2, 0, 2) });
        }
        DockPanel.SetDock(summary, Dock.Top);
        root.Children.Add(summary);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var save = new Button { Content = "Save as text…", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => Save(scriptName);
        var copy = new Button { Content = "Copy", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += (_, _) => Clipboard.SetText(_text);
        var close = new Button { Content = "Close", Padding = new Thickness(12, 4, 12, 4), IsCancel = true, IsDefault = true };
        close.Click += (_, _) => Close();
        buttons.Children.Add(save);
        buttons.Children.Add(copy);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var items = RehearsalReportText.Items(report, script);
        var hint = new TextBlock
        {
            Text = items.Count == 0 ? "Clean run: no skipped lines, ad-libs or pace changes." : "Click an entry to go to that line.",
            Foreground = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99)),
            Margin = new Thickness(0, 0, 0, 6),
        };
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);

        var list = new ListBox
        {
            Background = new SolidColorBrush(Color.FromRgb(0x26, 0x26, 0x26)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            FontSize = 15,
        };
        foreach (var item in items)
        {
            var row = new ListBoxItem
            {
                Content = new TextBlock { Text = item.Text, TextWrapping = TextWrapping.Wrap, Foreground = ColourFor(item.Text) },
                Tag = item.LineIndex,
                Padding = new Thickness(6, 4, 6, 4),
                Cursor = item.LineIndex is null ? Cursors.Arrow : Cursors.Hand,
            };
            row.PreviewMouseLeftButtonUp += (_, _) =>
            {
                if (row.Tag is int line) jumpToLine(line);
            };
            list.Items.Add(row);
        }
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        root.Children.Add(list);

        Content = root;
    }

    private static Brush ColourFor(string text) => text switch
    {
        _ when text.StartsWith("Skipped", StringComparison.Ordinal) => new SolidColorBrush(Color.FromRgb(0xE0, 0x7A, 0x6F)),
        _ when text.StartsWith("Ad-lib", StringComparison.Ordinal) || text.StartsWith("Lost", StringComparison.Ordinal) => new SolidColorBrush(Color.FromRgb(0x7F, 0xB5, 0xEC)),
        _ => new SolidColorBrush(Color.FromRgb(0xE8, 0xC4, 0x6A)),
    };

    private void Save(string scriptName)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save rehearsal report",
            Filter = "Text (*.txt)|*.txt",
            FileName = $"{Path.GetFileNameWithoutExtension(scriptName)} rehearsal {DateTime.Now:yyyy-MM-dd HHmm}.txt",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, _text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Could not save the report:\n{ex.Message}", "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
