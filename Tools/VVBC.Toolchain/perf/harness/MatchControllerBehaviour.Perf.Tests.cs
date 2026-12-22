using Tsukimi;
using UnityEngine;
using VRC.Udon;

// Performance driver for the production change notification (NotifyChanged, _NotifyDeferred) with the
// listeners registered in the groups production uses. Scenario methods are generated from
// perf/budgets.json by run.py (MatchControllerBehaviour.Perf.Scenarios.Tests.cs).
public partial class MatchControllerBehaviour
{
    // Wired by the runner to the placed instance of each type.
    private UmpireEngineBehaviour perfEngine;
    private MatchEventReceiverBehaviour perfReceiver;
    private PlayEventLogSyncBehaviour perfLogSync;
    private PracticeGameStateBehaviour perfPractice;
    private FieldModeAdapterBehaviour perfFieldMode;
    private TagContactDetectorBehaviour perfTags;
    private MatchBatterBoxBehaviour perfBatterBox;
    private CountDisplayBehaviour perfCount;
    private BaseRunnerDisplayBehaviour perfRunners;
    private BattingOrderBehaviour perfOrder;
    private InningScoreboardBehaviour perfScoreboard;
    private BroadcastAdapterBehaviour perfBroadcast;
    private RosterGloveEquipmentBehaviour perfGloves;

    // mode 0 = an official match in progress and the listeners registered, 1 = + `changes` changes in
    // one frame (the same-frame listeners), 2 = + the next frame (the next-frame listeners),
    // 3 = + the frames after it until every spread listener has heard the change.
    private void PerfNotify(int changes, int mode)
    {
        roster = null;
        _match = MatchRules.NewState();
        _match[MatchRules.Revision] = 1;
        _match[MatchRules.FieldMode] = MatchRules.FieldMatch;
        _match[MatchRules.Phase] = MatchRules.PhaseInProgress;
        _play = PlayRules.NewPlay();
        _playTimes = PlayRules.NewTimes();
        _stateKnown = true;
        _recovering = false;
        for (int r = 0; r < 9; r++)
        {
            _snapRoles[RosterRules.RoleSlot(0, r)] = 11 + r;
            _snapBatters[RosterRules.OrderSlot(0, r)] = 11 + r;
            _snapRoles[RosterRules.RoleSlot(1, r)] = 21 + r;
            _snapBatters[RosterRules.OrderSlot(1, r)] = 21 + r;
        }
        PerfListen(true);
        if (mode < 1) return;
        for (int i = 0; i < changes; i++)
        {
            _match[MatchRules.Balls] = 1 + (i & 1);
            NotifyChanged();
        }
        if (mode < 2) return;
        _NotifyDeferred();
        if (mode < 3) return;
        for (int frame = 0; frame < 16 && _spreadLeft > 0; frame++) _NotifyDeferred();
    }

    private int PerfShownBalls() { return perfCount.GetShownBalls(); }

    // As the listeners' own Start: rules and state consumers in the frame of the change, displays later.
    private void PerfListen(bool engine)
    {
        if (engine) AddChangeListener((UdonBehaviour)(Component)perfEngine);
        AddChangeListener((UdonBehaviour)(Component)perfReceiver);
        AddChangeListener((UdonBehaviour)(Component)perfLogSync);
        AddChangeListener((UdonBehaviour)(Component)perfPractice);
        AddChangeListener((UdonBehaviour)(Component)perfFieldMode);
        AddChangeListener((UdonBehaviour)(Component)perfTags);
        AddDeferredChangeListener((UdonBehaviour)(Component)perfBatterBox, false);
        AddDeferredChangeListener((UdonBehaviour)(Component)perfCount, true);
        AddDeferredChangeListener((UdonBehaviour)(Component)perfRunners, true);
        AddDeferredChangeListener((UdonBehaviour)(Component)perfOrder, true);
        AddDeferredChangeListener((UdonBehaviour)(Component)perfScoreboard, true);
        AddDeferredChangeListener((UdonBehaviour)(Component)perfBroadcast, true);
        AddDeferredChangeListener((UdonBehaviour)(Component)perfGloves, true);
    }

    // A practice play of a pitch, live, in practice mode with the same listeners; a ruling of it goes
    // through the production route (AdjApplyRuling -> the practice state's Publish -> _PracticeChanged
    // -> NotifyChanged), and the listeners read the practice state through the controller.
    // mode 0 = the practice play of a pitch just started, 1 = + its notice (the pitch release publishes the
    // new play: the listeners meet a new play id), 2 = + the frames until every display has drawn it,
    // 3 = + `rulings` rulings in one frame, 4 = + the next frame, 5 = + the frames after it until every
    // spread listener has heard the ruling.
    private void PerfPractice(int rulings, int mode)
    {
        roster = null;
        _match = MatchRules.NewState();
        _match[MatchRules.Revision] = 1;
        _match[MatchRules.FieldMode] = MatchRules.FieldPractice;
        _play = PlayRules.NewPlay();
        _playTimes = PlayRules.NewTimes();
        _stateKnown = true;
        _recovering = false;
        practice = perfPractice;
        perfPractice.match = this;
        perfPractice.ballQuery = null;
        // Without the engine: with a live practice play its handler runs a whole pass, which reads the
        // server clock (the pass itself is the engine-batted scenarios).
        PerfListen(false);
        // As in the world, the practice state has heard of the mode before the pitch (its first notice of
        // practice mode ends whatever was live).
        perfPractice._OnMatchChanged();
        perfPractice.StartForPitch(5, 1, 100.0, 12);
        if (mode < 1) return;
        _PracticeChanged();
        if (mode < 2) return;
        for (int frame = 0; frame < 16 && _deferredQueued; frame++) _NotifyDeferred();
        if (mode < 3) return;
        for (int i = 0; i < rulings; i++)
            AdjApplyRuling(perfPractice.GetPlayId(), 7, i + 1, 101.0 + i, (i & 1) == 0 ? PlayRules.JudgeBall : PlayRules.JudgeCalledStrike, 0, 0, false);
        if (mode < 4) return;
        _NotifyDeferred();
        if (mode < 5) return;
        for (int frame = 0; frame < 16 && _spreadLeft > 0; frame++) _NotifyDeferred();
    }

    private bool PerfPracticeLive() { return perfPractice.IsLive(); }
}
