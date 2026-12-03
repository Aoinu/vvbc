using Tsukimi;
using UnityEngine;

// The 27 knock presets of one field: nine positions x Fly / Liner / Grounder, each the five
// centres and five random widths of a shot (KnockMath order). Index = position * 3 + type.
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

    // Rows: P, C, 1B, 2B, 3B, SS, LF, CF, RF; columns: Fly, Liner, Grounder.
    [Tooltip("Launch speed, km/h, per preset (position * 3 + type: Fly, Liner, Grounder).")]
    public float[] speedKmh = {
        70f, 90f, 68f,
        81f, 47f, 20f,
        86f, 121f, 78f,
        103f, 136f, 89f,
        83f, 118f, 76f,
        103f, 136f, 89f,
        129f, 186f, 132f,
        132f, 190f, 134f,
        129f, 186f, 132f
    };
    [Tooltip("Launch angle, degrees above horizontal.")]
    public float[] launchAngle = {
        70f, 8f, -8f,
        80f, 16f, -10f,
        62f, 8f, -5f,
        62f, 8f, -5f,
        62f, 8f, -5f,
        62f, 8f, -5f,
        30f, 9f, -3f,
        30f, 9f, -3f,
        30f, 9f, -3f
    };
    [Tooltip("Direction, degrees: 0 centre field, + right field.")]
    public float[] direction = {
        0f, 0f, 0f,
        161.6f, 0f, 7.1f,
        38.9f, 38.9f, 38.9f,
        15f, 15f, 15f,
        -38.7f, -38.7f, -38.7f,
        -15f, -15f, -15f,
        -29.4f, -29.4f, -29.4f,
        0f, 0f, 0f,
        29.4f, 29.4f, 29.4f
    };
    [Tooltip("Spin rate, rpm.")]
    public float[] spinRpm = {
        2500f, 1500f, 1200f,
        2500f, 1500f, 300f,
        2500f, 1500f, 1200f,
        2500f, 1500f, 1200f,
        2500f, 1500f, 1200f,
        2500f, 1500f, 1200f,
        2200f, 1500f, 1200f,
        2200f, 1500f, 1200f,
        2200f, 1500f, 1200f
    };
    [Tooltip("Spin axis roll, degrees: 0 backspin, 180 topspin, +90 breaks right.")]
    public float[] spinRoll = {
        0f, 0f, 180f,
        0f, 0f, 180f,
        0f, 0f, 180f,
        0f, 0f, 180f,
        0f, 0f, 180f,
        0f, 0f, 180f,
        0f, 0f, 180f,
        0f, 0f, 180f,
        0f, 0f, 180f
    };
    public float[] speedWidth = {
        3f, 3f, 4f,
        3f, 3f, 2f,
        3f, 3f, 4f,
        3f, 3f, 4f,
        3f, 3f, 4f,
        3f, 3f, 4f,
        4f, 3f, 4f,
        4f, 3f, 4f,
        4f, 3f, 4f
    };
    public float[] angleWidth = {
        2f, 2f, 1f,
        2f, 2f, 2f,
        3f, 2f, 1f,
        3f, 2f, 1f,
        3f, 2f, 1f,
        3f, 2f, 1f,
        3f, 2f, 1f,
        3f, 2f, 1f,
        3f, 2f, 1f
    };
    public float[] directionWidth = {
        5f, 3f, 4f,
        8f, 3f, 8f,
        4f, 3f, 4f,
        4f, 3f, 4f,
        4f, 3f, 4f,
        4f, 3f, 4f,
        3f, 3f, 3f,
        3f, 3f, 3f,
        3f, 3f, 3f
    };
    public float[] spinWidth = {
        200f, 150f, 150f,
        200f, 150f, 50f,
        200f, 150f, 150f,
        200f, 150f, 150f,
        200f, 150f, 150f,
        200f, 150f, 150f,
        200f, 150f, 150f,
        200f, 150f, 150f,
        200f, 150f, 150f
    };
    public float[] rollWidth = {
        10f, 10f, 10f,
        10f, 10f, 10f,
        10f, 10f, 10f,
        10f, 10f, 10f,
        10f, 10f, 10f,
        10f, 10f, 10f,
        10f, 10f, 10f,
        10f, 10f, 10f,
        10f, 10f, 10f
    };

    // Whether every array holds every preset.
    public bool IsComplete()
    {
        return Full(speedKmh) && Full(launchAngle) && Full(direction) && Full(spinRpm) && Full(spinRoll) &&
            Full(speedWidth) && Full(angleWidth) && Full(directionWidth) && Full(spinWidth) && Full(rollWidth);
    }

    private bool Full(float[] values) { return values != null && values.Length >= PresetCount; }

    // Writes the preset's ten values (centres, then widths) into values; false for an unknown preset.
    public bool Read(int preset, float[] values)
    {
        if (preset < 0 || preset >= PresetCount || values == null || values.Length < 10 || !IsComplete()) return false;
        values[0] = speedKmh[preset];
        values[1] = launchAngle[preset];
        values[2] = direction[preset];
        values[3] = spinRpm[preset];
        values[4] = spinRoll[preset];
        values[5] = speedWidth[preset];
        values[6] = angleWidth[preset];
        values[7] = directionWidth[preset];
        values[8] = spinWidth[preset];
        values[9] = rollWidth[preset];
        return true;
    }
}
