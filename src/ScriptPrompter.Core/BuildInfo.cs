using System.Reflection;

namespace ScriptPrompter.Core;

/// <summary>Version, commit and build details, for the window title and the About box.</summary>
public sealed record BuildInfo(string Version, string? Commit, string? BuildNumber, string? BuildDate)
{
    /// <summary>"0.4.0", or "0.4.0 build 57 (1a2b3c4)" for a CI build.</summary>
    public string Display
    {
        get
        {
            var text = Version;
            if (BuildNumber is not null) text += $" build {BuildNumber}";
            if (Commit is not null) text += $" ({Commit})";
            return text;
        }
    }

    /// <summary>
    /// Parses an informational version such as "0.4.0+1a2b3c4d5e..." (the SDK appends the commit)
    /// plus the BuildNumber and BuildDate assembly metadata.
    /// </summary>
    public static BuildInfo Parse(string? informationalVersion, string? buildNumber, string? buildDate)
    {
        var raw = string.IsNullOrWhiteSpace(informationalVersion) ? "0.0.0" : informationalVersion.Trim();
        int plus = raw.IndexOf('+');
        string version = plus < 0 ? raw : raw[..plus];
        string? commit = plus < 0 ? null : raw[(plus + 1)..];
        if (commit is { Length: > 7 }) commit = commit[..7];
        if (string.IsNullOrEmpty(commit)) commit = null;
        return new BuildInfo(version, commit, NullIfEmpty(buildNumber), NullIfEmpty(buildDate));
    }

    /// <summary>Reads the details from an assembly's attributes.</summary>
    public static BuildInfo FromAssembly(Assembly assembly)
    {
        string? Metadata(string key) => assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)?.Value;
        return Parse(
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            Metadata("BuildNumber"),
            Metadata("BuildDate"));
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
