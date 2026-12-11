using ScriptPrompter.Core.Alignment;

namespace ScriptPrompter.Core.Tracking;

/// <summary>What the reading-zone marker tells the speaker at a glance.</summary>
public enum IndicatorLevel
{
    /// <summary>Not listening.</summary>
    Idle,
    /// <summary>Listening and following the script.</summary>
    Following,
    /// <summary>Hearing words that are not in the script; the place is held.</summary>
    Holding,
    /// <summary>Lost the place; listening anywhere in the script.</summary>
    Searching,
}

/// <summary>Maps the tracker's state to the marker level and status wording shown in the window.</summary>
public static class TrackingIndicator
{
    public static IndicatorLevel Level(bool listening, TrackingState state) => !listening
        ? IndicatorLevel.Idle
        : state switch
        {
            TrackingState.Locked => IndicatorLevel.Following,
            TrackingState.Waiting => IndicatorLevel.Following,
            TrackingState.OffScript => IndicatorLevel.Holding,
            TrackingState.Searching => IndicatorLevel.Searching,
            _ => IndicatorLevel.Idle,
        };

    public static string Describe(bool listening, bool modelLoaded, TrackingState state) => !listening
        ? (modelLoaded ? "Paused, press Space to start" : "Speech model not loaded")
        : state switch
        {
            TrackingState.Waiting => "Listening for the first words",
            TrackingState.Locked => "Following",
            TrackingState.OffScript => "Off script, holding your place",
            TrackingState.Searching => "Lost the place, listening for the script",
            _ => "",
        };
}
