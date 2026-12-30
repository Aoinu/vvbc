// Written by the repository tool menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.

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
    public const int TextEndMatch = 14;
    public const int TextNewMatch = 15;
    public const int TextEndMatchAsk = 16;
    public const int TextEndMatchNote = 17;
    public const int TextNewMatchAsk = 18;
    public const int TextNewMatchNote = 19;
    public const int TextVirtualRunner = 20;
    public const int TextSyncing = 21;
    public const int TextWrongBatter = 22;
    public const int TextAttention = 23;
    public const int TextLockPending = 24;
    public const int TextPastBoard = 25;
    public const int TextNotAnswered = 26;
    public const int TextUmpireOnly = 27;
    public const int TextStale = 28;
    public const int TextOnlyInTime = 29;
    public const int TextUmpireChangedDropped = 30;
    public const int TextNoPitcher = 31;
    public const int TextEmptyRow = 32;
    public const int TextBatterOnBase = 33;
    public const int TextNotInOrder = 34;
    public const int TextNeedsUmpire = 35;
    public const int TextMatchOver = 36;
    public const int TextRosterNotReady = 37;
    public const int TextNoBatter = 38;
    public const int TextLockTimeout = 39;
    public const int TextBatterChanged = 40;
    public const int TextRefused = 41;
    public const int TextLogEnd = 42;
    public const int TextLogTouch = 43;
    public const int TextLogLeave = 44;
    public const int TextLogTag = 45;
    public const int TextLogCatch = 46;
    public const int TextLogHomer = 47;
    public const int TextLogNotBatter = 48;
    public const int TextLogTheBall = 49;
    public const int TextLogPitch = 50;
    public const int TextLogBall = 51;
    public const int TextLogStrike = 52;
    public const int TextLogSwing = 53;
    public const int TextLogFoul = 54;
    public const int TextLogTip = 55;
    public const int TextLogHitByPitch = 56;
    public const int TextLogWalk = 57;
    public const int TextLogStrikeout = 58;
    public const int TextLogUncaught = 59;
    public const int TextLogFair = 60;
    public const int TextLogNoCatch = 61;
    public const int TextLogOut = 62;
    public const int TextLogSafe = 63;
    public const int TextLogAdvance = 64;
    public const int TextLogRun = 65;
    public const int TextLogDead = 66;
    public const int TextLogAward = 67;
    public const int TextLogHit = 68;
    public const int TextLogError = 69;
    public const int TextLogHome = 70;
    public const int TextLogBases = 71;
    public const int TextLogOutOfPlay = 72;
    public const int TextLogThreeOuts = 73;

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
        "End game",
        "New game",
        "End the game?",
        "The game ends with this score, and the end of the game is presented.\nIt cannot be resumed.",
        "Start over with a new game?",
        "The score, the count and the pitch counts are cleared, back to the top of the 1st.\nThe roster and the batting orders stay.",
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
        "The game is over. Press New game",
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
