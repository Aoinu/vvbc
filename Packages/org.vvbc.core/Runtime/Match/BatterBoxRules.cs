using Tsukimi;

// The match-mode rules of the main field's batter box (docs/development/batter-box-match.md):
// who should be in the box, whether the one there is the wrong batter, what the strike zone frame
// shows, and whether a player may bat. Decided on every client from synced state; nothing here
// refuses PLAY or a pitch.
public partial struct BatterBoxRules
{
    public const int ZoneNone = 0;     // live play with the roster lock: nothing shown
    public const int ZoneTime = 1;     // not live: a red cross and TIME
    public const int ZoneStandby = 2;  // live, the roster lock not held yet (rulings wait): yellow STANDBY

    public int unused;

    // A match on the main field in progress (not practice, not before or after the game).
    public static bool MatchOn(bool ready, bool matchMode, bool inProgress, bool practice)
    {
        return ready && matchMode && inProgress && !practice;
    }

    // The batter at bat, or the next in the order when no plate appearance is open.
    public static int ExpectedBatter(int paBatter, int nextInOrder)
    {
        return paBatter > 0 ? paBatter : nextInOrder;
    }

    // The player in the box is not registered on any team, or is not the expected batter. An empty
    // box, or no batter to expect, is never wrong.
    public static bool WrongBatter(bool matchOn, int occupant, int occupantTeam, int expected)
    {
        if (!matchOn || occupant <= 0) return false;
        if (occupantTeam < 0) return true;
        return expected > 0 && occupant != expected;
    }

    public static int ZoneStatus(bool matchOn, bool live, bool lockHeld)
    {
        if (!matchOn) return ZoneNone;
        if (!live) return ZoneTime;
        return lockHeld ? ZoneNone : ZoneStandby;
    }

    // During a match only the offense bats: everyone else has no bat from the main field.
    public static bool BatBlocked(bool matchOn, int localTeam, int offenseTeam)
    {
        return matchOn && localTeam != offenseTeam;
    }
}
