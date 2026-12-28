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
    // KindThrow: arg = ThrowToRole + role, a throw to the fielder of that role (the relay man).
    public const int ThrowToRole = 16;
    // KindHold: the holder waits to give the ball back to the pitcher (arg 0: any other hold).
    public const int HoldForPitcher = 32;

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

    // ---- Flies ----

    // Samples a fly may take from the catch range's top to its shoulder; a ball that drops more
    // slowly is a liner and is met where it comes into reach.
    public const int DropSamples = 4;

    // For a ball met at `index` (every second sample is looked at, for a height of `top` or less):
    // the first sample from there where it has come down to `low`, at most DropSamples on; `index`
    // itself when it drops more slowly. A high fly may fall from above `top` to the ground between
    // two looked-at samples: then the one between them, if it is that low.
    public static int DropIndex(Vector3[] path, int index, int count, float low, float top)
    {
        if (index >= 2 && path[index - 2].y > top && path[index - 1].y <= low) return index - 1;
        float height = path[index].y;
        if (height <= low) return index;
        int last = Mathf.Min(index + DropSamples, count - 1);
        for (int i = index + 1; i <= last; i++)
        {
            float next = path[i].y;
            if (next >= height) return index;
            if (next <= low) return i;
            height = next;
        }
        return index;
    }

    // Where the path is `low` high between the samples index - 1 and index (else the sample itself).
    public static Vector3 PointAtHeight(Vector3[] path, int index, float low)
    {
        Vector3 to = path[index];
        if (index < 1) return to;
        Vector3 from = path[index - 1];
        if (!(from.y > low) || to.y >= low) return to;
        return from + (to - from) * ((from.y - low) / (from.y - to.y));
    }

    // Whether a ball met at `index` (as in DropIndex) is met before it has touched the ground.
    public static bool MetInAir(Vector3[] path, int index, float ground, float top)
    {
        float floor = ground + 0.06f;
        int last = index >= 2 && path[index - 2].y > top ? index - 2 : index;
        for (int i = 1; i <= last; i++) if (path[i].y <= floor) return false;
        return true;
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

    // Whether a ball there is in reach and moves away from the actor: from the vertical line through
    // its feet, or above the shoulder from the shoulder.
    public static bool LeavingReach(Vector3 fromFeet, Vector3 velocity, float radius, float shoulder)
    {
        if (!InReach(fromFeet, radius, shoulder)) return false;
        // Not "fromFeet.y = ...fromFeet.y...": T# 0.11.0 writes that into a copy and loses it.
        float up = Mathf.Max(0f, fromFeet.y - shoulder);
        return fromFeet.x * velocity.x + up * velocity.y + fromFeet.z * velocity.z >= 0f;
    }

    // ---- Places ----

    // The point `depth` metres behind the plate's origin, on the line from second base through home.
    public static Vector3 BehindPlate(Vector3 home, Vector3 second, float depth)
    {
        Vector3 axis = second - home;
        axis.y = 0f;
        axis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.forward;
        return home - axis * depth;
    }

    // Where a player shown at `shown` with `velocity` really is by now, when this client shows
    // them `delay` seconds late; `shown` itself when the delay is not known (0 or less).
    public static Vector3 Ahead(Vector3 shown, Vector3 velocity, float delay)
    {
        if (!(delay > 0f)) return shown;
        return shown + velocity * delay;
    }

    // Where a run from `from` toward `to` ends when a fence is hit `hitDistance` metres along it:
    // `margin` short of the fence (never behind `from`); `to` itself when the fence is beyond it.
    public static Vector3 FenceStop(Vector3 from, Vector3 to, float hitDistance, float margin)
    {
        float x = to.x - from.x;
        float z = to.z - from.z;
        float length = Mathf.Sqrt(x * x + z * z);
        float stop = Mathf.Max(0f, hitDistance - margin);
        if (!(length > 0.0001f) || stop >= length) return to;
        float k = stop / length;
        return new Vector3(from.x + x * k, to.y, from.z + z * k);
    }

    // ---- Overhead icons (what a row shows above its actor) ----

    public const int IconNone = 0;
    public const int IconBall = 1;    // holds the ball (deciding, carrying it, going for a tag)
    public const int IconThrow = 2;   // ball, arrow, the throw's target
    public const int IconWait = 3;    // ball, clock, P: waits to give the ball back to the pitcher

    public static int IconState(int kind, int arg)
    {
        if (kind == KindThrow) return arg == ThrowToPitcher ? IconWait : IconThrow;
        if (kind == KindHold) return arg == HoldForPitcher ? IconWait : IconBall;
        if (kind == KindCarry || kind == KindChase) return IconBall;
        return IconNone;
    }

    // The icon atlas cell of a throw's target: 0 ball, 1 arrow, 2 clock, 3..5 first to third
    // base, 6 home, 7 + role for P .. RF.
    public static int IconTargetCell(int arg)
    {
        if (arg == ThrowToPitcher) return 7;
        if (arg >= ThrowToRole && arg <= ThrowToRole + RoleRF) return 7 + arg - ThrowToRole;
        if (arg >= Base1 && arg <= Base3) return 2 + arg;
        return 6;
    }

    // The text that stands for a target cell until the atlas exists.
    public static string IconLabel(int cell)
    {
        if (cell == 3) return "1";
        if (cell == 4) return "2";
        if (cell == 5) return "3";
        if (cell == 6) return "H";
        if (cell == 7) return "P";
        if (cell == 8) return "C";
        if (cell == 9) return "1B";
        if (cell == 10) return "2B";
        if (cell == 11) return "3B";
        if (cell == 12) return "SS";
        if (cell == 13) return "LF";
        if (cell == 14) return "CF";
        if (cell == 15) return "RF";
        return "";
    }
}
