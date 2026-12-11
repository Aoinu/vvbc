using UnityEngine;

// Base contacts of the AI actors (docs/development/ai-fielders.md#facts-for-the-umpire-engine):
// when each actor's feet are on a bag, derived from the plans this client applied. A plan is a
// closed form, so its contacts are known when it is applied; a plan replaced before a contact
// began takes that contact with it, and one replaced during a contact ends it there (the new
// plan continues it when it starts on the bag). The umpire engine reads the public arrays (the
// root adapter hands it the same arrays), and never a contact that begins after its own time.
public partial class AiDirectorBehaviour
{
    public const int ContactCapacity = 64;

    [Header("Base contact")]
    [Tooltip("An AI actor touches a base while its feet are within this distance of the bag point, in metres. Default 0.3 (half a bag and a foot).")]
    public float baseTouchRadius = 0.3f;

    // One entry per contact: the actor id (0 = free), the base (0 home .. 3), since when and
    // until when (contactOpen: no end yet). The oldest entry is overwritten.
    [HideInInspector] public int[] contactActor = new int[ContactCapacity];
    [HideInInspector] public int[] contactBase = new int[ContactCapacity];
    [HideInInspector] public double[] contactEnter = new double[ContactCapacity];
    [HideInInspector] public double[] contactExit = new double[ContactCapacity];
    [HideInInspector] public bool[] contactOpen = new bool[ContactCapacity];
    private int _contactNext;
    // The host tells the engine once a carried ball's contact has begun.
    private bool _contactDueKnown;
    private double _contactDue;

    // The actor's plan ends at `at`: contacts that had not begun are gone, the others end there.
    private void EndContacts(int actor, double at)
    {
        for (int i = 0; i < ContactCapacity; i++)
        {
            if (contactActor[i] != actor) continue;
            if (AiPlanRules.Delta(at, contactEnter[i]) >= 0.0) { contactActor[i] = 0; continue; }
            if (!contactOpen[i] && AiPlanRules.Delta(contactExit[i], at) >= 0.0) continue;
            contactExit[i] = at;
            contactOpen[i] = false;
        }
    }

    // The contacts of row r's plan, which holds from `since` (the earlier of its start and now:
    // the actor stands at the plan's first point until it starts).
    private void AddContacts(int r, int actor, double since)
    {
        int at = r * AiPlanRules.FloatsPerRow;
        float fromX = _rowFloats[at + AiPlanRules.FFromX];
        float fromZ = _rowFloats[at + AiPlanRules.FFromZ];
        float x = _rowFloats[at + AiPlanRules.FToX] - fromX;
        float z = _rowFloats[at + AiPlanRules.FToZ] - fromZ;
        float length = Mathf.Sqrt(x * x + z * z);
        float startSpeed = _rowFloats[at + AiPlanRules.FStartSpeed];
        float radius = baseTouchRadius;
        bool carry = AiPlanRules.RowKind(_rows[r]) == AiPlanRules.KindCarry;
        for (int b = 0; b < AiPlanRules.BaseCount; b++)
        {
            float dx = _basePoints[b].x - fromX;
            float dz = _basePoints[b].z - fromZ;
            float along = length > 0.0001f ? (dx * x + dz * z) / length : 0f;
            float off = dx * dx + dz * dz - along * along;
            if (off > radius * radius) continue;
            float half = Mathf.Sqrt(Mathf.Max(0f, radius * radius - off));
            float first = along - half;
            float last = along + half;
            if (last < 0f || first > length) continue;
            double enter = first <= 0f ? since
                : AiPlanRules.Add(_rowStart[r], AiPlanRules.RunTime(first, maximumSpeed, acceleration, startSpeed));
            bool open = last >= length;
            double exit = open ? enter
                : AiPlanRules.Add(_rowStart[r], AiPlanRules.RunTime(last, maximumSpeed, acceleration, startSpeed));
            // A contact the previous plan ended at this very time goes on.
            int entry = -1;
            for (int i = 0; i < ContactCapacity && entry < 0; i++)
                if (contactActor[i] == actor && contactBase[i] == b && !contactOpen[i] && contactExit[i] == enter) entry = i;
            if (entry < 0)
            {
                entry = _contactNext;
                _contactNext = (_contactNext + 1) % ContactCapacity;
                contactActor[entry] = actor;
                contactBase[entry] = b;
                contactEnter[entry] = enter;
            }
            contactExit[entry] = exit;
            contactOpen[entry] = open;
            if (carry && AiPlanRules.Delta(_applyNow, enter) > 0.0 && (!_contactDueKnown || AiPlanRules.Delta(enter, _contactDue) > 0.0))
            {
                _contactDueKnown = true;
                _contactDue = enter;
            }
        }
    }

    // Whether the actor touches the base at `time` (tests and tools; the engine reads the arrays).
    public bool ContactAt(int actor, int baseIndex, double time)
    {
        for (int i = 0; i < ContactCapacity; i++)
        {
            if (contactActor[i] != actor || contactBase[i] != baseIndex) continue;
            if (AiPlanRules.Delta(contactEnter[i], time) < 0.0) continue;
            if (contactOpen[i] || AiPlanRules.Delta(time, contactExit[i]) > 0.0) return true;
        }
        return false;
    }
}
