using Tsukimi;
using UnityEngine;

// The default presets: all 27 are present and loadable, valid for the knock's ranges, and fly as
// their type to their position's target with the shared flight model (BallFlightModel, Ball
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

    // Flies a preset with the flight model until it first touches the ground. Returns the first
    // contact; apex[0] gets the highest point, and heightAt[0] the height where the ball first
    // reaches the given horizontal range (-1 if it lands before).
    private Vector3 FlyPreset(int preset, float range, float[] apex, float[] heightAt)
    {
        Vector3 v = Velocity(speedKmh[preset], launchAngle[preset], direction[preset]);
        Vector3 d = v.normalized;
        BallFlightState state = new BallFlightState();
        state.position = new Vector3(0f, OriginHeight, 0f);
        state.velocity = v;
        state.spin = KnockMath.SpinVector(d, Vector3.up, spinRpm[preset], spinRoll[preset]);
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
                Assert.AreEqual(speedKmh[preset], values[0]);
                Assert.AreEqual(launchAngle[preset], values[1]);
                Assert.AreEqual(direction[preset], values[2]);
                Assert.AreEqual(spinRpm[preset], values[3]);
                Assert.AreEqual(spinRoll[preset], values[4]);
                Assert.AreEqual(speedWidth[preset], values[5]);
                Assert.AreEqual(angleWidth[preset], values[6]);
                Assert.AreEqual(directionWidth[preset], values[7]);
                Assert.AreEqual(spinWidth[preset], values[8]);
                Assert.AreEqual(rollWidth[preset], values[9]);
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
            Assert.IsTrue(speedKmh[i] >= 20f && speedKmh[i] <= 200f, "speed " + i);
            Assert.IsTrue(launchAngle[i] >= -10f && launchAngle[i] <= 85f, "angle " + i);
            Assert.IsTrue(direction[i] >= -180f && direction[i] <= 180f, "direction " + i);
            Assert.IsTrue(spinRpm[i] >= 0f && spinRpm[i] <= 3500f, "spin " + i);
            Assert.IsTrue(spinRoll[i] >= -180f && spinRoll[i] <= 180f, "roll " + i);
            Assert.IsTrue(speedWidth[i] >= 0f && angleWidth[i] >= 0f && directionWidth[i] >= 0f && spinWidth[i] >= 0f && rollWidth[i] >= 0f, "widths " + i);
        }
    }

    [TsukimiTest]
    public void FlyLinerAndGrounderAreOrderedByLaunchAngleAndSpin()
    {
        for (int p = 0; p < PositionCount; p++)
        {
            int fly = KnockMath.PresetIndex(p, Fly), liner = KnockMath.PresetIndex(p, Liner), grounder = KnockMath.PresetIndex(p, Grounder);
            Assert.IsTrue(launchAngle[fly] > launchAngle[liner] && launchAngle[liner] > launchAngle[grounder], KnockMath.PositionName(p) + " angles");
            Assert.IsTrue(Mathf.Abs(spinRoll[fly]) < 45f, KnockMath.PositionName(p) + " fly has backspin");
            Assert.IsTrue(Mathf.Abs(spinRoll[grounder]) > 135f, KnockMath.PositionName(p) + " grounder has topspin");
        }
        Assert.IsTrue(speedKmh[KnockMath.PresetIndex(Center, Fly)] > speedKmh[KnockMath.PresetIndex(Second, Fly)],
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
