using UnityEngine;

// A batted ball leaving the field (docs/development/automatic-umpire.md#out-of-play): where the
// ball's path between two samples first enters a dead-ball zone (DeadBallZoneBehaviour, a box) or
// touches a foul pole, and what that exit means under the rules. Pure geometry and rules: the
// umpire engine feeds it its own samples of the batted ball, so a ball crossing a zone between two
// samples (or within one physics step) is found as well as one seen inside it, and the exit point
// is where it entered, never where the next sample happens to be.
public static class OutOfPlayRules
{
    // Exit kinds. The two zone kinds are the DeadBallZoneType values.
    public const int ExitNone = 0;
    public const int ExitHomeRunBoundary = 1;  // a zone a fair fly ball may leave the park over (outfield stands)
    public const int ExitGeneral = 2;          // any other zone (foul stands, dugouts, ...)
    public const int ExitFoulPole = 3;         // a foul pole above the fence, touched in flight
    public const int ExitUnknownEntry = 4;     // first seen already inside a zone: where it entered is not known
    public const int ExitDistance = 5;         // past the field's outOfPlayDistance (fields without zones)

    // BoxEntry / PoleEntry answers besides a fraction 0..1 of the step.
    public const float NoEntry = -1f;
    public const float AlreadyInside = -2f;

    // Outcomes of an exit.
    public const int OutcomeReview = 0;
    public const int OutcomeFoul = 1;
    public const int OutcomeHomeRun = 2;
    public const int OutcomeTwoBases = 3;

    // A ball of this radius moving from a to b first touches the box (centre, unit axes, half
    // extents along them) at this fraction of the step; AlreadyInside when it touches it at a,
    // NoEntry when it does not in this step. The box is grown by the radius on every axis (its
    // corners are reached slightly early, by at most the radius).
    public static float BoxEntry(Vector3 a, Vector3 b, Vector3 center, Vector3 axisX, Vector3 axisY, Vector3 axisZ, Vector3 half, float radius)
    {
        Vector3 from = a - center;
        Vector3 step = b - a;
        float px = Vector3.Dot(from, axisX), py = Vector3.Dot(from, axisY), pz = Vector3.Dot(from, axisZ);
        float hx = half.x + radius, hy = half.y + radius, hz = half.z + radius;
        if (Mathf.Abs(px) <= hx && Mathf.Abs(py) <= hy && Mathf.Abs(pz) <= hz) return AlreadyInside;
        float dx = Vector3.Dot(step, axisX), dy = Vector3.Dot(step, axisY), dz = Vector3.Dot(step, axisZ);
        float enter = Mathf.Max(SlabEnter(px, dx, hx), Mathf.Max(SlabEnter(py, dy, hy), SlabEnter(pz, dz, hz)));
        float leave = Mathf.Min(SlabLeave(px, dx, hx), Mathf.Min(SlabLeave(py, dy, hy), SlabLeave(pz, dz, hz)));
        if (enter > leave || enter < 0f || enter > 1f) return NoEntry;
        return enter;
    }

    // The point is inside the box grown by radius.
    public static bool InsideBox(Vector3 p, Vector3 center, Vector3 axisX, Vector3 axisY, Vector3 axisZ, Vector3 half, float radius)
    {
        Vector3 d = p - center;
        return Mathf.Abs(Vector3.Dot(d, axisX)) <= half.x + radius && Mathf.Abs(Vector3.Dot(d, axisY)) <= half.y + radius
            && Mathf.Abs(Vector3.Dot(d, axisZ)) <= half.z + radius;
    }

    // Where one slab (|p + d t| <= h) is entered and left along the step, as fractions; a step
    // parallel to it is inside for every t or for none.
    private static float SlabEnter(float p, float d, float h)
    {
        if (Mathf.Abs(d) < 1e-6f) return Mathf.Abs(p) <= h ? -1e9f : 1e9f;
        float t0 = (-h - p) / d, t1 = (h - p) / d;
        return t0 < t1 ? t0 : t1;
    }

    private static float SlabLeave(float p, float d, float h)
    {
        if (Mathf.Abs(d) < 1e-6f) return Mathf.Abs(p) <= h ? 1e9f : -1e9f;
        float t0 = (-h - p) / d, t1 = (h - p) / d;
        return t0 > t1 ? t0 : t1;
    }

    // A ball of this radius moving from a to b first touches a vertical pole (base point, pole
    // radius) between the heights bottom and top (world y) at this fraction of the step, else
    // NoEntry. The part of the pole below bottom (in front of the fence) never counts.
    public static float PoleEntry(Vector3 a, Vector3 b, Vector3 pole, float poleRadius, float bottom, float top, float radius)
    {
        float reach = poleRadius + radius;
        float dx = a.x - pole.x, dz = a.z - pole.z;
        float ux = b.x - a.x, uz = b.z - a.z;
        float c = dx * dx + dz * dz - reach * reach;
        float t;
        if (c <= 0f) t = 0f;
        else
        {
            float qa = ux * ux + uz * uz;
            if (qa < 1e-8f) return NoEntry;
            float qb = 2f * (dx * ux + dz * uz);
            float disc = qb * qb - 4f * qa * c;
            if (disc < 0f) return NoEntry;
            t = (-qb - Mathf.Sqrt(disc)) / (2f * qa);
            if (t < 0f || t > 1f) return NoEntry;
        }
        float y = a.y + (b.y - a.y) * t;
        if (y < bottom - radius || y > top + radius) return NoEntry;
        return t;
    }

    // What an exit means (OBR 5.05(a)(5)-(6), 5.06(b)(4)(F)-(I), the definitions of fair and foul
    // balls). grounded: the ball touched the ground before the exit; prior: fair / foul as decided
    // before the exit (ruled, or a landing / passing a base before it), FairFoulRules.Undecided
    // otherwise; fairAtExit: the exit point is over fair territory (lines included); pastBase: it
    // is past first or third base along its line. Anything the facts do not settle is the umpire's.
    public static int Outcome(int exit, bool grounded, int prior, bool fairAtExit, bool pastBase)
    {
        if (prior == FairFoulRules.Foul) return OutcomeFoul;
        if (exit == ExitFoulPole) return grounded ? OutcomeReview : OutcomeHomeRun;
        if (exit != ExitHomeRunBoundary && exit != ExitGeneral) return OutcomeReview;
        if (prior == FairFoulRules.Fair)
        {
            // Fair already: it never becomes foul by where it leaves the field.
            if (grounded) return OutcomeTwoBases;
            return exit == ExitHomeRunBoundary ? OutcomeHomeRun : OutcomeReview;
        }
        // Not decided before: a fly is decided where it leaves the field, a ground ball before
        // the bases leaving over foul ground is foul.
        if (!fairAtExit) return OutcomeFoul;
        if (!grounded) return exit == ExitHomeRunBoundary ? OutcomeHomeRun : OutcomeReview;
        return pastBase ? OutcomeTwoBases : OutcomeReview;
    }
}
