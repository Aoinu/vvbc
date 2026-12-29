// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class LocalLaneSwitchBehaviour
{
    public const int TextBatting = 0;
    public const int TextPitching = 1;
    public const int TextStart = 2;
    public const int TextStop = 3;
    public const int TextStartBatting = 4;
    public const int TextStopBatting = 5;
    public const int TextStartPitching = 6;
    public const int TextStopPitching = 7;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "BATTING",
        "PITCHING",
        "START",
        "STOP",
        "Start batting practice",
        "Stop batting practice",
        "Start pitching practice",
        "Stop pitching practice",
    };
}
