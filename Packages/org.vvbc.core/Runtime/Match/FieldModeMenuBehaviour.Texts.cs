// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class FieldModeMenuBehaviour
{
    public const int TextPractice = 0;
    public const int TextLiveNow = 1;
    public const int TextDeadNow = 2;
    public const int TextSyncing = 3;
    public const int TextUmpireOnly = 4;
    public const int TextLive = 5;
    public const int TextInProgress = 6;
    public const int TextAiIfEmpty = 7;
    public const int TextAiAlways = 8;
    public const int TextAiOff = 9;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Practice mode",
        "In PLAY",
        "In TIME",
        "Syncing…",
        "Umpire only",
        "Not during PLAY",
        "Not while a match is in progress",
        "AUTO",
        "Always",
        "Off",
    };
}
