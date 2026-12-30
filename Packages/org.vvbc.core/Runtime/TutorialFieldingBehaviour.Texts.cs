// Written by the repository tool menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class TutorialFieldingBehaviour
{
    public const int TextDone = 0;
    public const int TextDoneCatch = 1;
    public const int TextNext = 2;
    public const int TextHintCatch = 3;
    public const int TextHintThrow = 4;
    public const int TextHintHold = 5;
    public const int TextHintRelease = 6;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "You can throw to bases and to players",
        "You caught 3 balls",
        "On to the next place",
        "Turn the inside of the glove to the ball",
        "Swing your arm a little faster",
        "Keep the glove-hand grip held while you throw",
        "Let go of the glove-hand grip, then throw",
    };
}
