using ScriptPrompter.Core.Display;

namespace ScriptPrompter.Core.Tests;

public class OutputDisplayTests
{
    private static readonly DisplayInfo Laptop = new(@"\\.\DISPLAY1", 0, 0, 1920, 1200, IsPrimary: true);
    private static readonly DisplayInfo Glass = new(@"\\.\DISPLAY2", 1920, 0, 1920, 1080, IsPrimary: false);
    private static readonly DisplayInfo Spare = new(@"\\.\DISPLAY3", -1280, 0, 1280, 1024, IsPrimary: false);

    [Fact]
    public void Picks_a_display_other_than_the_main_one() =>
        Assert.Equal(Glass, OutputDisplay.Choose([Laptop, Glass], null));

    [Fact]
    public void Prefers_the_saved_display_when_it_is_connected()
    {
        Assert.Equal(Spare, OutputDisplay.Choose([Laptop, Glass, Spare], @"\\.\display3"));
        Assert.Equal(Glass, OutputDisplay.Choose([Laptop, Glass], @"\\.\DISPLAY3"));
    }

    [Fact]
    public void No_output_with_a_single_display() => Assert.Null(OutputDisplay.Choose([Laptop], null));

    [Fact]
    public void Describe_names_the_main_display() =>
        Assert.Equal("Display 1 (main)  1920 × 1200", Laptop.Describe(1));
}
