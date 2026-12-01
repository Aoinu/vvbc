using UnityEngine;

namespace VVBC.Menu
{
    // Pure rules of the VVBC menus (docs/development/menu.md): reading the VRChat menu state
    // from a collider count, the view-relative placement of the Quick Menu panel and of a
    // summoned Main Menu, follow smoothing and the throw decision. No state, no Unity objects.
    public static class MenuMath
    {
        public const int MenuClosed = 0;
        public const int MenuQuick = 1;
        public const int MenuMain = 2;

        // The VRChat menu a count of InternalUI colliders around the view stands for. Both bands
        // are inclusive; the Quick Menu band is checked first, so overlapping bands favour it.
        public static int ClassifyMenu(int colliders, int quickMin, int quickMax, int mainMin, int mainMax)
        {
            if (colliders >= quickMin && colliders <= quickMax) return MenuQuick;
            if (colliders >= mainMin && colliders <= mainMax) return MenuMain;
            return MenuClosed;
        }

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

        // The Quick Menu panel: an offset in the view's own axes (x right, y up, z ahead).
        public static Vector3 PanelPosition(Vector3 viewPosition, Quaternion viewRotation, float distance, float right, float up)
        {
            return viewPosition + viewRotation * new Vector3(right, up, distance);
        }

        public static Quaternion PanelRotation(Quaternion viewRotation, Vector3 rotationOffsetEuler)
        {
            return viewRotation * Quaternion.Euler(rotationOffsetEuler);
        }

        // Exponential smoothing factor for one frame: 1 follows at once, near 0 barely moves.
        public static float FollowFactor(float deltaSeconds, float smoothSeconds)
        {
            if (smoothSeconds <= 0f || deltaSeconds <= 0f) return 1f;
            return 1f - Mathf.Exp(-deltaSeconds / smoothSeconds);
        }

        // One follow step of a position: a target within `deadzone` metres of the current position
        // is ignored (small head tremor), anything further is approached by the follow factor.
        public static Vector3 FollowPosition(Vector3 current, Vector3 target, float factor, float deadzone)
        {
            if ((target - current).sqrMagnitude <= deadzone * deadzone) return current;
            return Vector3.Lerp(current, target, factor);
        }

        public static Quaternion FollowRotation(Quaternion current, Quaternion target, float factor, float deadzoneDegrees)
        {
            if (Quaternion.Angle(current, target) <= deadzoneDegrees) return current;
            return Quaternion.Slerp(current, target, factor);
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
