using UnityEngine;

// Harness seam: the player this collector belongs to, and a base touch of theirs (the recording itself is the
// production RecordAt with the clock and the play passed in).
public partial class PlayerEventCollectorBehaviour
{
    public void PerfSource(int playerId) { sourceId = playerId; }

    public void PerfTouch(int playId, int baseIndex, double time)
    {
        RecordAt(ContactRules.TypeBaseTouchEnter, 0, baseIndex, ContactRules.PartCapsule, Vector3.zero, 0, 0, 0, time, playId, time);
        SetTouchMaskLocal(1 << baseIndex);
    }
}
