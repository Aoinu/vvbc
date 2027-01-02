// Written by the repository tool menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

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
    public const int TextFull = 11;
    public const int TextUnavailable = 12;
    public const int TextConflict = 13;
    public const int TextPitchTitle = 14;
    public const int TextRandom = 15;
    public const int TextInOrder = 16;
    public const int TextAfterCatch = 17;
    public const int TextOnTimer = 18;
    public const int TextPitch = 19;
    public const int TextParameter = 29;
    public const int TextLow = 45;
    public const int TextHigh = 61;
    public const int TextForm = 77;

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
        "The list is full (10 pitches)",
        "Could not change it (waiting for data)",
        "Someone else changed it first",
        "Pitch {0}",
        "Random",
        "In order",
        "{0} s after a catch",
        "Every {0} s",
        "4-Seam 4SFB", // pitch.FF
        "2-Seam 2SFB", // pitch.FT
        "Sinker SNK", // pitch.SI
        "Cutter CUT", // pitch.FC
        "Slider SL", // pitch.SL
        "Sweeper SWP", // pitch.ST
        "Curve CB", // pitch.CU
        "Splitter SPL", // pitch.FS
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
        "Overhand R1", // pitchForm.overR1
        "Overhand R2", // pitchForm.overR2
        "Overhand R3", // pitchForm.overR3
        "Overhand R4", // pitchForm.overR4
        "Overhand R5", // pitchForm.overR5
        "Overhand L1", // pitchForm.overL1
        "Overhand L2", // pitchForm.overL2
        "Overhand L3", // pitchForm.overL3
        "Overhand L4", // pitchForm.overL4
        "Underhand R1", // pitchForm.underR1
    };
}
