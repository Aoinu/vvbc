// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

public partial class UmpireConsoleBehaviour
{
    public const int TextPlay = 0;
    public const int TextTime = 1;
    public const int TextUmpire = 2;
    public const int TextUmpireYou = 3;
    public const int TextUmpireChanged = 4;
    public const int TextTakeOver = 5;
    public const int TextTakeOverAgain = 6;
    public const int TextTakingOver = 7;
    public const int TextReset = 8;
    public const int TextResetAgain = 9;
    public const int TextBatting = 10;
    public const int TextFielding = 11;
    public const int TextPitches = 12;
    public const int TextAtBat = 13;
    public const int TextNext = 14;
    public const int TextOnFirst = 15;
    public const int TextOnSecond = 16;
    public const int TextOnThird = 17;
    public const int TextPickRuns = 18;
    public const int TextPickPitches = 19;
    public const int TextPickRow = 20;
    public const int TextNoRow = 21;
    public const int TextVirtualRunner = 22;
    public const int TextSyncing = 23;
    public const int TextWrongBatter = 24;
    public const int TextAttention = 25;
    public const int TextLockPending = 26;
    public const int TextPastBoard = 27;
    public const int TextNotAnswered = 28;
    public const int TextUmpireOnly = 29;
    public const int TextStale = 30;
    public const int TextOnlyInTime = 31;
    public const int TextUmpireChangedDropped = 32;
    public const int TextNoPitcher = 33;
    public const int TextEmptyRow = 34;
    public const int TextBatterOnBase = 35;
    public const int TextNotInOrder = 36;
    public const int TextNeedsUmpire = 37;
    public const int TextMatchOver = 38;
    public const int TextRosterNotReady = 39;
    public const int TextNoBatter = 40;
    public const int TextLockTimeout = 41;
    public const int TextBatterChanged = 42;
    public const int TextRefused = 43;
    public const int TextLogPlay = 44;
    public const int TextLogEnd = 45;
    public const int TextLogTouch = 46;
    public const int TextLogLeave = 47;
    public const int TextLogTag = 48;
    public const int TextLogCatch = 49;
    public const int TextLogHomer = 50;
    public const int TextLogNotBatter = 51;
    public const int TextLogBall = 52;
    public const int TextLogStrike = 53;
    public const int TextLogSwing = 54;
    public const int TextLogFoul = 55;
    public const int TextLogTip = 56;
    public const int TextLogHitByPitch = 57;
    public const int TextLogWalk = 58;
    public const int TextLogStrikeout = 59;
    public const int TextLogUncaught = 60;
    public const int TextLogFair = 61;
    public const int TextLogNoCatch = 62;
    public const int TextLogOut = 63;
    public const int TextLogSafe = 64;
    public const int TextLogAdvance = 65;
    public const int TextLogRun = 66;
    public const int TextLogDead = 67;
    public const int TextLogAward = 68;
    public const int TextLogHit = 69;
    public const int TextLogError = 70;
    public const int TextLogHome = 71;
    public const int TextLogBases = 72;
    public const int TextLogOutOfPlay = 73;
    public const int TextLogThreeOuts = 74;

    [UnityEngine.HideInInspector]
    public string[] texts =
    {
        "Play",
        "Time",
        "Umpire: {0}",
        "Umpire: you",
        "Umpire: {0} ← {1}",
        "Take over as umpire",
        "Press again to take over",
        "Taking over…",
        "Reset the match",
        "Press again to reset",
        "{0} batting",
        "{0} fielding",
        "Pitches {0}",
        "At bat",
        "Next",
        "1B",
        "2B",
        "3B",
        "{0}, inning {1}",
        "{0} pitches",
        "{0} {1}, {2}",
        "Nobody selected",
        "(virtual runner)",
        "Syncing…",
        "{0} in the box is not the batter",
        "Check the play ({0}). Play goes on with it",
        "Waiting to lock the roster. Calls are held",
        "Inning {0} (the board shows 12)",
        "No answer. Press again",
        "Umpire only",
        "Something changed first. Press again",
        "Only during time",
        "The umpire changed, so it was dropped",
        "No pitcher is registered",
        "That spot in the order is empty",
        "The batter cannot be a runner",
        "Not in the batting team's order",
        "The umpire has to check first",
        "The match is over. Reset it first",
        "The roster is not ready yet",
        "No batter. Register players first",
        "The roster did not lock. Press Play again",
        "The batter changed. Choose the batter again",
        "Could not change it ({0})",
        "Play",
        "End",
        "Touch",
        "Leave",
        "Tag",
        "Catch",
        "Homer",
        "Not batter",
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
