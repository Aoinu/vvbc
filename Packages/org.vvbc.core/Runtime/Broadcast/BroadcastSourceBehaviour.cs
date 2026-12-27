using Tsukimi;
using UnityEngine;
using VRC.Udon;

// The ball and the match as the broadcast reads them (docs/development/broadcast-camera.md). T#
// sees only the own folder and below, and Broadcast/ sees neither Gameplay/Ball/ nor Match/, so the
// director and the graphics ask this abstract source; its implementation (BroadcastAdapterBehaviour
// in Runtime/) reads BallBehaviour, MatchControllerBehaviour, the roster and the team names.
//
// A registered ball listener receives the ball's presentation events (PitchReleasedEventName,
// BattedFlightStartedEventName, GroundContactEventName, RecalledEventName and the ball's other presentation events).
// A registered match listener receives MatchChangedEventName after the snapshot below was read.
// Listeners are never removed, so their handlers return at once while the broadcast is off; the
// first registration happens at the first broadcast start, so nothing runs before it.
public abstract class BroadcastSourceBehaviour : TsukimiBehaviour
{
    public const string PitchReleasedEventName = "_OnBallPitchReleased";
    public const string BattedFlightStartedEventName = "_OnBallBattedFlightStarted";
    public const string GroundContactEventName = "_OnBallGroundContact";
    public const string RecalledEventName = "_OnBallRecalled";
    public const string MatchChangedEventName = "_OnBroadcastMatchChanged";
    public const string HomeRunEventName = "_OnHomeRun";

    // Match snapshot (read by the director and the graphics as fields: cheaper than calls).
    // matchReady is false outside a match (practice, state unknown): nothing below is meaningful then.
    [HideInInspector] public bool matchReady;
    [HideInInspector] public int phase;
    [HideInInspector] public bool live;
    [HideInInspector] public int inning = 1;
    [HideInInspector] public int half;
    [HideInInspector] public int outs;
    [HideInInspector] public int balls;
    [HideInInspector] public int strikes;
    [HideInInspector] public int awayRuns;
    [HideInInspector] public int homeRuns;
    // Bit 0 = runner on 1B, 1 = 2B, 2 = 3B.
    [HideInInspector] public int runnerMask;
    // The players on 1B, 2B and 3B (0 = nobody, -1 = a runner who is no player of the instance).
    [HideInInspector] public int[] runnerIds = new int[3];
    [HideInInspector] public int plateAppearance;
    // VRChat player id of the batter (0 = none), his batting order (1..9, 0 = none) and position.
    [HideInInspector] public int batterId;
    [HideInInspector] public int batterOrder;
    [HideInInspector] public string batterPosition = "";
    [HideInInspector] public string batterName = "";
    // The defense's pitcher (a player in the P slot) and their pitches; "" and -1 = unknown.
    [HideInInspector] public int pitcherId;
    [HideInInspector] public string pitcherName = "";
    [HideInInspector] public int pitchCount = -1;
    // The batter who was put out last (0 = none) and his plate appearance, a new id for a new out.
    [HideInInspector] public int outBatterId;
    [HideInInspector] public int outPlateAppearance;
    [HideInInspector] public string awayName = "AWAY";
    [HideInInspector] public string homeName = "HOME";

    public abstract void RegisterBallListener(UdonBehaviour listener);
    public abstract void RegisterMatchListener(UdonBehaviour listener);
    public abstract bool IsBallHeld();
    // The player standing in the main field's batter's box (synced), 0 when none.
    public abstract int BatterInBox();
    // The ball's velocity as the batted flight started (read in that event).
    public abstract Vector3 GetBattedVelocity();
    // While the broadcast runs the ball's distance enlargement is suspended on this client (the
    // enlarged model would show in the feed); the player's setting is kept.
    public abstract void SuspendBallEnlargement(bool suspended);
}
