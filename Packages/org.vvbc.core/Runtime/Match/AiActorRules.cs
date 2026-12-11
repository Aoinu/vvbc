// AI actors on the match side (docs/development/ai-fielders.md): their ids, the duty modes kept
// in the MatchState and the effective lineup of a play.
//
// An AI actor is one role slot (team * 10 + role) played by no VRChat player. Its id is positive
// and in a reserved range, because every non-positive id already means "nobody" (NoPlayer 0,
// VirtualRunner / NotRegistered / SharedPdhKey -1):
//   1 .. 999 999            VRChat playerIds
//   1 000 000 + playerId    manual ruling sources (PlayEvents.SourceManualBase)
//   2 000 000 + playerId    engine ruling sources (PlayEvents.SourceEngineBase)
//   3 000 000 .. 3 000 019  AI actors
//   1 000 000 000 + ...     machine pitchers (PitchLineage.MachineBase)
// A positive id is therefore not always a player: code that turns an id into a VRCPlayerApi
// asks IsPlayerId first. Ball/Ai/ repeats ActorBase (a sibling folder cannot see this file); the
// root adapter compares the two at Start.
// No static arrays (every program in a parent folder would carry a copy).
public static class AiActorRules
{
    public const int ActorBase = 3000000;
    public const int MaxPlayerId = 999999;

    // Duties of a slot, 2 bits each in MatchRules.AiDuty + team * DutyCount + duty (bits 2 * role).
    // Only Field is used; the others are reserved for later AI duties and must stay 0.
    public const int DutyField = 0;
    public const int DutyBat = 1;
    public const int DutyRun = 2;
    public const int DutyPitch = 3;
    public const int DutyCount = 4;

    // Field duty of a slot. The stored default (0) is IfEmpty, so a state that was never edited,
    // reset or recovered empty fields its empty positions.
    public const int FieldIfEmpty = 0;   // an AI fields while nobody is registered at the role
    public const int FieldOff = 1;       // never
    public const int FieldAlways = 2;    // an AI fields even when a player is registered (they still bat)

    public const int Applied = 1;
    public const int Unchanged = 2;
    public const int Invalid = -1;

    public static bool IsPlayerId(int id) { return id > 0 && id <= MaxPlayerId; }
    public static bool IsAiActor(int id) { return id >= ActorBase && id < ActorBase + RosterRules.RoleTableLength; }
    public static int ActorId(int team, int role) { return ActorBase + RosterRules.RoleSlot(team, role); }
    // The role slot of an AI actor, -1 for any other id.
    public static int SlotOf(int id) { return IsAiActor(id) ? id - ActorBase : -1; }

    // The roles an AI may field: C .. RF. The P is always a player and the DH never fields.
    public static bool CanField(int role) { return role >= RosterRules.RoleC && role <= RosterRules.RoleRF; }

    public static int DutyIndex(int team, int duty) { return MatchRules.AiDuty + team * DutyCount + duty; }

    public static int DutyMode(int[] m, int team, int role, int duty)
    {
        if (!RosterRules.ValidTeam(team) || !RosterRules.ValidRole(role) || duty < 0 || duty >= DutyCount) return 0;
        return (m[DutyIndex(team, duty)] >> (role * 2)) & 3;
    }

    public static int FieldMode(int[] m, int team, int role)
    {
        return CanField(role) ? DutyMode(m, team, role, DutyField) : FieldOff;
    }

    // One slot's mode of one duty. Only the Field duty of a fielding role can be set.
    public static int SetDutyMode(int[] m, int team, int role, int duty, int mode)
    {
        if (!RosterRules.ValidTeam(team) || duty != DutyField || !CanField(role)) return Invalid;
        if (mode != FieldIfEmpty && mode != FieldOff && mode != FieldAlways) return Invalid;
        int at = DutyIndex(team, duty);
        int shift = role * 2;
        if (((m[at] >> shift) & 3) == mode) return Unchanged;
        m[at] = (m[at] & ~(3 << shift)) | (mode << shift);
        return Applied;
    }

    // The duty words are valid: nothing in a reserved duty, nothing for P or DH, no mode 3.
    public static bool ValidDuties(int[] m)
    {
        for (int team = 0; team < RosterRules.TeamCount; team++)
        {
            for (int duty = 1; duty < DutyCount; duty++) if (m[DutyIndex(team, duty)] != 0) return false;
            int word = m[DutyIndex(team, DutyField)];
            if (word < 0 || (word >> (RosterRules.RoleCount * 2)) != 0) return false;
            for (int role = 0; role < RosterRules.RoleCount; role++)
            {
                int mode = (word >> (role * 2)) & 3;
                if (mode == 3 || (mode != 0 && !CanField(role))) return false;
            }
        }
        return true;
    }

    // Who fields a role: the registered player, or the slot's AI actor (Always, or IfEmpty with
    // nobody registered). 0 = nobody (Off and empty, or an empty P / DH).
    public static int FielderOf(int mode, int team, int role, int registered)
    {
        if (!CanField(role)) return registered;
        if (mode == FieldAlways || (mode == FieldIfEmpty && registered <= 0)) return ActorId(team, role);
        return registered;
    }

    // The effective lineup of team in roles (team * 10 + role -> registered playerId): each
    // fielding role is replaced by who fields it. A replaced player keeps their order row.
    public static void ResolveFielders(int[] m, int[] roles, int team)
    {
        if (!RosterRules.ValidTeam(team)) return;
        int word = m[DutyIndex(team, DutyField)];
        for (int role = RosterRules.RoleC; role <= RosterRules.RoleRF; role++)
        {
            int slot = RosterRules.RoleSlot(team, role);
            roles[slot] = FielderOf((word >> (role * 2)) & 3, team, role, roles[slot]);
        }
    }
}
