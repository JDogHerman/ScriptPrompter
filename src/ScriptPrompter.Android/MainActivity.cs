using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Media;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Widget;
using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Script;
using ScriptPrompter.Core.Tracking;
using ScriptPrompter.Speech;
using AudioEncoding = Android.Media.Encoding;
using Environment = System.Environment;
using OperationCanceledException = System.OperationCanceledException;
using Orientation = Android.Widget.Orientation;
using Path = System.IO.Path;

namespace ScriptPrompter.Droid;

/// <summary>
/// Phase 1 speed test: runs the Windows app's speech model and tracker on the phone.
/// "Run tracking tests" replays the bundled fixtures; "Live test" listens to the microphone
/// against a sample script and shows whether the phone keeps up over a long read.
/// </summary>
[Activity(Label = "ScriptPrompter speed test", MainLauncher = true, ScreenOrientation = ScreenOrientation.Portrait)]
public sealed class MainActivity : Activity
{
    private const int MicRequest = 1;
    private readonly StringBuilder _log = new();
    private TextView _info = null!;
    private TextView _live = null!;
    private TextView _logView = null!;
    private Spinner _model = null!;
    private Spinner _threads = null!;
    private Button _bench = null!;
    private Button _liveButton = null!;
    private string? _bundle;
    private bool _busy;
    private CancellationTokenSource? _liveStop;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);

        var pad = (int)(16 * Resources!.DisplayMetrics!.Density);
        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        layout.SetPadding(pad, pad, pad, pad);

        _info = new TextView(this) { Text = DeviceInfo() };
        layout.AddView(_info);

        _model = Picker(["nemo", "zipformer"]);
        _threads = Picker(["2", "4", "1"]);
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.AddView(new TextView(this) { Text = "Model " });
        row.AddView(_model);
        row.AddView(new TextView(this) { Text = "  Threads " });
        row.AddView(_threads);
        layout.AddView(row);

        _bench = new Button(this) { Text = "Run tracking tests" };
        _bench.Click += async (_, _) => await RunBenchmarkAsync();
        layout.AddView(_bench);

        _liveButton = new Button(this) { Text = "Live test (read the sample script)" };
        _liveButton.Click += (_, _) => ToggleLive();
        layout.AddView(_liveButton);

        var copy = new Button(this) { Text = "Copy results" };
        copy.Click += (_, _) => CopyResults();
        layout.AddView(copy);

        _live = new TextView(this) { TextSize = 20 };
        _live.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        layout.AddView(_live);

        _logView = new TextView(this) { TextSize = 12 };
        _logView.SetTextIsSelectable(true);
        var scroll = new ScrollView(this);
        scroll.AddView(_logView);
        layout.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        SetContentView(layout);
        Log(DeviceInfo());
    }

    private Spinner Picker(string[] items)
    {
        var spinner = new Spinner(this);
        spinner.Adapter = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleSpinnerDropDownItem, items);
        return spinner;
    }

    private string SelectedModel => _model.SelectedItem!.ToString()!;

    private int SelectedThreads => int.Parse(_threads.SelectedItem!.ToString()!, CultureInfo.InvariantCulture);

    private static string DeviceInfo()
    {
        var soc = OperatingSystem.IsAndroidVersionAtLeast(31) ? $", chip {Build.SocManufacturer} {Build.SocModel}" : "";
        return $"{Build.Manufacturer} {Build.Model}, Android {Build.VERSION.Release} (API {(int)Build.VERSION.SdkInt}), "
            + $"{Environment.ProcessorCount} cores{soc}, {string.Join("/", Build.SupportedAbis ?? [])}";
    }

    private async Task<string> EnsureBundleAsync()
    {
        if (_bundle is not null) return _bundle;
        Log("First run: unpacking the models from the app (no download)…");
        _bundle = await Task.Run(() => AssetInstaller.Install(this, s => RunOnUiThread(() => _live.Text = s)));
        _live.Text = "";
        Log("Ready.");
        return _bundle;
    }

    private async Task RunBenchmarkAsync()
    {
        if (_busy) return;
        _busy = true;
        _bench.Enabled = _liveButton.Enabled = false;
        try
        {
            var bundle = await EnsureBundleAsync();
            Log($"Thermal at start: {Thermal()}");
            await Task.Run(() => Benchmark.RunAsync(bundle, SelectedModel, SelectedThreads, s => RunOnUiThread(() => Log(s))));
            Log($"Thermal at end: {Thermal()}");
        }
        catch (Exception ex)
        {
            Log("Error: " + ex);
        }
        finally
        {
            _busy = false;
            _bench.Enabled = _liveButton.Enabled = true;
        }
    }

    private void ToggleLive()
    {
        if (_liveStop is not null)
        {
            _liveStop.Cancel();
            return;
        }
        if (CheckSelfPermission(Manifest.Permission.RecordAudio) != Permission.Granted)
        {
            RequestPermissions([Manifest.Permission.RecordAudio], MicRequest);
            return;
        }
        _ = RunLiveAsync();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, [GeneratedEnum] Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == MicRequest && grantResults.Length > 0 && grantResults[0] == Permission.Granted) _ = RunLiveAsync();
        else if (requestCode == MicRequest) Log("Microphone permission was not granted.");
    }

    private async Task RunLiveAsync()
    {
        if (_busy) return;
        _busy = true;
        _bench.Enabled = false;
        _liveStop = new CancellationTokenSource();
        var stop = _liveStop.Token;
        _liveButton.Text = "Stop live test";
        try
        {
            var bundle = await EnsureBundleAsync();
            var script = ScriptParser.Parse(await File.ReadAllTextAsync(Path.Combine(bundle, "sample-script.txt"), stop));
            ShowScript(script);
            var options = new SherpaModelOptions { ModelDirectory = Path.Combine(bundle, "models", SelectedModel), NumThreads = SelectedThreads };
            var recognizer = await Task.Run(() => new TimingRecognizer(new SherpaRecognizer(options)), stop);
            await using var session = new TrackingSession(script, recognizer) { IsListening = true };

            int position = -1;
            TrackingState state = TrackingState.Waiting;
            string heard = "";
            session.PositionChanged += (_, u) => { position = u.Position; state = u.State; };
            session.Heard += (_, e) => heard = string.Join(' ', e.Words.TakeLast(8).Select(w => w.Text));

            Log($"Live test: {SelectedModel}, {SelectedThreads} threads. Thermal: {Thermal()}. Read the script aloud.");
            var started = DateTime.UtcNow;
            var capture = Task.Run(() => Capture(session, stop), stop);
            double lastLogged = 0;
            while (!capture.IsCompleted)
            {
                await Task.Delay(500);
                double minutes = (DateTime.UtcNow - started).TotalMinutes;
                double rtf = recognizer.AudioSeconds > 0 ? recognizer.BusySeconds / recognizer.AudioSeconds : 0;
                string line = position >= 0 ? script.Lines[script.LineOf(position)].Text : "(waiting for the first words)";
                _live.Text = string.Create(CultureInfo.InvariantCulture,
                    $"{minutes:0.0} min · RTF {rtf:0.00} · {state} · {Thermal()}\nLine: {line}\nHeard: {heard}");
                if (minutes - lastLogged >= 1)
                {
                    lastLogged = Math.Floor(minutes);
                    Log(string.Create(CultureInfo.InvariantCulture, $"{lastLogged:0} min: RTF so far {rtf:0.00}, thermal {Thermal()}, line {(position >= 0 ? script.LineOf(position) + 1 : 0)} of {script.Lines.Count}"));
                }
            }
            await capture;
            double finalRtf = recognizer.AudioSeconds > 0 ? recognizer.BusySeconds / recognizer.AudioSeconds : 0;
            Log(string.Create(CultureInfo.InvariantCulture,
                $"Live test ended after {(DateTime.UtcNow - started).TotalMinutes:0.0} min: RTF {finalRtf:0.00}, reached line {(position >= 0 ? script.LineOf(position) + 1 : 0)} of {script.Lines.Count}, thermal {Thermal()}"));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log("Error: " + ex);
        }
        finally
        {
            _liveStop.Dispose();
            _liveStop = null;
            _busy = false;
            _bench.Enabled = true;
            _liveButton.Text = "Live test (read the sample script)";
        }
    }

    /// <summary>16 kHz mono from the voice-recognition source, which skips the phone's call processing.</summary>
    private static void Capture(TrackingSession session, CancellationToken stop)
    {
        int min = AudioRecord.GetMinBufferSize(16000, ChannelIn.Mono, AudioEncoding.Pcm16bit);
        using var record = new AudioRecord(AudioSource.VoiceRecognition, 16000, ChannelIn.Mono, AudioEncoding.Pcm16bit, Math.Max(min, 16000));
        if (record.State != State.Initialized) throw new InvalidOperationException("The microphone could not be opened.");
        var buffer = new short[1600];
        var samples = new float[1600];
        record.StartRecording();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                int read = record.Read(buffer, 0, buffer.Length);
                if (read <= 0) continue;
                for (int i = 0; i < read; i++) samples[i] = buffer[i] / 32768f;
                session.AddSamples(samples.AsSpan(0, read));
            }
        }
        finally
        {
            record.Stop();
        }
    }

    private void ShowScript(ScriptDocument script) =>
        Log("Sample script:\n" + string.Join("\n", script.Lines.Select(l => l.Text)));

    private string Thermal()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(29)) return "thermal n/a";
        var power = GetSystemService(PowerService)?.JavaCast<PowerManager>();
        return power is null ? "thermal n/a" : "thermal " + power.CurrentThermalStatus;
    }

    private void CopyResults()
    {
        var clipboard = GetSystemService(ClipboardService)?.JavaCast<ClipboardManager>();
        if (clipboard is null) return;
        clipboard.PrimaryClip = ClipData.NewPlainText("ScriptPrompter speed test", _log.ToString());
        Toast.MakeText(this, "Results copied", ToastLength.Short)!.Show();
    }

    private void Log(string line)
    {
        _log.AppendLine(line);
        _logView.Text = _log.ToString();
    }
}
