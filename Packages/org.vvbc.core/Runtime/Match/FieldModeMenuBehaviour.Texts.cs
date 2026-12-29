// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class FieldModeMenuBehaviour
{
    public const int TextPractice = 0;
    public const int TextMatch = 1;
    public const int TextSyncing = 2;
    public const int TextUmpireOnly = 3;
    public const int TextLive = 4;
    public const int TextInProgress = 5;
    public const int TextAiIfEmpty = 6;
    public const int TextAiAlways = 7;
    public const int TextAiOff = 8;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Practice mode",
        "Match mode",
        "Syncing…",
        "Umpire only",
        "Live play: only during time",
        "Not while a match is in progress",
        "If empty",
        "Always",
        "Off",
    };
}
