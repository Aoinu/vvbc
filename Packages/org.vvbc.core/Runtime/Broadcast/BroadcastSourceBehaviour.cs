using Tsukimi;
using VRC.Udon;

// The ball as the broadcast director reads it (docs/development/broadcast-camera.md). T# sees only
// the own folder and below, and Broadcast/ does not see Gameplay/Ball/, so the director asks this
// abstract source; its implementation (BroadcastAdapterBehaviour in Runtime/) reads BallBehaviour.
//
// A registered listener receives the ball's presentation events (PitchReleasedEventName,
// BattedFlightStartedEventName, GroundContactEventName and the ball's other presentation events)
// from then on; it is never removed, so its handlers return at once while the broadcast is off.
public abstract class BroadcastSourceBehaviour : TsukimiBehaviour
{
    public const string PitchReleasedEventName = "_OnBallPitchReleased";
    public const string BattedFlightStartedEventName = "_OnBallBattedFlightStarted";
    public const string GroundContactEventName = "_OnBallGroundContact";

    public abstract void RegisterBallListener(UdonBehaviour listener);
    public abstract bool IsBallHeld();
}
