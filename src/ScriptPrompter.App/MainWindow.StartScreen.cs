using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.App;

/// <summary>
/// Quick start screen: recent scripts, and a "paste and go" box for last-minute reads.
/// Shown at launch and with Ctrl+N; any script that loads hides it. The list itself lives in Core (RecentScriptList).
/// </summary>
public partial class MainWindow
{
    private RecentScriptList? _recent;

    private RecentScriptList Recent => _recent ??= LoadRecent();

    private RecentScriptList LoadRecent()
    {
        var list = new RecentScriptList(_settings.RecentScripts);
        // Earlier versions only remembered the last script; start the list with it.
        if (list.Items.Count == 0 && _settings.LastScriptPath is { } last && File.Exists(last))
            list.Touch(new RecentScript(last, Path.GetFileNameWithoutExtension(last), File.GetLastWriteTimeUtc(last), 0));
        return list;
    }

    private bool StartScreenVisible => StartScreen.Visibility == Visibility.Visible;

    private void ShowStartScreen()
    {
        Pause();
        LayoutButton.IsChecked = false;
        RemoteButton.IsChecked = false;
        OscButton.IsChecked = false;
        SelfieButton.IsChecked = false;
        Toolbar.Visibility = Visibility.Visible;
        Recent.Prune(File.Exists);
        SaveRecent();
        RefreshRecentList();
        StartScreenClose.Visibility = _doc is null ? Visibility.Collapsed : Visibility.Visible;
        StartScreen.Visibility = Visibility.Visible;
        UpdatePasteButtons();
    }

    private void HideStartScreen()
    {
        if (!StartScreenVisible) return;
        StartScreen.Visibility = Visibility.Collapsed;
        Keyboard.Focus(this); // so Space and the arrows reach the prompter, not the paste box
    }

    private void OnQuickStart(object sender, RoutedEventArgs e)
    {
        if (StartScreenVisible && _doc is not null) HideStartScreen();
        else ShowStartScreen();
    }

    private void OnStartScreenClose(object sender, RoutedEventArgs e) => HideStartScreen();

    /// <summary>Keys for the start screen, and Ctrl+N anywhere. Returns true when the key was used.</summary>
    private bool HandleStartScreenKey(KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (!StartScreenVisible)
        {
            if (e.Key != Key.N || !ctrl) return false;
            ShowStartScreen();
            return true;
        }

        switch (e.Key)
        {
            case Key.Enter when ctrl:
                PasteAndGo(PasteBox.Text);
                return true;
            case Key.Escape:
            case Key.N when ctrl:
                if (_doc is not null) HideStartScreen();
                return true;
        }
        if (e.OriginalSource is TextBox) return false; // typing in the paste box

        int digit = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1
            : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1
            : -1;
        switch (e.Key)
        {
            case Key.Enter:
                if (Recent.Items.Count > 0) OpenRecent(Recent.Items[0]);
                return true;
            case Key.V when ctrl:
                OnClipboardGo(this, new RoutedEventArgs());
                return true;
            case Key.Space:
                if (_doc is not null) ToggleListening(); // carries on with the loaded script
                return true;
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.F2:
                return true; // don't move a script that is hidden behind the screen
            case not Key.None when digit >= 0 && !ctrl:
                if (digit < Recent.Items.Count) OpenRecent(Recent.Items[digit]);
                return true;
            default:
                return false;
        }
    }

    // ---------------------------------------------------------------- paste and go

    private void OnPasteBoxChanged(object sender, TextChangedEventArgs e)
    {
        PastePlaceholder.Visibility = PasteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdatePasteButtons();
    }

    private void UpdatePasteButtons() => PasteGoButton.IsEnabled = !string.IsNullOrWhiteSpace(PasteBox.Text);

    private void OnPasteGo(object sender, RoutedEventArgs e) => PasteAndGo(PasteBox.Text);

    private void OnClipboardGo(object sender, RoutedEventArgs e)
    {
        if (!Clipboard.ContainsText())
        {
            UpdateStatus("The clipboard has no text. Copy the script first, or type it in the box.");
            return;
        }
        PasteAndGo(Clipboard.GetText());
    }

    /// <summary>Loads pasted text and starts listening straight away (after the countdown, if it is on).</summary>
    private void PasteAndGo(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !LoadPasted(text)) return;
        PasteBox.Clear();
        ToggleListening(); // starts now, or as soon as the speech model has loaded
    }

    /// <summary>Loads pasted text and keeps a copy so it shows under recent scripts.</summary>
    private bool LoadPasted(string text)
    {
        if (!LoadScript(text, "Pasted script")) return false;
        string? copy = SavePastedCopy(text);
        _settings.LastScriptPath = copy;
        if (copy is not null) RememberRecent(copy, RecentScriptText.TitleOf(text), pasted: true);
        return true;
    }

    private static string? SavePastedCopy(string text)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.PastedFolder);
            string name = RecentScriptText.PastedFileName(DateTime.Now);
            string path = Path.Combine(AppSettings.PastedFolder, name);
            for (int n = 2; File.Exists(path); n++)
                path = Path.Combine(AppSettings.PastedFolder, $"{Path.GetFileNameWithoutExtension(name)}-{n}.txt");
            File.WriteAllText(path, text);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // the read still goes ahead; it just won't be listed
        }
    }

    private static bool IsPastedCopy(string path) =>
        Path.GetFullPath(path).StartsWith(Path.GetFullPath(AppSettings.PastedFolder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- recent scripts

    private void RememberRecent(string path, string? title = null, bool pasted = false)
    {
        int words = _doc?.Tokens.Count ?? 0;
        var evicted = Recent.Touch(new RecentScript(path, title ?? Path.GetFileNameWithoutExtension(path), DateTime.UtcNow, words, pasted));
        foreach (var gone in evicted) DeletePastedCopy(gone);
        SaveRecent();
    }

    private void SaveRecent()
    {
        _settings.RecentScripts = [.. Recent.Items];
        _settings.Save();
    }

    private static void DeletePastedCopy(RecentScript entry)
    {
        if (!entry.Pasted || !IsPastedCopy(entry.Path)) return;
        try
        {
            File.Delete(entry.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind; harmless.
        }
    }

    private void OpenRecent(RecentScript entry)
    {
        if (!File.Exists(entry.Path))
        {
            Recent.Remove(entry.Path);
            SaveRecent();
            RefreshRecentList();
            UpdateStatus($"{Path.GetFileName(entry.Path)} has moved or been deleted, so it was taken off the list");
            return;
        }
        if (entry.Pasted)
        {
            // Reopen as pasted text, so Ctrl+S still asks where to save it.
            try
            {
                if (LoadScript(File.ReadAllText(entry.Path), "Pasted script"))
                {
                    _settings.LastScriptPath = entry.Path;
                    RememberRecent(entry.Path, entry.Title, pasted: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, $"Could not open the pasted script:\n{ex.Message}", "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            return;
        }
        LoadScriptFile(entry.Path);
    }

    private void RemoveRecent(RecentScript entry)
    {
        if (Recent.Remove(entry.Path) is { } removed) DeletePastedCopy(removed);
        SaveRecent();
        RefreshRecentList();
    }

    private void RefreshRecentList()
    {
        var items = new List<UIElement>();
        var now = DateTime.Now;
        for (int i = 0; i < Recent.Items.Count; i++) items.Add(RecentItem(Recent.Items[i], i, now));
        RecentList.ItemsSource = items;
        NoRecentText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static readonly Brush ItemBack = Frozen(0x22, 0x22, 0x22);
    private static readonly Brush ItemHover = Frozen(0x2E, 0x2E, 0x2E);
    private static readonly Brush TitleBrush = Frozen(0xEE, 0xEE, 0xEE);
    private static readonly Brush DetailBrush = Frozen(0x8A, 0x8A, 0x8A);
    private static readonly Brush BadgeBrush = Frozen(0xE8, 0xB3, 0x3C);

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private UIElement RecentItem(RecentScript entry, int index, DateTime now)
    {
        var details = new List<string>
        {
            entry.Pasted ? "Pasted" : Path.GetFileName(Path.GetDirectoryName(entry.Path)) is { Length: > 0 } folder ? folder : entry.Path,
            RecentScriptText.When(entry.OpenedUtc.ToLocalTime(), now),
        };
        if (entry.Words > 0) details.Add(RecentScriptText.Length(entry.Words));

        var text = new StackPanel();
        text.Children.Add(new TextBlock
        {
            Text = entry.Title, Foreground = TitleBrush, FontSize = 17, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock
        {
            Text = string.Join("  ·  ", details), Foreground = DetailBrush, FontSize = 13, Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var row = new DockPanel();
        var badge = new TextBlock
        {
            Text = index < 9 ? $"{index + 1}" : "", Foreground = BadgeBrush, FontSize = 17, FontWeight = FontWeights.Bold,
            Width = 26, VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(badge, Dock.Left);
        row.Children.Add(badge);
        row.Children.Add(text);

        var border = new Border
        {
            Background = ItemBack, CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 10, 40, 10),
            Child = row, Cursor = Cursors.Hand,
            ToolTip = entry.Pasted ? "Pasted script" : entry.Path,
        };
        border.MouseEnter += (_, _) => border.Background = ItemHover;
        border.MouseLeave += (_, _) => border.Background = ItemBack;
        border.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenRecent(entry);
        };

        var remove = new Button
        {
            Content = "✕", Focusable = false, Width = 28, Height = 28, Margin = new Thickness(0, 0, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = DetailBrush,
            ToolTip = entry.Pasted ? "Remove from the list and delete the pasted copy" : "Remove from the list (the file is kept)",
        };
        remove.Click += (_, e) =>
        {
            e.Handled = true;
            RemoveRecent(entry);
        };

        var cell = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        cell.Children.Add(border);
        cell.Children.Add(remove);
        return cell;
    }
}
