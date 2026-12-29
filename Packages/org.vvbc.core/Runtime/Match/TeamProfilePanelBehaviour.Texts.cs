// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class TeamProfilePanelBehaviour
{
    public const int TextNone = 0;
    public const int TextLoading = 1;
    public const int TextBlocked = 2;
    public const int TextFailed = 3;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "None",
        "Loading",
        "URL not allowed",
        "Could not load",
    };
}
