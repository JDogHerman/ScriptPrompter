using ScriptPrompter.Core.Display;
using ScriptPrompter.Core.Recording;

namespace ScriptPrompter.Core.Tests;

public class SelfieRecordingTests
{
    [Fact]
    public void Column_is_centred_under_a_top_centre_camera()
    {
        var (left, right) = SelfieLayout.Margins(1000, 0.4, CameraPosition.TopCenter);
        Assert.Equal(300, left, 6);
        Assert.Equal(300, right, 6);
    }

    [Fact]
    public void Column_hugs_the_side_of_a_corner_camera()
    {
        var (left, right) = SelfieLayout.Margins(1000, 0.4, CameraPosition.TopLeft);
        Assert.Equal(PrompterLayout.MinSideMargin, left, 6);
        Assert.Equal(1000 - 400 - PrompterLayout.MinSideMargin, right, 6);
        Assert.Equal((right, left), SelfieLayout.Margins(1000, 0.4, CameraPosition.TopRight));
    }

    [Fact]
    public void Column_never_reaches_the_window_edge_and_survives_bad_values()
    {
        var (left, right) = SelfieLayout.Margins(1000, 1.0, CameraPosition.TopCenter);
        Assert.Equal(PrompterLayout.MinSideMargin, left, 6);
        Assert.Equal(PrompterLayout.MinSideMargin, right, 6);
        Assert.Equal(SelfieLayout.DefaultColumnFraction, SelfieLayout.ClampColumnFraction(double.NaN));
        Assert.Equal(SelfieLayout.MinColumnFraction, SelfieLayout.ClampColumnFraction(0));
        Assert.Equal(SelfieLayout.MaxReadingZone, SelfieLayout.ClampReadingZone(0.9));
        var tiny = SelfieLayout.Margins(0, 0.5, CameraPosition.TopCenter);
        Assert.True(tiny.Left >= PrompterLayout.MinSideMargin && tiny.Right >= PrompterLayout.MinSideMargin);
    }

    private static readonly VideoFormat[] Webcam =
    [
        new(640, 480, 30), new(1280, 720, 30), new(1280, 720, 15), new(1920, 1080, 30), new(1920, 1080, 5), new(960, 720, 30),
    ];

    [Fact]
    public void Wanted_format_is_used_when_the_camera_has_it()
    {
        Assert.Equal(new VideoFormat(1920, 1080, 30), RecordingPlan.Choose(Webcam, 1080, 30));
        Assert.Equal(new VideoFormat(1280, 720, 15), RecordingPlan.Choose(Webcam, 720, 15));
    }

    [Fact]
    public void Missing_height_falls_back_to_the_tallest_below_then_the_smallest_above()
    {
        Assert.Equal(new VideoFormat(1920, 1080, 30), RecordingPlan.Choose(Webcam, 2160, 30));
        Assert.Equal(new VideoFormat(640, 480, 30), RecordingPlan.Choose(Webcam, 360, 30));
        Assert.Null(RecordingPlan.Choose([], 1080, 30));
    }

    [Fact]
    public void Nearest_frame_rate_wins_then_the_widest_frame()
    {
        Assert.Equal(new VideoFormat(1920, 1080, 30), RecordingPlan.Choose(Webcam, 1080, 60));
        Assert.Equal(new VideoFormat(1280, 720, 30), RecordingPlan.Choose(Webcam, 720, 30));
        Assert.Equal(new VideoFormat(1920, 1080, 29.97), RecordingPlan.Choose([new(1920, 1080, 29.97), new(1920, 1080, 15)], 1080, 30));
    }

    [Fact]
    public void Lists_offer_each_height_and_rate_once()
    {
        Assert.Equal([1080, 720, 480], RecordingPlan.Heights(Webcam));
        Assert.Equal([30, 5], RecordingPlan.FrameRates(Webcam, 1080));
        Assert.Equal([30], RecordingPlan.FrameRates([new(1920, 1080, 29.97)], 1080));
    }

    [Fact]
    public void File_name_uses_the_script_and_start_time_and_is_safe()
    {
        var when = new DateTime(2026, 12, 12, 9, 30, 5);
        Assert.Equal("Keynote 2026-12-12 09-30-05.mp4", RecordingPlan.FileName("Keynote.docx", when));
        Assert.Equal("Q_A_ part 2026-12-12 09-30-05.mp4", RecordingPlan.FileName("Q:A? part.txt", when));
        Assert.Equal("Recording 2026-12-12 09-30-05.mp4", RecordingPlan.FileName(null, when));
        Assert.Equal("Recording 2026-12-12 09-30-05.mp4", RecordingPlan.FileName("  .txt", when));
        Assert.True(RecordingPlan.FileName(new string('a', 200), when).Length < 90);
    }

    [Fact]
    public void Tracking_microphone_is_found_from_its_shortened_name()
    {
        string[] names = ["Headset Microphone (Jabra Evolve2 65)", "Microphone Array (Realtek(R) Audio)"];
        Assert.Equal(1, RecordingPlan.MatchMicrophone(names, "Microphone Array (Realtek(R) Au"));
        Assert.Equal(0, RecordingPlan.MatchMicrophone(names, "headset microphone (jabra evolve2 65)"));
        Assert.Null(RecordingPlan.MatchMicrophone(names, "USB Mic"));
        Assert.Null(RecordingPlan.MatchMicrophone(names, null));
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(42, "0:42")]
    [InlineData(725, "12:05")]
    [InlineData(3723, "1:02:03")]
    [InlineData(-5, "0:00")]
    public void Elapsed_time_reads_like_a_clock(int seconds, string expected)
    {
        Assert.Equal(expected, RecordingPlan.Elapsed(TimeSpan.FromSeconds(seconds)));
    }
}
