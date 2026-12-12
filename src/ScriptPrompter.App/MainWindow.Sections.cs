using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.App;

/// <summary>
/// The sections jump list beside the script: headings (bracketed lines such as [INTRO], and Markdown or
/// Word headings) or, in a script without any, its paragraphs. Click one to go there; tracking carries
/// on from that line. The list is built in Core (<see cref="ScriptNavigator.Sections"/>); this only shows it.
/// </summary>
public partial class MainWindow
{
    private IReadOnlyList<ScriptSection> _sections = [];
    private int _shownSection = -2;

    private void InitSections()
    {
        SectionsButton.IsChecked = _settings.ShowSections;
        SectionsPanel.Visibility = _settings.ShowSections ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Rebuilds the list after a script is loaded or edited.</summary>
    private void RefreshSections()
    {
        _sections = _doc is null ? [] : ScriptNavigator.Sections(_doc);
        SectionsList.ItemsSource = _sections;
        bool headings = _doc is not null && _sections.Count > 0 && !_doc.Lines[_sections[0].LineIndex].IsSpoken;
        SectionsHint.Text = _doc is null ? ""
            : _sections.Count == 0 ? "No sections in this script."
            : headings ? "Click to jump. Ctrl+Page Down and Ctrl+Page Up move a section at a time."
            : "No headings, so paragraphs are listed. Put a heading on its own line in [brackets] (or use # in Markdown) to name sections.";
        _shownSection = -2;
        UpdateCurrentSection();
    }

    /// <summary>Marks the section being read; called with every status update.</summary>
    private void UpdateCurrentSection()
    {
        if (_doc is null || _sections.Count == 0)
        {
            SectionsList.SelectedIndex = -1;
            return;
        }
        int current = ScriptNavigator.CurrentSection(_doc, _sections, _position);
        if (current == _shownSection) return;
        _shownSection = current;
        SectionsList.SelectedIndex = current;
        if (current >= 0 && SectionsPanel.IsVisible) SectionsList.ScrollIntoView(_sections[current]);
    }

    private void OnSectionsToggle(object sender, RoutedEventArgs e) => ShowSections(SectionsButton.IsChecked == true);

    private void ToggleSections() => ShowSections(!_settings.ShowSections);

    private void ShowSections(bool show)
    {
        _settings.ShowSections = show;
        SectionsButton.IsChecked = show;
        SectionsPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _shownSection = -2;
        UpdateCurrentSection();
    }

    private void OnSectionClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        var item = ItemsControl.ContainerFromElement(SectionsList, source) as ListBoxItem;
        if (item?.DataContext is ScriptSection section)
        {
            SeekToLine(section.LineIndex);
            e.Handled = true;
        }
    }

    /// <summary>Next or previous section (pedal, hotkey, Ctrl+Page Down / Ctrl+Page Up).</summary>
    private void MoveSections(int delta)
    {
        if (_doc is null) return;
        if (_sections.Count == 0)
        {
            UpdateStatus("This script has no sections to jump between");
            return;
        }
        SeekToPosition(ScriptNavigator.MoveSections(_doc, _sections, _position, delta));
    }
}
