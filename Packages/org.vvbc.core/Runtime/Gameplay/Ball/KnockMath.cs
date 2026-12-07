using UnityEngine;

// Pure rules of the automatic knock (docs/development/automatic-knock.md): the launch velocity
// and spin of a shot from its five parameters, the uniform draw between each parameter's minimum
// and maximum, value limits and the reset gate. Everything is relative to the knock origin's
// basis, never to world axes.
public static class KnockMath
{
    // The five shot parameters, in the order of every per-parameter array and setting index.
    public const int Speed = 0;
    public const int LaunchAngle = 1;
    public const int Direction = 2;
    public const int SpinRate = 3;
    public const int SpinRoll = 4;
    public const int ParameterCount = 5;

    // Timing settings, after the five minimums and the five maximums.
    public const int HoldSeconds = 10;
    public const int CatchResetSeconds = 11;
    public const int BounceResetSeconds = 12;
    public const int TimeoutSeconds = 13;
    public const int SettingCount = 14;

    public const float MinHoldSeconds = 0.5f, MaxHoldSeconds = 10f;
    public const float MinCatchResetSeconds = 0.5f, MaxCatchResetSeconds = 15f;
    public const float MinBounceResetSeconds = 1f, MaxBounceResetSeconds = 30f;
    public const float MinTimeoutSeconds = 5f, MaxTimeoutSeconds = 120f;
    // A drawn launch angle never reaches straight up or down, so the flight always has a direction.
    public const float MaxAbsLaunchAngle = 89f;
    public const float RpmToRadians = 2f * Mathf.PI / 60f;

    // Setting index of a parameter's minimum and of its maximum.
    public static int MinIndex(int parameter) { return parameter; }
    public static int MaxIndex(int parameter) { return ParameterCount + parameter; }

    // The spin axis roll is an angle around the flight: its range may pass through +/-180, so a
    // minimum above its maximum is the arc from the minimum up through +/-180 to the maximum, and
    // -180 to 180 is the whole circle. Every other parameter is an ordinary interval.
    public static bool Wraps(int parameter) { return parameter == SpinRoll; }

    // Horizontal forward of the origin (its +Z projected on the plane normal to up); the origin's
    // own pitch or roll never tilts the shot. Falls back to the origin's up-perpendicular right.
    public static Vector3 HorizontalForward(Vector3 forward, Vector3 right, Vector3 up)
    {
        Vector3 f = forward - Vector3.Dot(forward, up) * up;
        if (f.sqrMagnitude > 0.000001f) return f.normalized;
        Vector3 r = right - Vector3.Dot(right, up) * up;
        return Vector3.Cross(r.normalized, up).normalized;
    }

    // Unit launch direction: direction 0 = origin forward (centre field), positive turns toward
    // the origin's right (right field); launch angle 0 = horizontal, positive = upward.
    public static Vector3 LaunchDirection(Vector3 horizontalForward, Vector3 up, float launchAngleDeg, float directionDeg)
    {
        Vector3 right = Vector3.Cross(up, horizontalForward);
        float yaw = directionDeg * Mathf.Deg2Rad;
        float pitch = launchAngleDeg * Mathf.Deg2Rad;
        Vector3 horizontal = horizontalForward * Mathf.Cos(yaw) + right * Mathf.Sin(yaw);
        return (horizontal * Mathf.Cos(pitch) + up * Mathf.Sin(pitch)).normalized;
    }

    // Direction of the Magnus force for a spin axis roll about the flight direction d: 0 = lift
    // (backspin), 180 = down (topspin), +90 = toward the right of the flight as seen from behind
    // the ball, -90 = toward its left. Lift is up made perpendicular to d.
    public static Vector3 MagnusDirection(Vector3 d, Vector3 up, float rollDeg)
    {
        Vector3 lift = up - Vector3.Dot(up, d) * d;
        if (lift.sqrMagnitude < 0.000001f) lift = Vector3.Cross(d, Vector3.right);
        lift = lift.normalized;
        Vector3 side = Vector3.Cross(lift, d);
        float roll = rollDeg * Mathf.Deg2Rad;
        return lift * Mathf.Cos(roll) + side * Mathf.Sin(roll);
    }

    // Unit spin axis whose Magnus force kM (w x v) points along MagnusDirection: axis = d x F.
    public static Vector3 SpinAxis(Vector3 d, Vector3 up, float rollDeg)
    {
        return Vector3.Cross(d, MagnusDirection(d, up, rollDeg)).normalized;
    }

    // Angular velocity in rad/s.
    public static Vector3 SpinVector(Vector3 d, Vector3 up, float rpm, float rollDeg)
    {
        return SpinAxis(d, up, rollDeg) * (Mathf.Max(0f, rpm) * RpmToRadians);
    }

    // Size of a range: max - min (either order) for an interval; for the roll the arc from the
    // minimum up to the maximum, through +/-180 when the minimum is the larger.
    public static float RangeSpan(int parameter, float min, float max)
    {
        if (!Wraps(parameter)) return Mathf.Abs(max - min);
        return max >= min ? max - min : max - min + 360f;
    }

    // Uniform(min, max) with unit in [0, 1] (0 gives the minimum, 1 the maximum). An interval
    // given the wrong way round is read in order; the roll follows its arc and is wrapped.
    public static float DrawRange(int parameter, float min, float max, float unit)
    {
        float u = Mathf.Clamp01(unit);
        if (Wraps(parameter)) return WrapDegrees(min + RangeSpan(parameter, min, max) * u);
        float lo = Mathf.Min(min, max);
        return lo + (Mathf.Max(min, max) - lo) * u;
    }

    // The middle of a range (the roll's arc middle, wrapped).
    public static float RangeCenter(int parameter, float min, float max)
    {
        if (Wraps(parameter)) return WrapDegrees(min + RangeSpan(parameter, min, max) * 0.5f);
        return (min + max) * 0.5f;
    }

    // A range bound made valid: speed, launch angle and spin rate inside their ranges, direction
    // and roll inside [-180, 180] (180 stays 180, so -180..180 can name the whole roll circle).
    public static float LimitBound(int parameter, float value, float minSpeed, float maxSpeed, float minAngle, float maxAngle, float maxRpm)
    {
        if (float.IsNaN(value)) value = 0f;
        if (parameter == Speed) return Mathf.Clamp(value, Mathf.Max(0f, minSpeed), Mathf.Max(0f, maxSpeed));
        if (parameter == LaunchAngle)
            return Mathf.Clamp(value, Mathf.Max(-MaxAbsLaunchAngle, minAngle), Mathf.Min(MaxAbsLaunchAngle, maxAngle));
        if (parameter == SpinRate) return Mathf.Clamp(value, 0f, Mathf.Max(0f, maxRpm));
        return Mathf.Clamp(value, -180f, 180f);
    }

    // An angle folded into [-180, 180).
    public static float WrapDegrees(float degrees)
    {
        float wrapped = Mathf.Repeat(degrees + 180f, 360f) - 180f;
        return wrapped;
    }

    // A drawn value made valid: speed within its range (never negative), spin rate 0 or more,
    // launch angle within its range and short of vertical, direction and roll wrapped.
    public static float Limit(int parameter, float value, float minSpeed, float maxSpeed, float minAngle, float maxAngle, float maxRpm)
    {
        if (float.IsNaN(value)) value = 0f;
        if (parameter == Speed) return Mathf.Clamp(value, Mathf.Max(0f, minSpeed), Mathf.Max(0f, maxSpeed));
        if (parameter == LaunchAngle)
            return Mathf.Clamp(value, Mathf.Max(-MaxAbsLaunchAngle, minAngle), Mathf.Min(MaxAbsLaunchAngle, maxAngle));
        if (parameter == SpinRate) return Mathf.Clamp(value, 0f, Mathf.Max(0f, maxRpm));
        return WrapDegrees(value);
    }

    // Limits of each timing setting.
    public static float LimitTiming(int index, float value)
    {
        if (float.IsNaN(value)) value = 0f;
        if (index == HoldSeconds) return Mathf.Clamp(value, MinHoldSeconds, MaxHoldSeconds);
        if (index == CatchResetSeconds) return Mathf.Clamp(value, MinCatchResetSeconds, MaxCatchResetSeconds);
        if (index == BounceResetSeconds) return Mathf.Clamp(value, MinBounceResetSeconds, MaxBounceResetSeconds);
        return Mathf.Clamp(value, MinTimeoutSeconds, MaxTimeoutSeconds);
    }

    // Seconds after the launch when the shot's ball is reset: a catch (also one after a bounce)
    // wins over the first bounce, and the safety timeout from the launch caps both. Times are
    // seconds after the launch; a negative time means the event has not happened.
    public static float ResetAfterLaunch(float catchAt, float bounceAt, float catchDelay, float bounceDelay, float timeout)
    {
        float reset = timeout;
        if (catchAt >= 0f) reset = Mathf.Min(reset, catchAt + catchDelay);
        else if (bounceAt >= 0f) reset = Mathf.Min(reset, bounceAt + bounceDelay);
        return Mathf.Max(0f, reset);
    }

    // Bat contact strength (0-1) of a knock: launch speed over the speed that sounds as a full hit.
    public static float HitSoundStrength(float speedKmh, float fullSpeedKmh)
    {
        if (!(fullSpeedKmh > 0f)) return 1f;
        return Mathf.Clamp01(speedKmh / fullSpeedKmh);
    }

    // The hit sound is played by a client that launched the shot itself, at most maxAge late
    // (a late joiner or a long hitch hears nothing, like an old remote hit).
    public static bool PlaysHitSound(bool launchedHere, float secondsLate, float maxAge)
    {
        return launchedHere && secondsLate <= Mathf.Max(0f, maxAge);
    }

    // ---- Presets (KnockPresetTableBehaviour): index = position * 3 + type ----

    public static int PresetIndex(int position, int type)
    {
        if (position < 0 || position >= KnockPresetTableBehaviour.PositionCount || type < 0 || type >= KnockPresetTableBehaviour.TypeCount) return -1;
        return position * KnockPresetTableBehaviour.TypeCount + type;
    }

    public static int PresetPosition(int preset) { return preset < 0 ? -1 : preset / KnockPresetTableBehaviour.TypeCount; }
    public static int PresetType(int preset) { return preset < 0 ? -1 : preset % KnockPresetTableBehaviour.TypeCount; }

    public static string PositionName(int position)
    {
        switch (position)
        {
            case KnockPresetTableBehaviour.Pitcher: return "P";
            case KnockPresetTableBehaviour.Catcher: return "C";
            case KnockPresetTableBehaviour.First: return "1B";
            case KnockPresetTableBehaviour.Second: return "2B";
            case KnockPresetTableBehaviour.Third: return "3B";
            case KnockPresetTableBehaviour.Short: return "SS";
            case KnockPresetTableBehaviour.Left: return "LF";
            case KnockPresetTableBehaviour.Center: return "CF";
            case KnockPresetTableBehaviour.Right: return "RF";
        }
        return "-";
    }

    public static string TypeName(int type)
    {
        switch (type)
        {
            case KnockPresetTableBehaviour.Fly: return "FLY";
            case KnockPresetTableBehaviour.Liner: return "LINER";
            case KnockPresetTableBehaviour.Grounder: return "GROUNDER";
        }
        return "-";
    }

    // Where each preset's ball is meant to go, in the origin frame (metres: x toward the right
    // field side, y toward centre field) for a regulation field with the origin at home plate:
    // the usual fielding spot of the position. The catcher's fly is a pop-up behind the plate, its
    // liner and grounder are short balls in front of it (a bunt-like dribbler for the grounder).
    public static Vector2 PresetTarget(int position, int type)
    {
        switch (position)
        {
            case KnockPresetTableBehaviour.Pitcher: return new Vector2(0f, 17f);
            case KnockPresetTableBehaviour.Catcher:
                return type == KnockPresetTableBehaviour.Fly ? new Vector2(2f, -6f)
                    : type == KnockPresetTableBehaviour.Liner ? new Vector2(0f, 8f) : new Vector2(1f, 8f);
            case KnockPresetTableBehaviour.First: return new Vector2(21f, 26f);
            case KnockPresetTableBehaviour.Second: return new Vector2(11f, 41f);
            case KnockPresetTableBehaviour.Third: return new Vector2(-20f, 25f);
            case KnockPresetTableBehaviour.Short: return new Vector2(-11f, 41f);
            case KnockPresetTableBehaviour.Left: return new Vector2(-45f, 80f);
            case KnockPresetTableBehaviour.Center: return new Vector2(0f, 95f);
            case KnockPresetTableBehaviour.Right: return new Vector2(45f, 80f);
        }
        return Vector2.zero;
    }
}

// The five drawn parameters of one shot (KnockMath order); KnockMath.Tests.cs extends it.
public partial struct KnockShot
{
    public float speedKmh, launchAngle, direction, spinRpm, spinRoll;
}
