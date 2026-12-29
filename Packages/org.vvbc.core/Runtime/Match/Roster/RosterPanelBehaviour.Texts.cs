// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class RosterPanelBehaviour
{
    public const int TextEntry = 0;
    public const int TextOpen = 1;
    public const int TextPending = 2;
    public const int TextSyncing = 3;
    public const int TextFirst = 4;
    public const int TextSecond = 5;
    public const int TextLocked = 6;
    public const int TextMine = 7;
    public const int TextMinePitcher = 8;
    public const int TextRetrying = 9;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Entry",
        "Entry",
        "Pending…",
        "Syncing…",
        "bats first",
        "bats second",
        "No roster changes during PLAY",
        "{0} {1}, batting {2}",
        "{0} {1}, the DH bats for you",
        "Sending again",
    };
}
