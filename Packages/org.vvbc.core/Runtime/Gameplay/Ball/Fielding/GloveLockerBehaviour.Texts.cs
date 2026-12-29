// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class GloveLockerBehaviour
{
    public const int TextAuto = 0;
    public const int TextSaved = 1;
    public const int TextPreparing = 2;
    public const int TextHoldsBall = 3;
    public const int TextNotNow = 4;
    public const int TextEquipLater = 5;
    public const int TextUnequipLater = 6;
    public const int TextAutomatic = 7;
    public const int TextSave = 8;
    public const int TextSaveIn = 9;
    public const int TextGrab = 10;
    public const int TextGrabFine = 11;
    public const int TextRelease = 12;
    public const int TextTooFar = 13;
    public const int TextTooFarFine = 14;
    public const int TextRejected = 15;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Auto",
        "Saved",
        "Your glove is getting ready",
        "Let go of the ball to change it",
        "Position and size: fielders only, during TIME",
        "Goes on once you let go of the ball",
        "Comes off once you let go of the ball",
        "Follows your roster spot during a match",
        "Save",
        "Save ({0})",
        "Grab it with your throwing hand",
        "Grab it to fine-tune this glove only",
        "Let go where it fits",
        "Too far from your hand (up to {0} m)",
        "Too far from the base position (up to {0} m, {1}°)",
        "Could not save",
    };
}
