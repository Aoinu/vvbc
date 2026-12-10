// Server time arithmetic (docs/development/server-time.md). Networking.GetServerTimeInSeconds is
// the shared int32 millisecond clock divided by 1000: any value in [-HalfPeriod, HalfPeriod) is a
// time (zero and negative ones included), and it wraps from +2147483.647 s to -2147483.648 s. Two
// times are ordered by their folded difference, exact while they are less than about 24.8 days
// apart. A time value never says whether a time exists: callers keep presence in their own state.
// Pure arithmetic (no Networking), so rules and tests use it as is.
public static class ServerTimeRules
{
    public const double Period = 4294967.296;
    public const double HalfPeriod = 2147483.648;

    // Any finite value folded into [-HalfPeriod, HalfPeriod).
    public static double Fold(double time)
    {
        if (time >= -HalfPeriod && time < HalfPeriod) return time;
        return time - System.Math.Floor((time + HalfPeriod) / Period) * Period;
    }

    // to - from, folded: positive when `to` is later.
    public static double Delta(double from, double to) { return Fold(to - from); }

    // A time moved by seconds (either sign), folded back into the range.
    public static double Add(double time, double seconds) { return Fold(time + seconds); }

    public static bool Before(double a, double b) { return Fold(a - b) < 0.0; }
    public static bool AtOrBefore(double a, double b) { return Fold(a - b) <= 0.0; }

    // The later / earlier of two times (wrap-aware Max / Min).
    public static double Later(double a, double b) { return Fold(a - b) >= 0.0 ? a : b; }
    public static double Earlier(double a, double b) { return Fold(a - b) <= 0.0 ? a : b; }

    // A stored or received time: finite and already in the range (NaN fails).
    public static bool Valid(double time) { return time >= -HalfPeriod && time < HalfPeriod; }

    // A time handed in from outside (an event, a ruling): any finite value, folded on use.
    public static bool Finite(double time) { return time > -1e12 && time < 1e12; }
}
