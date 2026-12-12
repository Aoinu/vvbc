using UnityEngine;

// Barrel judgement of a batted ball (docs/development/batting-result-panel.md#barrel-rule):
// Statcast's barrel zone on exit velocity and launch angle. The table is given by the caller (the
// panel's Inspector arrays, km/h ascending, with the launch-angle range at each speed); between two
// rows the range moves linearly, above the last row the last range holds, below the first never.
// A Bunt is never a barrel.
public static class BarrelRule
{
    // The defaults: 98, 99, 100 and 116 mph.
    public const float Mph98Kmh = 157.715f;
    public const float Mph99Kmh = 159.325f;
    public const float Mph100Kmh = 160.934f;
    public const float Mph116Kmh = 186.684f;

    public static bool IsBarrel(float exitKmh, float launchDegrees, bool bunt,
        float[] speedsKmh, float[] minDegrees, float[] maxDegrees)
    {
        if (bunt || speedsKmh == null || minDegrees == null || maxDegrees == null) return false;
        int count = speedsKmh.Length;
        if (minDegrees.Length < count) count = minDegrees.Length;
        if (maxDegrees.Length < count) count = maxDegrees.Length;
        if (count == 0 || float.IsNaN(exitKmh) || float.IsNaN(launchDegrees)) return false;
        if (exitKmh < speedsKmh[0]) return false;
        float low = minDegrees[count - 1], high = maxDegrees[count - 1];
        for (int i = 1; i < count; i++)
        {
            if (exitKmh > speedsKmh[i]) continue;
            float span = speedsKmh[i] - speedsKmh[i - 1];
            float t = span > 0f ? (exitKmh - speedsKmh[i - 1]) / span : 1f;
            low = Mathf.Lerp(minDegrees[i - 1], minDegrees[i], t);
            high = Mathf.Lerp(maxDegrees[i - 1], maxDegrees[i], t);
            break;
        }
        if (count == 1) { low = minDegrees[0]; high = maxDegrees[0]; }
        return launchDegrees >= low && launchDegrees <= high;
    }
}
