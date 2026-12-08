using UnityEngine;

namespace VVBC.Locomotion
{
    // Closed form of Locomotion's run from rest (docs/development/locomotion.md#control): the
    // initial speed v0 at once, then a(v) = a0 (1 - v / Vmax), so
    // v(t) = Vmax - (Vmax - v0) e^(-t / tau) and D(t) = Vmax t - (Vmax - v0) tau (1 - e^(-t / tau))
    // with tau = Vmax / a0. No measurement delay, feedback or turn braking: a straight run on an
    // ideal client. Used by the fielding balance report (docs/development/fielding-balance.md).
    public static class RunningMath
    {
        public static float Speed(float t, float maximum, float acceleration, float initial)
        {
            if (!(t > 0f)) return Start(maximum, initial);
            float vmax = Mathf.Max(0.0001f, maximum);
            float v0 = Start(vmax, initial);
            if (!(acceleration > 0f)) return v0;
            return vmax - (vmax - v0) * Mathf.Exp(-t * acceleration / vmax);
        }

        public static float Distance(float t, float maximum, float acceleration, float initial)
        {
            if (!(t > 0f)) return 0f;
            float vmax = Mathf.Max(0.0001f, maximum);
            float v0 = Start(vmax, initial);
            if (!(acceleration > 0f)) return v0 * t;
            float tau = vmax / acceleration;
            return vmax * t - (vmax - v0) * tau * (1f - Mathf.Exp(-t / tau));
        }

        // Seconds to cover distance from rest; D is increasing, so a bisection between 0 and the
        // time at the slower of v0 and Vmax / 2 past the distance always converges. A run that
        // cannot move (v0 = 0 and no acceleration) never arrives: returns +infinity.
        public static float TimeToCover(float distance, float maximum, float acceleration, float initial)
        {
            if (!(distance > 0f)) return 0f;
            float vmax = Mathf.Max(0.0001f, maximum);
            float v0 = Start(vmax, initial);
            if (!(acceleration > 0f))
                return v0 > 0f ? distance / v0 : float.PositiveInfinity;
            float lo = 0f;
            float hi = distance / vmax + vmax / acceleration + 1f;
            for (int i = 0; i < 48; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (Distance(mid, vmax, acceleration, v0) < distance) lo = mid;
                else hi = mid;
            }
            return hi;
        }

        private static float Start(float maximum, float initial)
        {
            return Mathf.Clamp(initial, 0f, Mathf.Max(0f, maximum));
        }
    }
}
