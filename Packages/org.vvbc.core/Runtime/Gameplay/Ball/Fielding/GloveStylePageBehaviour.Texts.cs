// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class GloveStylePageBehaviour
{
    public const int TextFielderGlove = 0;
    public const int TextCatcherMitt = 1;
    public const int TextFirstBaseMitt = 2;
    public const int TextBlack = 3;
    public const int TextTan = 4;
    public const int TextPreparing = 5;
    public const int TextLater = 6;
    public const int TextByPosition = 7;
    public const int TextDeadBallOnly = 8;
    public const int TextUrlHint = 9;
    public const int TextPictureOff = 10;
    public const int TextLoading = 11;
    public const int TextLoaded = 12;
    public const int TextBlocked = 13;
    public const int TextFailed = 14;
    public const int TextDropped = 15;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Fielder's Glove",
        "Catcher's Mitt",
        "First Base Mitt",
        "Black",
        "Tan",
        "Your glove is getting ready",
        "Changes to {0} once you let go of the ball",
        "Set by your position during a match",
        "Change it while the ball is dead",
        "PNG or JPG, up to 2048 px a side",
        "The picture is off",
        "Loading",
        "Using the picture",
        "Turn on \"Allow Untrusted URLs\" in VRChat to use it",
        "Could not load it {0}",
        "Taken off: too many pictures are in use",
    };
}
