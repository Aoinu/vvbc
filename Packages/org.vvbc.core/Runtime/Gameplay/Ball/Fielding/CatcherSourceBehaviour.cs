using Tsukimi;

// The defense's catcher as ThrowAim reads it for player throw targets
// (docs/development/fielding-system.md#player-targets): a throw from the mound in pitcher mode
// does not offer the catcher. T# sees only the own folder and below, and Ball/Fielding does not see
// Match/, so ThrowAim asks this abstract source; its implementation (CatcherAdapterBehaviour in
// Runtime/) reads MatchControllerBehaviour and RosterManagerBehaviour and registers itself on
// ThrowAim. The roster is read for nothing else in player mode.
public abstract class CatcherSourceBehaviour : TsukimiBehaviour
{
    // The playerId of the defense's catcher (C), or 0 when it is not known or not registered.
    public abstract int CatcherPlayerId();
}
