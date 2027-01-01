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
    public const int TextPalmTurn = 7;
    public const int TextPalmFront = 8;
    public const int TextPalmAny = 9;
    public const int TextSideGlove = 10;
    public const int TextSideArm = 11;
    public const int TextRelease = 12;
    public const int TextGood = 13;
    public const int TextPalmFix = 14;
    public const int TextPalmUp = 15;
    public const int TextEarly = 16;
    public const int TextLate = 17;
    public const int TextHintPalm = 18;
    public const int TextVerdictGood = 19;
    public const int TextVerdictPalm = 20;
    public const int TextVerdictUp = 21;
    public const int TextVerdictEarly = 22;
    public const int TextVerdictLate = 23;
    public const int TextTypes = 24;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Choose the {0}, then a location",
        "Throw the {0}",
        "You threw the {0}",
        "On to the next place",
        "It missed the release plate. Let go at the mark",
        "The arm is slow. Swing a little faster",
        "Outside",
        "From the catcher, turn the palm about {0}° to the {1}",
        "Face the palm to the catcher",
        "The palm may face any way",
        "glove side",
        "throwing-arm side",
        "Let go at the mark",
        "Good",
        "About {0}° more to the {1}\nThis way it breaks less",
        "Tipped up too far. Lower it\nThis way it breaks less",
        "Early. Wait for the mark\nIt strays from your aim",
        "Late. Let go at the mark\nIt strays from your aim",
        "The palm first: match it to the blue line",
        "Good pitch!",
        "Palm: about {0}° more to the {1}",
        "The palm is tipped up too far",
        "Good palm. Let go later",
        "Good palm. Let go earlier",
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
