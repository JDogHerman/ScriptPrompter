namespace ScriptPrompter.Core.Tests;

public class BuildInfoTests
{
    [Fact]
    public void Ci_build_shows_version_build_and_short_commit()
    {
        var info = BuildInfo.Parse("0.4.0+1a2b3c4d5e6f7a8b", "57", "2026-12-11");
        Assert.Equal("0.4.0", info.Version);
        Assert.Equal("1a2b3c4", info.Commit);
        Assert.Equal("0.4.0 build 57 (1a2b3c4)", info.Display);
        Assert.Equal("2026-12-11", info.BuildDate);
    }

    [Fact]
    public void Local_build_without_metadata_shows_version_only()
    {
        Assert.Equal("0.4.0", BuildInfo.Parse("0.4.0", null, "").Display);
        Assert.Equal("0.0.0", BuildInfo.Parse(null, null, null).Display);
    }

    [Fact]
    public void Reads_this_assembly()
    {
        var info = BuildInfo.FromAssembly(typeof(BuildInfo).Assembly);
        Assert.Equal("0.4.0", info.Version);
        Assert.NotNull(info.BuildDate);
    }
}
