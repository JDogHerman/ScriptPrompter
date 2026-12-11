namespace ScriptPrompter.Core.Tracking;

/// <summary>
/// Moves the prompter's scroll offset toward a target with a critically damped spring, so the view
/// glides at the speaker's pace instead of stepping line by line. It only ever chases the target it
/// is given: when matched words stop, the target stops and so does the view (no timer-driven scroll).
/// </summary>
public sealed class ScrollFollower
{
    /// <summary>Roughly the time to cover most of a small move (seconds). Lower follows faster.</summary>
    public double SmoothTime { get; init; } = 0.22;

    /// <summary>Smooth time used for a long jump (a skip, a click on another line).</summary>
    public double JumpSmoothTime { get; init; } = 0.12;

    public double Offset { get; private set; }
    public double Velocity { get; private set; }

    /// <summary>Puts the view at <paramref name="offset"/> with no motion.</summary>
    public void Reset(double offset)
    {
        Offset = offset;
        Velocity = 0;
    }

    /// <summary>
    /// Advances by <paramref name="dt"/> seconds toward <paramref name="target"/>. A move longer than
    /// <paramref name="jumpDistance"/> uses the faster jump smoothing. Never overshoots the target.
    /// </summary>
    public double Step(double target, double dt, double jumpDistance = double.PositiveInfinity)
    {
        if (dt <= 0) return Offset;
        dt = Math.Min(dt, 0.1); // a stalled frame should not fling the view
        double change = Offset - target;
        if (Math.Abs(change) < 0.05 && Math.Abs(Velocity) < 1)
        {
            Reset(target);
            return Offset;
        }

        double smooth = Math.Abs(change) > jumpDistance ? JumpSmoothTime : SmoothTime;
        // Critically damped spring, closed-form approximation (Game Programming Gems 4, 1.10).
        double omega = 2.0 / smooth;
        double x = omega * dt;
        double exp = 1.0 / (1.0 + x + 0.48 * x * x + 0.235 * x * x * x);
        double temp = (Velocity + omega * change) * dt;
        Velocity = (Velocity - omega * temp) * exp;
        double next = target + (change + temp) * exp;

        // Do not overshoot: a prompter that bounces past the line is worse than one that settles.
        if ((target - Offset > 0) == (next > target))
        {
            next = target;
            Velocity = 0;
        }
        Offset = next;
        return Offset;
    }

    /// <summary>
    /// Where the view should be while reading a line: it glides from the line's own reading position
    /// (<paramref name="lineStart"/>) toward the next spoken line's (<paramref name="nextStart"/>) as its
    /// words are said, so the next line is arriving as the speaker reaches the end of this one.
    /// </summary>
    /// <param name="saidInLine">Words of this line said so far (0 to <paramref name="wordsInLine"/>).</param>
    /// <param name="leadWords">How many words ahead of the last matched word to aim; covers recogniser lag.</param>
    public static double LineTarget(double lineStart, double nextStart, int saidInLine, int wordsInLine, double leadWords)
    {
        if (wordsInLine <= 0) return lineStart;
        // The first word said keeps the line on the marker; each further word (plus the lead) moves
        // one word's share of the way to the next line.
        double progress = Math.Clamp((saidInLine - 1 + leadWords) / wordsInLine, 0, 1);
        if (saidInLine <= 0) progress = 0;
        return lineStart + (nextStart - lineStart) * progress;
    }
}
