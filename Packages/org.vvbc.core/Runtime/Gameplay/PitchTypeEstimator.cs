using UnityEngine;

// Estimates a pitch's type from its release (docs/development/batting-result-panel.md#pitch-type-estimation).
// The batter's client never receives the type, so the released spin and wake are compared with
// templates made by PitchPropertiesCalculator. Pure: the caller keeps the template table (flat
// arrays, filled once by FillTemplates) and passes it in.
//
// Features of a pitch, in its local frame (PitchSpin: x right, y up, z along the flight):
// the Magnus direction m = (ay, -ax) of the unit spin axis (its length is the active share, so a
// gyro pitch's direction counts for little), the wake w = coefficient * (dx, dy) of a Fixed wake,
// and the spin rate. A Rotating wake is always the Knuckle.
public static class PitchTypeEstimator
{
    public const int Unknown = -1;
    // Templates: every type but the Knuckle, its spin and wake parameters (FeatureParameter) at
    // TemplateSteps even steps from 0 to 1 and the rest at the default (141 builds), and their
    // left-hand mirror images. A parameter that changes only the speed adds nothing to compare.
    public const int TemplateSteps = 7;
    public const int TemplateCapacity = 282;
    public const float DefaultTemplateSpinRpm = 2200f;
    public const float DefaultHandedThreshold = 0.10f;
    public const float DefaultUnknownDistance = 2.0f;
    private const float MagnusScale = 0.25f;
    private const float WakeScale = 0.020f;
    private const float RpmWeight = 0.25f;

    public static string Code(int type)
    {
        switch (type)
        {
            case PitchType.FourSeam: return "4SFB";
            case PitchType.TwoSeam: return "2SFB";
            case PitchType.Sinker: return "SNK";
            case PitchType.Cutter: return "CUT";
            case PitchType.Slider: return "SL";
            case PitchType.Sweeper: return "SWP";
            case PitchType.Curve: return "CB";
            case PitchType.Split: return "SPL";
            case PitchType.Change: return "CH";
            case PitchType.Knuckle: return "KN";
        }
        return "—";
    }

    // The parameters (0 A, 1 B, 2 C) that change a type's spin axis, rate or wake; -1 = none. A
    // switch, so no static array enters the panel's program.
    public static int FeatureParameter(int type, int index)
    {
        switch (type)
        {
            case PitchType.TwoSeam: return index == 0 ? 0 : -1;
            case PitchType.Sinker: return index == 0 ? 0 : (index == 1 ? 1 : -1);
            case PitchType.Cutter: return index == 0 ? 0 : -1;
            case PitchType.Slider: return index == 0 ? 1 : (index == 1 ? 2 : -1);
            case PitchType.Sweeper: return index == 0 ? 0 : -1;
            case PitchType.Curve: return index == 0 ? 0 : -1;
            case PitchType.Split: return index == 0 ? 0 : -1;
            case PitchType.Change: return index == 0 ? 1 : -1;
        }
        return -1;
    }

    // Fills the table (each array at least TemplateCapacity long); returns the number of templates.
    // leftHand[i] marks a mirror image.
    public static int FillTemplates(float[] magnusX, float[] magnusY, float[] wakeX, float[] wakeY, float[] rpm,
        int[] types, bool[] leftHand, float baseSpinRpm)
    {
        int count = 0;
        for (int type = 0; type < PitchType.Count; type++)
        {
            if (type == PitchType.Knuckle) continue;
            int first = FeatureParameter(type, 0), second = FeatureParameter(type, 1);
            int builds = first < 0 ? 1 : (second < 0 ? TemplateSteps : TemplateSteps * TemplateSteps);
            for (int index = 0; index < builds; index++)
            {
                float u = (index % TemplateSteps) / (float)(TemplateSteps - 1);
                float v = (index / TemplateSteps) / (float)(TemplateSteps - 1);
                PitchBuild build = new PitchBuild();
                build.pitchTypeId = type;
                build.parameterA = first == 0 ? u : PitchBuild.DefaultParameter;
                build.parameterB = first == 1 ? u : (second == 1 ? v : PitchBuild.DefaultParameter);
                build.parameterC = second == 2 ? v : PitchBuild.DefaultParameter;
                PitchProperties right = PitchPropertiesCalculator.Calculate(build,
                    PitchPropertiesCalculator.DefaultBaseSpeedMps, baseSpinRpm);
                for (int hand = 0; hand < 2; hand++)
                {
                    if (count >= magnusX.Length) return count;
                    PitchProperties p = hand == 0 ? right : PitchPropertiesCalculator.MirrorForLeftHand(right);
                    magnusX[count] = p.spinAxisLocal.y;
                    magnusY[count] = -p.spinAxisLocal.x;
                    bool fixedWake = p.wakeLocal.mode == BallAerodynamics.WakeFixed;
                    wakeX[count] = fixedWake ? p.wakeLocal.coefficient * p.wakeLocal.direction.x : 0f;
                    wakeY[count] = fixedWake ? p.wakeLocal.coefficient * p.wakeLocal.direction.y : 0f;
                    rpm[count] = p.spinRpm;
                    types[count] = type;
                    leftHand[count] = hand == 1;
                    count++;
                }
            }
        }
        return count;
    }

    // The released pitch's type, or Unknown. handSide is the release's lateral offset along the
    // plate's right (a right-hander releases at a negative side); beyond handedThreshold only that
    // hand's templates are used.
    public static int Classify(Vector3 releaseVelocity, Vector3 spin, int wakeMode, float wakeCoefficient,
        Vector3 wakeDirection, float handSide, float handedThreshold, float unknownDistance,
        float[] magnusX, float[] magnusY, float[] wakeX, float[] wakeY, float[] rpm, int[] types, bool[] leftHand,
        int count)
    {
        if (wakeMode == BallAerodynamics.WakeRotating) return PitchType.Knuckle;
        if (!Finite(releaseVelocity) || !Finite(spin) || !Finite(wakeDirection) || float.IsNaN(wakeCoefficient) ||
            float.IsNaN(handSide) || releaseVelocity.sqrMagnitude < 0.0001f) return Unknown;
        Vector3 forward = releaseVelocity.normalized;
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        if (right.sqrMagnitude < 0.5f) right = Vector3.right;
        Vector3 up = Vector3.Cross(forward, right).normalized;

        float rate = spin.magnitude;
        float spinRpm = rate * 60f / (2f * Mathf.PI);
        float mx = 0f, my = 0f;
        if (rate > 0.000001f)
        {
            mx = Vector3.Dot(spin, up) / rate;
            my = -Vector3.Dot(spin, right) / rate;
        }
        float wx = 0f, wy = 0f;
        if (wakeMode == BallAerodynamics.WakeFixed)
        {
            wx = wakeCoefficient * Vector3.Dot(wakeDirection, right);
            wy = wakeCoefficient * Vector3.Dot(wakeDirection, up);
        }
        bool rightOnly = handSide < -handedThreshold;
        bool leftOnly = handSide > handedThreshold;
        float logRpm = Mathf.Log(Mathf.Max(spinRpm, 1f));
        float invLn2 = 1f / Mathf.Log(2f);

        int best = Unknown;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            bool left = leftHand[i];
            if ((rightOnly && left) || (leftOnly && !left)) continue;
            float dmx = (mx - magnusX[i]) / MagnusScale, dmy = (my - magnusY[i]) / MagnusScale;
            float dwx = (wx - wakeX[i]) / WakeScale, dwy = (wy - wakeY[i]) / WakeScale;
            float octaves = (logRpm - Mathf.Log(Mathf.Max(rpm[i], 1f))) * invLn2;
            float d = dmx * dmx + dmy * dmy + dwx * dwx + dwy * dwy + RpmWeight * octaves * octaves;
            if (d < bestDistance) { bestDistance = d; best = types[i]; }
        }
        if (best == Unknown || bestDistance > unknownDistance * unknownDistance) return Unknown;
        return best;
    }

    private static bool Finite(Vector3 v)
    {
        return Finite(v.x) && Finite(v.y) && Finite(v.z);
    }

    private static bool Finite(float value)
    {
        return !float.IsNaN(value) && value <= float.MaxValue && value >= -float.MaxValue;
    }
}
