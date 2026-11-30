using Tsukimi;
using UnityEngine;
using VRC.Udon;

// What a dead-ball zone stands for on the field, not a ruling: the umpire engine decides what a
// batted ball leaving the field there means (docs/development/automatic-umpire.md#out-of-play).
public enum DeadBallZoneType
{
    // Outfield stands: a fair fly ball leaving the park over it is a home run.
    HomeRunBoundary = OutOfPlayRules.ExitHomeRunBoundary,
    // Foul stands, dugouts, anything else out of play.
    GeneralOutOfPlay = OutOfPlayRules.ExitGeneral
}

// One box of out-of-play space of a field (stands, a dugout). Any number per field, listed on the
// field's FairFoulFieldGeometryBehaviour; a large or curved area is several boxes. The BoxCollider
// is a trigger, so the ball flies, bounces and rolls through it unchanged.
//
// The zone itself only describes its box: the umpire engine (MatchManager Owner) sweeps its own
// samples of the batted ball through every zone and takes the first point where the path entered
// one, so a ball crossing a zone between two samples or within one physics step is found. The
// trigger only asks the engine for a sample at once when the ball enters; it never decides
// anything and is ignored on every other client and for anything but the match ball.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class DeadBallZoneBehaviour : TsukimiBehaviour
{
    public const string EnteredEventName = "_OnDeadBallZoneEntered";

    [Tooltip("What this space is: outfield stands a fair fly ball can leave the park over (home run), or any other out-of-play space (foul stands, dugouts).")]
    public DeadBallZoneType zoneType = DeadBallZoneType.GeneralOutOfPlay;
    [Tooltip("Off: the zone is ignored (no out-of-play exit is found in it).")]
    public bool zoneEnabled = true;
    [Tooltip("The zone's box (Is Trigger on). Its centre, size and the object's rotation and scale make the zone.")]
    public BoxCollider box;

    private UdonBehaviour _listener;
    private Rigidbody _ball;

    // A zone counts while enabled, its box is enabled and its object active.
    public bool IsActiveZone()
    {
        return zoneEnabled && box != null && box.enabled && gameObject.activeInHierarchy;
    }

    public int ZoneKind() { return (int)zoneType; }

    // The box in world space at index: centre, unit axes and half extents along them.
    public void Describe(Vector3[] centers, Vector3[] axesX, Vector3[] axesY, Vector3[] axesZ, Vector3[] halves, int index)
    {
        Transform t = box.transform;
        Vector3 scale = t.lossyScale;
        centers[index] = t.TransformPoint(box.center);
        axesX[index] = t.right;
        axesY[index] = t.up;
        axesZ[index] = t.forward;
        Vector3 size = box.size;
        halves[index] = new Vector3(Mathf.Abs(size.x * scale.x), Mathf.Abs(size.y * scale.y), Mathf.Abs(size.z * scale.z)) * 0.5f;
    }

    // The engine to prompt and the match ball's body (the only collider that prompts it).
    public void Attach(UdonBehaviour listener, Rigidbody ball)
    {
        _listener = listener;
        _ball = ball;
    }

    public void OnTriggerEnter(Collider other)
    {
        if (_listener == null || _ball == null || other == null || !zoneEnabled) return;
        if (other.attachedRigidbody != _ball) return;
        _listener.SendCustomEvent(EnteredEventName);
    }
}
