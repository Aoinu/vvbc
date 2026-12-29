using Tsukimi;
using UnityEngine;
using VRC.Udon;

// Confirmed possession of the match ball, as MatchControllerBehaviour needs it for Time.
// T# sees only the own folder and below, and Match/ does not see Ball/, so the controller asks
// this adapter; its implementation (MatchBallQueryAdapterBehaviour in Runtime/) sees both.
// Only possession that the ball's sync has confirmed counts: a local catch or pickup still
// waiting for ownership never does.
//
// The tag sensor queries serve TagContactDetectorBehaviour on the holder's own client: the
// region a tag is made with for the current confirmed hold (the glove's TagSensor for a glove
// hold, the ball for a hand hold). They never change the ball, the glove or their sync.
public abstract class MatchBallQueryBehaviour : TsukimiBehaviour
{
    public const int HoldFree = 0;
    public const int HoldGlove = 1;
    public const int HoldHand = 2;

    public abstract bool HasConfirmedHold();
    // HoldGlove / HoldHand, HoldFree when nothing is confirmed.
    public abstract int ConfirmedHoldMode();
    public abstract int ConfirmedHolderId();
    // Sequence of the accepted possession that confirms it (0 when none); grows with each change.
    public abstract int ConfirmedHoldSequence();
    // Publisher of that possession (sequences are compared only within one publisher's stream).
    public abstract int ConfirmedHoldPublisher();

    // The accepted states this client has seen, newest first (entry 0), a fixed short history kept
    // locally by the ball and never synced. A state that never reached this client is not in it.
    public const int HistorySequence = 0;
    public const int HistoryPublisher = 1;
    public const int HistoryIsPossession = 2;
    public const int HistoryHold = 3;
    public const int HistoryHolder = 4;
    // Read by the umpire engine (docs/development/automatic-umpire.md): what the state was and
    // which pitch it belongs to (BallBehaviour.HistoryKind* numbers).
    public const int HistoryKind = 5;
    public const int HistoryPitcher = 6;
    public const int HistoryPitchNumber = 7;
    public const int HistoryBatter = 8;
    public const int HistoryBunt = 9;   // 1 when the hit was a bunt
    // How the holder or thrower came to the ball, as that player's own client saw the flight
    // (0 = nothing known): Catch* below.
    public const int HistoryCatch = 10;
    public const int HistoryFields = 11;
    public const int CatchFromPitch = 1;           // from the pitch flight itself, before the ground
    public const int CatchFromPitchGrounded = 2;   // from the pitch flight, after it touched the ground
    public const int CatchGrounded = 3;            // any other ball, after it touched the ground
    public const int KindStage = 1;
    public const int KindPitch = 2;
    public const int KindHit = 3;
    public const int KindThrow = 4;
    public const int KindPossession = 5;
    public const int KindHandPitch = 6;
    public abstract int HoldHistoryCapacity();
    // Changes whenever an entry is recorded: a reader keeps its copy while it is the same.
    public abstract int HoldHistoryRevision();
    // The whole history at once, entry 0 the newest: HistoryFields ints per entry, its time and
    // (positions optional) the ball position the state was published with (a catch: where it was
    // caught). Returns how many entries were copied (no more than times holds).
    public abstract int CopyHoldHistory(int[] fields, double[] times, Vector3[] positions);

    // The ball as this client simulates it now (the umpire engine on the MatchManager Owner tracks
    // a batted ball with it). Local only: nothing is synced for it.
    public abstract bool BallAvailable();
    public abstract Vector3 BallPosition();
    public abstract Vector3 BallVelocity();
    public abstract bool BallBattedFlight();
    public abstract bool BallFlightGrounded();
    public abstract int BallLineagePitcher();
    public abstract int BallLineageNumber();
    // listener receives the ball's presentation events (_OnBallPitchReleased, _OnBallGroundContact,
    // _OnBallBattedFlightStarted, _OnBallPresentationChanged) on this client.
    public abstract void RegisterBallListener(UdonBehaviour listener);
    // The batted ball flying here was hit by this client: its ball is the reference the others follow
    // (docs/development/batted-ball-agreement.md). Its engine tells them where it left the field.
    public virtual bool BallBattedHere() { return false; }
    public virtual void AnnounceBattedExit(int exitKind, bool grounded, Vector3 point, double time) { }
    // The batter's newest fact of the batted ball, read in _OnBallBattedFact: FactGround /
    // FactObstacle (its first contact) or FactExit + the exit's kind.
    public const int FactGround = 1;
    public const int FactObstacle = 2;
    public const int FactExit = 10;
    public virtual int BattedFactKind() { return 0; }
    public virtual bool BattedFactGrounded() { return false; }
    public virtual Vector3 BattedFactPosition() { return Vector3.zero; }
    public virtual double BattedFactTime() { return 0.0; }
    // The ball's Rigidbody (dead-ball zones tell it from other colliders entering them), null when none.
    public virtual Rigidbody BallBody() { return null; }
    // The ball into the local player's glove, whatever its state (the umpire console's ball to the
    // pitcher, run on the pitcher's own client). False when there is no ball.
    public virtual bool RecallBallToLocalGlove() { return false; }
    // The player in the batter's box of this ball's field (the practice umpire's batter), 0 when none.
    public virtual int BatterInBox() { return 0; }

    // The local player holds the ball (confirmed) and the region for that hold is usable now.
    public abstract bool LocalTagSensorReady();
    public abstract Vector3 LocalTagSensorCenter();
    public abstract float LocalTagSensorRadius();
}
