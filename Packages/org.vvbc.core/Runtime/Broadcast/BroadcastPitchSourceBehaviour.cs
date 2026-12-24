using Tsukimi;
using UnityEngine;
using VRC.Udon;

// The pitch just thrown as the broadcast's pitch panel reads it (docs/development/broadcast-camera.md#pitch-panel).
// Broadcast/ does not see Gameplay/, so the panel asks this abstract source; its implementation
// (BroadcastPitchAdapterBehaviour in Runtime/) reads the ball and its strike-zone observer.
public abstract class BroadcastPitchSourceBehaviour : TsukimiBehaviour
{
    // A player threw a pitch: nothing below describes it yet.
    public const string PitchThrownEventName = "_OnBroadcastPitchThrown";
    // It passed the plate, was hit or bounced, or nothing told where it went: everything below is set.
    public const string PitchPlacedEventName = "_OnBroadcastPitchPlaced";

    // PitchType's number, BroadcastRules.UnknownPitch when not recognised.
    [HideInInspector] public int type = BroadcastRules.UnknownPitch;
    [HideInInspector] public int kmh;
    [HideInInspector] public bool leftHanded;
    // Where it passed the zone (BroadcastRules.ZoneSpot); false = not known on this client.
    [HideInInspector] public bool located;
    [HideInInspector] public Vector2 spot;

    // Pitches are told to `listener` from now on; End stops that.
    public abstract void Begin(UdonBehaviour listener);
    public abstract void End();
}
