// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class AutomaticKnockPanelBehaviour
{
    public const int TextBall = 0;
    public const int TextStopped = 3;
    public const int TextSyncing = 4;
    public const int TextPreparing = 5;
    public const int TextInPlay = 6;
    public const int TextHeld = 7;
    public const int TextPitch = 8;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Fly", // practiceBall.1
        "Liner", // practiceBall.2
        "Grounder", // practiceBall.3
        "Stopped",
        "Syncing",
        "Preparing",
        "Ball in play",
        "Once you let go of the ball",
        "Waiting for the pitch",
    };
}
