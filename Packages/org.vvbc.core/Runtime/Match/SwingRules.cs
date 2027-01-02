using UnityEngine;

// All distances are metres in a plate frame: x goes from the batter across the
// plate, z towards the pitcher, y up. The physical pentagon is independent of ABS.
public static class SwingRules
{
    public const int SwingNo = 0;
    public const int SwingYes = 1;
    public const int SwingUnknown = 2;
    public const int Direct = 1;
    public const int Bracket = 2;
    // The longest time between two observations of one stroke: as long as a ready pose may precede
    // the start, so a client at 20 fps that loses a frame (two frames, 150-185 ms) keeps the stroke.
    public const double Gap = 0.220001;
    // How far from the plate crossing an observation may be to show an offer.
    public const double OfferGap = 0.150001;
    public const double StartLimit = 0.220001;
    public const double StrokeLimit = 0.300001;
    public const double ConfirmLimit = 0.200001;
    public const double CatchWait = 0.50;
    public const double AfterCatch = 0.25;
    public const float Shake = 10f;
    // How long a retreat past Shake has to last before it cancels the attempt: a single frame turned
    // back is the solved axis shaking, not a check (device logs 2026-12-20). A later observation decides.
    public const double ShakeHold = 0.030001;
    // How long the bat may be too steep for a yaw before D without ending the attempt: a low-to-high swing
    // points steeply down or up for a frame or two (device logs 2026-12-25 and 12-27). A stance lasts longer.
    public const double SteepHold = 0.030001;
    // Up to this time between two poses the root may move one bat length; over a longer time in proportion more.
    // A swing at 20 to 25 fps moves it farther than the bat's length in one frame (device logs 2027-01-01).
    public const double JumpTime = 0.033334;
    // How far past the plate's front edge (towards the pitcher) the sweet spot shows a swing whatever its yaw:
    // the barrel of a low-to-high swing rises before the yaw is round. The checked swings of the device logs
    // came 0.03 m past it at most, the swings lost this way 0.24 m or more.
    public const float SwingReach = 0.2f;
    // Largest yaw step between the poses Sweeps tests between two observations.
    public const float SweepStep = 5f;
    // How far in front of the plate (towards the pitcher) a bat held out still offers at the pitch.
    public const float OfferReach = 0.3f;

    public static double Close(double plate, double ground, double caught, double bounceWait)
    {
        double limit = plate >= 0 ? plate + CatchWait : ground >= 0 ? ground + bounceWait : caught;
        return caught >= 0 && caught <= limit ? caught + AfterCatch : limit;
    }

    // Clip the interval of positions along the bat against slope * u < remaining.
    private static Vector2 Clip(Vector2 span, float slope, float remaining)
    {
        if (Mathf.Abs(slope) < 0.000001f) return remaining > 0f ? span : Vector2.zero;
        float edge = remaining / slope;
        // Return a new value. Component writes on a Vector2 argument can be
        // lost on the optimized Udon path.
        if (slope > 0f) return new Vector2(span.x, Mathf.Min(span.y, edge));
        return new Vector2(Mathf.Max(span.x, edge), span.y);
    }

    // front is the distance of the front edge from the rear tip: the plate's depth, or more for Offers.
    public static Vector2 Inside(Vector3 root, Vector3 axis, Vector2 barrel, float width, float depth, float front, float inset)
    {
        float side = width * 0.5f - inset;
        float k = depth / width;
        float corner = root.z - inset * Mathf.Sqrt(1f + k * k);
        Vector2 span = Clip(barrel, axis.x, side - root.x);
        span = Clip(span, -axis.x, side + root.x);
        span = Clip(span, axis.z, front - inset - root.z);
        span = Clip(span, k * axis.x - axis.z, corner - k * root.x);
        span = Clip(span, -k * axis.x - axis.z, corner + k * root.x);
        return Clip(span, -axis.y, root.y - inset);
    }

    public static bool Crosses(Vector3 root, Vector3 axis, Vector2 barrel, float width, float depth)
    {
        Vector2 part = Inside(root, axis, barrel, width, depth, depth, 0f);
        return part.y - part.x > 0.0001f;
    }

    // The barrel is over the plate or up to OfferReach in front of it, at any height: a bat held
    // there while the pitch passes is an offer (a bunt attempt, a swing stopped over the plate).
    public static bool Offers(Vector3 root, Vector3 axis, Vector2 barrel, float width, float depth)
    {
        Vector2 part = Inside(root, axis, barrel, width, depth, depth + OfferReach, 0f);
        return part.y - part.x > 0.0001f;
    }

    // Poses between two observations: the yaw turned by `turn` degrees in steps of at most SweepStep,
    // elevation and root moved linearly. A client that drops a frame can lose the only observation
    // of the barrel over the plate; the endpoints themselves are tested by Crosses.
    public static bool Sweeps(Vector3 root0, Vector3 axis0, Vector3 root1, Vector3 axis1, float turn,
        Vector2 barrel, float width, float depth)
    {
        float yaw0 = Mathf.Atan2(axis0.z, axis0.x);
        float rise0 = Mathf.Atan2(axis0.y, Mathf.Sqrt(axis0.x * axis0.x + axis0.z * axis0.z));
        float rise1 = Mathf.Atan2(axis1.y, Mathf.Sqrt(axis1.x * axis1.x + axis1.z * axis1.z));
        int steps = (int)(Mathf.Abs(turn) / SweepStep) + 1;
        float yawStep = turn * Mathf.Deg2Rad / steps;
        for (int i = 1; i < steps; i++)
        {
            float u = (float)i / steps;
            float yaw = yaw0 + yawStep * i;
            float rise = rise0 + (rise1 - rise0) * u;
            float flat = Mathf.Cos(rise);
            Vector3 axis = new Vector3(flat * Mathf.Cos(yaw), Mathf.Sin(rise), flat * Mathf.Sin(yaw));
            if (Crosses(root0 + (root1 - root0) * u, axis, barrel, width, depth)) return true;
        }
        return false;
    }

    // Only the same lengthwise piece of barrel reaching the inset plate in both
    // zero-yaw projections can bridge a short gap. Never synthesize a deep pose.
    public static bool Spans(Vector3 b0, Vector3 a0, Vector3 b1, Vector3 a1, Vector2 barrel, float width, float depth)
    {
        Vector3 flat0 = new Vector3(Mathf.Sqrt(a0.x * a0.x + a0.z * a0.z), a0.y, 0f);
        Vector3 flat1 = new Vector3(Mathf.Sqrt(a1.x * a1.x + a1.z * a1.z), a1.y, 0f);
        Vector2 part = Inside(b0, flat0, barrel, width, depth, depth, 0.02f);
        if (part.y <= part.x) return false;
        part = Inside(b1, flat1, part, width, depth, depth, 0.02f);
        return part.y - part.x > 0.0001f;
    }

    // finish is the stroke's deep pose: it has to fall inside the window; the stroke may have started
    // up to StrokeLimit before it. An observed onset can carry exactly this attempt past the deadline.
    public static bool Eligible(double motion, double start, double finish, double open, double close)
    {
        if (finish < open || finish < start || finish > close + ConfirmLimit || finish - start > StrokeLimit) return false;
        return start <= close || (motion >= open && motion <= close && start - motion <= ConfirmLimit);
    }
}

// Independent of the ball. The deep pose (deepAt) or a far reach (reached) is the swing at a pitch; a
// complete stroke over the plate is local feedback, also during dry swings.
public struct SwingStroke
{
    public const int Idle = 0, Ready = 1, Started = 2, Deep = 3, Finished = 4;
    public const int Normal = 0, Check = 1, Broken = 2, Outside = 3, Inconclusive = 4, Through = 5, Upright = 6;
    public int phase, reason, pass, serial;
    public double readyAt, motionAt, startedAt, passAt, deepAt, lastAt;
    public float angle, forward, peak, retreat;
    // This observation has the sweet spot SwingReach past the plate: a swing at a pitch like the deep pose.
    // The phase goes on without it, so the sound still needs D and Q.
    public bool reached;
    private Vector3 _root, _axis;
    private float _readyZ, _deepAngle, _baseAngle, _baseZ, _raw;
    private double _baseAt;
    // The first observation of a retreat past Shake still held (not yet a check), or -1. Set at M and S,
    // before any retreat is measured.
    private double _retreatAt;
    // The first of the steep observations since the last measured yaw, or -1. Set at every measured yaw.
    private double _steepAt;
    private bool _previous;

    public void BreakTrack()
    {
        phase = Idle;
        pass = 0;
        reason = Broken;
        motionAt = -1;
        _previous = false;
        reached = false;
    }

    // Returns true exactly once until a new ready pose has been observed.
    public bool Observe(double time, Vector3 root, Vector3 axis, float sweetZ, float length,
        Vector2 barrel, float width, float depth)
    {
        reason = Normal;
        retreat = 0f;
        reached = false;
        float flat = axis.x * axis.x + axis.z * axis.z;
        bool valid = time >= 0 && root.sqrMagnitude < float.MaxValue && axis.sqrMagnitude < float.MaxValue &&
            Mathf.Abs(sweetZ) < float.MaxValue && width > 0f && depth > 0f && length > 0f && barrel.x < barrel.y;
        if (valid && flat < 0.16f)
        {
            // Before D the first steep poses are held: the next measured yaw is compared with the last one.
            if (_previous && (phase == Ready || phase == Started) && time > lastAt &&
                (_steepAt < 0 || time - _steepAt < SwingRules.SteepHold))
            {
                if (_steepAt < 0) _steepAt = time;
                return false;
            }
            // An upright bat is a measured pose without a yaw: it ends the attempt, it is not a gap.
            reason = phase == Deep ? Inconclusive : phase == Started ? Check : Upright;
            phase = Idle;
            pass = 0;
            motionAt = -1;
            _previous = false;
            lastAt = time;
            return false;
        }
        float raw = valid ? Mathf.Atan2(axis.z, axis.x) * Mathf.Rad2Deg : 0f;
        double dt = time - lastAt;
        // The shortest turn from the last pose. An attempt keeps one continuous yaw across the half turn.
        float turn = _previous ? Mathf.Repeat(raw - _raw + 180f, 360f) - 180f : 0f;
        // A turn near the half turn does not tell its direction. From a ready or started pose, one
        // that ends with the sweet spot farther forward and inside the range a stroke starts in is the
        // forward turn (a fast stroke seen at a low frame rate), not a break. A take-back past the
        // half turn ends beyond that range.
        float ahead = turn < 0f ? turn + 360f : turn;
        bool forwardTurn = _previous && (phase == Ready || phase == Started) && Mathf.Abs(turn) > 155f &&
            sweetZ > forward && angle + ahead <= 155f;
        if (forwardTurn) turn = ahead;
        float yaw = _previous && phase >= Ready && phase <= Deep ? angle + turn : raw;
        float jump = dt > SwingRules.JumpTime ? length * (float)(dt / SwingRules.JumpTime) : length;
        if (!valid || (_previous && (dt <= 0 || dt > SwingRules.Gap || (Mathf.Abs(turn) > 155f && !forwardTurn) ||
            (root - _root).sqrMagnitude > jump * jump)))
        {
            // T# cannot call a mutating struct method on this.
            phase = Idle;
            pass = 0;
            // After a held steep pose the bat was observed all along: the attempt ends as an upright bat's.
            reason = valid && _previous && _steepAt >= 0 ? Upright : Broken;
            motionAt = -1;
            _previous = false;
            if (!valid) return false;
            yaw = raw;
        }
        _steepAt = -1;
        bool advances = _previous && turn > 0f && sweetZ > forward;
        bool finish = false;
        if (phase == Finished) phase = Idle;
        if ((phase == Started || phase == Deep) && time - startedAt > SwingRules.StrokeLimit)
        {
            reason = phase == Deep ? Inconclusive : Check;
            phase = Idle;
        }
        // Expiring an optional onset only removes the late-start grace.
        // A fresh ready pose can still qualify directly before the deadline.
        if (phase == Ready && motionAt >= 0 && time - motionAt > SwingRules.ConfirmLimit) motionAt = -1;
        if (phase >= Started || (phase == Ready && motionAt >= 0))
        {
            peak = Mathf.Max(peak, yaw);
            retreat = peak - yaw;
            if (retreat <= SwingRules.Shake) _retreatAt = -1;
            else if (_retreatAt < 0 || time - _retreatAt < SwingRules.ShakeHold)
            {
                // Held: this observation only carries the continuity on, and judges nothing.
                if (_retreatAt < 0) _retreatAt = time;
                _root = root;
                _axis = axis;
                _raw = raw;
                angle = yaw;
                forward = sweetZ;
                _previous = true;
                lastAt = time;
                return false;
            }
            else
            {
                phase = Idle;
                reason = Check;
            }
        }
        if (phase == Idle)
        {
            motionAt = -1;
            pass = 0;
        }
        if (phase == Ready && motionAt < 0)
        {
            if (time - _baseAt > 0.120001)
            {
                _baseAt = readyAt;
                _baseAngle = angle;
                _baseZ = forward;
            }
            if (time - _baseAt <= 0.120001 && yaw - _baseAngle >= 12f && sweetZ - _baseZ >= 0.05f * length)
            {
                motionAt = time;
                peak = yaw;
                _retreatAt = -1;
            }
        }
        if (raw >= -115f && raw <= -25f)
        {
            yaw = raw;
            if (phase != Ready || yaw <= _baseAngle)
            {
                _baseAt = time;
                _baseAngle = yaw;
                _baseZ = sweetZ;
            }
            if (phase != Ready) motionAt = -1;
            phase = Ready;
            readyAt = time;
            _readyZ = sweetZ;
            pass = 0;
        }
        else if (phase == Ready || phase == Started)
        {
            if (advances && pass == 0)
            {
                if (SwingRules.Crosses(root, axis, barrel, width, depth) ||
                    SwingRules.Crosses(_root, _axis, barrel, width, depth)) pass = SwingRules.Direct;
                // Inferred between two observations, only when they are close enough together.
                else if (dt <= 0.110001 &&
                    ((angle < 0 && yaw > 0 && SwingRules.Spans(_root, _axis, root, axis, barrel, width, depth)) ||
                     SwingRules.Sweeps(_root, _axis, root, axis, turn, barrel, width, depth))) pass = SwingRules.Bracket;
                if (pass != 0) passAt = time;
            }
            bool far = sweetZ >= depth + SwingRules.SwingReach && sweetZ - _readyZ >= 0.2f * length &&
                time - readyAt <= SwingRules.StartLimit;
            if (phase == Ready && (far || (yaw >= -10f && yaw <= 155f)))
            {
                if (time - readyAt <= SwingRules.StartLimit)
                {
                    startedAt = time;
                    peak = yaw;
                    _retreatAt = -1;
                    phase = Started;
                }
                else { phase = Idle; reason = Check; }
            }
            reached = far && phase == Started;
            // The sweet spot has come round in front of the plate's rear tip (z = 0). A bat turned in the stance
            // passes 45 degrees behind it (0.2 to 0.5 m in the device logs); the swings were 0.22 m or more in front.
            if (phase == Started && yaw >= 45f && sweetZ - _readyZ >= 0.2f * length && sweetZ >= 0f)
            {
                phase = Deep;
                deepAt = time;
                _deepAngle = yaw;
                // D fell between two observations of the stroke: this one, 15° or more past it, is also Q.
                finish = startedAt < time && angle < 45f && yaw >= 60f;
            }
        }
        else if (phase == Deep && yaw >= 60f && yaw - _deepAngle >= 5f) finish = true;
        if (finish)
        {
            phase = Finished;
            if (pass > 0)
            {
                serial++;
                reason = Through;
            }
            else reason = Mathf.Max(root.x, _root.x) + barrel.y < -width * 0.5f ? Outside : Inconclusive;
        }
        _root = root;
        _axis = axis;
        _raw = raw;
        angle = yaw;
        forward = sweetZ;
        _previous = true;
        lastAt = time;
        return reason == Through;
    }

    public double Deadline(double open, double close)
    {
        if (phase == Ready && motionAt >= open && motionAt <= close)
            return System.Math.Max(close, motionAt + SwingRules.ConfirmLimit);
        // A deep stroke is already a swing: only one still short of it is waited for.
        if (phase == Started && SwingRules.Eligible(motionAt, startedAt, startedAt, open, close))
            return System.Math.Max(close, System.Math.Min(startedAt + SwingRules.StrokeLimit, close + SwingRules.ConfirmLimit));
        return close;
    }
}
