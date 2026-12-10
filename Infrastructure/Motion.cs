namespace HonorMagicBookHelper;

/// <summary>
/// How the panel moves: one curve per direction and the time each one runs for.
///
/// The shapes follow Windows' flyout motion - decelerate on the way in, accelerate on the
/// way out - so the panel reads as part of the shell; the exact control points differ where
/// the shell's own ones jump on a tall window (see each curve). Changing how it feels means
/// changing these four numbers, not the code that applies them.
/// </summary>
internal static class Motion
{
    /// <summary>
    /// Entrance: fast at first, then it settles. Ease-out cubic, 1 - (1 - t)^3, written as the
    /// bezier that is exactly that polynomial. Not Windows' flyout curve (0, 0, 0, 1): that one
    /// starts with a vertical tangent, so on a 120 Hz screen the first frame alone covered a
    /// quarter of a 1552-pixel slide and the panel appeared to jump out before it decelerated.
    /// This one starts at three times the average speed - about a tenth of the distance per
    /// frame - and still arrives decelerating.
    /// </summary>
    internal const int SlideInMilliseconds = 250;

    internal static readonly CubicBezier SlideIn = new(1d / 3, 1, 2d / 3, 1);

    /// <summary>
    /// Exit: slower at first, then it leaves accelerating away instead of settling.
    /// Not Fluent's accelerate curve: that one ends almost vertical, so the last frame carries
    /// whatever is left of the panel off the screen in one step.
    /// </summary>
    internal const int SlideOutMilliseconds = 200;

    internal static readonly CubicBezier SlideOut = new(0.42, 0, 1, 1);

    /// <summary>
    /// A frame later than this distorts the curve. Twenty milliseconds is a little over one
    /// 60 Hz refresh, so a 60 Hz screen never triggers it by itself, while a batch of missed
    /// compositions on a 120 Hz one no longer lands as a single long step.
    /// </summary>
    internal const int LateFrameMilliseconds = 20;

    /// <summary>Wall-clock ceiling: a slide that keeps missing frames is put in place anyway.</summary>
    internal const int LimitMilliseconds = 600;
}

/// <summary>
/// A CSS-style cubic-bezier timing function: <c>x</c> is the elapsed fraction of the time,
/// <c>y</c> the fraction of the distance covered. The four values are the control points CSS
/// would be given, so a curve can be compared with, or copied from, a web design tool.
/// </summary>
internal readonly record struct CubicBezier(double X1, double Y1, double X2, double Y2)
{
    internal double Ease(double progress)
    {
        if (progress <= 0)
            return 0;
        if (progress >= 1)
            return 1;

        // x(t) rises monotonically for the curves used here, so bisection finds the t that
        // belongs to this x. Newton converges faster, and this runs twice per frame at most.
        var low = 0d;
        var high = 1d;
        for (var step = 0; step < 20; step++)
        {
            var middle = (low + high) / 2;
            if (X(middle) < progress)
                low = middle;
            else
                high = middle;
        }

        return Y((low + high) / 2);
    }

    private double X(double t) => 3 * (1 - t) * (1 - t) * t * X1 + 3 * (1 - t) * t * t * X2 + t * t * t;

    private double Y(double t) => 3 * (1 - t) * (1 - t) * t * Y1 + 3 * (1 - t) * t * t * Y2 + t * t * t;
}
