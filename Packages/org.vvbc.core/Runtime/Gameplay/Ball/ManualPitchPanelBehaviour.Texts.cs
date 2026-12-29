// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class ManualPitchPanelBehaviour
{
    public const int TextHeight = 0;
    public const int TextRight = 1;
    public const int TextLeft = 2;
    public const int TextForward = 3;
    public const int TextBack = 4;
    public const int TextNoFeet = 5;
    public const int TextReset = 6;
    public const int TextLeftMound = 7;
    public const int TextHowToMove = 8;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "{0} m high",
        "{0} m right",
        "{0} m left",
        "{0} m forward",
        "{0} m back",
        "This avatar has no foot bones: works as with Mound",
        "Back to the default position",
        "You left the mound: it went back",
        "On a mound with the glove on, grab the plate to move it (VR)",
    };
}
