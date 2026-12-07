using Tsukimi;
using VRC.Udon;

// The main field's mode (practice or match, docs/development/match-state.md#field-mode) as the
// main field's knock and batting pitcher read it. T# sees only the own folder and below, and
// Ball/ does not see Match/, so they ask this abstract source; its implementation
// (FieldModeAdapterBehaviour in Runtime/) reads MatchControllerBehaviour. Both answers are false
// until the controller holds a known, ready state. Listeners get FieldModeChangedEventName when
// the mode, or its being known, changes.
public abstract class FieldModeSourceBehaviour : TsukimiBehaviour
{
    public const string FieldModeChangedEventName = "_OnFieldModeChanged";

    public abstract bool IsPracticeMode();
    public abstract bool IsMatchMode();
    public abstract void RegisterFieldModeListener(UdonBehaviour listener);
}
