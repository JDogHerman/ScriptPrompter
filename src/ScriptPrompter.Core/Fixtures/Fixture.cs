using System.Text.Json;
using System.Text.Json.Serialization;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Fixtures;

/// <summary>
/// One word actually spoken in a fixture recording, with ground truth.
/// </summary>
/// <param name="Text">The word as spoken (raw; it is normalised on load).</param>
/// <param name="Start">Seconds from the start of the recording.</param>
/// <param name="End">Seconds from the start of the recording.</param>
/// <param name="ScriptIndex">Index of the script token this word reads, or null for an ad-lib or filler.</param>
public sealed record SpokenWord(string Text, double Start, double End, int? ScriptIndex);

/// <summary>
/// A test case: a script, what the speaker actually said (with timings and the script token
/// each word belongs to) and, for real recordings, the audio file.
/// Stored as <c>fixture.json</c> next to <c>script.txt</c> and optionally <c>audio.wav</c>.
/// </summary>
public sealed class Fixture
{
    public required string Name { get; init; }

    public string Description { get; init; } = "";

    /// <summary>Categories such as clean, adlib, pause, skip, jump-back, repetition.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Script file name relative to the fixture folder.</summary>
    public string Script { get; init; } = "script.txt";

    /// <summary>Optional audio file relative to the fixture folder (synthetic fixtures have none).</summary>
    public string? Audio { get; init; }

    public required IReadOnlyList<SpokenWord> Words { get; init; }

    [JsonIgnore]
    public ScriptDocument Document { get; private set; } = new([], []);

    [JsonIgnore]
    public string Folder { get; private set; } = "";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Loads <c>fixture.json</c> and its script from a folder and validates them.</summary>
    public static Fixture Load(string folder)
    {
        var json = File.ReadAllText(Path.Combine(folder, "fixture.json"));
        var fixture = JsonSerializer.Deserialize<Fixture>(json, JsonOptions)
            ?? throw new InvalidDataException($"Empty fixture in {folder}");
        fixture.Folder = folder;
        fixture.Document = ScriptParser.Parse(File.ReadAllText(Path.Combine(folder, fixture.Script)));
        fixture.Validate();
        return fixture;
    }

    /// <summary>Loads every sub-folder that contains a fixture.json.</summary>
    public static IReadOnlyList<Fixture> LoadAll(string root) =>
        Directory.EnumerateFiles(root, "fixture.json", SearchOption.AllDirectories)
            .Select(f => Load(Path.GetDirectoryName(f)!))
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .ToList();

    public void Save(string folder, string scriptText)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, Script), scriptText);
        File.WriteAllText(Path.Combine(folder, "fixture.json"), JsonSerializer.Serialize(this, JsonOptions) + "\n");
    }

    /// <summary>The true script position (last token said) at time t.</summary>
    public int TruthAt(double t)
    {
        int pos = -1;
        foreach (var w in Words)
        {
            if (w.End > t) break;
            if (w.ScriptIndex is int i) pos = i;
        }
        return pos;
    }

    private void Validate()
    {
        double last = 0;
        foreach (var w in Words)
        {
            if (w.End < w.Start) throw new InvalidDataException($"{Name}: word '{w.Text}' ends before it starts");
            if (w.Start < last - 1e-6) throw new InvalidDataException($"{Name}: words are not in time order at '{w.Text}'");
            if (w.ScriptIndex is int i && (i < 0 || i >= Document.Tokens.Count))
            {
                throw new InvalidDataException($"{Name}: scriptIndex {i} is outside the script ({Document.Tokens.Count} tokens)");
            }
            last = w.Start;
        }
    }
}
