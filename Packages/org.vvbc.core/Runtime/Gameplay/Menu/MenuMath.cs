using UnityEngine;

namespace VVBC.Menu
{
    // Pure rules of the VVBC Main Menu (docs/development/menu.md): the summon pose in front of
    // the view and the throw decision. No state, no Unity objects.
    public static class MenuMath
    {
        // Route kinds the mode route (FieldModeMenuBehaviour, Match folder) answers a summon with.
        public const int RouteNone = 0;
        public const int RoutePractice = 1;
        public const int RouteUmpire = 2;

        // The forward direction of a rotation on the horizontal plane (unit length). Looking
        // straight up or down falls back to the rotation's up, so the result is never zero.
        public static Vector3 FlatForward(Quaternion rotation)
        {
            Vector3 forward = rotation * Vector3.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-6f)
            {
                forward = rotation * Vector3.up;
                forward.y = 0f;
                if (forward.sqrMagnitude < 1e-6f) return Vector3.forward;
            }
            return forward.normalized;
        }

        // A summoned Main Menu: `distance` ahead of the view on the horizontal plane and `height`
        // above (negative: below) the view.
        public static Vector3 SummonPosition(Vector3 viewPosition, Quaternion viewRotation, float distance, float height)
        {
            return viewPosition + FlatForward(viewRotation) * distance + Vector3.up * height;
        }

        // Upright and level; the menu's forward points away from the viewer, which is the side a
        // World Space Canvas is read from.
        public static Quaternion SummonRotation(Quaternion viewRotation)
        {
            Vector3 forward = FlatForward(viewRotation);
            return Quaternion.Euler(0f, Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg, 0f);
        }

        // The mean of the newest `count` entries of a ring buffer whose next write goes to `next`.
        public static Vector3 RecentMean(Vector3[] ring, int stored, int next, int count)
        {
            int length = ring.Length;
            int n = Mathf.Min(Mathf.Min(stored, count), length);
            if (n <= 0) return Vector3.zero;
            Vector3 sum = Vector3.zero;
            for (int i = 1; i <= n; i++)
                sum += ring[(next - i + length * 2) % length];
            return sum / n;
        }

        public static bool IsThrow(Vector3 relativeVelocity, float thresholdMetresPerSecond)
        {
            return thresholdMetresPerSecond > 0f &&
                relativeVelocity.sqrMagnitude >= thresholdMetresPerSecond * thresholdMetresPerSecond;
        }
    }
}
