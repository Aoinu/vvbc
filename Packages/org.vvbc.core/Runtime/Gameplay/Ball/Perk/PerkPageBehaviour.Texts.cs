// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class PerkPageBehaviour
{
    public const int TextPerk = 0;
    public const int TextStage = 17;
    public const int TextBanned = 23;
    public const int TextFree = 24;
    public const int TextShort = 25;
    public const int TextLoading = 26;
    public const int TextSlotsFull = 27;
    public const int TextHasBanned = 28;
    public const int TextRefused = 29;
    public const int TextClear = 30;
    public const int TextClearAgain = 31;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Bunt", // perk.Bunt
        "Homing", // perk.Homing
        "Batted ball speed", // perk.BattedBallSpeed
        "Sweet spot", // perk.SweetSpotTolerance
        "Contact range", // perk.ContactRange
        "Timing window", // perk.TimingTolerance
        "Pitch speed", // perk.PitchSpeed
        "Spin", // perk.Spin
        "Control", // perk.Control
        "Repertoire", // perk.PitchRepertoire
        "Top speed", // perk.MaxSpeed
        "Acceleration", // perk.Acceleration
        "Jump", // perk.Jump
        "Catch radius", // perk.CatchRadius
        "Throw speed", // perk.ThrowSpeed
        "Pitch path", // perk.PitchFade
        "Landing spot", // perk.LandingIndicator
        "Weaker", // stage.debuff
        "Normal", // stage.standard
        "I", // stage.one
        "II", // stage.two
        "III", // stage.three
        "ON", // stage.on
        "Banned",
        "Free",
        "{0} short",
        "Loading your saved data",
        "Up to {0} upgrades",
        "A chosen perk is banned: {0}",
        "Could not change it",
        "Clear",
        "Press again to clear",
    };
}
