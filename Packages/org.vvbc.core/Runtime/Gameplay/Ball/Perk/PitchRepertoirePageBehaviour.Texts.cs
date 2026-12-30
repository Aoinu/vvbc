// Written by the repository tool menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class PitchRepertoirePageBehaviour
{
    public const int TextPitch = 0;
    public const int TextLoading = 10;
    public const int TextRefused = 11;
    public const int TextEmpty = 12;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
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
        "Loading your saved data",
        "Could not change it",
        "Empty",
    };
}
