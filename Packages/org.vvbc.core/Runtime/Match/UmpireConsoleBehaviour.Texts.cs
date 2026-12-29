// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class UmpireConsoleBehaviour
{
    public const int TextLive = 0;
    public const int TextDead = 1;
    public const int TextTop = 2;
    public const int TextBottom = 3;
    public const int TextPractice = 4;
    public const int TextPitcher = 5;
    public const int TextSending = 6;
    public const int TextUmpire = 7;
    public const int TextUmpireYou = 8;
    public const int TextUmpireChanged = 9;
    public const int TextTakeOver = 10;
    public const int TextTakeOverAgain = 11;
    public const int TextTakingOver = 12;
    public const int TextUmpiring = 13;
    public const int TextReset = 14;
    public const int TextResetAgain = 15;
    public const int TextVirtualRunner = 16;
    public const int TextSyncing = 17;
    public const int TextWrongBatter = 18;
    public const int TextAttention = 19;
    public const int TextLockPending = 20;
    public const int TextPastBoard = 21;
    public const int TextNotAnswered = 22;
    public const int TextUmpireOnly = 23;
    public const int TextStale = 24;
    public const int TextOnlyInTime = 25;
    public const int TextUmpireChangedDropped = 26;
    public const int TextNoPitcher = 27;
    public const int TextEmptyRow = 28;
    public const int TextBatterOnBase = 29;
    public const int TextNotInOrder = 30;
    public const int TextNeedsUmpire = 31;
    public const int TextMatchOver = 32;
    public const int TextRosterNotReady = 33;
    public const int TextNoBatter = 34;
    public const int TextLockTimeout = 35;
    public const int TextBatterChanged = 36;
    public const int TextRefused = 37;
    public const int TextLogEnd = 38;
    public const int TextLogTouch = 39;
    public const int TextLogLeave = 40;
    public const int TextLogTag = 41;
    public const int TextLogCatch = 42;
    public const int TextLogHomer = 43;
    public const int TextLogNotBatter = 44;
    public const int TextLogTheBall = 45;
    public const int TextLogPitch = 46;
    public const int TextLogBall = 47;
    public const int TextLogStrike = 48;
    public const int TextLogSwing = 49;
    public const int TextLogFoul = 50;
    public const int TextLogTip = 51;
    public const int TextLogHitByPitch = 52;
    public const int TextLogWalk = 53;
    public const int TextLogStrikeout = 54;
    public const int TextLogUncaught = 55;
    public const int TextLogFair = 56;
    public const int TextLogNoCatch = 57;
    public const int TextLogOut = 58;
    public const int TextLogSafe = 59;
    public const int TextLogAdvance = 60;
    public const int TextLogRun = 61;
    public const int TextLogDead = 62;
    public const int TextLogAward = 63;
    public const int TextLogHit = 64;
    public const int TextLogError = 65;
    public const int TextLogHome = 66;
    public const int TextLogBases = 67;
    public const int TextLogOutOfPlay = 68;
    public const int TextLogThreeOuts = 69;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "In PLAY",
        "In TIME",
        "Top {0}",
        "Bottom {0}",
        "Practice (count outs by hand)",
        "P {0}",
        "Sending… {0}",
        "Umpire: {0}",
        "Umpire: you",
        "Umpire: {0} ← {1}",
        "Take over as umpire",
        "Press again to take over",
        "Taking over…",
        "You are the umpire",
        "Reset",
        "Press again\nto clear",
        "(virtual runner)",
        "Syncing…",
        "{0} in the box is not the batter",
        "Check the play ({0}). PLAY goes on with it",
        "Waiting to lock the roster. Calls are held",
        "Inning {0} (the board shows 12)",
        "No answer. Press again",
        "Umpire only",
        "Something changed first. Press again",
        "Only during TIME",
        "The umpire changed, so it was dropped",
        "No pitcher is registered",
        "That spot in the order is empty",
        "The batter cannot be a runner",
        "Not in the batting team's order",
        "The umpire has to check first",
        "The match is over. Reset it first",
        "The roster is not ready yet",
        "No batter. Register players first",
        "The roster did not lock. Press PLAY again",
        "The batter changed. Choose the batter again",
        "Could not change it ({0})",
        "End",
        "Touch",
        "Leave",
        "Tag",
        "Catch",
        "Homer",
        "Not batter",
        "Ball",
        "Pitch",
        "Ball",
        "Strike",
        "Swing",
        "Foul",
        "Foul tip",
        "HBP",
        "Walk",
        "K",
        "K, drop",
        "Fair",
        "No catch",
        "Out",
        "Safe",
        "Advance",
        "Run",
        "Dead",
        "Award",
        "Hit",
        "Error",
        "Home",
        "{0} base",
        "Out of play",
        "Three outs",
    };
}
