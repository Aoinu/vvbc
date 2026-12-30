// Written by the repository tool menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class TutorialPitchingBehaviour
{
    public const int TextChoose = 0;
    public const int TextBreaking = 1;
    public const int TextDone = 2;
    public const int TextNext = 3;
    public const int TextHintPlate = 4;
    public const int TextHintArm = 5;
    public const int TextOutside = 6;
    public const int TextTypes = 7;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Choose the {0}, then a location",
        "Throw the {0}",
        "You threw 3 pitches: {0}",
        "On to the next place",
        "It missed the plate. Let go at the plate",
        "The arm is slow. Swing a little faster",
        "Outside",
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
    };
}
