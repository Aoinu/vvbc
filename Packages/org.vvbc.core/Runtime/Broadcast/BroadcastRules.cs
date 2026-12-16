using UnityEngine;

// Pure rules of the broadcast camera (docs/development/broadcast-camera.md): the RenderTexture
// sizes of the resolution setting, the nearest fielder a follow shot frames with the ball, and
// the play-over and fit-volume tests. No state; tested from BroadcastDirectorBehaviour.Rules.Tests.cs.
public static class BroadcastRules
{
    public const int Resolution720 = 0;
    public const int Resolution1080 = 1;
    public const int Resolution4K = 2;
    public const int DefaultResolution = Resolution1080;

    // A stored value outside the three settings falls back to the default.
    public static int ClampResolution(int resolution)
    {
        return resolution < Resolution720 || resolution > Resolution4K ? DefaultResolution : resolution;
    }

    public static int Width(int resolution)
    {
        return resolution == Resolution720 ? 1280 : resolution == Resolution4K ? 3840 : 1920;
    }

    public static int Height(int resolution)
    {
        return resolution == Resolution720 ? 720 : resolution == Resolution4K ? 2160 : 1080;
    }

    // The key of the candidate nearest to `target` on the ground plane. The current one is kept
    // unless another is nearer by more than `hysteresis` metres, so the framing does not flip
    // between two fielders at about the same distance. Keys are never 0; 0 = no candidate.
    public static int PickNearest(Vector3[] positions, int[] keys, int count, Vector3 target, int current, float hysteresis)
    {
        int best = 0;
        float bestDistance = float.MaxValue;
        float currentDistance = -1f;
        for (int i = 0; i < count; i++)
        {
            float dx = positions[i].x - target.x;
            float dz = positions[i].z - target.z;
            float distance = Mathf.Sqrt(dx * dx + dz * dz);
            if (keys[i] == current) currentDistance = distance;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = keys[i];
            }
        }
        if (current != 0 && currentDistance >= 0f && best != current && currentDistance - bestDistance <= hysteresis) return current;
        return best;
    }

    // A held ball within `radius` of the pitching plate on the ground plane: the play is over.
    public static bool AtPlate(Vector3 ball, Vector3 plate, float radius)
    {
        float dx = ball.x - plate.x;
        float dz = ball.z - plate.z;
        return dx * dx + dz * dz <= radius * radius;
    }

    // A point in the local space of the fit volume (a unit cube scaled by its transform) is inside it.
    public static bool InsideUnitBox(Vector3 local)
    {
        return local.x >= -0.5f && local.x <= 0.5f && local.y >= -0.5f && local.y <= 0.5f && local.z >= -0.5f && local.z <= 0.5f;
    }
}
