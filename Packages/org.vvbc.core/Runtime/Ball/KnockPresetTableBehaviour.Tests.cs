using Tsukimi;
using UnityEngine;

// The default presets: all 27 are present and loadable, valid for the knock's ranges, and the
// middle of each range flies as its type to its position's target with the shared flight model (BallFlightModel, Ball
// defaults, origin 1 m above the ground at home plate). The bounces and the roll of grounders are
// checked in PhysX by Tools > VVBC > Knock > Verify Presets (KnockPresetVerifier).
public partial class KnockPresetTableBehaviour
{
    // Physics.gravity is not modelled by the test runner; the project uses the default.
    private static readonly Vector3 Gravity = new Vector3(0f, -9.81f, 0f);
    private const float OriginHeight = 1f;
    private const float Radius = 0.0366f;
    private const float Step = 0.02f;

    private static Vector3 Velocity(float speed, float angle, float direction)
    {
        return KnockMath.LaunchDirection(Vector3.forward, Vector3.up, angle, direction) * (speed / 3.6f);
    }

    // The middle of a preset's range of one parameter.
    private float Mid(int preset, int parameter)
    {
        float[] values = new float[10];
        Read(preset, values);
        return KnockMath.RangeCenter(parameter, values[KnockMath.MinIndex(parameter)], values[KnockMath.MaxIndex(parameter)]);
    }

    // Flies a preset with the flight model until it first touches the ground. Returns the first
    // contact; apex[0] gets the highest point, and heightAt[0] the height where the ball first
    // reaches the given horizontal range (-1 if it lands before).
    private Vector3 FlyPreset(int preset, float range, float[] apex, float[] heightAt)
    {
        Vector3 v = Velocity(Mid(preset, KnockMath.Speed), Mid(preset, KnockMath.LaunchAngle), Mid(preset, KnockMath.Direction));
        Vector3 d = v.normalized;
        BallFlightState state = new BallFlightState();
        state.position = new Vector3(0f, OriginHeight, 0f);
        state.velocity = v;
        state.spin = KnockMath.SpinVector(d, Vector3.up, Mid(preset, KnockMath.SpinRate), Mid(preset, KnockMath.SpinRoll));
        apex[0] = OriginHeight;
        heightAt[0] = -1f;
        for (int i = 0; i < 1000; i++)
        {
            BallFlightState next = BallFlightModel.AdvanceDecayingSpin(state, state.spin, Gravity, 0.00622f, 0.00055f, Step, Step, 5f);
            if (next.position.y > apex[0]) apex[0] = next.position.y;
            float h = new Vector2(next.position.x, next.position.z).magnitude;
            if (heightAt[0] < 0f && h >= range) heightAt[0] = next.position.y;
            if (next.position.y <= Radius) return next.position;
            state = next;
        }
        return state.position;
    }

    // Degrees between two horizontal directions (Vector2.Angle is not modelled by the runner).
    private static float DirectionError(Vector2 a, Vector2 b)
    {
        float d = (Mathf.Atan2(a.x, a.y) - Mathf.Atan2(b.x, b.y)) * Mathf.Rad2Deg;
        while (d > 180f) d -= 360f;
        while (d < -180f) d += 360f;
        return Mathf.Abs(d);
    }

    [TsukimiTest]
    public void AllTwentySevenPresetsArePresentAndLoadable()
    {
        Assert.IsTrue(IsComplete());
        float[] values = new float[10];
        for (int p = 0; p < PositionCount; p++)
            for (int t = 0; t < TypeCount; t++)
            {
                int preset = KnockMath.PresetIndex(p, t);
                Assert.IsTrue(Read(preset, values), "preset " + preset);
                Assert.AreEqual(speedMinKmh[preset], values[0]);
                Assert.AreEqual(angleMin[preset], values[1]);
                Assert.AreEqual(directionMin[preset], values[2]);
                Assert.AreEqual(spinMinRpm[preset], values[3]);
                Assert.AreEqual(rollMin[preset], values[4]);
                Assert.AreEqual(speedMaxKmh[preset], values[5]);
                Assert.AreEqual(angleMax[preset], values[6]);
                Assert.AreEqual(directionMax[preset], values[7]);
                Assert.AreEqual(spinMaxRpm[preset], values[8]);
                Assert.AreEqual(rollMax[preset], values[9]);
            }
        Assert.IsFalse(Read(-1, values));
        Assert.IsFalse(Read(PresetCount, values));
        Assert.IsFalse(Read(0, new float[3]));
    }

    [TsukimiTest]
    public void EveryPresetIsInsideTheDefaultRanges()
    {
        for (int i = 0; i < PresetCount; i++)
        {
            Assert.IsTrue(speedMinKmh[i] >= 20f && speedMaxKmh[i] <= 200f && speedMinKmh[i] <= speedMaxKmh[i], "speed " + i);
            Assert.IsTrue(angleMin[i] >= -10f && angleMax[i] <= 85f && angleMin[i] <= angleMax[i], "angle " + i);
            Assert.IsTrue(directionMin[i] >= -180f && directionMax[i] <= 180f && directionMin[i] <= directionMax[i], "direction " + i);
            Assert.IsTrue(spinMinRpm[i] >= 0f && spinMaxRpm[i] <= 3500f && spinMinRpm[i] <= spinMaxRpm[i], "spin " + i);
            Assert.IsTrue(rollMin[i] >= -180f && rollMin[i] <= 180f && rollMax[i] >= -180f && rollMax[i] <= 180f, "roll " + i);
            Assert.IsTrue(KnockMath.RangeSpan(KnockMath.SpinRoll, rollMin[i], rollMax[i]) <= 30f, "a narrow roll range " + i);
        }
    }

    [TsukimiTest]
    public void FlyLinerAndGrounderAreOrderedByLaunchAngleAndSpin()
    {
        for (int p = 0; p < PositionCount; p++)
        {
            int fly = KnockMath.PresetIndex(p, Fly), liner = KnockMath.PresetIndex(p, Liner), grounder = KnockMath.PresetIndex(p, Grounder);
            Assert.IsTrue(Mid(fly, KnockMath.LaunchAngle) > Mid(liner, KnockMath.LaunchAngle) &&
                Mid(liner, KnockMath.LaunchAngle) > Mid(grounder, KnockMath.LaunchAngle), KnockMath.PositionName(p) + " angles");
            Assert.IsTrue(Mathf.Abs(Mid(fly, KnockMath.SpinRoll)) < 45f, KnockMath.PositionName(p) + " fly has backspin");
            Assert.IsTrue(Mathf.Abs(Mid(grounder, KnockMath.SpinRoll)) > 135f, KnockMath.PositionName(p) + " grounder has topspin");
        }
        Assert.IsTrue(Mid(KnockMath.PresetIndex(Center, Fly), KnockMath.Speed) > Mid(KnockMath.PresetIndex(Second, Fly), KnockMath.Speed),
            "outfield flies are hit harder than infield pop-ups");
    }

    [TsukimiTest]
    public void FliesLandAtTheirPosition()
    {
        float[] apex = new float[1], at = new float[1];
        for (int p = 0; p < PositionCount; p++)
        {
            Vector2 target = KnockMath.PresetTarget(p, Fly);
            Vector3 land = FlyPreset(KnockMath.PresetIndex(p, Fly), target.magnitude, apex, at);
            float miss = (new Vector2(land.x, land.z) - target).magnitude;
            Assert.IsTrue(miss <= 4f, KnockMath.PositionName(p) + " fly lands " + miss + " m from the target");
            Assert.IsTrue(apex[0] >= 8f, KnockMath.PositionName(p) + " fly goes up: " + apex[0]);
        }
    }

    [TsukimiTest]
    public void LinersStayLowTowardTheirPosition()
    {
        float[] apex = new float[1], at = new float[1];
        for (int p = 0; p < PositionCount; p++)
        {
            Vector2 target = KnockMath.PresetTarget(p, Liner);
            Vector3 land = FlyPreset(KnockMath.PresetIndex(p, Liner), target.magnitude, apex, at);
            Assert.IsTrue(apex[0] <= 6f, KnockMath.PositionName(p) + " liner apex " + apex[0]);
            Vector2 first = new Vector2(land.x, land.z);
            Assert.IsTrue(DirectionError(first, target) < 3f, KnockMath.PositionName(p) + " liner direction");
            if (p >= Left)
                Assert.IsTrue((first - target).magnitude <= 8f, KnockMath.PositionName(p) + " liner first bounce near the fielder");
            else
                Assert.IsTrue(at[0] >= 0.3f && at[0] <= 3f, KnockMath.PositionName(p) + " liner reaches the fielder at " + at[0] + " m");
        }
    }

    [TsukimiTest]
    public void GroundersTouchDownEarlyTowardTheirPosition()
    {
        float[] apex = new float[1], at = new float[1];
        for (int p = 0; p < PositionCount; p++)
        {
            Vector2 target = KnockMath.PresetTarget(p, Grounder);
            Vector3 land = FlyPreset(KnockMath.PresetIndex(p, Grounder), target.magnitude, apex, at);
            Vector2 first = new Vector2(land.x, land.z);
            Assert.IsTrue(apex[0] <= 2.5f, KnockMath.PositionName(p) + " grounder apex " + apex[0]);
            Assert.IsTrue(first.magnitude <= Mathf.Max(3f, target.magnitude * 0.4f), KnockMath.PositionName(p) + " grounder first contact " + first.magnitude);
            Assert.IsTrue(DirectionError(first, target) < 3f, KnockMath.PositionName(p) + " grounder direction");
        }
    }
}
