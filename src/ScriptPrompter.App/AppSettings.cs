using System.IO;
using System.Text.Json;

namespace ScriptPrompter.App;

public enum PrompterFontWeight
{
    Light,
    Regular,
    SemiBold,
    Bold,
}

public enum PrompterTheme
{
    Dark,
    Light,
    HighContrast,
}

/// <summary>User preferences, saved as JSON in %AppData%\ScriptPrompter\settings.json.</summary>
public sealed class AppSettings
{
    public double FontSize { get; set; } = 48;

    /// <summary>Font family for the script; null or a font that is not installed means Segoe UI.</summary>
    public string? FontFamily { get; set; }

    public PrompterFontWeight FontWeight { get; set; } = PrompterFontWeight.Regular;

    /// <summary>Side margins as a fraction of the window width (0 to 0.3).</summary>
    public double MarginFraction { get; set; } = 0.08;

    /// <summary>Mirror the prompter area left to right, for teleprompter glass.</summary>
    public bool MirrorHorizontal { get; set; }

    /// <summary>Flip the prompter area upside down, for rigs where the monitor lies face up.</summary>
    public bool MirrorVertical { get; set; }

    /// <summary>Where the line being read sits, as a fraction of the window height from the top.</summary>
    public double ReadingZone { get; set; } = 0.33;

    /// <summary>Words ahead of the last heard word that the view aims for, to cover recogniser delay.</summary>
    public double LookAheadWords { get; set; } = 2.0;

    public PrompterTheme Theme { get; set; } = PrompterTheme.Dark;

    /// <summary>How the current word and line are marked (Ctrl+H cycles).</summary>
    public ScriptPrompter.Core.Display.HighlightStyle Highlight { get; set; } = ScriptPrompter.Core.Display.HighlightStyle.WordAndLine;

    /// <summary>WinMM device number; -1 is the Windows default input.</summary>
    public int MicrophoneDevice { get; set; } = -1;

    public bool Countdown { get; set; }

    /// <summary>Display for the second-screen output (system name, e.g. \\.\DISPLAY2); null picks the first non-main display.</summary>
    public string? OutputDisplayId { get; set; }

    /// <summary>Mirror the second-screen output left to right; on by default since it usually feeds glass.</summary>
    public bool OutputMirrorHorizontal { get; set; } = true;

    public bool OutputMirrorVertical { get; set; }

    /// <summary>Target length of a run in seconds, for the "running long" cue; null for none.</summary>
    public double? TargetSeconds { get; set; }

    public bool ShowHeardWords { get; set; }

    /// <summary>Sections jump list beside the script (Ctrl+J).</summary>
    public bool ShowSections { get; set; }

    /// <summary>
    /// Auto-scroll fallback. Off by default: only matched words move the script. When on, a microphone
    /// dropout (or, in NoSpeech mode, a quiet spell) keeps scrolling at the recent pace until it hears the speaker.
    /// </summary>
    public ScriptPrompter.Core.Tracking.FallbackMode AutoScrollFallback { get; set; } = ScriptPrompter.Core.Tracking.FallbackMode.Off;

    /// <summary>Seconds of hearing nothing before the NoSpeech fallback takes over (1 to 30).</summary>
    public double FallbackQuietSeconds { get; set; } = 4;

    /// <summary>Keys for pedals, clickers and Stream Deck buttons; null means the defaults (media keys).</summary>
    public List<ScriptPrompter.Core.Input.HotkeyBinding>? Hotkeys { get; set; }

    /// <summary>Register those keys system-wide so they work while another app is in front.</summary>
    public bool GlobalHotkeys { get; set; }

    public string? LastScriptPath { get; set; }

    /// <summary>The speaker whose lines are mine in a script with several speakers; null for everyone's.</summary>
    public string? MyPart { get; set; }

    /// <summary>Scripts on the quick start screen, newest first.</summary>
    public List<ScriptPrompter.Core.Script.RecentScript> RecentScripts { get; set; } = [];

    /// <summary>Which marks enclose stage directions that are shown but not followed.</summary>
    public ScriptPrompter.Core.Script.DirectionMarkers DirectionMarkers { get; set; } = ScriptPrompter.Core.Script.DirectionMarkers.Default;

    /// <summary>Phone remote on this computer's network. Off until the speaker turns it on.</summary>
    public bool RemoteEnabled { get; set; }

    public int RemotePort { get; set; } = ScriptPrompter.Core.Remote.RemoteAccess.DefaultPort;

    /// <summary>Pairing key in the QR code; kept so a phone that paired once can reconnect.</summary>
    public string? RemoteKey { get; set; }

    /// <summary>OSC output for show control (QLab, desks). Off until the speaker turns it on.</summary>
    public bool OscEnabled { get; set; }

    /// <summary>IP address to send OSC to: this computer or one on the local network.</summary>
    public string OscHost { get; set; } = "127.0.0.1";

    public int OscPort { get; set; } = ScriptPrompter.Core.Osc.OscSender.DefaultPort;

    /// <summary>Start of the position and state addresses; cue markers send their own addresses.</summary>
    public string OscPrefix { get; set; } = ScriptPrompter.Core.Osc.OscFeed.DefaultPrefix;

    /// <summary>Selfie mode: the text sits in a narrow column under the webcam and the camera is on. Off by default.</summary>
    public bool SelfieMode { get; set; }

    /// <summary>Where the webcam is, so the column of text goes under it.</summary>
    public ScriptPrompter.Core.Display.CameraPosition CameraPosition { get; set; } = ScriptPrompter.Core.Display.CameraPosition.TopCenter;

    /// <summary>Width of the selfie-mode column as a fraction of the window width.</summary>
    public double SelfieColumnFraction { get; set; } = ScriptPrompter.Core.Display.SelfieLayout.DefaultColumnFraction;

    /// <summary>Where the line being read sits in selfie mode, as a fraction of the height from the top.</summary>
    public double SelfieReadingZone { get; set; } = ScriptPrompter.Core.Display.SelfieLayout.DefaultReadingZone;

    /// <summary>Windows device id of the webcam; null for the first one.</summary>
    public string? CameraDeviceId { get; set; }

    public bool ShowCameraPreview { get; set; } = true;

    /// <summary>Show the preview like a mirror. The recording itself is never mirrored.</summary>
    public bool MirrorCameraPreview { get; set; } = true;

    public int RecordHeight { get; set; } = ScriptPrompter.Core.Recording.RecordingPlan.DefaultHeight;

    public double RecordFrameRate { get; set; } = ScriptPrompter.Core.Recording.RecordingPlan.DefaultFrameRate;

    /// <summary>Folder for recordings; null means Videos\ScriptPrompter.</summary>
    public string? RecordFolder { get; set; }

    /// <summary>Start recording when the speaker presses Start in selfie mode.</summary>
    public bool RecordOnStart { get; set; } = true;

    public static string DefaultRecordFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "ScriptPrompter");

    private static string Folder =>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScriptPrompter");

    private static string FilePath => Path.Combine(Folder, "settings.json");

    /// <summary>Where pasted scripts are kept so they show up under recent scripts.</summary>
    public static string PastedFolder => Path.Combine(Folder, "Pasted");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings()
                : new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience; failing to save must never interrupt prompting.
        }
    }
}
