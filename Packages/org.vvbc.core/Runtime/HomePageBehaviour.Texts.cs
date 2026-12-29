// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class HomePageBehaviour
{
    public const int TextOpen = 0;
    public const int TextPlace = 1;
    public const int TextOff = 2;
    public const int TextOffShort = 3;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "{0} open",
        "{0}, batting {1}",
        "Not in force",
        "Not in force, {0} short",
    };
}
