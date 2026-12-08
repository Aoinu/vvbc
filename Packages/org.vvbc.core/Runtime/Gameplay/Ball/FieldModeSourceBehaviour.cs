using Tsukimi;
using VRC.Udon;

// The main field's mode (practice or match, docs/development/match-state.md#field-mode) as the
// main field's knock and batting pitcher read it. T# sees only the own folder and below, and
// Ball/ does not see Match/, so they ask this abstract source; its implementation
// (FieldModeAdapterBehaviour in Runtime/) reads MatchControllerBehaviour. Both answers are false
// until the controller holds a known, ready state. Listeners get FieldModeChangedEventName when
// the mode, or its being known, changes.
//
// The main field's mound also asks whether pitching is held: a batted ball's batter-runner is
// not ruled yet (safe or out) in the live play, so no pitch may start
// (docs/development/manual-pitching.md#pitcher-mode). Its listeners get
// PitchingHeldChangedEventName when that answer changes.
public abstract class FieldModeSourceBehaviour : TsukimiBehaviour
{
    public const string FieldModeChangedEventName = "_OnFieldModeChanged";
    public const string PitchingHeldChangedEventName = "_OnPitchingHeldChanged";

    public abstract bool IsPracticeMode();
    public abstract bool IsMatchMode();
    public abstract void RegisterFieldModeListener(UdonBehaviour listener);
    public abstract bool IsPitchingHeld();
    public abstract void RegisterPitchingHeldListener(UdonBehaviour listener);
}
