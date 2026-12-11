using System.IO;
using System.Text.Json;

namespace ScriptPrompter.App;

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

    /// <summary>Side margins as a fraction of the window width.</summary>
    public double MarginFraction { get; set; } = 0.08;

    /// <summary>Where the line being read sits, as a fraction of the window height from the top.</summary>
    public double ReadingZone { get; set; } = 0.33;

    /// <summary>Words ahead of the last heard word that the view aims for, to cover recogniser delay.</summary>
    public double LookAheadWords { get; set; } = 2.0;

    public PrompterTheme Theme { get; set; } = PrompterTheme.Dark;

    /// <summary>WinMM device number; -1 is the Windows default input.</summary>
    public int MicrophoneDevice { get; set; } = -1;

    public bool Countdown { get; set; }

    public bool ShowHeardWords { get; set; }

    public string? LastScriptPath { get; set; }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScriptPrompter", "settings.json");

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
