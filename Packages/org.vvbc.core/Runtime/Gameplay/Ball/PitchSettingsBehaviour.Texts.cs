// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class PitchSettingsBehaviour
{
    public const int TextStart = 0;
    public const int TextStop = 1;
    public const int TextStopped = 2;
    public const int TextMatch = 3;
    public const int TextAwaiting = 4;
    public const int TextResetting = 5;
    public const int TextHeld = 6;
    public const int TextPreparing = 7;
    public const int TextScheduled = 8;
    public const int TextSyncing = 9;
    public const int TextNext = 10;
    public const int TextZone = 11;
    public const int TextAllZones = 12;
    public const int TextNew = 13;
    public const int TextEdit = 14;
    public const int TextRemoved = 15;
    public const int TextNoZone = 16;
    public const int TextSaving = 17;
    public const int TextFull = 18;
    public const int TextUnavailable = 19;
    public const int TextConflict = 20;
    public const int TextPitch = 21;
    public const int TextParameter = 31;
    public const int TextLow = 47;
    public const int TextHigh = 63;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Start",
        "Stop",
        "Stopped",
        "Match in progress",
        "Waiting for the hit",
        "Next ball in",
        "Let go of the ball",
        "Preparing",
        "Pitching",
        "Syncing",
        "Next",
        "Zone {0}",
        "All zones",
        "Add a pitch",
        "Pitch {0}",
        "Removed (saving adds it)",
        "None picked: 5",
        "Saving",
        "The list is full (10 pitches)",
        "Waiting for data. Save again",
        "Someone changed the list. Save again",
        "4-seam FF", // pitch.FF
        "2-seam FT", // pitch.FT
        "Sinker SI", // pitch.SI
        "Cutter FC", // pitch.FC
        "Slider SL", // pitch.SL
        "Sweeper ST", // pitch.ST
        "Curve CU", // pitch.CU
        "Splitter FS", // pitch.FS
        "Changeup CH", // pitch.CH
        "Knuckle KN", // pitch.KN
        "Run", // parameter.FT
        "Break", // parameter.SI1
        "Direction", // parameter.SI2
        "Cut", // parameter.FC
        "Velocity", // parameter.SL1
        "Break", // parameter.SL2
        "Shape", // parameter.SL3
        "Shape", // parameter.ST
        "Axis", // parameter.CU1
        "Tempo", // parameter.CU2
        "Arm-side run", // parameter.FS
        "Tempo", // parameter.CH1
        "Direction", // parameter.CH2
        "Flutter rate", // parameter.KN1
        "Direction", // parameter.KN2
        "Flutter size", // parameter.KN3
        "Small", // parameterLow.FT
        "Small", // parameterLow.SI1
        "Run", // parameterLow.SI2
        "Small", // parameterLow.FC
        "Slow", // parameterLow.SL1
        "Small", // parameterLow.SL2
        "Horizontal", // parameterLow.SL3
        "Sweep", // parameterLow.ST
        "Drop", // parameterLow.CU1
        "Normal", // parameterLow.CU2
        "Small", // parameterLow.FS
        "Firm", // parameterLow.CH1
        "Arm side", // parameterLow.CH2
        "Slow", // parameterLow.KN1
        "Glove side", // parameterLow.KN2
        "Small", // parameterLow.KN3
        "Large", // parameterHigh.FT
        "Large", // parameterHigh.SI1
        "Sink", // parameterHigh.SI2
        "Large", // parameterHigh.FC
        "Fast", // parameterHigh.SL1
        "Large", // parameterHigh.SL2
        "Vertical", // parameterHigh.SL3
        "Lift", // parameterHigh.ST
        "Slurve", // parameterHigh.CU1
        "Slow", // parameterHigh.CU2
        "Large", // parameterHigh.FS
        "Slow", // parameterHigh.CH1
        "Down", // parameterHigh.CH2
        "Fast", // parameterHigh.KN1
        "Arm side", // parameterHigh.KN2
        "Large", // parameterHigh.KN3
    };
}
