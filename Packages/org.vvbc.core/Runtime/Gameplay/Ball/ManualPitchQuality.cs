using UnityEngine;

// The quality of one manual pitch (Phase 2): how far the palm of the throwing hand was from the
// type's ideal half circle (the palm at the ideal twist about the slot axis, tipped by any snap),
// whether the release came at the ideal timing, and the final quality the release blends the
// type's ideal flight with the common failure mode by. A snapshot of one release: nothing here is
// synced or recomputed.
public partial struct PitchQuality
{
    public bool poseEvaluated;
    // False when the palm pointed (almost) along the slot axis: no twist (only recorded; the
    // palm is still judged against the ideal arc).
    public bool twistDefined;
    // The palm was measured and judged against the ideal arc (ManualPitchQuality.BandError).
    public bool poseMeasured;
    // The palm's snap toward +s (up, degrees) is beyond the snap limit: the pose is BAD. A snap
    // toward -s (the wrist snapped down) has no limit.
    public bool snapLimited;
    // Pitch-local (x right, y up, z toward the plate), unit: the slot axis the twist is measured
    // about (straight up, or ManualPitchQuality.SlotAxis when the mound follows the arm slot; the
    // 0-degree palm is +z, the palm facing the plate), the ideal palm (+z turned by the ideal
    // twist) and the measured palm (made perpendicular to the slot axis), and the palm as
    // measured (unit, its snap kept: what the guide shows).
    public Vector3 slotAxis;
    public Vector3 idealPalm;
    public Vector3 actualPalm;
    public Vector3 handPalm;
    // Twists in degrees from the reference: pronation (toward the arm side) positive, supination
    // (toward the glove side) negative, the same for both hands. The measured twist is only
    // recorded (Record Pose), never judged.
    public float idealTwist;
    public float actualTwist;
    // The palm's angle out of the plane perpendicular to the slot axis, degrees (-90..90).
    public float snapAngle;
    // The palm's signed distance from the ideal half circle (ManualPitchQuality.BandError):
    // pronation side positive; 0 when the palm is not measured.
    public float poseError;
    // |poseError|, 0..180; 180 when the palm is not measured.
    public float poseAngle;
    public float goodAngle;
    public float badAngle;
    public float poseQuality;
    public bool timingIdeal;
    public float timingCap;
    public float finalQuality;
}

// The flight a manual pitch is aimed with, of one type: what the solver aimed with, kept with
// the course so that a release never mixes one type's solve with another type's flight.
public struct ManualPitchCourse
{
    public bool ready;
    public bool isDefault;
    public int pitchType;
    public PitchBuild build;
    public Vector3 target;
    public Vector3 release;
    public Vector3 direction;
    // The aim for the failure flight (quality 0), when it has been solved too; a release turns
    // the aim between it and `direction` by its quality.
    public bool failureReady;
    public Vector3 failureDirection;
    public Vector3 predicted;
    public float solverError;
    public bool converged;
    // The type's speed as a multiple of the 4-Seam speed, and the solver's speed (with it), km/h.
    public float speedMultiplier;
    public float solverSpeedKmh;
    // The 4-Seam speed limit (km/h) the course was solved with; the release uses the same one.
    public float maxSpeedKmh;
    // The type's ideal spin and wake for the throwing hand (pitch-local, a Rotating phase drawn).
    public PitchProperties ideal;
}

// A pitcher's spin ability for hand pitches (see ManualPitchQuality.IdealPropertiesWithProfile).
public struct PitchSpinProfile
{
    public float fourSeamRpm;
    public float breakingMultiplier;
    public float splitRpm;
    public float changeRpm;
    public float knuckleSsw;
}

// Pure functions of the manual pitch types: their ideal flight for a throwing hand, the common
// failure mode, the pose quality and the blend. No scene, clock, network or randomness.
// See docs/development/manual-pitching.md.
public static class ManualPitchQuality
{
    // ---- Ideal and failure flights ----

    // The calculator supplies the ideal pitch-local flight and wake. The 4-Seam keeps the
    // mound's own spin rate. A left-hander's flight is the mirror image.
    // speedMps is the calculator's at its default base and is not the release speed: the release
    // multiplies the mound's 4-Seam speed by PitchPropertiesCalculator.SpeedMultiplier.
    public static PitchProperties IdealProperties(PitchBuild build, float fourSeamRpm, bool leftHanded)
    {
        float rpm = FourSeamRpm(fourSeamRpm);
        PitchProperties p = PitchPropertiesCalculator.Calculate(build, PitchPropertiesCalculator.DefaultBaseSpeedMps, rpm);
        if (PitchType.Safe(build.pitchTypeId) == PitchType.FourSeam) p.spinRpm = rpm;
        return leftHanded ? PitchPropertiesCalculator.MirrorForLeftHand(p) : p;
    }

    // A pitcher's spin ability (hand pitches with the Spin perk): the types are computed at the
    // profile standard (4-Seam ProfileStandardFourSeamRpm), then the 4-Seam, Split and Change take
    // the profile's absolute rpm, a general breaking ball (2-Seam to Curve) its standard rpm x the
    // multiplier, and the Knuckle the profile's SSW coefficient (its rpm, axis, cone and phase
    // unchanged). Axes, wakes other than the Knuckle's coefficient, and speeds are untouched; the
    // batting pitcher never uses this.
    public const float ProfileStandardFourSeamRpm = 2200f;

    public static PitchProperties IdealPropertiesWithProfile(PitchBuild build, PitchSpinProfile profile, bool leftHanded)
    {
        int type = PitchType.Safe(build.pitchTypeId);
        PitchProperties p = PitchPropertiesCalculator.Calculate(build, PitchPropertiesCalculator.DefaultBaseSpeedMps, ProfileStandardFourSeamRpm);
        if (type == PitchType.FourSeam) p.spinRpm = ProfileRpm(profile.fourSeamRpm);
        else if (type == PitchType.Split) p.spinRpm = ProfileRpm(profile.splitRpm);
        else if (type == PitchType.Change) p.spinRpm = ProfileRpm(profile.changeRpm);
        else if (type == PitchType.Knuckle)
            p.wakeLocal.coefficient = Mathf.Clamp(ManualPitchMath.Finite(profile.knuckleSsw) ? profile.knuckleSsw : 0f,
                0f, BallAerodynamics.MaxWakeCoefficient);
        else
        {
            float multiplier = ManualPitchMath.Finite(profile.breakingMultiplier) && profile.breakingMultiplier > 0f ? profile.breakingMultiplier : 0f;
            p.spinRpm = Mathf.Clamp(p.spinRpm * multiplier, 0f, PitchPropertiesCalculator.MaxSpinRpm);
        }
        return leftHanded ? PitchPropertiesCalculator.MirrorForLeftHand(p) : p;
    }

    // The failure mode of a profile: failureRatio of the same pitcher's 4-Seam rpm.
    public static PitchProperties FailurePropertiesWithProfile(PitchSpinProfile profile, float failureRatio, bool leftHanded)
    {
        return FailureProperties(ProfileRpm(profile.fourSeamRpm), failureRatio, leftHanded);
    }

    private static float ProfileRpm(float rpm)
    {
        return ManualPitchMath.Finite(rpm) ? Mathf.Clamp(rpm, 0f, PitchPropertiesCalculator.MaxSpinRpm) : 0f;
    }

    // The common failure mode: the type's own speed, the hand's fixed 4-Seam axis, failureRatio
    // of the pitcher's 4-Seam rpm (never of the type's own) and the 4-Seam's SSW.
    public static PitchProperties FailureProperties(float fourSeamRpm, float failureRatio, bool leftHanded)
    {
        PitchProperties p = new PitchProperties();
        p.spinAxisLocal = new Vector3(PitchPropertiesCalculator.FourSeamAxisX, PitchPropertiesCalculator.FourSeamAxisY, 0f);
        p.spinRpm = FourSeamRpm(fourSeamRpm) * Mathf.Clamp01(ManualPitchMath.Finite(failureRatio) ? failureRatio : 0f);
        p.wakeLocal = PitchPropertiesCalculator.FourSeamWake();
        return leftHanded ? PitchPropertiesCalculator.MirrorForLeftHand(p) : p;
    }

    // The mound's 4-Seam rpm as given (already limited to its maximum), never negative or NaN.
    private static float FourSeamRpm(float rpm)
    {
        return ManualPitchMath.Finite(rpm) && rpm > 0f ? rpm : 0f;
    }

    // ---- Pose ----

    // The arm slot of a calibrated release (pitching frame, from the chest): atan2(|x|, y) in
    // degrees, 0 straight above the chest, 90 beside it, more below it. The depth (z) is not
    // part of it. 0 for a release at the chest or a non-finite one.
    public static float SlotAngle(Vector3 relative)
    {
        if (!ManualPitchMath.FiniteVector(relative)) return 0f;
        float x = Mathf.Abs(relative.x);
        if (x * x + relative.y * relative.y < 0.00000001f) return 0f;
        return Mathf.Atan2(x, relative.y) * Mathf.Rad2Deg;
    }

    // ---- Twist about the slot axis ----

    // The arm-slot axis, in the pitching frame: the calibrated release seen from behind (its right
    // and up from the chest, the depth dropped), never how far forward the hand is or where the
    // fingers point. Used only by a mound that follows the arm slot (poseFollowsArmSlot); the
    // others measure about straight up. Straight up when there is no such direction (no slot, or a
    // release at the chest). Always perpendicular to the plate direction, so the 0-degree palm
    // (+z) is always defined.
    public static Vector3 SlotAxis(Vector3 relative)
    {
        if (!ManualPitchMath.FiniteVector(relative)) return Vector3.up;
        Vector3 s = new Vector3(relative.x, relative.y, 0f);
        float length = s.magnitude;
        return length > 0.0001f ? s / length : Vector3.up;
    }

    // The palm made perpendicular to the axis (its tilt along the axis removed).
    public static Vector3 PalmAroundAxis(Vector3 axis, Vector3 palm)
    {
        Vector3 a = Unit(axis);
        if (a == Vector3.zero) return a;
        return Unit(palm - a * Vector3.Dot(palm, a));
    }

    // The palm's signed twist from the reference about the axis, in degrees (-180..180):
    // pronation (the palm turning toward the arm side) positive. A left-hander's is mirrored, so
    // the same number is the same hand shape for both hands. NaN when undefined.
    public static float Twist(Vector3 axis, Vector3 reference, Vector3 palm, bool leftHanded)
    {
        Vector3 a = Unit(axis);
        Vector3 n = PalmAroundAxis(a, palm);
        if (a == Vector3.zero || n == Vector3.zero || reference == Vector3.zero) return float.NaN;
        float angle = Mathf.Atan2(Vector3.Dot(Vector3.Cross(reference, n), a), Vector3.Dot(reference, n)) * Mathf.Rad2Deg;
        return leftHanded ? -angle : angle;
    }

    // The palm at a twist (degrees, pronation positive) from the reference about the axis.
    public static Vector3 PalmAtTwist(Vector3 axis, Vector3 reference, float twistDegrees, bool leftHanded)
    {
        Vector3 a = Unit(axis);
        if (a == Vector3.zero || reference == Vector3.zero) return Vector3.zero;
        float t = (ManualPitchMath.Finite(twistDegrees) ? twistDegrees : 0f) * Mathf.Deg2Rad;
        return Unit(ManualPitchMath.RotateAbout(reference, a, leftHanded ? -t : t));
    }

    // The palm's snap: its angle out of the plane perpendicular to the axis, in degrees (-90..90),
    // positive toward +axis. NaN when undefined.
    public static float Snap(Vector3 axis, Vector3 palm)
    {
        Vector3 a = Unit(axis);
        Vector3 p = Unit(palm);
        if (a == Vector3.zero || p == Vector3.zero) return float.NaN;
        return Mathf.Asin(Mathf.Clamp(Vector3.Dot(p, a), -1f, 1f)) * Mathf.Rad2Deg;
    }

    // The lower end of the ideal arc, in degrees of the arc parameter: past -axis (the wrist
    // snapped down, palm straight down at -90) on to the palm facing away from the plate (-180).
    public const float LowerArcDegrees = -180f;

    // The palm's signed distance from the ideal arc (from the palm facing away from the plate,
    // through -axis and the ideal palm, to +axis: about 270 degrees), in degrees, pronation side
    // positive (a left-hander's mirrored, as the twist). Anywhere along the arc it is the angle
    // between the palm and the arc's plane, so the same error is the same width at every snap: the
    // good and bad ranges are bands of constant width along the arc, never lunes closing at the
    // poles. Behind the upper quarter (the palm turned away from the ideal palm and tipped toward
    // +axis) it is 180 minus that angle, always 90 or more: never rewarded. NaN when undefined.
    public static float BandError(Vector3 axis, Vector3 idealPalm, Vector3 palm, bool leftHanded)
    {
        Vector3 a = Unit(axis);
        Vector3 u = Unit(idealPalm);
        Vector3 p = Unit(palm);
        Vector3 t = Unit(Vector3.Cross(a, u));
        if (a == Vector3.zero || p == Vector3.zero || t == Vector3.zero) return float.NaN;
        float side = Mathf.Asin(Mathf.Clamp(Vector3.Dot(p, t), -1f, 1f)) * Mathf.Rad2Deg;
        if (Vector3.Dot(p, u) < 0f && Vector3.Dot(p, a) > 0f) side = (side >= 0f ? 180f : -180f) - side;
        return leftHanded ? -side : side;
    }

    // A palm on the edge of a band: the arc of the ideal twist (arc LowerArcDegrees..+90: from the
    // palm facing away from the plate, through -axis and the ideal palm, to +axis) moved
    // offsetDegrees toward the pronation side (negative: supination). Offset 0 is the arc itself
    // (between -90 and +90 the guide's GuidePalm). Unit, pitch-local.
    public static Vector3 BandPalm(Vector3 axis, float idealTwistDegrees, float offsetDegrees, float arcDegrees, bool leftHanded)
    {
        Vector3 a = Unit(axis);
        Vector3 u = PalmAtTwist(a, Vector3.forward, idealTwistDegrees, leftHanded);
        Vector3 t = Unit(Vector3.Cross(a, u));
        if (a == Vector3.zero || u == Vector3.zero || t == Vector3.zero) return Vector3.zero;
        if (leftHanded) t = -t;
        float g = (ManualPitchMath.Finite(offsetDegrees) ? Mathf.Clamp(offsetDegrees, -90f, 90f) : 0f) * Mathf.Deg2Rad;
        float arc = (ManualPitchMath.Finite(arcDegrees) ? Mathf.Clamp(arcDegrees, LowerArcDegrees, 90f) : 0f) * Mathf.Deg2Rad;
        Vector3 onArc = u * Mathf.Cos(arc) + a * Mathf.Sin(arc);
        return Unit(onArc * Mathf.Cos(g) + t * Mathf.Sin(g));
    }

    // The largest arc parameter (degrees) of a band edge offsetDegrees from the arc whose palms
    // keep within the snap limit toward +axis: the snap of BandPalm is asin(cos(offset) sin(arc)).
    // The lower end has no limit (LowerArcDegrees).
    public static float BandArcLimit(float offsetDegrees, float snapLimitDegrees)
    {
        float limit = ManualPitchMath.Finite(snapLimitDegrees) ? Mathf.Clamp(snapLimitDegrees, 0f, 90f) : 90f;
        float c = Mathf.Cos((ManualPitchMath.Finite(offsetDegrees) ? Mathf.Clamp(Mathf.Abs(offsetDegrees), 0f, 90f) : 0f) * Mathf.Deg2Rad);
        float sine = Mathf.Sin(limit * Mathf.Deg2Rad);
        if (!(c > 0.000001f) || sine >= c) return 90f;
        return Mathf.Asin(sine / c) * Mathf.Rad2Deg;
    }

    // |actual - ideal| wrapped into 0..180 degrees; 180 when either is not finite.
    public static float TwistError(float actual, float ideal)
    {
        if (!ManualPitchMath.Finite(actual) || !ManualPitchMath.Finite(ideal)) return 180f;
        float d = (actual - ideal) % 360f;
        if (d > 180f) d -= 360f;
        if (d < -180f) d += 360f;
        return Mathf.Abs(d);
    }

    // 1 when the type is not evaluated; otherwise 1 - smoothstep between good and bad angles
    // (1 at or below good, 0 at or above bad). A bad angle not above the good one is a step at
    // the good angle; a non-finite angle (unknown palm) is 0.
    public static float PoseQuality(bool evaluated, float errorDegrees, float goodDegrees, float badDegrees)
    {
        if (!evaluated) return 1f;
        float good = ManualPitchMath.Finite(goodDegrees) ? goodDegrees : 0f;
        float bad = ManualPitchMath.Finite(badDegrees) ? badDegrees : good;
        return 1f - ManualPitchMath.PoseFailure(errorDegrees, good, bad);
    }

    // min(pose quality, timing cap), the cap applying only outside the ideal timing. 0..1.
    public static float FinalQuality(float poseQuality, bool timingIdeal, float timingCap)
    {
        float pose = ManualPitchMath.Finite(poseQuality) ? Mathf.Clamp01(poseQuality) : 0f;
        if (timingIdeal) return pose;
        return Mathf.Min(pose, ManualPitchMath.Finite(timingCap) ? Mathf.Clamp01(timingCap) : 0f);
    }

    // ---- Blend ----

    // The flight at quality q: q = 1 the ideal, q = 0 the failure, between the two. The speed is
    // the ideal's (quality never changes it). The axis is turned along the great circle and the
    // rpm interpolated on its own, so the two axes never cancel the spin. SSW: see BlendWake.
    public static PitchProperties Blend(PitchProperties ideal, PitchProperties failure, float quality)
    {
        float q = ManualPitchMath.Finite(quality) ? Mathf.Clamp01(quality) : 0f;
        PitchProperties p = ideal;
        p.spinRpm = failure.spinRpm + (ideal.spinRpm - failure.spinRpm) * q;
        p.spinAxisLocal = SlerpUnit(failure.spinAxisLocal, ideal.spinAxisLocal, q);
        p.wakeLocal = BlendWake(ideal.wakeLocal, failure.wakeLocal, q);
        return p;
    }

    // The wake at quality q between an ideal and a Fixed (or None) failure wake. A missing wake
    // has coefficient 0 and takes the other's direction, so it fades in or out. Fixed to Fixed:
    // the coefficient interpolated, the direction turned. A Rotating ideal (Knuckle) stays
    // Rotating with its cone narrowed by q and its axis turned toward the failure's direction:
    // at cone 0 a Rotating wake's force is its axis, exactly the Fixed wake along it, so the
    // force changes continuously into the failure's at q = 0 (where the Fixed form is returned).
    public static WakeProfile BlendWake(WakeProfile ideal, WakeProfile failure, float quality)
    {
        float q = ManualPitchMath.Finite(quality) ? Mathf.Clamp01(quality) : 0f;
        if (q >= 1f) return ideal;
        if (q <= 0f) return failure;
        bool idealOn = ideal.mode != BallAerodynamics.WakeNone;
        bool failureOn = failure.mode != BallAerodynamics.WakeNone;
        WakeProfile wake = new WakeProfile();
        if (!idealOn && !failureOn) return wake;
        float idealCoefficient = idealOn ? ideal.coefficient : 0f;
        float failureCoefficient = failureOn ? failure.coefficient : 0f;
        Vector3 idealDirection = Unit(idealOn ? ideal.direction : failure.direction);
        Vector3 failureDirection = Unit(failureOn ? failure.direction : ideal.direction);
        wake.coefficient = failureCoefficient + (idealCoefficient - failureCoefficient) * q;
        wake.direction = SlerpUnit(failureDirection, idealDirection, q);
        if (ideal.mode == BallAerodynamics.WakeRotating)
        {
            wake.mode = BallAerodynamics.WakeRotating;
            wake.coneAngle = ideal.coneAngle * q;
            wake.initialPhase = ideal.initialPhase;
            return wake;
        }
        wake.mode = wake.coefficient > 0f ? BallAerodynamics.WakeFixed : BallAerodynamics.WakeNone;
        if (wake.mode == BallAerodynamics.WakeNone) wake.direction = Vector3.zero;
        return wake;
    }

    // Unit vector turned from a toward b by the fraction t of the angle between them, along the
    // great circle. Nearly equal: the normalized straight blend. Nearly opposite: turned about a
    // fixed axis perpendicular to a (never NaN, zero or a sudden flip). A zero input gives the other.
    public static Vector3 SlerpUnit(Vector3 a, Vector3 b, float t)
    {
        Vector3 from = Unit(a);
        Vector3 to = Unit(b);
        if (from == Vector3.zero) return to;
        if (to == Vector3.zero) return from;
        float s = ManualPitchMath.Finite(t) ? Mathf.Clamp01(t) : 0f;
        float dot = Mathf.Clamp(Vector3.Dot(from, to), -1f, 1f);
        float angle = Mathf.Acos(dot);
        if (angle < 0.0001f) return Unit(from + (to - from) * s);
        Vector3 axis = Vector3.Cross(from, to);
        if (axis.sqrMagnitude < 0.00000001f)
        {
            axis = Vector3.Cross(from, Vector3.forward);
            if (axis.sqrMagnitude < 0.000001f) axis = Vector3.Cross(from, Vector3.up);
        }
        axis = axis.normalized;
        return Unit(ManualPitchMath.RotateAbout(from, axis, angle * s));
    }


    public static Vector3 Unit(Vector3 v)
    {
        if (!ManualPitchMath.FiniteVector(v)) return Vector3.zero;
        float length = v.magnitude;
        return length > 0.000001f ? v / length : Vector3.zero;
    }
}
