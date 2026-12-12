using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.App;

/// <summary>
/// Live script edits: right-click a line (or F2 for the current one) to fix it without losing the place;
/// Ctrl+S saves. Right-click rather than double-click, because a left click already moves the place.
/// </summary>
public partial class MainWindow
{
    private int _scriptLoads;
    private bool _scriptEdited;

    private void OnLineRightClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TextBlock { Tag: int line }) return;
        e.Handled = true;
        EditLine(line);
    }

    /// <summary>Opens the edit box. Listening carries on meanwhile; the place is mapped when the edit is saved.</summary>
    private void EditLine(int lineIndex)
    {
        if (_doc is null || lineIndex < 0 || lineIndex >= _doc.Lines.Count) return;
        var dialog = new EditLineWindow(_doc.Lines[lineIndex].Text, lineIndex + 1) { Owner = this };
        if (dialog.ShowDialog() != true || _doc is null) return;
        ApplyEdit(lineIndex, dialog.Text);
    }

    private void ApplyEdit(int lineIndex, string text)
    {
        var before = _doc!;
        if (lineIndex >= before.Lines.Count || text.TrimEnd() == before.Lines[lineIndex].Text) return;
        var after = ScriptEditor.ReplaceLine(before, lineIndex, text);
        if (after.Tokens.Count == 0)
        {
            MessageBox.Show(this, "That would leave the script with no words to follow.", "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _scriptEdited = true;
        SwapDocument(before, after);
        UpdateStatus(CanSaveInPlace() ? "Line changed. Ctrl+S saves the script" : "Line changed. Ctrl+S saves a copy of the script as text");
    }

    /// <summary>Puts a re-parsed script in place, keeping the speaker's place.</summary>
    private void SwapDocument(ScriptDocument before, ScriptDocument after)
    {
        int position = ScriptEditor.MapPosition(before, after, _position);
        _doc = after;
        _tokensByLine = after.Tokens.ToLookup(t => t.LineIndex);
        _position = position;
        _session?.ReplaceScript(after, position);
        BuildLines();
        ResetRehearsal(); // word positions changed, so the report starts afresh from here
    }

    private void ShowDirectionMarkers()
    {
        var m = _settings.DirectionMarkers;
        MarkBracketsBox.IsChecked = m.HasFlag(DirectionMarkers.Brackets);
        MarkParensBox.IsChecked = m.HasFlag(DirectionMarkers.Parentheses);
        MarkBracesBox.IsChecked = m.HasFlag(DirectionMarkers.Braces);
        MarkAnglesBox.IsChecked = m.HasFlag(DirectionMarkers.AngleBrackets);
    }

    /// <summary>The "Not spoken" marks changed: re-read the open script with them, keeping the place.</summary>
    private void OnDirectionMarkersChanged(object sender, RoutedEventArgs e)
    {
        var markers = DirectionMarkers.None;
        if (MarkBracketsBox.IsChecked == true) markers |= DirectionMarkers.Brackets;
        if (MarkParensBox.IsChecked == true) markers |= DirectionMarkers.Parentheses;
        if (MarkBracesBox.IsChecked == true) markers |= DirectionMarkers.Braces;
        if (MarkAnglesBox.IsChecked == true) markers |= DirectionMarkers.AngleBrackets;
        if (markers == _settings.DirectionMarkers) return;

        if (_doc is not null)
        {
            var after = ScriptEditor.WithMarkers(_doc, markers);
            if (after.Tokens.Count == 0)
            {
                MessageBox.Show(this, "With those marks the script would have no words to follow.", "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Information);
                ShowDirectionMarkers();
                return;
            }
            _settings.DirectionMarkers = markers;
            SwapDocument(_doc, after);
        }
        _settings.DirectionMarkers = markers;
    }

    /// <summary>
    /// Only plain-text scripts are written back over; anything else would lose its formatting.
    /// Pasted scripts are kept in the app's own folder, so saving one asks where it should go.
    /// </summary>
    private bool CanSaveInPlace() =>
        _settings.LastScriptPath is { } path && Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase) && File.Exists(path)
        && !IsPastedCopy(path);

    private void SaveScript()
    {
        if (_doc is null) return;
        string? path = CanSaveInPlace() ? _settings.LastScriptPath : null;
        if (path is null)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save script as text",
                Filter = "Text (*.txt)|*.txt",
                FileName = Path.GetFileNameWithoutExtension(_scriptName) + (_scriptEdited ? " (edited)" : "") + ".txt",
            };
            if (dialog.ShowDialog(this) != true) return;
            path = dialog.FileName;
        }
        try
        {
            File.WriteAllText(path, ScriptEditor.TextOf(_doc).Replace("\n", Environment.NewLine));
            _settings.LastScriptPath = path;
            _scriptName = Path.GetFileName(path);
            _scriptEdited = false;
            RememberRecent(path);
            UpdateStatus($"Saved {_scriptName}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Could not save the script:\n{ex.Message}", "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
