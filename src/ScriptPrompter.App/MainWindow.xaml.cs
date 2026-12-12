using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using ScriptPrompter.Core;
using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Display;
using ScriptPrompter.Core.Script;
using ScriptPrompter.Core.Tracking;
using ScriptPrompter.Speech;

namespace ScriptPrompter.App;

/// <summary>
/// The prompter: one window, the script in large type, kept level with the reading-zone marker
/// as the speaker talks. Space starts and pauses; clicking a line or the arrow keys move the place.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly List<TextBlock> _lineBlocks = [];
    // Each line sits in a full-width border that carries the current-line band and accent bar.
    private readonly List<Border> _lineBorders = [];
    private readonly DispatcherTimer _toolbarTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private ScriptDocument? _doc;
    private ILookup<int, ScriptToken> _tokensByLine = Array.Empty<ScriptToken>().ToLookup(t => t.LineIndex);
    private string _scriptName = "";
    private TrackingSession? _session;
    private Task<TrackingSession?>? _sessionLoading;
    private MicrophoneSource? _mic;
    private int _position = -1;
    private int _renderedPosition = -2;
    private TrackingState _state = TrackingState.Waiting;
    private bool _listening;
    private bool _startWhenReady;
    private readonly ScrollFollower _follower = new();
    private static readonly BuildInfo Build = BuildInfo.FromAssembly(typeof(MainWindow).Assembly);
    private volatile string? _modelName;
    private TimeSpan _lastFrame;
    private WindowState _stateBeforeFullScreen;

    public MainWindow()
    {
        InitializeComponent();
        Title = $"ScriptPrompter {Build.Display}";

        FontSlider.Value = _settings.FontSize;
        ThemeBox.ItemsSource = new[] { "Dark", "Light", "High contrast" };
        ThemeBox.SelectedIndex = (int)_settings.Theme;
        CountdownBox.IsChecked = _settings.Countdown;
        HeardBox.IsChecked = _settings.ShowHeardWords;
        LoadMicrophones();
        LoadLayoutOptions();
        LoadOutputOptions();
        InitRemote();
        InitSections();
        InitFallback();
        InitHotkeys();
        InitOsc();
        InitSelfie();

        _toolbarTimer.Tick += (_, _) =>
        {
            _toolbarTimer.Stop();
            if (_listening) Toolbar.Visibility = Visibility.Collapsed;
        };
        PrompterArea.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged) ApplyMargins();
            LayoutReadingZone();
        };
        CompositionTarget.Rendering += OnRendering;
        Closing += OnClosing;
        // The options popup is its own little window; don't leave it floating over other apps.
        Deactivated += (_, _) => LayoutButton.IsChecked = false;
        LocationChanged += (_, _) => LayoutButton.IsChecked = false;
        Deactivated += (_, _) => RemoteButton.IsChecked = false;
        LocationChanged += (_, _) => RemoteButton.IsChecked = false;
        Deactivated += (_, _) => OscButton.IsChecked = false;
        LocationChanged += (_, _) => OscButton.IsChecked = false;
        Loaded += (_, _) => ShowStartScreen();
    }

    // ---------------------------------------------------------------- script loading

    private bool LoadScriptFile(string path)
    {
        try
        {
            if (!LoadScript(ScriptImporter.LoadText(path), Path.GetFileName(path))) return false;
            _settings.LastScriptPath = path;
            RememberRecent(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException)
        {
            MessageBox.Show(this, $"Could not open {Path.GetFileName(path)}:\n{ex.Message}", "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private bool LoadScript(string text, string name)
    {
        _recorder = null; // the old run ends without a report
        Pause();
        if (IsRecording) _ = StopRecordingAsync(); // a new script ends the take
        var doc = ScriptParser.Parse(text, _settings.DirectionMarkers);
        if (doc.Tokens.Count == 0)
        {
            MessageBox.Show(this, "That script has no words to follow.", "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        _doc = doc;
        _tokensByLine = doc.Tokens.ToLookup(t => t.LineIndex);
        _scriptName = name;
        _scriptLoads++;
        _scriptEdited = false;
        _position = -1;
        _renderedPosition = -2;
        _state = TrackingState.Waiting;
        _follower.Reset(0);
        EmptyHint.Visibility = Visibility.Collapsed;
        HideStartScreen();
        BuildLines();
        ResetRehearsal();
        Scroller.ScrollToVerticalOffset(0);
        _ = CreateSessionAsync(doc);
        UpdateStatus();
        return true;
    }

    private async Task CreateSessionAsync(ScriptDocument doc)
    {
        int load = _scriptLoads;
        var old = _session;
        _session = null;
        if (old is not null) await old.DisposeAsync();

        var modelDir = ModelLocator.Find();
        if (modelDir is null)
        {
            MessageBox.Show(this, ModelLocator.MissingMessage(), "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Warning);
            UpdateStatus();
            return;
        }

        UpdateStatus("Loading speech model…");
        _sessionLoading = Task.Run(() =>
        {
            var recognizer = new SherpaRecognizer(new SherpaModelOptions { ModelDirectory = modelDir, NumThreads = 2 });
            _modelName = recognizer.ModelName;
            return (TrackingSession?)new TrackingSession(doc, recognizer);
        });

        TrackingSession? session;
        try
        {
            session = await _sessionLoading;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or DllNotFoundException or BadImageFormatException)
        {
            MessageBox.Show(this, $"The speech model could not be loaded:\n{ex.Message}", "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Error);
            UpdateStatus();
            return;
        }

        if (session is null || load != _scriptLoads)
        {
            if (session is not null) await session.DisposeAsync(); // the script changed while loading
            return;
        }

        _session = session;
        if (!ReferenceEquals(doc, _doc)) _session.ReplaceScript(_doc!, _position); // edited while the model loaded
        _session.Seek(_position);
        _session.PositionChanged += (_, u) => Dispatcher.BeginInvoke(() => OnPositionChanged(u));
        _session.Heard += (_, e) =>
        {
            var words = string.Join(' ', e.Words.TakeLast(8).Select(w => w.Text));
            Dispatcher.BeginInvoke(() =>
            {
                HeardText.Text = HeardBox.IsChecked == true ? words : "";
                RecoveryHeard(e);
                FallbackHeard(e);
            });
        };
        UpdateStatus();
        if (_startWhenReady)
        {
            _startWhenReady = false;
            StartListening();
        }
    }

    private void OnAbout(object sender, RoutedEventArgs e) => ShowAbout();

    /// <summary>Version, build and model details; the text can be copied with Ctrl+C.</summary>
    private void ShowAbout()
    {
        var lines = new List<string>
        {
            $"ScriptPrompter {Build.Display}",
        };
        if (Build.BuildDate is not null) lines.Add($"Built {Build.BuildDate}");
        lines.Add($"Speech model: {_modelName ?? "not loaded yet"}");
        lines.Add($".NET {Environment.Version}");
        lines.Add("");
        lines.Add("Runs fully offline. Nothing you say leaves this computer.");
        MessageBox.Show(this, string.Join("\n", lines), "About ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ---------------------------------------------------------------- rendering the script

    private void BuildLines()
    {
        LinesPanel.Children.Clear();
        _lineBlocks.Clear();
        _lineBorders.Clear();
        RefreshSpeakers();
        if (_doc is null) return;

        foreach (var line in _doc.Lines)
        {
            var block = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Tag = line.Index,
                Cursor = Cursors.Hand,
            };
            block.MouseLeftButtonUp += OnLineClicked;
            block.MouseRightButtonUp += OnLineRightClicked;
            var border = new Border { Child = block, BorderBrush = Brushes.Transparent, Background = Brushes.Transparent };
            _lineBlocks.Add(block);
            _lineBorders.Add(border);
            LinesPanel.Children.Add(border);
        }
        ApplyStyle();
        RefreshSections();
    }

    /// <summary>Applies font, size, margins and theme colours to every line, then redraws highlights.</summary>
    private void ApplyStyle()
    {
        var (background, _, _, _) = Palette();
        Background = new SolidColorBrush(background);
        _output?.SetBackground(background);
        double size = _settings.FontSize;
        var family = new FontFamily(PrompterLayout.ResolveFontFamily(_settings.FontFamily, InstalledFonts()));
        var weight = WeightOf(_settings.FontWeight);
        foreach (var block in _lineBlocks)
        {
            var line = _doc!.Lines[(int)block.Tag];
            block.FontFamily = family;
            block.FontWeight = weight;
            // Another speaker's lines are cues when a part is chosen: smaller, so mine stand out.
            block.FontSize = (line.IsSpoken ? size : size * 0.7) * (IsOthersLine(line.Index) ? 0.75 : 1);
            block.FontStyle = line.IsSpoken ? FontStyles.Normal : FontStyles.Italic;
            block.LineHeight = block.FontSize * 1.3;
        }
        ApplyMargins();
        _renderedPosition = -2;
        RenderHighlights();
        LayoutReadingZone();
    }

    /// <summary>Side margins follow the window width, so they are redone on resize and full screen.</summary>
    private void ApplyMargins()
    {
        var (left, right) = SideMargins();
        double gap = _settings.FontSize * 0.35;
        foreach (var border in _lineBorders)
        {
            // The band spans the full width and the gap around the line; the bar sits at the left edge.
            border.BorderThickness = new Thickness(CurrentBarWidth, 0, 0, 0);
            border.Padding = new Thickness(Math.Max(0, left - CurrentBarWidth), gap / 2, right, gap / 2);
        }
    }

    /// <summary>Mirrors only the prompter area; the toolbar and status bar stay readable.</summary>
    private void ApplyMirror()
    {
        var (x, y) = PrompterLayout.MirrorScale(_settings.MirrorHorizontal, _settings.MirrorVertical);
        PrompterArea.RenderTransform = x == 1 && y == 1 ? Transform.Identity : new ScaleTransform(x, y);
    }

    private static FontWeight WeightOf(PrompterFontWeight weight) => weight switch
    {
        PrompterFontWeight.Light => FontWeights.Light,
        PrompterFontWeight.SemiBold => FontWeights.SemiBold,
        PrompterFontWeight.Bold => FontWeights.Bold,
        _ => FontWeights.Normal,
    };

    private static List<string>? _installedFonts;

    private static List<string> InstalledFonts() => _installedFonts ??=
        [.. Fonts.SystemFontFamilies.Select(f => f.Source).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];

    private (Color Background, Color Upcoming, Color Said, Color Direction) Palette() => _settings.Theme switch
    {
        PrompterTheme.Light => (Colors.White, Color.FromRgb(0x11, 0x11, 0x11), Color.FromRgb(0xA0, 0xA0, 0xA0), Color.FromRgb(0x55, 0x55, 0x99)),
        PrompterTheme.HighContrast => (Colors.Black, Color.FromRgb(0xFF, 0xF2, 0x00), Color.FromRgb(0x80, 0x7A, 0x20), Color.FromRgb(0x66, 0xCC, 0xFF)),
        _ => (Colors.Black, Colors.White, Color.FromRgb(0x77, 0x77, 0x77), Color.FromRgb(0x88, 0x99, 0xCC)),
    };

    private const double CurrentBarWidth = 10;

    /// <summary>Current word text and background, and the band behind the current line.</summary>
    /// Ahead is the colour of later lines, a step softer than the current line so it stands out.
    private (Color Word, Color WordBack, Color Band, Color Ahead) CurrentPalette() => _settings.Theme switch
    {
        PrompterTheme.Light => (Color.FromRgb(0x00, 0x00, 0x00), Color.FromRgb(0xFF, 0xD8, 0x66), Color.FromRgb(0xC4, 0xDA, 0xF7), Color.FromRgb(0x44, 0x44, 0x44)),
        PrompterTheme.HighContrast => (Color.FromRgb(0x00, 0x00, 0x00), Color.FromRgb(0x00, 0xE5, 0xFF), Color.FromRgb(0x0B, 0x3B, 0x8C), Color.FromRgb(0xD9, 0xCE, 0x00)),
        _ => (Color.FromRgb(0x11, 0x11, 0x11), Color.FromRgb(0xE8, 0xB3, 0x3C), Color.FromRgb(0x24, 0x44, 0x7A), Color.FromRgb(0xC4, 0xC4, 0xC4)),
    };

    /// <summary>
    /// Past, present and future: said words are dimmed, the word just heard is marked in the accent
    /// colour, the current line has a band behind it, and words still to come are bright (Ctrl+H
    /// switches the marks). Only lines whose state changed since the last call are rebuilt, so this
    /// is cheap on every position update.
    /// </summary>
    private void RenderHighlights()
    {
        if (_doc is null || _renderedPosition == _position) return;
        var (_, upcoming, said, direction) = Palette();
        var (word, wordBack, band, ahead) = CurrentPalette();
        var aheadBrush = new SolidColorBrush(ahead);
        var saidBrush = new SolidColorBrush(said);
        var upcomingBrush = new SolidColorBrush(upcoming);
        var directionBrush = new SolidColorBrush(direction);
        var wordBrush = new SolidColorBrush(word);
        var wordBackBrush = new SolidColorBrush(wordBack);
        var bandBrush = new SolidColorBrush(band);
        bool markWord = ReadingSpans.ShowsWord(_settings.Highlight);
        bool markLine = ReadingSpans.ShowsLine(_settings.Highlight);
        int currentLine = _position < 0 ? -1 : _doc.LineOf(_position);

        int fromLine, toLine;
        // Before the first word no line is current, so starting or restarting redraws everything.
        if (_renderedPosition < 0 || _position < 0)
        {
            fromLine = 0;
            toLine = _doc.Lines.Count - 1;
        }
        else
        {
            int a = _doc.LineOf(Math.Max(_renderedPosition, 0)), b = _doc.LineOf(Math.Max(_position, 0));
            fromLine = Math.Min(a, b);
            toLine = Math.Max(a, b);
        }

        for (int li = fromLine; li <= toLine; li++)
        {
            var line = _doc.Lines[li];
            var block = _lineBlocks[li];
            block.Inlines.Clear();
            bool isCurrent = markLine && li == currentLine;
            _lineBorders[li].Background = isCurrent ? bandBrush : Brushes.Transparent;
            // With several speakers, the left edge carries the colour of whoever reads the line.
            _lineBorders[li].BorderBrush = isCurrent ? wordBackBrush : SpeakerBrush(li) ?? Brushes.Transparent;
            AddRecoveryBadge(block, li);
            int from = AddSpeakerLabel(block, li, line.Text);
            if (!line.IsSpoken)
            {
                if (from == 0) AddDirectionLine(block, line.Text, directionBrush);
                continue;
            }

            var spans = ReadingSpans.For(line.Text.Length, _tokensByLine[li], _position, markWord);
            var futureBrush = markLine && li > currentLine && currentLine >= 0 ? aheadBrush : upcomingBrush;
            if (IsOthersLine(li)) futureBrush = saidBrush; // another speaker's line: a cue, not mine to read
            // Past, current word and future, drawn through the delivery marks (cues, emphasis, directions).
            AddMarkedLine(block, line, spans, saidBrush, wordBrush, wordBackBrush, futureBrush, directionBrush, from);
        }
        _renderedPosition = _position;
    }

    /// <summary>Ctrl+H: word and line, word only, line only, off.</summary>
    private void CycleHighlight()
    {
        _settings.Highlight = ReadingSpans.Next(_settings.Highlight);
        _renderedPosition = -2;
        RenderHighlights();
        string what = _settings.Highlight switch
        {
            HighlightStyle.WordAndLine => "current word and line",
            HighlightStyle.Word => "current word",
            HighlightStyle.Line => "current line",
            _ => "said words dimmed only",
        };
        UpdateStatus($"Highlight: {what}  (Ctrl+H to change)");
    }

    private void LayoutReadingZone()
    {
        double zone = PrompterArea.ActualHeight * ReadingZoneFraction;
        // Padding lets the first line sit on the marker and the last line scroll up to it.
        LinesPanel.Margin = new Thickness(0, zone, 0, Math.Max(0, PrompterArea.ActualHeight - zone));
        var (left, _) = SideMargins();
        // The marker sits just left of the text, which in selfie mode is the column under the camera.
        Canvas.SetLeft(ZoneArrow, Math.Max(6, left - 30));
        Canvas.SetTop(ZoneArrow, zone - 12);
        ZoneArrow.Visibility = left > 30 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Glides the scroll offset toward the reading position, every frame.</summary>
    private void OnRendering(object? sender, EventArgs e)
    {
        if (_doc is null || _lineBlocks.Count == 0 || e is not RenderingEventArgs args) return;
        double dt = _lastFrame == TimeSpan.Zero ? 0.016 : (args.RenderingTime - _lastFrame).TotalSeconds;
        _lastFrame = args.RenderingTime;
        if (dt <= 0) return;

        double target = TargetOffset();
        if (Math.Abs(target - _follower.Offset) < 0.05 && _follower.Velocity == 0) return;
        double offset = _follower.Step(target, dt, jumpDistance: PrompterArea.ActualHeight);
        Scroller.ScrollToVerticalOffset(Math.Max(0, offset));
    }

    /// <summary>
    /// Scroll offset for the current word: the line being read sits on the reading-zone marker
    /// and the view moves smoothly toward the next spoken line as its words are said.
    /// </summary>
    private double TargetOffset()
    {
        int tokenIndex = Math.Max(_position, 0);
        int lineIndex = _doc!.LineOf(tokenIndex);
        double? start = ReadingPosition(lineIndex);
        if (start is null) return _follower.Offset;

        // The next line with words to track; stage directions in between are glided past.
        int next = lineIndex + 1;
        while (next < _doc.Lines.Count && !_tokensByLine[next].Any()) next++;
        double nextStart = next < _doc.Lines.Count
            ? ReadingPosition(next) ?? start.Value
            : start.Value + _lineBlocks[lineIndex].ActualHeight;

        var lineTokens = _tokensByLine[lineIndex];
        int said = _position < 0 ? 0 : lineTokens.Count(t => t.Index <= _position);
        // LinesPanel's top margin equals the zone height, so scrolling by a row's centre
        // (measured inside the panel) puts that centre level with the marker.
        return ScrollFollower.LineTarget(start.Value, nextStart, said, lineTokens.Count(), _settings.LookAheadWords);
    }

    /// <summary>Centre of a line's first row, inside the lines panel; null before layout.</summary>
    private double? ReadingPosition(int lineIndex)
    {
        var block = _lineBlocks[lineIndex];
        if (!block.IsLoaded || block.ActualHeight <= 0) return null;
        double top = block.TranslatePoint(new Point(0, 0), LinesPanel).Y;
        double row = block.LineHeight > 0 ? block.LineHeight : block.FontSize * 1.3;
        return top + row / 2;
    }

    // ---------------------------------------------------------------- tracking

    private void OnPositionChanged(AlignmentUpdate update)
    {
        FallbackPosition(_position, update.Position);
        _position = update.Position;
        _state = update.State;
        PublishOsc(fromTracking: true);
        RehearsalPosition(update);
        RecoveryPosition(update);
        RenderHighlights();
        UpdateStatus();
    }

    /// <summary>Colours the reading-zone arrow: amber following, blue holding (off script), red searching, grey paused.</summary>
    private void UpdateIndicator()
    {
        var level = TrackingIndicator.Level(_listening, _state);
        var color = level switch
        {
            IndicatorLevel.Following => Color.FromRgb(0xE8, 0xB3, 0x3C),
            IndicatorLevel.Holding => Color.FromRgb(0x4F, 0x9D, 0xE8),
            IndicatorLevel.Searching => Color.FromRgb(0xE0, 0x55, 0x4B),
            _ => Color.FromRgb(0x77, 0x77, 0x77),
        };
        ZoneArrow.Fill = new SolidColorBrush(color);
        ZoneArrow.ToolTip = TrackingIndicator.Describe(_listening, _session is not null, _state);
    }

    private void OnStartPause(object sender, RoutedEventArgs e) => ToggleListening();

    private void ToggleListening()
    {
        if (_listening || _startWhenReady)
        {
            Pause();
            return;
        }
        if (_doc is null)
        {
            if (!StartScreenVisible) ShowStartScreen();
            return;
        }
        HideStartScreen(); // e.g. Start pressed on the phone remote while the start screen was open
        if (_session is null)
        {
            if (_sessionLoading is { IsCompleted: false })
            {
                _startWhenReady = true; // starts as soon as the model has loaded
                UpdateStatus("Loading speech model… will start when ready");
            }
            else
            {
                MessageBox.Show(this, ModelLocator.MissingMessage(), "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            return;
        }

        if (CountdownBox.IsChecked == true) RunCountdown(StartListening);
        else StartListening();
    }

    private void RunCountdown(Action then)
    {
        int n = 3;
        CountdownText.Text = n.ToString();
        CountdownText.Visibility = Visibility.Visible;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            n--;
            if (n > 0)
            {
                CountdownText.Text = n.ToString();
                return;
            }
            timer.Stop();
            CountdownText.Visibility = Visibility.Collapsed;
            then();
        };
        timer.Start();
    }

    private void StartListening()
    {
        if (_session is null) return;
        try
        {
            _mic ??= CreateMicrophone();
            _mic.Start();
        }
        catch (Exception ex) when (ex is NAudio.MmException or InvalidOperationException)
        {
            _mic?.Dispose();
            _mic = null;
            MessageBox.Show(this, $"The microphone could not be opened:\n{ex.Message}", "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _session.IsListening = true;
        _listening = true;
        RehearsalStarted();
        FallbackStarted();
        SelfieStarted();
        StartButton.Content = "Pause (Space)";
        LayoutButton.IsChecked = false;
        Toolbar.Visibility = Visibility.Collapsed;
        UpdateStatus();
    }

    private MicrophoneSource CreateMicrophone()
    {
        var mic = new MicrophoneSource(_settings.MicrophoneDevice);
        mic.SamplesAvailable += samples => _session?.AddSamples(samples);
        mic.LevelChanged += level => Dispatcher.BeginInvoke(() =>
        {
            LevelBar.Width = Math.Min(1, level * 1.5) * 120;
            FallbackAudio(level);
        });
        mic.Failed += (_, ex) => Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(mic, _mic) || FallbackMicFailed()) return; // the fallback keeps going and retries
            Pause();
            MessageBox.Show(this, $"The microphone stopped:\n{ex.Message}", "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Warning);
        });
        return mic;
    }

    private void Pause()
    {
        _startWhenReady = false;
        bool wasListening = _listening;
        if (_session is not null) _session.IsListening = false;
        if (_listening) _mic?.Stop();
        _listening = false;
        FallbackStopped();
        LevelBar.Width = 0;
        StartButton.Content = "Start (Space)";
        Toolbar.Visibility = Visibility.Visible;
        UpdateStatus();
        if (wasListening) RehearsalPaused();
    }

    /// <summary>Manual move: the session (if loaded) keeps tracking from the new place.</summary>
    private void SeekToLine(int lineIndex)
    {
        if (_doc is null) return;
        SeekToPosition(ScriptNavigator.PositionForLine(_doc, lineIndex));
    }

    private void SeekToPosition(int position)
    {
        if (_doc is null) return;
        _position = Math.Clamp(position, -1, _doc.Tokens.Count - 1);
        _session?.Seek(_position);
        _fallback.Seek(Now);
        RehearsalSeek(_position);
        ClearRecovery();
        RenderHighlights();
        UpdateStatus();
    }

    /// <summary>Moves by spoken lines (skipping blank lines and directions).</summary>
    private void MoveLines(int delta)
    {
        if (_doc is null) return;
        SeekToPosition(ScriptNavigator.MoveLines(_doc, _position, delta));
    }

    // ---------------------------------------------------------------- status

    private void UpdateStatus(string? message = null)
    {
        PublishRemote();
        PublishOsc(fromTracking: false);
        if (message is not null)
        {
            StatusText.Text = message;
            return;
        }
        if (_doc is null)
        {
            StatusText.Text = "No script loaded";
            return;
        }

        int spokenLines = _doc.Lines.Count(l => l.IsSpoken);
        int lineNumber = _doc.Lines.Take(_doc.LineOf(Math.Max(_position, 0)) + 1).Count(l => l.IsSpoken);
        string where = $"{_scriptName}  ·  line {lineNumber} of {spokenLines}";
        string state = FallbackStatus() ?? TrackingIndicator.Describe(_listening, _session is not null, _state);
        if (SpeakerStatus() is { Length: > 0 } turn) where += $"  ·  {turn}";
        if (HasRecoveryCandidates) state += $"  ·  press {(_candidates.Count == 1 ? "1" : $"1 to {_candidates.Count}")} or click a highlighted line";
        StatusText.Text = $"{state}  ·  {where}";
        UpdateIndicator();
        UpdatePace();
        UpdateCurrentSection();
    }

    // ---------------------------------------------------------------- input

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (HandleStartScreenKey(e))
        {
            e.Handled = true;
            return;
        }
        if (e.OriginalSource is TextBox) return; // typing in an option box, not prompter keys
        if (HandleCustomKey(e))
        {
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.PageDown when ctrl:
                MoveSections(1);
                break;
            case Key.PageUp when ctrl:
                MoveSections(-1);
                break;
            case Key.J when ctrl:
                ToggleSections();
                break;
            case Key.K when ctrl:
                ShowHotkeys();
                break;
            case Key.Space:
                ToggleListening();
                break;
            case Key.Down:
                MoveLines(1);
                break;
            case Key.Up:
                MoveLines(-1);
                break;
            case Key.PageDown:
                MoveLines(5);
                break;
            case Key.PageUp:
                MoveLines(-5);
                break;
            case Key.Home:
                BackToTop();
                break;
            case Key.R when ctrl:
                ShowReport();
                break;
            case Key.D1 or Key.D2 or Key.D3 or Key.NumPad1 or Key.NumPad2 or Key.NumPad3 when !ctrl && HasRecoveryCandidates:
                JumpToCandidate(e.Key is Key.D1 or Key.NumPad1 ? 0 : e.Key is Key.D2 or Key.NumPad2 ? 1 : 2);
                break;
            case Key.F1:
                ShowAbout();
                break;
            case Key.F9:
                ToggleRecording();
                break;
            case Key.F11:
                ToggleFullScreen();
                break;
            case Key.M when ctrl:
                MirrorHBox.IsChecked = MirrorHBox.IsChecked != true;
                OnMirrorChanged(this, new RoutedEventArgs());
                UpdateStatus(_settings.MirrorHorizontal ? "Mirrored for teleprompter glass (Ctrl+M to undo)" : "Mirroring off (Ctrl+M to mirror)");
                break;
            case Key.Escape:
                if (WindowStyle == WindowStyle.None) ToggleFullScreen();
                else Pause();
                break;
            case Key.F2:
                EditLine(_doc is null ? 0 : _doc.LineOf(Math.Max(_position, 0)));
                break;
            case Key.S when ctrl:
                SaveScript();
                break;
            case Key.D when ctrl:
                ToggleOutput();
                break;
            case Key.O when ctrl:
                OnOpen(this, new RoutedEventArgs());
                break;
            case Key.V when ctrl:
                OnPaste(this, new RoutedEventArgs());
                break;
            case Key.OemPlus or Key.Add when ctrl:
                FontSlider.Value = Math.Min(FontSlider.Maximum, FontSlider.Value + 4);
                break;
            case Key.OemMinus or Key.Subtract when ctrl:
                FontSlider.Value = Math.Max(FontSlider.Minimum, FontSlider.Value - 4);
                break;
            case Key.H when ctrl:
                CycleHighlight();
                break;
            case Key.OemCloseBrackets when ctrl:
                ChangeLookAhead(+0.5);
                break;
            case Key.OemOpenBrackets when ctrl:
                ChangeLookAhead(-0.5);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        MoveLines(e.Delta > 0 ? -1 : 1);
        e.Handled = true;
    }

    private void OnLineClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBlock { Tag: int line }) SeekToLine(line);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_listening) return;
        if (e.GetPosition(this).Y < 80)
        {
            Toolbar.Visibility = Visibility.Visible;
            _toolbarTimer.Stop();
            _toolbarTimer.Start();
        }
    }

    private void ToggleFullScreen()
    {
        if (WindowStyle == WindowStyle.None)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = _stateBeforeFullScreen;
        }
        else
        {
            _stateBeforeFullScreen = WindowState;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Normal; // re-maximise so the taskbar is covered
            WindowState = WindowState.Maximized;
        }
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = ScriptImporter.FileFilter, Title = "Open script" };
        if (dialog.ShowDialog(this) == true) LoadScriptFile(dialog.FileName);
    }

    private void OnPaste(object sender, RoutedEventArgs e)
    {
        if (!Clipboard.ContainsText()) return;
        LoadPasted(Clipboard.GetText());
    }

    private void OnRestart(object sender, RoutedEventArgs e) => BackToTop();

    /// <summary>Back to the first line; also starts a fresh rehearsal run.</summary>
    private void BackToTop()
    {
        SeekToPosition(-1);
        ResetRehearsal();
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) LoadScriptFile(files[0]);
    }

    private void OnFontSizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _settings.FontSize = Math.Round(e.NewValue);
        if (IsInitialized && _doc is not null) ApplyStyle();
        if (IsInitialized) PublishRemote();
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        _settings.Theme = (PrompterTheme)Math.Max(0, ThemeBox.SelectedIndex);
        if (_doc is not null) ApplyStyle();
        else Background = new SolidColorBrush(Palette().Background);
    }

    private void LoadMicrophones()
    {
        try
        {
            var devices = MicrophoneSource.ListDevices();
            MicBox.ItemsSource = devices.Select(d => d.Name).ToList();
            MicBox.Tag = devices;
            int index = devices.ToList().FindIndex(d => d.Number == _settings.MicrophoneDevice);
            MicBox.SelectedIndex = Math.Max(0, index);
        }
        catch (Exception ex) when (ex is NAudio.MmException or DllNotFoundException)
        {
            MicBox.ItemsSource = new[] { "No microphone found" };
            MicBox.SelectedIndex = 0;
        }
    }

    private void OnMicChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MicBox.Tag is not IReadOnlyList<(int Number, string Name)> devices || MicBox.SelectedIndex < 0) return;
        _settings.MicrophoneDevice = devices[MicBox.SelectedIndex].Number;
        bool wasListening = _listening;
        if (wasListening) Pause();
        _mic?.Dispose();
        _mic = null;
        if (wasListening) StartListening();
        if (IsLoaded) _ = ReopenCameraAsync(); // the recording takes its sound from the same microphone
    }

    private static readonly string[] WeightNames = ["Light", "Regular", "Semibold", "Bold"];

    private void LoadLayoutOptions()
    {
        var fonts = InstalledFonts();
        FontBox.ItemsSource = fonts;
        FontBox.SelectedItem = PrompterLayout.ResolveFontFamily(_settings.FontFamily, fonts);
        WeightBox.ItemsSource = WeightNames;
        WeightBox.SelectedIndex = Math.Clamp((int)_settings.FontWeight, 0, WeightNames.Length - 1);
        _settings.MarginFraction = PrompterLayout.ClampMarginFraction(_settings.MarginFraction);
        MarginSlider.Value = _settings.MarginFraction;
        MarginText.Text = $"{_settings.MarginFraction:P0}";
        MirrorHBox.IsChecked = _settings.MirrorHorizontal;
        MirrorVBox.IsChecked = _settings.MirrorVertical;
        ApplyMirror();
        ShowDirectionMarkers();
    }

    private void OnFontChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FontBox.SelectedItem is string family) _settings.FontFamily = family;
        if (WeightBox.SelectedIndex >= 0) _settings.FontWeight = (PrompterFontWeight)WeightBox.SelectedIndex;
        if (_doc is not null) ApplyStyle();
    }

    private void OnMarginChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _settings.MarginFraction = PrompterLayout.ClampMarginFraction(Math.Round(e.NewValue, 2));
        if (MarginText is not null) MarginText.Text = $"{_settings.MarginFraction:P0}";
        if (IsInitialized)
        {
            ApplyMargins();
            LayoutReadingZone();
        }
    }

    private void OnMirrorChanged(object sender, RoutedEventArgs e)
    {
        _settings.MirrorHorizontal = MirrorHBox.IsChecked == true;
        _settings.MirrorVertical = MirrorVBox.IsChecked == true;
        ApplyMirror();
    }

    private void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        _settings.Countdown = CountdownBox.IsChecked == true;
        _settings.ShowHeardWords = HeardBox.IsChecked == true;
        if (!_settings.ShowHeardWords) HeardText.Text = "";
    }

    /// <summary>Ctrl+] scrolls further ahead of the voice, Ctrl+[ less; saved with the settings.</summary>
    private void ChangeLookAhead(double delta)
    {
        _settings.LookAheadWords = Math.Clamp(Math.Round((_settings.LookAheadWords + delta) * 2) / 2, 0, 5);
        UpdateStatus($"Scroll look-ahead: {_settings.LookAheadWords:0.0} words  (Ctrl+[ less, Ctrl+] more)");
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_camera is not null || _cameraOpening is { IsCompleted: false })
        {
            // Finish the video file before closing, or it will not play.
            e.Cancel = true;
            await CloseCameraAsync();
            Close();
            return;
        }
        CompositionTarget.Rendering -= OnRendering;
        _output?.Close();
        _globalHotkeys?.Dispose();
        _settings.Save();
        _mic?.Dispose();
        _mic = null;
        await StopRemoteAsync();
        StopOsc();
        if (_session is not null)
        {
            var session = _session;
            _session = null;
            await session.DisposeAsync();
        }
    }
}
