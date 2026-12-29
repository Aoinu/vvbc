// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class RecordPageBehaviour
{
    public const int TextNotReady = 0;
    public const int TextUmpireOnly = 1;
    public const int TextCollecting = 2;
    public const int TextByHand = 3;
    public const int TextCorrected = 4;
    public const int TextPitch = 5;
    public const int TextNoPitch = 6;
    public const int TextReceived = 7;
    public const int TextRefused = 8;
    public const int TextMissing = 9;
    public const int TextWritten = 10;
    public const int TextOwnStopped = 11;
    public const int TextOthersStopped = 12;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Not available here",
        "Umpire only",
        "Collecting",
        "Collected by hand",
        "After a correction",
        "{0}, pitch {1}",
        "{0}, no pitch",
        "Received {0} of {1}",
        "refused {0}",
        "missing {0}",
        "Written to this PC's VRChat log",
        "Your swings are not judged any more. Rejoin the world.",
        "Swings not judged any more (ask them to rejoin the world):{0}",
    };
}
