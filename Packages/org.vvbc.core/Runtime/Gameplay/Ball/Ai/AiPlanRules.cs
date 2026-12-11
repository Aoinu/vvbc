using UnityEngine;

// The AI actors' plan table (docs/development/ai-fielders.md): its layout, the motion a row
// stands for, and the ids. Pure: every client computes the same motion from the same row.
// Ball/Ai/ sees neither Match/ nor Locomotion/ (sibling folders), so the actor id base, the
// role numbers, the server time fold and the running closed form are repeated here; the root
// adapter compares the ids with Match/ at Start. No static arrays.
public static class AiPlanRules
{
    // = Match/AiActorRules.ActorBase and RosterRules' roles (slot = team * 10 + role).
    public const int ActorBase = 3000000;
    public const int RoleCount = 10;
    public const int SlotCount = 20;
    public const int RoleP = 0;
    public const int RoleC = 1;
    public const int Role1B = 2;
    public const int Role2B = 3;
    public const int Role3B = 4;
    public const int RoleSS = 5;
    public const int RoleLF = 6;
    public const int RoleCF = 7;
    public const int RoleRF = 8;

    public const int BaseHome = 0;
    public const int Base1 = 1;
    public const int Base2 = 2;
    public const int Base3 = 3;
    public const int BaseCount = 4;

    // ---- Rows ----

    // One row per AI duty that exists: the eight fielders C to RF. Every table change sends the
    // whole table, so rows nobody uses yet are not carried (a later duty adds its rows).
    public const int Rows = 8;
    // What the actor of a row does (an open list; later duties add values).
    public const int KindNone = 0;      // a free row
    public const int KindStation = 1;   // at, or going back to, its standard position
    public const int KindMove = 2;      // to a point (arg unused)
    public const int KindField = 3;     // to where it meets the ball
    public const int KindCover = 4;     // to a base (arg = base)
    public const int KindHold = 5;      // holds the ball where it is
    public const int KindThrow = 6;     // holds the ball and throws at the action time (arg = target base, or ThrowToPitcher)
    public const int KindCarry = 7;     // runs to a base with the ball (arg = base)
    public const int KindBackup = 8;    // behind where the ball is played (arg = NoBase) or behind a base a throw goes to (arg = base)
    public const int KindRelay = 9;     // between the ball and a base, to pass a long throw on (arg = base)
    public const int KindChase = 10;    // runs at a runner with the ball (arg = the runner's index in the game view)
    public const int KindCount = 11;
    public const int NoBase = 15;
    public const int ThrowToPitcher = 15;

    // One packed int per row: slot + 1 (bits 0-5, 0 = free), kind (6-9), arg (10-17), the action
    // time exists (18). A time value never says whether a time exists (server-time.md).
    public const int FloatsPerRow = 6;
    public const int FFromX = 0;
    public const int FFromZ = 1;
    public const int FToX = 2;
    public const int FToZ = 3;
    public const int FStartSpeed = 4;
    public const int FActionDelay = 5;  // seconds from the row's start time to its action

    public static int Pack(int slot, int kind, int arg, bool hasAction)
    {
        if (slot < 0 || slot >= SlotCount || kind <= KindNone || kind >= KindCount) return 0;
        return (slot + 1) | (kind << 6) | ((arg & 255) << 10) | (hasAction ? 1 << 18 : 0);
    }

    public static int RowSlot(int packed) { return (packed & 63) - 1; }
    public static int RowKind(int packed) { return (packed >> 6) & 15; }
    public static int RowArg(int packed) { return (packed >> 10) & 255; }
    public static bool RowHasAction(int packed) { return ((packed >> 18) & 1) == 1; }

    // A row a receiver may apply: free, or a known slot and kind.
    public static bool ValidRow(int packed)
    {
        if (packed == 0) return true;
        int slot = RowSlot(packed);
        int kind = RowKind(packed);
        return packed > 0 && (packed >> 19) == 0 && slot >= 0 && slot < SlotCount && kind > KindNone && kind < KindCount;
    }

    public static bool IsAiActor(int id) { return id >= ActorBase && id < ActorBase + SlotCount; }
    public static int SlotOf(int id) { return IsAiActor(id) ? id - ActorBase : -1; }
    public static int ActorId(int slot) { return ActorBase + slot; }
    public static int RoleOfSlot(int slot) { return slot % RoleCount; }
    public static int TeamOfSlot(int slot) { return slot / RoleCount; }

    // ---- Server time (as Match/ServerTimeRules) ----

    public const double Period = 4294967.296;
    public const double HalfPeriod = 2147483.648;

    // to - from, folded into [-HalfPeriod, HalfPeriod).
    public static double Delta(double from, double to)
    {
        double d = to - from;
        if (d >= HalfPeriod || d < -HalfPeriod) d -= System.Math.Floor((d + HalfPeriod) / Period) * Period;
        return d;
    }

    public static double Add(double time, double seconds)
    {
        return Delta(0.0, time + seconds);
    }

    // ---- Motion (as Locomotion/RunningMath: a(v) = a0 (1 - v / vmax)) ----

    public static float RunSpeed(float t, float maximum, float acceleration, float initial)
    {
        float vmax = Mathf.Max(0.0001f, maximum);
        float v0 = Mathf.Clamp(initial, 0f, vmax);
        if (!(t > 0f) || !(acceleration > 0f)) return v0;
        return vmax - (vmax - v0) * Mathf.Exp(-t * acceleration / vmax);
    }

    public static float RunDistance(float t, float maximum, float acceleration, float initial)
    {
        if (!(t > 0f)) return 0f;
        float vmax = Mathf.Max(0.0001f, maximum);
        float v0 = Mathf.Clamp(initial, 0f, vmax);
        if (!(acceleration > 0f)) return v0 * t;
        float tau = vmax / acceleration;
        return vmax * t - (vmax - v0) * tau * (1f - Mathf.Exp(-t / tau));
    }

    public static float RunTime(float distance, float maximum, float acceleration, float initial)
    {
        if (!(distance > 0f)) return 0f;
        float vmax = Mathf.Max(0.0001f, maximum);
        float v0 = Mathf.Clamp(initial, 0f, vmax);
        if (!(acceleration > 0f)) return v0 > 0f ? distance / v0 : float.PositiveInfinity;
        float lo = 0f;
        float hi = distance / vmax + vmax / acceleration + 1f;
        for (int i = 0; i < 32; i++)
        {
            float mid = (lo + hi) * 0.5f;
            if (RunDistance(mid, vmax, acceleration, v0) < distance) lo = mid;
            else hi = mid;
        }
        return hi;
    }

    // Distance run along a segment of `length` after `elapsed` seconds: 0 before the start,
    // the whole length once arrived (the actor stops there).
    public static float Along(float elapsed, float length, float maximum, float acceleration, float initial)
    {
        if (!(length > 0f) || !(elapsed > 0f)) return 0f;
        float d = RunDistance(elapsed, maximum, acceleration, initial);
        return d < length ? d : length;
    }

    // ---- Throws ----

    // Throw speed (m/s) by distance: slow up to `nearDistance`, fast from `farDistance`, linear between.
    public static float ThrowSpeed(float distance, float nearDistance, float farDistance, float slowKmh, float fastKmh)
    {
        float k = farDistance > nearDistance ? Mathf.Clamp01((distance - nearDistance) / (farDistance - nearDistance)) : 1f;
        return (slowKmh + (fastKmh - slowKmh) * k) / 3.6f;
    }

    // ---- Reach ----

    // The catch range around an actor's feet: a cylinder of `radius` up to `shoulder`, then a
    // hemisphere centred there (fielding-balance.md). fromFeet = ball centre - feet.
    public static bool InReach(Vector3 fromFeet, float radius, float shoulder)
    {
        float y = fromFeet.y;
        if (y < -0.25f) return false;
        float flat = fromFeet.x * fromFeet.x + fromFeet.z * fromFeet.z;
        if (y <= shoulder) return flat <= radius * radius;
        float up = y - shoulder;
        return flat + up * up <= radius * radius;
    }
}
