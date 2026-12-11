using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.App;

/// <summary>
/// Recovery helper: while the tracker has lost the place, the most likely lines are tinted and
/// numbered 1 to 3. Press the number or click the line to go there. Nothing scrolls by itself.
/// </summary>
public partial class MainWindow
{
    private RecoveryHelper? _recovery;
    private IReadOnlyList<RecoveryCandidate> _candidates = [];
    private int _lastSure = -1;
    private long _lastRecoveryTicks;

    private bool HasRecoveryCandidates => _candidates.Count > 0;

    private void RecoveryPosition(AlignmentUpdate update)
    {
        if (update.State == TrackingState.Locked)
        {
            _lastSure = update.Position;
            if (_candidates.Count > 0) ClearRecovery();
            _recovery?.Clear();
        }
        else if (update.State == TrackingState.Searching)
        {
            RefreshCandidates(force: true);
        }
    }

    private void RecoveryHeard(RecognitionEvent e)
    {
        if (_recovery is null) return;
        _recovery.OnHeard(e);
        if (_listening && _state == TrackingState.Searching) RefreshCandidates(force: false);
    }

    /// <summary>Recomputes the places at most three times a second; the script search is not free.</summary>
    private void RefreshCandidates(bool force)
    {
        if (_recovery is null || !_listening) return;
        long now = Environment.TickCount64;
        if (!force && now - _lastRecoveryTicks < 300) return;
        _lastRecoveryTicks = now;

        var next = _recovery.Candidates(_lastSure);
        if (next.Select(c => c.LineIndex).SequenceEqual(_candidates.Select(c => c.LineIndex))) return;
        _candidates = next;
        ShowCandidates();
    }

    private void ClearRecovery()
    {
        if (_candidates.Count == 0) return;
        _candidates = [];
        ShowCandidates();
    }

    private void ShowCandidates()
    {
        foreach (var block in _lineBlocks) block.Background = null;
        for (int i = 0; i < _candidates.Count; i++)
        {
            if (_candidates[i].LineIndex < _lineBlocks.Count) _lineBlocks[_candidates[i].LineIndex].Background = CandidateBrush(i);
        }
        _renderedPosition = -2; // redraw so the number badges appear or go
        RenderHighlights();
        UpdateStatus();
    }

    private static Brush CandidateBrush(int rank)
    {
        byte alpha = rank switch { 0 => 0x50, 1 => 0x34, _ => 0x22 };
        var brush = new SolidColorBrush(Color.FromArgb(alpha, 0xE0, 0x55, 0x4B));
        brush.Freeze();
        return brush;
    }

    /// <summary>The number to press, at the start of a highlighted line.</summary>
    private void AddRecoveryBadge(TextBlock block, int lineIndex)
    {
        for (int i = 0; i < _candidates.Count; i++)
        {
            if (_candidates[i].LineIndex != lineIndex) continue;
            block.Inlines.Add(new Run($" {i + 1} ")
            {
                FontSize = Math.Max(12, block.FontSize * 0.5),
                FontWeight = System.Windows.FontWeights.Bold,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0xE0, 0x55, 0x4B)),
                BaselineAlignment = System.Windows.BaselineAlignment.Center,
            });
            block.Inlines.Add(new Run(" "));
            return;
        }
    }

    private void JumpToCandidate(int index)
    {
        if (index >= _candidates.Count) return;
        var target = _candidates[index];
        SeekToPosition(target.Position);
    }
}
