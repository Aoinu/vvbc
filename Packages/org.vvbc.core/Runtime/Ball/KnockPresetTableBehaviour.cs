using Tsukimi;
using UnityEngine;

// The 27 knock presets of one field: nine positions x Fly / Liner / Grounder, each the five
// minimums and five maximums of a shot (KnockMath order). Index = position * 3 + type.
// The defaults were tuned with the existing flight model for a regulation field whose knock
// origin stands at home plate facing centre field (Tools > VVBC > Knock > Verify Presets checks
// them against the open scene's ground); adjust them per stadium in the Inspector.
// Nothing here is synced: loading a preset sends its values through AutomaticKnockBehaviour.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class KnockPresetTableBehaviour : TsukimiBehaviour
{
    public const int PositionCount = 9;
    public const int TypeCount = 3;
    public const int PresetCount = PositionCount * TypeCount;
    public const int Pitcher = 0, Catcher = 1, First = 2, Second = 3, Third = 4, Short = 5, Left = 6, Center = 7, Right = 8;
    public const int Fly = 0, Liner = 1, Grounder = 2;

    // Rows: P, C, 1B, 2B, 3B, SS, LF, CF, RF; columns: Fly, Liner, Grounder. Each shot is drawn
    // uniformly between a parameter's minimum and maximum; the roll range runs from its minimum up
    // to its maximum and may pass through 180 (topspin 170 .. -170).
    [Tooltip("Launch speed minimum, km/h, per preset (position * 3 + type: Fly, Liner, Grounder).")]
    public float[] speedMinKmh = {
        67f, 87f, 64f,
        78f, 44f, 20f,
        83f, 118f, 74f,
        100f, 133f, 85f,
        80f, 115f, 72f,
        100f, 133f, 85f,
        125f, 183f, 128f,
        128f, 187f, 130f,
        125f, 183f, 128f
    };
    [Tooltip("Launch angle minimum, degrees above horizontal.")]
    public float[] angleMin = {
        68f, 6f, -9f,
        78f, 14f, -10f,
        59f, 6f, -6f,
        59f, 6f, -6f,
        59f, 6f, -6f,
        59f, 6f, -6f,
        27f, 7f, -4f,
        27f, 7f, -4f,
        27f, 7f, -4f
    };
    [Tooltip("Direction minimum, degrees: 0 centre field, + right field.")]
    public float[] directionMin = {
        -5f, -3f, -4f,
        153.6f, -3f, -0.9f,
        34.9f, 35.9f, 34.9f,
        11f, 12f, 11f,
        -42.7f, -41.7f, -42.7f,
        -19f, -18f, -19f,
        -32.4f, -32.4f, -32.4f,
        -3f, -3f, -3f,
        26.4f, 26.4f, 26.4f
    };
    [Tooltip("Spin rate minimum, rpm.")]
    public float[] spinMinRpm = {
        2300f, 1350f, 1050f,
        2300f, 1350f, 250f,
        2300f, 1350f, 1050f,
        2300f, 1350f, 1050f,
        2300f, 1350f, 1050f,
        2300f, 1350f, 1050f,
        2000f, 1350f, 1050f,
        2000f, 1350f, 1050f,
        2000f, 1350f, 1050f
    };
    [Tooltip("Spin axis roll range start, degrees: 0 backspin, 180 topspin, +90 breaks right.")]
    public float[] rollMin = {
        -10f, -10f, 170f,
        -10f, -10f, 170f,
        -10f, -10f, 170f,
        -10f, -10f, 170f,
        -10f, -10f, 170f,
        -10f, -10f, 170f,
        -10f, -10f, 170f,
        -10f, -10f, 170f,
        -10f, -10f, 170f
    };
    [Tooltip("Launch speed maximum, km/h.")]
    public float[] speedMaxKmh = {
        73f, 93f, 72f,
        84f, 50f, 22f,
        89f, 124f, 82f,
        106f, 139f, 93f,
        86f, 121f, 80f,
        106f, 139f, 93f,
        133f, 189f, 136f,
        136f, 193f, 138f,
        133f, 189f, 136f
    };
    [Tooltip("Launch angle maximum, degrees above horizontal.")]
    public float[] angleMax = {
        72f, 10f, -7f,
        82f, 18f, -8f,
        65f, 10f, -4f,
        65f, 10f, -4f,
        65f, 10f, -4f,
        65f, 10f, -4f,
        33f, 11f, -2f,
        33f, 11f, -2f,
        33f, 11f, -2f
    };
    [Tooltip("Direction maximum, degrees.")]
    public float[] directionMax = {
        5f, 3f, 4f,
        169.6f, 3f, 15.1f,
        42.9f, 41.9f, 42.9f,
        19f, 18f, 19f,
        -34.7f, -35.7f, -34.7f,
        -11f, -12f, -11f,
        -26.4f, -26.4f, -26.4f,
        3f, 3f, 3f,
        32.4f, 32.4f, 32.4f
    };
    [Tooltip("Spin rate maximum, rpm.")]
    public float[] spinMaxRpm = {
        2700f, 1650f, 1350f,
        2700f, 1650f, 350f,
        2700f, 1650f, 1350f,
        2700f, 1650f, 1350f,
        2700f, 1650f, 1350f,
        2700f, 1650f, 1350f,
        2400f, 1650f, 1350f,
        2400f, 1650f, 1350f,
        2400f, 1650f, 1350f
    };
    [Tooltip("Spin axis roll range end, degrees (a range below its start passes through 180).")]
    public float[] rollMax = {
        10f, 10f, -170f,
        10f, 10f, -170f,
        10f, 10f, -170f,
        10f, 10f, -170f,
        10f, 10f, -170f,
        10f, 10f, -170f,
        10f, 10f, -170f,
        10f, 10f, -170f,
        10f, 10f, -170f
    };

    // Whether every array holds every preset.
    public bool IsComplete()
    {
        return Full(speedMinKmh) && Full(angleMin) && Full(directionMin) && Full(spinMinRpm) && Full(rollMin) &&
            Full(speedMaxKmh) && Full(angleMax) && Full(directionMax) && Full(spinMaxRpm) && Full(rollMax);
    }

    private bool Full(float[] values) { return values != null && values.Length >= PresetCount; }

    // Writes the preset's ten values (minimums, then maximums) into values; false for an unknown preset.
    public bool Read(int preset, float[] values)
    {
        if (preset < 0 || preset >= PresetCount || values == null || values.Length < 10 || !IsComplete()) return false;
        values[0] = speedMinKmh[preset];
        values[1] = angleMin[preset];
        values[2] = directionMin[preset];
        values[3] = spinMinRpm[preset];
        values[4] = rollMin[preset];
        values[5] = speedMaxKmh[preset];
        values[6] = angleMax[preset];
        values[7] = directionMax[preset];
        values[8] = spinMaxRpm[preset];
        values[9] = rollMax[preset];
        return true;
    }
}
