using Tsukimi;
using UnityEngine;

// The static rules the panel uses: the Barrel table and the pitch type estimator.
public partial class BattingResultPanelBehaviour
{
    private static float MphToKmh(float mph) { return mph * 1.609344f; }

    [TsukimiTest]
    public void BarrelTablePointsInterpolationAndLimits()
    {
        float[] s = barrelSpeedsKmh, lo = barrelMinDegrees, hi = barrelMaxDegrees;
        Assert.IsTrue(BarrelRule.IsBarrel(MphToKmh(98f) + 0.01f, 28f, false, s, lo, hi), "98 mph 28 deg");
        Assert.IsFalse(BarrelRule.IsBarrel(MphToKmh(98f) + 0.01f, 25f, false, s, lo, hi), "98 mph below 26 deg");
        Assert.IsFalse(BarrelRule.IsBarrel(MphToKmh(97.9f), 28f, false, s, lo, hi), "below 98 mph never");
        Assert.IsTrue(BarrelRule.IsBarrel(MphToKmh(100f) + 0.01f, 33f, false, s, lo, hi), "100 mph upper bound");
        Assert.IsFalse(BarrelRule.IsBarrel(MphToKmh(100f) + 0.01f, 34f, false, s, lo, hi));
        // 108 mph: half way from 100 to 116, 16-41.5 deg.
        Assert.IsTrue(BarrelRule.IsBarrel(MphToKmh(108f), 16.5f, false, s, lo, hi));
        Assert.IsTrue(BarrelRule.IsBarrel(MphToKmh(108f), 41f, false, s, lo, hi));
        Assert.IsFalse(BarrelRule.IsBarrel(MphToKmh(108f), 15f, false, s, lo, hi));
        Assert.IsFalse(BarrelRule.IsBarrel(MphToKmh(108f), 42.5f, false, s, lo, hi));
        Assert.IsTrue(BarrelRule.IsBarrel(MphToKmh(125f), 8f, false, s, lo, hi), "above 116 mph 8-50 deg");
        Assert.IsTrue(BarrelRule.IsBarrel(MphToKmh(125f), 50f, false, s, lo, hi));
        Assert.IsFalse(BarrelRule.IsBarrel(MphToKmh(125f), 51f, false, s, lo, hi));
        Assert.IsFalse(BarrelRule.IsBarrel(MphToKmh(110f), 28f, true, s, lo, hi), "a Bunt is never a barrel");
        Assert.IsFalse(BarrelRule.IsBarrel(float.NaN, 28f, false, s, lo, hi));
    }

    // The released world values of a build thrown along +Z, as BallBehaviour keeps them.
    private int ClassifyBuild(int type, float a, float b, float c, bool leftHand, float handSide)
    {
        PitchBuild build = new PitchBuild();
        build.pitchTypeId = type; build.parameterA = a; build.parameterB = b; build.parameterC = c;
        PitchProperties p = PitchPropertiesCalculator.Calculate(build, 38f, 2200f);
        if (leftHand) p = PitchPropertiesCalculator.MirrorForLeftHand(p);
        Vector3 direction = new Vector3(0.02f, -0.05f, -1f);
        Vector3 velocity = direction.normalized * p.speedMps;
        Vector3 spin = PitchSpin.ToWorld(PitchPropertiesCalculator.LocalSpin(p), velocity);
        Vector3 wake = PitchSpin.ToWorld(p.wakeLocal.direction, velocity);
        EnsureTemplates();
        return PitchTypeEstimator.Classify(velocity, spin, p.wakeLocal.mode, p.wakeLocal.coefficient, wake, handSide,
            handedThreshold, unknownDistance, _templateMagnusX, _templateMagnusY, _templateWakeX, _templateWakeY,
            _templateRpm, _templateTypes, _templateLeft, _templateCount);
    }

    [TsukimiTest]
    public void TheTemplateTableHoldsEveryBuildForBothHands()
    {
        EnsureTemplates();
        Assert.IsTrue(_templateCount == PitchTypeEstimator.TemplateCapacity, "141 builds x 2 hands");
    }

    [TsukimiTest(maxSteps: 50000000)]
    public void EveryTypeClassifiesAsItselfForBothHands()
    {
        for (int type = 0; type < PitchType.Knuckle; type++)
        for (int k = 0; k < 2; k++)
        {
            float v = k == 0 ? 0.25f : 0.75f;
            Assert.IsTrue(ClassifyBuild(type, v, v, v, false, -0.5f) == type, "right-hander " + type + " at " + v);
            Assert.IsTrue(ClassifyBuild(type, v, v, v, true, 0.5f) == type, "left-hander " + type + " at " + v);
            Assert.IsTrue(ClassifyBuild(type, v, v, v, false, 0f) == type, "centred release " + type + " at " + v);
        }
    }

    [TsukimiTest]
    public void KnuckleByWakeAndInvalidInputIsUnknown()
    {
        Assert.IsTrue(ClassifyBuild(PitchType.Knuckle, 0.5f, 0.5f, 0.5f, false, -0.5f) == PitchType.Knuckle);
        EnsureTemplates();
        Vector3 velocity = new Vector3(0f, 0f, -38f);
        Assert.IsTrue(PitchTypeEstimator.Classify(velocity, Vector3.zero, BallAerodynamics.WakeNone, 0f, Vector3.zero,
            -0.5f, handedThreshold, unknownDistance, _templateMagnusX, _templateMagnusY, _templateWakeX, _templateWakeY,
            _templateRpm, _templateTypes, _templateLeft, _templateCount) == PitchTypeEstimator.Unknown, "zero spin");
        Assert.IsTrue(PitchTypeEstimator.Classify(new Vector3(float.NaN, 0f, -38f), Vector3.one, BallAerodynamics.WakeNone,
            0f, Vector3.zero, -0.5f, handedThreshold, unknownDistance, _templateMagnusX, _templateMagnusY, _templateWakeX,
            _templateWakeY, _templateRpm, _templateTypes, _templateLeft, _templateCount) == PitchTypeEstimator.Unknown);
        Assert.IsTrue(PitchTypeEstimator.Code(PitchTypeEstimator.Unknown) == "—");
        Assert.IsTrue(PitchTypeEstimator.Code(PitchType.FourSeam) == "4SFB");
        Assert.IsTrue(PitchTypeEstimator.Code(PitchType.Sweeper) == "SWP");
    }
}
