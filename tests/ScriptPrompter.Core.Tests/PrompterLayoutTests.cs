using ScriptPrompter.Core.Display;

namespace ScriptPrompter.Core.Tests;

public class PrompterLayoutTests
{
    [Theory]
    [InlineData(1000, 0.08, 80)]
    [InlineData(1000, 0.2, 200)]
    [InlineData(1000, 0, PrompterLayout.MinSideMargin)]
    [InlineData(100, 0.08, PrompterLayout.MinSideMargin)]
    [InlineData(1000, 0.9, 300)]
    [InlineData(1000, -1, PrompterLayout.MinSideMargin)]
    [InlineData(0, 0.1, PrompterLayout.MinSideMargin)]
    public void Side_margin_is_a_clamped_fraction_of_the_width(double width, double fraction, double expected)
    {
        Assert.Equal(expected, PrompterLayout.SideMargin(width, fraction), 6);
    }

    [Fact]
    public void Margin_fraction_ignores_nonsense_values()
    {
        Assert.Equal(0, PrompterLayout.ClampMarginFraction(double.NaN));
        Assert.Equal(PrompterLayout.MaxMarginFraction, PrompterLayout.ClampMarginFraction(5));
    }

    [Theory]
    [InlineData(false, false, 1, 1)]
    [InlineData(true, false, -1, 1)]
    [InlineData(false, true, 1, -1)]
    [InlineData(true, true, -1, -1)]
    public void Mirroring_flips_the_right_axes(bool horizontal, bool vertical, double x, double y)
    {
        Assert.Equal((x, y), PrompterLayout.MirrorScale(horizontal, vertical));
    }

    [Fact]
    public void Saved_font_is_matched_ignoring_case()
    {
        string[] installed = ["Arial", "Segoe UI", "Verdana"];
        Assert.Equal("Verdana", PrompterLayout.ResolveFontFamily("verdana", installed));
    }

    [Fact]
    public void Missing_or_unset_font_falls_back_to_the_default()
    {
        string[] installed = ["Arial", "Segoe UI"];
        Assert.Equal("Segoe UI", PrompterLayout.ResolveFontFamily("Font From Another PC", installed));
        Assert.Equal("Segoe UI", PrompterLayout.ResolveFontFamily(null, installed));
        Assert.Equal(PrompterLayout.DefaultFontFamily, PrompterLayout.ResolveFontFamily(null, []));
    }
}
