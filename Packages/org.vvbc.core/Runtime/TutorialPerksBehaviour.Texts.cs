// Written by the repository tool menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class TutorialPerksBehaviour
{
    public const int TextDone = 0;
    public const int TextOver = 1;
    public const int TextHoming = 2;
    public const int TextControl = 3;
    public const int TextShort = 4;
    public const int TextBanned = 5;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "{0} III is on",
        "That is everything",
        "Contact assist",
        "Control",
        "{0} short",
        "Banned by the umpire for now",
    };
}
