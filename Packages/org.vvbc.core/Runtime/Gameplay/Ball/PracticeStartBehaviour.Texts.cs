// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class PracticeStartBehaviour
{
    public const int TextBullpen = 0;
    public const int TextField = 1;
    public const int TextHere = 2;
    public const int TextInMatch = 3;
    public const int TextInUse = 4;
    public const int TextTakeOver = 5;
    public const int TextStart = 6;
    public const int TextStop = 7;
    public const int TextStartHere = 8;
    public const int TextToBox = 9;
    public const int TextToMound = 10;
    public const int TextToSpot = 11;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Bullpen {0}",
        "Main field",
        "You are here",
        "Main field: match on",
        "In use by {0}",
        "Press again to stop {0}'s practice",
        "Start",
        "Stop",
        "Start without moving",
        "Go to the box",
        "Go to the mound",
        "Go to {0}",
    };
}
