// Written by the repository tool menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class ProfilePageBehaviour
{
    public const int TextNone = 0;
    public const int TextNoneNote = 1;
    public const int TextOwnLoading = 2;
    public const int TextInUse = 3;
    public const int TextOwnFailed = 4;
    public const int TextOff = 5;
    public const int TextRemove = 6;
    public const int TextRemoveAgain = 7;
    public const int TextRestoring = 8;
    public const int TextIdle = 9;
    public const int TextQueued = 10;
    public const int TextLoading = 11;
    public const int TextReady = 12;
    public const int TextReadyUnlisted = 13;
    public const int TextBadFormat = 14;
    public const int TextBlocked = 15;
    public const int TextNotPicture = 16;
    public const int TextFailed = 17;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "None",
        "Your batting order number is shown instead",
        "Loading",
        "In use",
        "Could not load",
        "You switched pictures off in Settings / Display",
        "Remove",
        "Press again to remove",
        "Loading your saved picture...",
        "A square (1:1) PNG or JPG, 512 x 512 recommended",
        "Waiting to load... (one picture every 5 seconds)",
        "Loading...",
        "Ready. Only you see it until you press USE.",
        "Ready, but others may not see it: this host is not on VRChat's list.",
        "Enter an address that starts with https://",
        "VRChat blocked this host. Use one of the hosts in HOW TO.",
        "This is not a picture, or it is over 2048 x 2048. Copy the address of the image itself, not of its page.",
        "Could not load it. Check the address and try again.",
    };
}
