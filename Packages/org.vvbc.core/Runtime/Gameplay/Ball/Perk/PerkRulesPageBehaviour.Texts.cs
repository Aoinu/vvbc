// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class PerkRulesPageBehaviour
{
    public const int TextStage = 0;
    public const int TextBanned = 6;
    public const int TextFree = 7;
    public const int TextReset = 8;
    public const int TextResetAgain = 9;
    public const int TextUmpireOnly = 10;
    public const int TextNotReady = 11;
    public const int TextRefused = 12;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Weaker", // stage.debuff
        "Normal", // stage.standard
        "I", // stage.one
        "II", // stage.two
        "III", // stage.three
        "ON", // stage.on
        "Banned",
        "Free",
        "Back to defaults",
        "Press again to reset",
        "Umpire only",
        "Not available here",
        "Could not change it",
    };
}
