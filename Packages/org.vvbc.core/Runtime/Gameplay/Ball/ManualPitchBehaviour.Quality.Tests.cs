using Tsukimi;
using UnityEngine;

// Tests of ManualPitchQuality (arm slot, ideal palm, pose quality, failure blend, Knuckle wake)
// and of the calculator's 4-Seam axis, speed multiplier and left-hand mirror.
public partial class ManualPitchBehaviour
{
    private const float QualityRpm4 = 2500f;

    private static PitchBuild QualityTypeBuild(int type)
    {
        PitchBuild build = new PitchBuild();
        build.pitchTypeId = type;
        build.parameterA = PitchBuild.DefaultParameter;
        build.parameterB = PitchBuild.DefaultParameter;
        build.parameterC = PitchBuild.DefaultParameter;
        return build;
    }

    private static PitchProperties QualityIdeal(int type, bool left)
    {
        PitchProperties p = ManualPitchQuality.IdealProperties(QualityTypeBuild(type), QualityRpm4, left);
        if (p.wakeLocal.mode == BallAerodynamics.WakeRotating) p.wakeLocal.initialPhase = 0.9f;
        return p;
    }

    private static PitchProperties QualityFailure(bool left)
    {
        return ManualPitchQuality.FailureProperties(QualityRpm4, 0.7f, left);
    }

    private static Vector3 QualitySpin(PitchProperties p)
    {
        return PitchPropertiesCalculator.LocalSpin(p);
    }

    // Pitch-local acceleration (Magnus + SSW, no gravity or drag) on a forward flight at time t.
    private static Vector3 QualityForce(PitchProperties p, float t)
    {
        Vector3 v = Vector3.forward * 38f;
        Vector3 w = QualitySpin(p);
        return BallAerodynamics.Acceleration(v, w, 0f, 0.00063f, BallAerodynamics.PrepareWake(p.wakeLocal, w), t);
    }

    private static Vector3 QualityMirror(Vector3 v) { return new Vector3(-v.x, v.y, v.z); }

    // ---- Calculator ----

    [TsukimiTest]
    public void TheCalculatorsFourSeamAxisIsTheManualOne()
    {
        PitchProperties p = PitchPropertiesCalculator.Calculate(QualityTypeBuild(PitchType.FourSeam), 120f / 3.6f, 2500f);
        Assert.IsTrue(Vector3.Distance(p.spinAxisLocal, new Vector3(-0.8660254f, 0.5f, 0f)) < 0.000001f, "right-hander " + p.spinAxisLocal);
        Assert.IsTrue(Vector3.Distance(p.spinAxisLocal, ManualPitchMath.FixedFourSeamAxis(false)) < 0.000001f);
        PitchProperties left = PitchPropertiesCalculator.MirrorForLeftHand(p);
        Assert.IsTrue(Vector3.Distance(left.spinAxisLocal, new Vector3(-0.8660254f, -0.5f, 0f)) < 0.000001f, "left-hander " + left.spinAxisLocal);
        Assert.IsTrue(Vector3.Distance(left.spinAxisLocal, ManualPitchMath.FixedFourSeamAxis(true)) < 0.000001f);
    }

    [TsukimiTest]
    public void TheSpeedMultiplierIsTheTypesShareOfTheBase()
    {
        float[] expected = { 1f, 0.97f, 0.95f, 0.945f, 0.855f, 0.84f, 0.735f, 0.89f, 0.805f, 0.65f };
        for (int type = 0; type < PitchType.Count; type++)
        {
            float m = PitchPropertiesCalculator.SpeedMultiplier(QualityTypeBuild(type));
            Assert.IsTrue(Mathf.Abs(m - expected[type]) < 0.0005f, PitchType.Name(type) + " x" + m);
            // Independent of any base inside the range: base x multiplier exactly.
            float at100 = PitchPropertiesCalculator.Calculate(QualityTypeBuild(type), 100f / 3.6f, 2500f).speedMps;
            Assert.IsTrue(Mathf.Abs(at100 - 100f / 3.6f * m) < 0.001f, PitchType.Name(type) + " at 100 km/h");
        }
    }

    // QualitySpin is an axial vector, a wake direction an ordinary one: the left-hander's flight is the
    // mirror image of the right-hander's at every moment, Knuckle included.
    [TsukimiTest]
    public void ALeftHandersFlightIsTheMirrorImageForEveryType()
    {
        for (int type = 0; type < PitchType.Count; type++)
        {
            PitchProperties right = QualityIdeal(type, false);
            PitchProperties left = PitchPropertiesCalculator.MirrorForLeftHand(right);
            float[] times = { 0f, 0.1f, 0.25f, 0.4f };
            for (int i = 0; i < times.Length; i++)
            {
                Vector3 r = QualityForce(right, times[i]);
                Vector3 l = QualityForce(left, times[i]);
                Assert.IsTrue(Vector3.Distance(QualityMirror(r), l) < 0.0005f, PitchType.Name(type) + " t=" + times[i] + ": " + r + " vs " + l);
            }
            Assert.AreEqual(right.speedMps, left.speedMps);
            Assert.AreEqual(right.spinRpm, left.spinRpm);
        }
    }

    [TsukimiTest]
    public void TheIdealWakeOfEveryTypeIsSharedWithTheCalculator()
    {
        PitchProperties four = QualityIdeal(PitchType.FourSeam, false);
        Assert.AreEqual(QualityRpm4, four.spinRpm);
        Assert.AreEqual(BallAerodynamics.WakeFixed, four.wakeLocal.mode);
        Assert.AreEqual(four.wakeLocal.direction, QualityMirror(QualityIdeal(PitchType.FourSeam, true).wakeLocal.direction));
        for (int type = 0; type < PitchType.Count; type++)
        {
            PitchProperties calc = PitchPropertiesCalculator.Calculate(QualityTypeBuild(type), PitchPropertiesCalculator.DefaultBaseSpeedMps, QualityRpm4);
            PitchProperties ideal = ManualPitchQuality.IdealProperties(QualityTypeBuild(type), QualityRpm4, false);
            Assert.AreEqual(calc.spinRpm, ideal.spinRpm, PitchType.Name(type));
            Assert.AreEqual(calc.spinAxisLocal, ideal.spinAxisLocal, PitchType.Name(type));
            Assert.AreEqual(calc.wakeLocal.mode, ideal.wakeLocal.mode, PitchType.Name(type));
            Assert.AreEqual(calc.wakeLocal.coefficient, ideal.wakeLocal.coefficient, PitchType.Name(type));
            Assert.AreEqual(calc.wakeLocal.direction, ideal.wakeLocal.direction, PitchType.Name(type));
        }
    }

    // ---- Arm slot and ideal palm ----

    [TsukimiTest]
    public void TheArmSlotIsMeasuredFromStraightUp()
    {
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.SlotAngle(new Vector3(0f, 0.5f, 0.3f))) < 0.001f, "overhead");
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.SlotAngle(new Vector3(0.5f, 0f, 0.3f)) - 90f) < 0.001f, "beside");
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.SlotAngle(new Vector3(0.5f, -0.5f, 0.3f)) - 135f) < 0.001f, "below");
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.SlotAngle(new Vector3(0.3f, 0.3f, 0f)) - 45f) < 0.001f);
        Assert.AreEqual(ManualPitchQuality.SlotAngle(new Vector3(0.3f, 0.2f, 0.4f)), ManualPitchQuality.SlotAngle(new Vector3(-0.3f, 0.2f, -0.9f)),
            "the side and the depth do not matter");
        Assert.AreEqual(0f, ManualPitchQuality.SlotAngle(Vector3.zero));
        Assert.AreEqual(0f, ManualPitchQuality.SlotAngle(new Vector3(float.NaN, 0f, 0f)));
    }

    // The slot axis is the calibrated release seen from behind: its right and up, the depth
    // dropped; straight up when there is none. Always perpendicular to the plate direction.
    [TsukimiTest]
    public void TheSlotAxisIsTheReleaseSeenFromBehind()
    {
        Vector3 overhand = ManualPitchQuality.SlotAxis(new Vector3(0.25f, 0.45f, 0.3f));
        Assert.IsTrue(Vector3.Distance(overhand, new Vector3(0.25f, 0.45f, 0f).normalized) < 0.00001f, "overhand " + overhand);
        Assert.IsTrue(Vector3.Distance(ManualPitchQuality.SlotAxis(new Vector3(0.6f, 0f, 0.2f)), Vector3.right) < 0.00001f, "sidearm");
        Assert.IsTrue(Vector3.Distance(ManualPitchQuality.SlotAxis(new Vector3(-0.6f, 0f, 0.2f)), Vector3.left) < 0.00001f, "a left-hander's sidearm");
        Assert.IsTrue(ManualPitchQuality.SlotAxis(new Vector3(0.4f, -0.4f, 0.1f)).y < 0f, "underhand: below the chest");
        Assert.AreEqual(ManualPitchQuality.SlotAxis(new Vector3(0.3f, 0.2f, 0.4f)), ManualPitchQuality.SlotAxis(new Vector3(0.3f, 0.2f, -0.9f)),
            "the depth does not matter");
        Assert.IsTrue(ManualPitchQuality.SlotAxis(new Vector3(0.3f, 0.6f, 0.9f)) != ManualPitchQuality.SlotAxis(new Vector3(0.3f, 0.2f, 0.9f)),
            "the height does");
        Assert.AreEqual(0f, ManualPitchQuality.SlotAxis(new Vector3(0.3f, 0.2f, 0.4f)).z);
        Assert.AreEqual(Vector3.up, ManualPitchQuality.SlotAxis(new Vector3(0f, 0f, 0.5f)), "a release straight ahead of the chest");
        Assert.AreEqual(Vector3.up, ManualPitchQuality.SlotAxis(Vector3.zero));
        Assert.AreEqual(Vector3.up, ManualPitchQuality.SlotAxis(new Vector3(float.NaN, 0f, 0f)));
    }

    // Pronation (the palm toward the arm side) is positive for both hands; the palm at a twist
    // and the twist of a palm are each other's inverse about every slot axis.
    [TsukimiTest]
    public void PronationIsPositiveAndTheTwistRoundTrips()
    {
        Vector3 up = Vector3.up;
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.Twist(up, Vector3.forward, Vector3.right, false) - 90f) < 0.001f,
            "a right-hander's palm to the arm side is pronation");
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.Twist(up, Vector3.forward, Vector3.left, false) + 90f) < 0.001f, "glove side: supination");
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.Twist(up, Vector3.forward, Vector3.left, true) - 90f) < 0.001f,
            "a left-hander's arm side is pronation too");
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.Twist(up, Vector3.forward, new Vector3(0.3f, 0.5f, 1f), false) - 16.7f) < 0.1f,
            "the tilt along the axis is removed");
        Vector3[] slots = { new Vector3(0f, 1f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0.6f, -0.6f, 0.2f), new Vector3(-0.2f, 0.9f, -0.3f) };
        bool[] hands = { false, true };
        for (int f = 0; f < slots.Length; f++)
            for (int h = 0; h < hands.Length; h++)
                for (int t = -170; t <= 170; t += 34)
                {
                    Vector3 axis = ManualPitchQuality.SlotAxis(slots[f]);
                    Vector3 palm = ManualPitchQuality.PalmAtTwist(axis, Vector3.forward, t, hands[h]);
                    Assert.IsTrue(Mathf.Abs(Vector3.Dot(palm, axis)) < 0.0001f && Mathf.Abs(palm.magnitude - 1f) < 0.0001f);
                    Assert.IsTrue(Mathf.Abs(ManualPitchQuality.Twist(axis, Vector3.forward, palm, hands[h]) - t) < 0.01f, "slot " + f + " twist " + t);
                }
        Assert.IsTrue(float.IsNaN(ManualPitchQuality.Twist(up, Vector3.zero, Vector3.right, false)), "no reference");
        Assert.IsTrue(float.IsNaN(ManualPitchQuality.Twist(up, Vector3.forward, up, false)), "a palm along the axis");
    }

    // The same twist turns with the slot axis (a supinated palm faces the glove side overhand and
    // up sidearm), and a left-hander's mirror image reads the same twist.
    [TsukimiTest]
    public void TheTwistTurnsWithTheSlotAndMirrorsForALeftHander()
    {
        // A supinated Slider palm (45 deg toward the glove side) overhand and sidearm.
        Vector3 overhand = new Vector3(-0.7071068f, 0f, 0.7071068f);
        Vector3 sidearm = new Vector3(0f, 0.7071068f, 0.7071068f);
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.Twist(Vector3.up, Vector3.forward, overhand, false) + 45f) < 0.01f);
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.Twist(Vector3.right, Vector3.forward, sidearm, false) + 45f) < 0.01f,
            "sidearm: the same -45 though the palm faces up, not to the glove side");
        Vector3 axis = ManualPitchQuality.SlotAxis(new Vector3(0.5f, 0.8f, -0.2f));
        Vector3 palm = ManualPitchQuality.PalmAtTwist(axis, Vector3.forward, -30f, false);
        Vector3 mirroredAxis = ManualPitchQuality.SlotAxis(new Vector3(-0.5f, 0.8f, -0.2f));
        Vector3 mirroredPalm = new Vector3(-palm.x, palm.y, palm.z);
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.Twist(mirroredAxis, Vector3.forward, mirroredPalm, true) + 30f) < 0.01f,
            "the mirror image reads the same twist");
    }

    [TsukimiTest]
    public void TheTwistErrorWrapsAround()
    {
        Assert.AreEqual(25f, ManualPitchQuality.TwistError(-20f, -45f));
        Assert.AreEqual(25f, ManualPitchQuality.TwistError(-70f, -45f));
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.TwistError(170f, -170f) - 20f) < 0.001f, "across 180");
        Assert.AreEqual(180f, ManualPitchQuality.TwistError(0f, 180f));
        Assert.AreEqual(180f, ManualPitchQuality.TwistError(float.NaN, 0f));
    }

    // ---- Band about the ideal half circle ----

    // The error is the palm's angle off the ideal half circle's plane, so a palm the same angle
    // off reads the same at every snap (a band of constant width, not a lune closing at the
    // poles): a palm 60 deg of twist off at snap 70 is only 17 deg off. The arc goes on past
    // straight down to the palm facing away from the plate (about 270 deg). Pronation positive for
    // both hands; behind the ideal palm and tipped up always 90 or more; the palm on the arc reads 0.
    [TsukimiTest]
    public void TheErrorIsTheSameWidthAtEverySnap()
    {
        Vector3[] axes = { Vector3.up, ManualPitchQuality.SlotAxis(new Vector3(0.6f, 0.4f, 0f)) };
        bool[] hands = { false, true };
        // Arc parameters: past -90 the arc goes on below, to the palm facing away from the plate.
        float[] snaps = { -175f, -130f, -100f, -70f, -40f, 0f, 30f, 70f };
        float[] offsets = { -40f, -10f, 0f, 25f, 45f };
        for (int a = 0; a < axes.Length; a++)
            for (int h = 0; h < hands.Length; h++)
            {
                Vector3 ideal = ManualPitchQuality.PalmAtTwist(axes[a], Vector3.forward, -45f, hands[h]);
                for (int s = 0; s < snaps.Length; s++)
                    for (int o = 0; o < offsets.Length; o++)
                    {
                        Vector3 palm = ManualPitchQuality.BandPalm(axes[a], -45f, offsets[o], snaps[s], hands[h]);
                        string name = "axis " + a + " hand " + h + " arc " + snaps[s] + " offset " + offsets[o];
                        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.BandError(axes[a], ideal, palm, hands[h]) - offsets[o]) < 0.01f, name);
                    }
                Assert.IsTrue(Mathf.Abs(ManualPitchQuality.BandError(axes[a], ideal, ideal, hands[h])) < 0.001f, "on the ideal");
            }
        // A palm 60 deg of twist off at snap 70: about 17 deg off the band's centre.
        Vector3 twisted = ManualPitchQuality.PalmAtTwist(Vector3.up, Vector3.forward, 15f, false);
        Vector3 tipped = twisted * Mathf.Cos(70f * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(70f * Mathf.Deg2Rad);
        Vector3 idealPalm = ManualPitchQuality.PalmAtTwist(Vector3.up, Vector3.forward, -45f, false);
        float error = ManualPitchQuality.BandError(Vector3.up, idealPalm, tipped, false);
        Assert.IsTrue(Mathf.Abs(error - 17.2f) < 0.1f, "pronation side, narrow at snap 70: " + error);
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.Snap(Vector3.up, tipped) - 70f) < 0.01f);
        // Behind the ideal palm (turned away) and tipped up: never within 90.
        Vector3 behind = ManualPitchQuality.PalmAtTwist(Vector3.up, Vector3.forward, 120f, false);
        Vector3 behindUp = behind * Mathf.Cos(30f * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(30f * Mathf.Deg2Rad);
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.BandError(Vector3.up, idealPalm, behindUp, false)) >= 90f, "behind, tipped up");
        Vector3 awayUp = -idealPalm * Mathf.Cos(10f * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(10f * Mathf.Deg2Rad);
        Assert.IsTrue(Mathf.Abs(Mathf.Abs(ManualPitchQuality.BandError(Vector3.up, idealPalm, awayUp, false)) - 180f) < 0.01f, "opposite, tipped up");
        // Behind and tipped down (the wrist snapped down past straight down): on the arc's plane,
        // so the same band. The palm facing straight away from the plate is the arc's end.
        Vector3 behindDown = behind * Mathf.Cos(30f * Mathf.Deg2Rad) - Vector3.up * Mathf.Sin(30f * Mathf.Deg2Rad);
        // 165 deg of twist from the ideal is 15 off the arc's plane, tipped 30 down: asin(sin 15 cos 30).
        float behindExpected = Mathf.Asin(Mathf.Sin(15f * Mathf.Deg2Rad) * Mathf.Cos(30f * Mathf.Deg2Rad)) * Mathf.Rad2Deg;
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.BandError(Vector3.up, idealPalm, behindDown, false) - behindExpected) < 0.01f,
            "behind, tipped down: pronation side, " + ManualPitchQuality.BandError(Vector3.up, idealPalm, behindDown, false));
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.BandError(Vector3.up, idealPalm, -idealPalm, false)) < 0.01f, "facing away: the arc's end");
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.BandError(Vector3.up, idealPalm, Vector3.down, false)) < 0.001f, "straight down: on the arc");
        // The palm turned to the arm side reads pronation (+) on either hand.
        Vector3 armSide = ManualPitchQuality.PalmAtTwist(Vector3.up, Vector3.forward, -25f, false);
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.BandError(Vector3.up, idealPalm, armSide, false) - 20f) < 0.01f, "right pronation");
        Vector3 leftIdeal = ManualPitchQuality.PalmAtTwist(Vector3.up, Vector3.forward, -45f, true);
        Vector3 leftArmSide = ManualPitchQuality.PalmAtTwist(Vector3.up, Vector3.forward, -25f, true);
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.BandError(Vector3.up, leftIdeal, leftArmSide, true) - 20f) < 0.01f, "left pronation");
        Assert.IsTrue(float.IsNaN(ManualPitchQuality.BandError(Vector3.up, idealPalm, Vector3.zero, false)));
        Assert.IsTrue(float.IsNaN(ManualPitchQuality.Snap(Vector3.up, Vector3.zero)));
    }

    // A band edge is cut where its palms reach the snap limit: the half circle at the limit
    // itself, an edge further out later (its palms tip less), and none when the limit is 90.
    [TsukimiTest]
    public void ABandEdgeIsCutAtTheSnapLimit()
    {
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.BandArcLimit(0f, 50f) - 50f) < 0.001f);
        float edge = ManualPitchQuality.BandArcLimit(35f, 50f);
        Assert.IsTrue(edge > 50f && edge < 90f, "an edge goes further: " + edge);
        Vector3 end = ManualPitchQuality.BandPalm(Vector3.up, -45f, 35f, edge, false);
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.Snap(Vector3.up, end) - 50f) < 0.01f, "its end tips by the limit");
        Assert.AreEqual(90f, ManualPitchQuality.BandArcLimit(45f, 90f));
        Assert.AreEqual(90f, ManualPitchQuality.BandArcLimit(60f, 50f), "an edge whose palms never reach the limit");
        // Below there is no cut: the arc ends at the palm facing away from the plate.
        Vector3 ideal = ManualPitchQuality.PalmAtTwist(Vector3.up, Vector3.forward, -45f, false);
        Assert.AreEqual(-180f, ManualPitchQuality.LowerArcDegrees);
        Assert.IsTrue(Vector3.Distance(ManualPitchQuality.BandPalm(Vector3.up, -45f, 0f, -180f, false), -ideal) < 0.0001f, "the lower end");
        Assert.IsTrue(Vector3.Distance(ManualPitchQuality.BandPalm(Vector3.up, -45f, 0f, -250f, false), -ideal) < 0.0001f, "clamped to the lower end");
        Assert.IsTrue(Vector3.Distance(ManualPitchQuality.BandPalm(Vector3.up, -45f, 0f, -90f, false), Vector3.down) < 0.0001f, "straight down on the way");
    }

    // ---- Pose and final quality ----

    [TsukimiTest]
    public void PoseQualityIsASmoothstepBetweenTheGoodAndBadAngles()
    {
        Assert.AreEqual(1f, ManualPitchQuality.PoseQuality(false, 170f, 25f, 60f), "not evaluated");
        Assert.AreEqual(1f, ManualPitchQuality.PoseQuality(true, 0f, 25f, 60f));
        Assert.AreEqual(1f, ManualPitchQuality.PoseQuality(true, 25f, 25f, 60f), "at the good angle");
        Assert.AreEqual(0f, ManualPitchQuality.PoseQuality(true, 60f, 25f, 60f), "at the bad angle");
        Assert.AreEqual(0f, ManualPitchQuality.PoseQuality(true, 120f, 25f, 60f));
        Assert.IsTrue(Mathf.Abs(ManualPitchQuality.PoseQuality(true, 42.5f, 25f, 60f) - 0.5f) < 0.0001f, "half way");
        float previous = 1f;
        for (float a = 25f; a <= 60f; a += 1f)
        {
            float q = ManualPitchQuality.PoseQuality(true, a, 25f, 60f);
            Assert.IsTrue(q <= previous + 0.000001f && previous - q < 0.05f, "monotone and continuous at " + a);
            previous = q;
        }
        // Not linear: slow near both ends.
        Assert.IsTrue(1f - ManualPitchQuality.PoseQuality(true, 28.5f, 25f, 60f) < 0.05f, "smooth start");
        // Bad not above good: a step at the good angle.
        Assert.AreEqual(1f, ManualPitchQuality.PoseQuality(true, 30f, 30f, 20f));
        Assert.AreEqual(0f, ManualPitchQuality.PoseQuality(true, 30.1f, 30f, 20f));
        Assert.AreEqual(0f, ManualPitchQuality.PoseQuality(true, float.NaN, 25f, 60f), "unknown palm");
        float unknown = ManualPitchQuality.PoseQuality(true, 10f, float.NaN, float.NaN);
        Assert.IsTrue(unknown == 0f || unknown == 1f, "NaN angles give a plain step, never NaN");
    }

    [TsukimiTest]
    public void TheTimingCapLimitsTheQualityOutsideTheIdealTimingOnly()
    {
        Assert.AreEqual(0.8f, ManualPitchQuality.FinalQuality(0.8f, true, 0.6f));
        Assert.AreEqual(0.6f, ManualPitchQuality.FinalQuality(0.8f, false, 0.6f));
        Assert.AreEqual(0.6f, ManualPitchQuality.FinalQuality(1f, false, 0.6f), "a perfect early release is capped");
        Assert.AreEqual(0.3f, ManualPitchQuality.FinalQuality(0.3f, false, 0.6f));
        Assert.AreEqual(0f, ManualPitchQuality.FinalQuality(1f, false, float.NaN));
        Assert.AreEqual(1f, ManualPitchQuality.FinalQuality(2f, true, 0.6f));
        Assert.IsTrue(ReleasePlateMath.QualityTimingIdeal(ReleasePlateMath.TimingIdeal));
        Assert.IsTrue(ReleasePlateMath.QualityTimingIdeal(ReleasePlateMath.TimingAuto), "the auto release is ideal for quality");
        Assert.IsFalse(ReleasePlateMath.QualityTimingIdeal(ReleasePlateMath.TimingEarly));
        Assert.IsFalse(ReleasePlateMath.QualityTimingIdeal(ReleasePlateMath.TimingLate));
        Assert.IsFalse(ReleasePlateMath.QualityTimingIdeal(ReleasePlateMath.TimingNone));
    }

    // ---- QualityFailure blend ----

    [TsukimiTest]
    public void EveryTypeGoesFromItsIdealToTheCommonFailureMode()
    {
        bool[] hands = { false, true };
        for (int h = 0; h < hands.Length; h++)
        {
            PitchProperties failure = QualityFailure(hands[h]);
            Assert.IsTrue(Mathf.Abs(failure.spinRpm - 1750f) < 0.01f, "70% of the 4-Seam rpm");
            Assert.IsTrue(Vector3.Distance(failure.spinAxisLocal, ManualPitchMath.FixedFourSeamAxis(hands[h])) < 0.000001f);
            Assert.AreEqual(BallAerodynamics.WakeFixed, failure.wakeLocal.mode);
            Assert.AreEqual(PitchPropertiesCalculator.FourSeamWake().coefficient, failure.wakeLocal.coefficient);
            for (int type = 0; type < PitchType.Count; type++)
            {
                PitchProperties ideal = QualityIdeal(type, hands[h]);
                PitchProperties best = ManualPitchQuality.Blend(ideal, failure, 1f);
                PitchProperties worst = ManualPitchQuality.Blend(ideal, failure, 0f);
                string name = PitchType.Name(type) + (hands[h] ? " L" : " R");
                Assert.IsTrue(Vector3.Distance(QualityForce(best, 0.2f), QualityForce(ideal, 0.2f)) < 0.00001f, name + ": quality 1 is the ideal");
                Assert.IsTrue(Vector3.Distance(QualityForce(worst, 0.2f), QualityForce(failure, 0.2f)) < 0.00001f, name + ": quality 0 is the failure");
                Assert.IsTrue(Mathf.Abs(worst.spinRpm - 1750f) < 0.01f, name + " rpm");
                Assert.IsTrue(Vector3.Distance(worst.spinAxisLocal, failure.spinAxisLocal) < 0.00001f, name + " axis");
                Assert.AreEqual(ideal.speedMps, worst.speedMps, name + ": the speed never changes");
                Assert.AreEqual(ideal.speedMps, ManualPitchQuality.Blend(ideal, failure, 0.4f).speedMps);
            }
        }
    }

    // Small quality steps make small force steps, through the whole range, for every type; the
    // axis stays unit and the rpm is interpolated on its own (never cancelled by the axes).
    [TsukimiTest(maxSteps: 20000000)]
    public void TheBlendIsContinuousForEveryTypeKnuckleIncluded()
    {
        PitchProperties failure = QualityFailure(false);
        for (int type = 0; type < PitchType.Count; type++)
        {
            PitchProperties ideal = QualityIdeal(type, false);
            Vector3 previous = QualityForce(ManualPitchQuality.Blend(ideal, failure, 0f), 0.3f);
            float previousRpm = failure.spinRpm;
            for (int i = 1; i <= 50; i++)
            {
                float q = i / 50f;
                PitchProperties p = ManualPitchQuality.Blend(ideal, failure, q);
                Vector3 force = QualityForce(p, 0.3f);
                string name = PitchType.Name(type) + " q=" + q;
                Assert.IsTrue(ManualPitchMath.FiniteVector(force), name);
                Assert.IsTrue(Mathf.Abs(p.spinAxisLocal.magnitude - 1f) < 0.0001f, name + " unit axis");
                Assert.IsTrue((force - previous).magnitude < 1.2f, name + " step " + (force - previous).magnitude);
                float expected = failure.spinRpm + (ideal.spinRpm - failure.spinRpm) * q;
                Assert.IsTrue(Mathf.Abs(p.spinRpm - expected) < 0.01f, name + " rpm");
                previous = force;
                previousRpm = p.spinRpm;
            }
        }
    }

    // The Knuckle's Rotating wake narrows its cone toward the failure's Fixed wake: at a quality
    // just above 0 its force is the Fixed one, and its flutter vanishes continuously.
    [TsukimiTest]
    public void TheKnuckleWakeTurnsIntoTheFourSeamWakeWithoutAJump()
    {
        PitchProperties ideal = QualityIdeal(PitchType.Knuckle, false);
        PitchProperties failure = QualityFailure(false);
        Assert.AreEqual(BallAerodynamics.WakeRotating, ideal.wakeLocal.mode);
        WakeProfile near = ManualPitchQuality.BlendWake(ideal.wakeLocal, failure.wakeLocal, 0.0001f);
        Assert.AreEqual(BallAerodynamics.WakeRotating, near.mode);
        Assert.IsTrue(near.coneAngle < 0.0001f);
        Vector3 v = Vector3.forward * 38f;
        float[] times = { 0f, 0.2f, 0.45f };
        for (int i = 0; i < times.Length; i++)
        {
            Vector3 a = BallAerodynamics.WakeAcceleration(BallAerodynamics.PrepareWake(near, Vector3.forward * 3f), v, times[i]);
            Vector3 b = BallAerodynamics.WakeAcceleration(BallAerodynamics.PrepareWake(failure.wakeLocal, Vector3.forward * 3f), v, times[i]);
            Assert.IsTrue(Vector3.Distance(a, b) < 0.001f, "the same force as the Fixed wake at t=" + times[i]);
        }
        // The turning part of the force (coefficient x sin(cone)) grows with the quality from 0.
        float previous = 0f;
        for (int i = 1; i <= 10; i++)
        {
            WakeProfile w = ManualPitchQuality.BlendWake(ideal.wakeLocal, failure.wakeLocal, i / 10f);
            Assert.IsTrue(Mathf.Abs(w.coneAngle - ideal.wakeLocal.coneAngle * i / 10f) < 0.00001f, "cone at " + i);
            float flutter = w.coefficient * Mathf.Sin(w.coneAngle);
            Assert.IsTrue(flutter > previous, "the flutter grows with the quality at " + i);
            previous = flutter;
        }
        Assert.IsTrue(Mathf.Abs(previous - ideal.wakeLocal.coefficient * Mathf.Sin(ideal.wakeLocal.coneAngle)) < 0.000001f, "the ideal Knuckle");
        Assert.AreEqual(ideal.wakeLocal.initialPhase, ManualPitchQuality.BlendWake(ideal.wakeLocal, failure.wakeLocal, 0.5f).initialPhase,
            "the phase the pitcher drew is kept");
    }

    [TsukimiTest]
    public void ATypeWithoutSswFadesTheFourSeamSswIn()
    {
        PitchProperties failure = QualityFailure(false);
        PitchProperties slider = QualityIdeal(PitchType.Slider, false);
        Assert.AreEqual(BallAerodynamics.WakeNone, slider.wakeLocal.mode);
        WakeProfile half = ManualPitchQuality.BlendWake(slider.wakeLocal, failure.wakeLocal, 0.5f);
        Assert.AreEqual(BallAerodynamics.WakeFixed, half.mode);
        Assert.IsTrue(Mathf.Abs(half.coefficient - PitchPropertiesCalculator.FourSeamWake().coefficient * 0.5f) < 0.000001f);
        Assert.IsTrue(Vector3.Distance(half.direction, failure.wakeLocal.direction) < 0.00001f);
        WakeProfile none = new WakeProfile();
        Assert.AreEqual(BallAerodynamics.WakeNone, ManualPitchQuality.BlendWake(none, none, 0.5f).mode, "no SSW on either side");
    }

    [TsukimiTest]
    public void TheGreatCircleBlendNeverBreaks()
    {
        Vector3 a = Vector3.right;
        Assert.IsTrue(Vector3.Distance(ManualPitchQuality.SlerpUnit(a, Vector3.up, 0.5f), new Vector3(1f, 1f, 0f).normalized) < 0.00001f);
        Assert.AreEqual(a, ManualPitchQuality.SlerpUnit(a, Vector3.up, 0f));
        Assert.IsTrue(Vector3.Distance(ManualPitchQuality.SlerpUnit(a, Vector3.up, 1f), Vector3.up) < 0.00001f);
        // Opposite: a fixed perpendicular way round, unit, never NaN or zero.
        Vector3 previous = a;
        for (int i = 1; i <= 20; i++)
        {
            Vector3 v = ManualPitchQuality.SlerpUnit(a, -a, i / 20f);
            Assert.IsTrue(ManualPitchMath.FiniteVector(v) && Mathf.Abs(v.magnitude - 1f) < 0.0001f, "opposite " + i);
            Assert.IsTrue(Vector3.Angle(previous, v) < 9.5f, "no jump at " + i);
            previous = v;
        }
        Assert.IsTrue(Vector3.Distance(previous, -a) < 0.0001f);
        Vector3 forward = ManualPitchQuality.SlerpUnit(Vector3.forward, Vector3.back, 0.5f);
        Assert.IsTrue(ManualPitchMath.FiniteVector(forward) && Mathf.Abs(forward.magnitude - 1f) < 0.0001f, "along the fallback axis");
        Assert.AreEqual(Vector3.up, ManualPitchQuality.SlerpUnit(Vector3.zero, Vector3.up, 0.3f));
        Assert.AreEqual(Vector3.up, ManualPitchQuality.SlerpUnit(Vector3.up, new Vector3(float.NaN, 0f, 0f), 0.3f));
    }
}
