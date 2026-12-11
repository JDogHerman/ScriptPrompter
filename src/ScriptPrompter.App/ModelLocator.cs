using System.IO;

namespace ScriptPrompter.App;

/// <summary>Finds the bundled speech model. Never downloads: the app is offline by design.</summary>
public static class ModelLocator
{
    public static IEnumerable<string> Candidates()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "models", "asr");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScriptPrompter", "models", "asr");
    }

    public static string? Find() =>
        Candidates().FirstOrDefault(dir => File.Exists(Path.Combine(dir, "tokens.txt")) && Directory.GetFiles(dir, "encoder*.onnx").Length > 0);

    public static string MissingMessage() =>
        "The speech model was not found. ScriptPrompter looks in:\n\n"
        + string.Join("\n", Candidates())
        + "\n\nRelease builds include it. For a development build, run eval\\get-models.ps1 and rebuild.";
}
