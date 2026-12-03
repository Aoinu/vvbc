using Tsukimi;
using UnityEngine;
using VRC.Udon;

// The field one game is played on, for the umpire engine's fair / foul and out-of-play decisions
// (docs/development/automatic-umpire.md#field-geometry). Placed once per field in the scene; the
// foul lines run from Home Plate through First Base and Third Base on the horizontal plane, so the
// field may be rotated or moved freely. Only read on the MatchManager Owner; nothing is synced.
//
// Out of play (docs/development/automatic-umpire.md#out-of-play): the field's dead-ball zones
// (stands, dugouts: DeadBallZoneBehaviour boxes) and its foul poles, which count from the fence
// top up. A field without zones may still give a radial out-of-play distance from home; a ball
// past it goes to the umpire.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class FairFoulFieldGeometryBehaviour : TsukimiBehaviour
{
    [Header("Bases (centres, on the ground)")]
    [Tooltip("Home plate (the apex of the foul lines; its height is the ground height).")]
    public Transform homePlate;
    [Tooltip("First base: the first-base foul line runs from home through it.")]
    public Transform firstBase;
    [Tooltip("Third base: the third-base foul line runs from home through it.")]
    public Transform thirdBase;

    [Header("Ball")]
    [Tooltip("Ball radius in metres: a ball within it of a foul line touches the line (fair). Default 0.037.")]
    public float ballRadius = 0.037f;
    [Tooltip("Reach around first / third base within which a ball near the ground touches the bag (fair), in metres. Default 0.3.")]
    public float baseTouchReach = 0.3f;

    [Header("Out of play")]
    [Tooltip("The field's dead-ball zones (outfield stands, foul stands, dugouts). Empty = no automatic out-of-play rulings.")]
    public DeadBallZoneBehaviour[] deadBallZones = new DeadBallZoneBehaviour[0];
    [Tooltip("Foul poles (base of each pole, on the ground). Empty = none. A fly ball touching one above the fence is a home run.")]
    public Transform[] foulPoles = new Transform[0];
    [Tooltip("Pole radius in metres. Default 0.15.")]
    public float foulPoleRadius = 0.15f;
    [Tooltip("Pole height above its base in metres. Default 20.")]
    public float foulPoleHeight = 20f;
    [Tooltip("Fence height at the poles, in metres above the pole base: the pole counts only from here up. Default 0 (the whole pole).")]
    public float foulPoleFenceHeight = 0f;
    [Tooltip("Fields without dead-ball zones only: horizontal distance from home beyond which a batted ball is out of play and goes to the umpire, in metres. 0 = not checked. Ignored when zones are set.")]
    public float outOfPlayDistance = 0f;

    // The frame (FairFoulRules) built from the transforms; false when a transform is missing or
    // the bases do not make a field.
    public bool BuildFrame(float[] frame)
    {
        if (homePlate == null || firstBase == null || thirdBase == null) return false;
        return FairFoulRules.BuildFrame(homePlate.position, firstBase.position, thirdBase.position, frame);
    }

    public float GroundHeight() { return homePlate != null ? homePlate.position.y : 0f; }

    // The active zones' boxes in world space (DeadBallZoneBehaviour.Describe), at most
    // kinds.Length. Returns how many.
    public int DescribeZones(int[] kinds, Vector3[] centers, Vector3[] axesX, Vector3[] axesY, Vector3[] axesZ, Vector3[] halves)
    {
        int count = 0;
        for (int i = 0; i < deadBallZones.Length && count < kinds.Length; i++)
        {
            DeadBallZoneBehaviour zone = deadBallZones[i];
            if (zone == null || !zone.IsActiveZone()) continue;
            kinds[count] = zone.ZoneKind();
            zone.Describe(centers, axesX, axesY, axesZ, halves, count);
            count++;
        }
        return count;
    }

    // The poles' base points, at most positions.Length. Returns how many.
    public int DescribePoles(Vector3[] positions)
    {
        int count = 0;
        for (int i = 0; i < foulPoles.Length && count < positions.Length; i++)
        {
            if (foulPoles[i] == null) continue;
            positions[count++] = foulPoles[i].position;
        }
        return count;
    }

    // Every zone prompts listener when the match ball (its body) enters it.
    public void AttachZones(UdonBehaviour listener, Rigidbody ball)
    {
        for (int i = 0; i < deadBallZones.Length; i++)
            if (deadBallZones[i] != null) deadBallZones[i].Attach(listener, ball);
    }
}
