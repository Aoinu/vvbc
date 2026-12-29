// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class PitchRepertoirePageBehaviour
{
    public const int TextPitch = 0;
    public const int TextLoading = 10;
    public const int TextFull = 11;
    public const int TextLocked = 12;
    public const int TextRefused = 13;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "4-seam FF", // pitch.FF
        "2-seam FT", // pitch.FT
        "Sinker SI", // pitch.SI
        "Cutter FC", // pitch.FC
        "Slider SL", // pitch.SL
        "Sweeper ST", // pitch.ST
        "Curve CU", // pitch.CU
        "Splitter FS", // pitch.FS
        "Changeup CH", // pitch.CH
        "Knuckle KN", // pitch.KN
        "Loading your saved data",
        "Up to {0} pitches: take one out first",
        "{0} cannot be thrown: your repertoire is smaller now",
        "Could not change it",
    };
}
