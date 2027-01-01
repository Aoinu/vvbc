using UnityEngine;
using VRC.SDKBase;

// Pitcher mode by contact with the pitcher's plate (the rubber): the player's own choice
// (ManualPitchPlayerSettingsBehaviour) for foot tracking. Standing on the mound makes the player
// ready (state): the type, the course, the lock and the catcher's lead work as ever. The pivot foot
// (the throwing arm's side: right for a right-hander) on the rubber then decides whether a release is
// a pitch (pitcher mode) or an ordinary throw (offRubber). The other foot is never read.
// Without the setting offRubber is never on, and being ready is pitcher mode.
//
// Contact changes nothing the catcher lead publishes, so it never calls Notify.
// See docs/development/manual-pitching.md#rubber-contact.
public partial class ManualPitchBehaviour
{
    [Header("Rubber contact (the player's setting; feet = the avatar's foot bones)")]
    [Tooltip("Width of the pitcher's plate, in metres. Default 0.61.")]
    public float rubberWidth = 0.61f;
    [Tooltip("Depth of the pitcher's plate, in metres. Default 0.15.")]
    public float rubberDepth = 0.15f;
    [Tooltip("Distance of the pitcher's plate's centre behind MoundCenter (which lies on its front edge), in metres. Default 0.076.")]
    public float rubberBehindCentre = 0.076f;
    [Tooltip("The pivot foot touches within this distance around the pitcher's plate, in metres. Default 0.10.")]
    public float rubberMargin = 0.10f;
    [Tooltip("The pivot foot touches up to this height above the pitcher's plate, in metres (the bone is the ankle). Default 0.20.")]
    public float rubberHeight = 0.20f;
    [Tooltip("A touching foot keeps touching this much farther out and up, in metres. Default 0.03.")]
    public float rubberKeepMargin = 0.03f;
    [Tooltip("Pitcher mode starts after the pivot foot touched for this long, in seconds. Default 0.15.")]
    public float rubberEnterSeconds = 0.15f;
    [Tooltip("With the ball in the hand, pitcher mode stays on this long after the pivot foot left toward home or upward, in seconds. Default 0.5.")]
    public float rubberGraceSeconds = 0.5f;

    // The player's setting, handed to every mound by ManualPitchPlayerSettingsBehaviour.
    [HideInInspector] public bool rubberContact;
    // The tutorial's mound (set by its lane): in pitcher mode all over it, whatever the player's
    // setting, so that the release plate it teaches is always there.
    [HideInInspector] public bool guided;
    // Ready, but not in pitcher mode: the pivot foot is not on the rubber. Read by the Ball at a release.
    [HideInInspector] public bool offRubber;

    public const int FootNone = 0;
    public const int FootOn = 1;
    public const int FootLifted = 2;
    public const int FootHome = 3;
    public const int FootAway = 4;

    // The rubber's centre on its surface and the horizontal direction to home.
    private Vector3 _rubberCentre, _rubberForward;
    // The pivot foot touches now.
    private bool _footOn;
    private double _rubberSince = -1.0;
    private double _rubberLeaveAt = -1.0;

    // The player became ready: with rubber contact off the rubber until the pivot foot has touched it.
    private void BeginRubber()
    {
        Transform centre = moundCenter != null ? moundCenter : transform;
        PlaceRubberAt(centre.position, strikeZone.PlateTransform().position);
        offRubber = rubberContact;
        _footOn = false;
        _rubberSince = -1.0;
        _rubberLeaveAt = -1.0;
    }

    public void PlaceRubberAt(Vector3 centre, Vector3 home)
    {
        _rubberForward = ManualPitchMath.HorizontalDirection(centre, home);
        _rubberCentre = centre - _rubberForward * rubberBehindCentre;
    }

    // Per frame while ready with rubber contact.
    private void TrackRubber()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        TrackRubberAt(Time.timeAsDouble, player.GetBonePosition(PivotFoot()), _frameSession);
    }

    // The foot on the throwing arm's side.
    public HumanBodyBones PivotFoot()
    {
        return _activeHand == GloveBehaviour.HandLeft ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot;
    }

    // VRChat gives zero for a bone the avatar does not have.
    private static bool FootFound(Vector3 foot)
    {
        return foot != Vector3.zero && ManualPitchMath.FiniteVector(foot);
    }

    // One sample of the pivot foot. session is the hold of the ball in the throwing hand (-1: none).
    // Without its bone the player is in pitcher mode as without the setting.
    public void TrackRubberAt(double time, Vector3 foot, int session)
    {
        int zone = FootZone(foot, _footOn);
        if (zone == FootNone)
        {
            if (offRubber) SetOffRubber(false);
            return;
        }
        bool on = zone == FootOn;
        if (offRubber)
        {
            _footOn = on;
            if (!on) _rubberSince = -1.0;
            else if (_rubberSince < 0.0) _rubberSince = time;
            if (on && time - _rubberSince >= rubberEnterSeconds) SetOffRubber(false);
            return;
        }
        if (on)
        {
            _footOn = true;
            return;
        }
        // The hand crossed the release plate: this hold is a pitch until its release.
        if (session >= 0 && HasCrossing(session)) return;
        if (_footOn)
        {
            _footOn = false;
            _rubberLeaveAt = time + rubberGraceSeconds;
        }
        // The pivot foot usually leaves before the ball does: toward home or upward is the pitching
        // motion, behind or to the side is stepping off.
        bool motion = zone == FootHome || zone == FootLifted;
        if (session < 0 || !motion || time >= _rubberLeaveAt) SetOffRubber(true);
    }

    // Where a foot is seen from the rubber. Out of the touching range by its front is FootHome even
    // when it is also beside the rubber (a stride is rarely straight); over it, FootLifted.
    public int FootZone(Vector3 foot, bool touching)
    {
        if (!FootFound(foot)) return FootNone;
        float x = foot.x - _rubberCentre.x, z = foot.z - _rubberCentre.z;
        float up = foot.y - _rubberCentre.y - rubberHeight;
        float ahead = x * _rubberForward.x + z * _rubberForward.z;
        float front = ahead - rubberDepth * 0.5f - rubberMargin;
        float back = -ahead - rubberDepth * 0.5f - rubberMargin;
        float side = Mathf.Abs(x * _rubberForward.z - z * _rubberForward.x) - rubberWidth * 0.5f - rubberMargin;
        float reach = touching ? rubberKeepMargin : 0f;
        if (up <= reach && front <= reach && back <= reach && side <= reach) return FootOn;
        if (front > rubberKeepMargin) return FootHome;
        return back > rubberKeepMargin || side > rubberKeepMargin ? FootAway : FootLifted;
    }

    // Pitcher mode ends (true) or starts. The lock, the course and the last pitch's result stay;
    // the ball in the hand stays there and its throw targets change at once.
    private void SetOffRubber(bool off)
    {
        offRubber = off;
        if (off) _footOn = false;
        _rubberSince = -1.0;
        _rubberLeaveAt = -1.0;
        // No crossing outlives pitcher mode, and none is joined to a sample from before it.
        ClearCrossing();
        ShowReleasePlate();
        if (_ball != null) _ball._UpdateAimPitcherMode();
    }

    // Called by the Ball for a throw off the rubber: like any release it frees the lock, and for
    // the catcher's lead that is no rejection.
    public void ReleasedOffRubber()
    {
        if (_lead != null) _lead._PitcherReleased();
        ResetArmSamples();
        if (state != StateInactive) Unlock();
        Notify();
    }
}
