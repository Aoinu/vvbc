using Tsukimi;
using UnityEngine;

// Tests of KnockMath: launch basis, spin axis by roll (checked against the shared aerodynamic
// model's kM (w x v)), uniform random width, value limits and the reset rule.
public partial class AutomaticKnockBehaviour
{
    // Physics.gravity is not modelled by the test runner; the project uses the default.
    private static readonly Vector3 Gravity = new Vector3(0f, -9.81f, 0f);
    private static bool Near(Vector3 a, Vector3 b) { return (a - b).magnitude < 0.0005f; }
    private static bool NearF(float a, float b) { return Mathf.Abs(a - b) < 0.0005f; }

    [TsukimiTest]
    public void DirectionZeroIsCentreAndPositiveTurnsTowardRightField()
    {
        Vector3 f = KnockMath.HorizontalForward(Vector3.forward, Vector3.right, Vector3.up);
        Assert.IsTrue(Near(Vector3.forward, KnockMath.LaunchDirection(f, Vector3.up, 0f, 0f)), "0, 0 is the origin forward");
        Assert.IsTrue(Near(Vector3.right, KnockMath.LaunchDirection(f, Vector3.up, 0f, 90f)), "+90 is the origin right (right field side)");
        Assert.IsTrue(Near(Vector3.left, KnockMath.LaunchDirection(f, Vector3.up, 0f, -90f)), "-90 is the left field side");
        Assert.IsTrue(Near(Vector3.back, KnockMath.LaunchDirection(f, Vector3.up, 0f, 180f)), "180 is behind the plate");
        Vector3 up30 = KnockMath.LaunchDirection(f, Vector3.up, 30f, 0f);
        Assert.IsTrue(NearF(0.5f, up30.y) && up30.z > 0.86f, "positive launch angle is upward");
        Assert.IsTrue(KnockMath.LaunchDirection(f, Vector3.up, -10f, 0f).y < 0f, "negative launch angle is downward");
    }

    [TsukimiTest]
    public void TheBasisFollowsTheOriginYawNotWorldAxes()
    {
        // The origin turned 180 degrees (as at a home plate facing world -Z), and pitched forward.
        Vector3 forward = new Vector3(0f, -0.2f, -1f).normalized;
        Vector3 f = KnockMath.HorizontalForward(forward, Vector3.left, Vector3.up);
        Assert.IsTrue(Near(Vector3.back, f), "only the yaw counts");
        Assert.IsTrue(Near(Vector3.left, KnockMath.LaunchDirection(f, Vector3.up, 0f, 90f)), "right of an origin facing -Z is world -X");
    }

    [TsukimiTest]
    public void RollZeroIsBackspinAndRollHundredEightyIsTopspin()
    {
        Vector3 d = Vector3.forward;
        Assert.IsTrue(Near(Vector3.up, KnockMath.MagnusDirection(d, Vector3.up, 0f)), "backspin lifts");
        Assert.IsTrue(Near(Vector3.down, KnockMath.MagnusDirection(d, Vector3.up, 180f)), "topspin dives");
        Assert.IsTrue(Near(Vector3.right, KnockMath.MagnusDirection(d, Vector3.up, 90f)), "+90 breaks right");
        Assert.IsTrue(Near(Vector3.left, KnockMath.MagnusDirection(d, Vector3.up, -90f)), "-90 breaks left");
        Assert.IsTrue(Near(Vector3.left, KnockMath.SpinAxis(d, Vector3.up, 0f)), "backspin axis of a ball flying +Z points -X");
    }

    [TsukimiTest]
    public void TheSpinVectorGivesTheIntendedForceInTheSharedModel()
    {
        float[] angles = { 0f, 25f, 60f, -8f };
        float[] dirs = { 0f, 40f, -70f, 150f };
        float[] rolls = { 0f, 90f, -90f, 180f, 45f };
        for (int a = 0; a < angles.Length; a++)
            for (int r = 0; r < rolls.Length; r++)
            {
                Vector3 d = KnockMath.LaunchDirection(Vector3.forward, Vector3.up, angles[a], dirs[a]);
                Vector3 spin = KnockMath.SpinVector(d, Vector3.up, 2000f, rolls[r]);
                Assert.IsTrue(NearF(2000f * 2f * Mathf.PI / 60f, spin.magnitude), "rpm to rad/s");
                Assert.IsTrue(Mathf.Abs(Vector3.Dot(spin.normalized, d)) < 0.0005f, "the axis is perpendicular to the flight");
                // a = -kD|v|v + kM (w x v): the Magnus part alone, along the intended direction.
                Vector3 v = d * 30f;
                Vector3 magnus = BallAerodynamics.Acceleration(v, spin, 0f, 0.00055f);
                Assert.IsTrue(Near(KnockMath.MagnusDirection(d, Vector3.up, rolls[r]), magnus.normalized), "force follows the roll");
            }
        Assert.AreEqual(Vector3.zero, KnockMath.SpinVector(Vector3.forward, Vector3.up, 0f, 0f), "0 rpm has no spin");
    }

    [TsukimiTest]
    public void SideSpinCurvesTheFlightToItsSide()
    {
        BallFlightState start = new BallFlightState();
        start.position = Vector3.up;
        Vector3 d = KnockMath.LaunchDirection(Vector3.forward, Vector3.up, 20f, 0f);
        start.velocity = d * 35f;
        BallFlightState right = BallFlightModel.AdvanceDecayingSpin(start, KnockMath.SpinVector(d, Vector3.up, 2000f, 90f),
            Gravity, 0.00622f, 0.00055f, 2f, 0.02f, 5f);
        BallFlightState left = BallFlightModel.AdvanceDecayingSpin(start, KnockMath.SpinVector(d, Vector3.up, 2000f, -90f),
            Gravity, 0.00622f, 0.00055f, 2f, 0.02f, 5f);
        BallFlightState back = BallFlightModel.AdvanceDecayingSpin(start, KnockMath.SpinVector(d, Vector3.up, 2000f, 0f),
            Gravity, 0.00622f, 0.00055f, 2f, 0.02f, 5f);
        BallFlightState top = BallFlightModel.AdvanceDecayingSpin(start, KnockMath.SpinVector(d, Vector3.up, 2000f, 180f),
            Gravity, 0.00622f, 0.00055f, 2f, 0.02f, 5f);
        Assert.IsTrue(right.position.x > 1f, "+90 drifts toward the right field side");
        Assert.IsTrue(left.position.x < -1f, "-90 drifts toward the left field side");
        Assert.IsTrue(back.position.y > top.position.y + 2f, "backspin carries higher than topspin");
    }

    [TsukimiTest]
    public void ADrawStaysBetweenTheMinimumAndTheMaximum()
    {
        Assert.AreEqual(100f, KnockMath.DrawRange(KnockMath.Speed, 100f, 100f, 0f), "equal bounds: that value");
        Assert.AreEqual(100f, KnockMath.DrawRange(KnockMath.Speed, 100f, 100f, 1f));
        Assert.AreEqual(95f, KnockMath.DrawRange(KnockMath.Speed, 95f, 105f, 0f), "unit 0 is the minimum");
        Assert.AreEqual(105f, KnockMath.DrawRange(KnockMath.Speed, 95f, 105f, 1f), "unit 1 is the maximum");
        Assert.AreEqual(100f, KnockMath.DrawRange(KnockMath.Speed, 95f, 105f, 0.5f), "unit 0.5 is the middle");
        Assert.AreEqual(95f, KnockMath.DrawRange(KnockMath.Speed, 105f, 95f, 0f), "an interval the wrong way round is read in order");
        for (int i = 0; i <= 20; i++)
        {
            float v = KnockMath.DrawRange(KnockMath.LaunchAngle, 26f, 34f, i / 20f);
            Assert.IsTrue(v >= 26f - 0.0001f && v <= 34f + 0.0001f, "inside the range");
        }
        // Equal steps of the unit give equal steps of the value: the draw is uniform, not normal.
        float step = KnockMath.DrawRange(KnockMath.Speed, -10f, 10f, 0.1f) - KnockMath.DrawRange(KnockMath.Speed, -10f, 10f, 0f);
        for (int i = 1; i < 10; i++)
            Assert.IsTrue(NearF(step, KnockMath.DrawRange(KnockMath.Speed, -10f, 10f, (i + 1) * 0.1f) -
                KnockMath.DrawRange(KnockMath.Speed, -10f, 10f, i * 0.1f)), "linear in the unit");
    }

    [TsukimiTest]
    public void TheRollRangeMayPassThroughOneEighty()
    {
        int roll = KnockMath.SpinRoll;
        Assert.AreEqual(20f, KnockMath.RangeSpan(roll, 170f, -170f), "170 up through 180 to -170");
        Assert.AreEqual(360f, KnockMath.RangeSpan(roll, -180f, 180f), "the whole circle");
        Assert.AreEqual(20f, KnockMath.RangeSpan(roll, -10f, 10f));
        Assert.AreEqual(170f, KnockMath.DrawRange(roll, 170f, -170f, 0f));
        Assert.AreEqual(-180f, KnockMath.DrawRange(roll, 170f, -170f, 0.5f), "the middle is topspin (180 wraps to -180)");
        Assert.AreEqual(-170f, KnockMath.DrawRange(roll, 170f, -170f, 1f));
        for (int i = 0; i <= 20; i++)
        {
            float v = KnockMath.DrawRange(roll, 170f, -170f, i / 20f);
            Assert.IsTrue(v >= 170f - 0.001f || v <= -170f + 0.001f, "never on the short side: " + v);
        }
        Assert.AreEqual(-180f, KnockMath.RangeCenter(roll, 170f, -170f));
        Assert.AreEqual(0f, KnockMath.RangeCenter(roll, -10f, 10f));
        Assert.AreEqual(5f, KnockMath.RangeCenter(KnockMath.Direction, 0f, 10f));
        Assert.AreEqual(5f, KnockMath.RangeSpan(KnockMath.Direction, 10f, 5f), "direction does not wrap");
        Assert.IsFalse(KnockMath.Wraps(KnockMath.Direction));
    }

    [TsukimiTest]
    public void RangeBoundsAreMadeValid()
    {
        Assert.AreEqual(20f, KnockMath.LimitBound(KnockMath.Speed, 5f, 20f, 200f, -10f, 85f, 3500f));
        Assert.AreEqual(85f, KnockMath.LimitBound(KnockMath.LaunchAngle, 90f, 20f, 200f, -10f, 85f, 3500f));
        Assert.AreEqual(0f, KnockMath.LimitBound(KnockMath.SpinRate, -1f, 20f, 200f, -10f, 85f, 3500f));
        Assert.AreEqual(180f, KnockMath.LimitBound(KnockMath.SpinRoll, 180f, 20f, 200f, -10f, 85f, 3500f), "180 is kept as a bound");
        Assert.AreEqual(-180f, KnockMath.LimitBound(KnockMath.Direction, -200f, 20f, 200f, -10f, 85f, 3500f));
        Assert.AreEqual(0f, KnockMath.LimitBound(KnockMath.Direction, float.NaN, 20f, 200f, -10f, 85f, 3500f));
    }

    [TsukimiTest]
    public void DrawnValuesAreMadeValid()
    {
        Assert.AreEqual(20f, KnockMath.Limit(KnockMath.Speed, 12f, 20f, 200f, -10f, 85f, 3500f), "speed stays in range");
        Assert.AreEqual(0f, KnockMath.Limit(KnockMath.Speed, -5f, -10f, 200f, -10f, 85f, 3500f), "speed is never negative");
        Assert.AreEqual(0f, KnockMath.Limit(KnockMath.SpinRate, -300f, 20f, 200f, -10f, 85f, 3500f), "spin rate is never negative");
        Assert.AreEqual(3500f, KnockMath.Limit(KnockMath.SpinRate, 3900f, 20f, 200f, -10f, 85f, 3500f));
        Assert.AreEqual(85f, KnockMath.Limit(KnockMath.LaunchAngle, 88f, 20f, 200f, -10f, 85f, 3500f));
        Assert.AreEqual(89f, KnockMath.Limit(KnockMath.LaunchAngle, 95f, 20f, 200f, -10f, 90f, 3500f), "never vertical");
        Assert.AreEqual(-170f, KnockMath.Limit(KnockMath.Direction, 190f, 20f, 200f, -10f, 85f, 3500f), "direction wraps");
        Assert.AreEqual(170f, KnockMath.Limit(KnockMath.SpinRoll, -190f, 20f, 200f, -10f, 85f, 3500f), "roll wraps");
        Assert.AreEqual(-180f, KnockMath.WrapDegrees(180f));
        Assert.AreEqual(0f, KnockMath.Limit(KnockMath.Direction, float.NaN, 20f, 200f, -10f, 85f, 3500f), "NaN reads as 0");
    }

    [TsukimiTest]
    public void TimingSettingsStayInTheirRanges()
    {
        Assert.AreEqual(0.5f, KnockMath.LimitTiming(KnockMath.HoldSeconds, 0f));
        Assert.AreEqual(10f, KnockMath.LimitTiming(KnockMath.HoldSeconds, 50f));
        Assert.AreEqual(2f, KnockMath.LimitTiming(KnockMath.CatchResetSeconds, 2f));
        Assert.AreEqual(30f, KnockMath.LimitTiming(KnockMath.BounceResetSeconds, 31f));
        Assert.AreEqual(5f, KnockMath.LimitTiming(KnockMath.TimeoutSeconds, 1f));
    }

    [TsukimiTest]
    public void TheResetRuleCatchWinsBounceThenTimeout()
    {
        Assert.AreEqual(30f, KnockMath.ResetAfterLaunch(-1f, -1f, 2f, 8f, 30f), "no event: the safety timeout");
        Assert.AreEqual(5f, KnockMath.ResetAfterLaunch(3f, -1f, 2f, 8f, 30f), "catch at 3 + 2");
        Assert.AreEqual(9f, KnockMath.ResetAfterLaunch(-1f, 1f, 2f, 8f, 30f), "first bounce at 1 + 8");
        Assert.AreEqual(6f, KnockMath.ResetAfterLaunch(4f, 1f, 2f, 8f, 30f), "a catch after a bounce replaces its timer");
        Assert.AreEqual(30f, KnockMath.ResetAfterLaunch(-1f, 25f, 2f, 8f, 30f), "the timeout from the launch caps the bounce");
        Assert.AreEqual(30f, KnockMath.ResetAfterLaunch(29f, -1f, 2f, 8f, 30f), "and the catch");
    }

    [TsukimiTest]
    public void PresetIndicesAndNames()
    {
        Assert.AreEqual(27, KnockPresetTableBehaviour.PresetCount);
        for (int p = 0; p < 9; p++)
            for (int t = 0; t < 3; t++)
            {
                int i = KnockMath.PresetIndex(p, t);
                Assert.AreEqual(p * 3 + t, i);
                Assert.AreEqual(p, KnockMath.PresetPosition(i));
                Assert.AreEqual(t, KnockMath.PresetType(i));
                Assert.AreNotEqual("-", KnockMath.PositionName(p));
                Assert.AreNotEqual("-", KnockMath.TypeName(t));
            }
        Assert.AreEqual(-1, KnockMath.PresetIndex(9, 0));
        Assert.AreEqual(-1, KnockMath.PresetIndex(0, 3));
        Assert.AreEqual("SS", KnockMath.PositionName(KnockPresetTableBehaviour.Short));
        Assert.AreEqual("GROUNDER", KnockMath.TypeName(KnockPresetTableBehaviour.Grounder));
    }

    [TsukimiTest]
    public void TheHitSoundFollowsTheLaunchSpeedAndOnlyALaunchedShotSoundsOnTime()
    {
        Assert.AreEqual(0.5f, KnockMath.HitSoundStrength(80f, 160f), "half speed, half strength");
        Assert.AreEqual(1f, KnockMath.HitSoundStrength(190f, 160f), "capped at a full hit");
        Assert.AreEqual(0f, KnockMath.HitSoundStrength(-5f, 160f));
        Assert.AreEqual(1f, KnockMath.HitSoundStrength(50f, 0f), "no reference speed: full");
        Assert.IsTrue(KnockMath.PlaysHitSound(true, 0f, 0.75f), "on time");
        Assert.IsTrue(KnockMath.PlaysHitSound(true, 0.7f, 0.75f), "a little late");
        Assert.IsFalse(KnockMath.PlaysHitSound(true, 2f, 0.75f), "too late: silent");
        Assert.IsFalse(KnockMath.PlaysHitSound(false, 0f, 0.75f), "not launched here (cancelled, held ball): silent");
    }
}
