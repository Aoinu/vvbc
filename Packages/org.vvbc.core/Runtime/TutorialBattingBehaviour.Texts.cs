// Written by the repository tool menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class TutorialBattingBehaviour
{
    public const int TextDone = 0;
    public const int TextNext = 1;
    public const int TextHintEarly = 2;
    public const int TextHintLate = 3;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "You hit 3 balls",
        "On to the next place",
        "A little early. Wait for the ball",
        "A little late. Start the swing sooner",
    };
}
