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
    private PlayerEventCollectorBehaviour perfCollector;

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
        RefreshContext();
        perfPractice._OnMatchChanged();
        perfPractice.StartForPitch(5, 1, 100.0, 12);
        if (mode < 1) return;
        perfPractice.PerfNotify();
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

    // ---- A play that goes live on the host, with the umpire engine and `collectors` players ----
    // The earlier state (the match or the practice play before) has reached every listener. The local player
    // stands for every player's collector and fields (official: Home RF).
    // mode 0 = that earlier state, 1 = + the next play goes live (official: BeginLive, practice: a pitch of the
    // ball) with its notice, 2 = + the frames until every display has drawn it, 3 = + the frames until the
    // receiver has read every collector for the new play, 4 = + a base touch of one player arrives (the
    // receiver, its listeners and the engine pass it asks for), 5 = + an engine pass with nothing new.
    private void PerfLive(bool practicePlay, int collectors, int mode)
    {
        PerfNotify(0, 0);
        AddChangeListener((UdonBehaviour)(Component)perfCollector);
        perfCollector.PerfSource(1);
        perfReceiver.PerfCollectors(perfCollector, collectors);
        perfReceiver.SetConsumer((UdonBehaviour)(Component)perfEngine);
        perfReceiver.AddChangeListener((UdonBehaviour)(Component)perfLogSync);
        practice = perfPractice;
        perfPractice.match = this;
        perfPractice.ballQuery = null;
        if (practicePlay)
        {
            _match[MatchRules.FieldMode] = MatchRules.FieldPractice;
            _match[MatchRules.Phase] = MatchRules.PhaseNotStarted;
            perfPractice._OnMatchChanged();
            perfPractice.PerfPitch(5, 1, 100.0, 12);
        }
        else
        {
            _snapRoles[RosterRules.RoleSlot(1, 8)] = 1;
            _snapBatters[RosterRules.OrderSlot(1, 8)] = 1;
            NotifyChanged();
        }
        PerfFinishRound();
        perfReceiver.PerfFinishScan();
        if (mode < 1) return;
        if (practicePlay) perfPractice.PerfPitch(5, 2, 101.0, 12);
        else BeginLive(1, 1, 1, 101.0);
        if (mode < 2) return;
        // Official: the broadcast looks its batter up by player id, which the runner does not model, and no
        // scenario measures that round, so it is left out here.
        if (practicePlay) PerfFinishRound();
        if (mode < 3) return;
        perfReceiver.PerfFinishScan();
        if (mode < 4) return;
        perfCollector.PerfTouch(AdjPlayId(), 1, 102.0);
        perfReceiver.CollectorChanged(perfCollector);
        if (mode < 5) return;
        perfEngine._Pass();
    }

    // Another client than the host receives a new live play (the test acts as that client).
    // mode 0 = the earlier state has reached every listener and the new one is packed, 1 = + its
    // deserialization (the unpacking, the checks and the listeners of the frame it arrives in),
    // 2 = + the frames until every display has drawn it.
    private void PerfReceive(bool practicePlay, int mode)
    {
        PerfNotify(0, 0);
        practice = perfPractice;
        perfPractice.match = this;
        perfPractice.ballQuery = null;
        if (practicePlay)
        {
            _match[MatchRules.FieldMode] = MatchRules.FieldPractice;
            _match[MatchRules.Phase] = MatchRules.PhaseNotStarted;
            NotifyChanged();
            perfPractice.PerfPitch(5, 1, 100.0, 12);
        }
        else NotifyChanged();
        PerfFinishRound();
        if (practicePlay) perfPractice.PerfPack(5, 2, 101.0, 12);
        else
        {
            PlayRules.TakeRoster(_play, _snapRoles, _snapBatters);
            PlayRules.Begin(_play, _playTimes, _match, 1, 101.0, 1, 1, 9);
            PackWire();
        }
        if (mode < 1) return;
        if (practicePlay) perfPractice.PerfArrive();
        else OnDeserialization();
        if (mode < 2) return;
        PerfFinishRound();
    }

    private void PerfFinishRound()
    {
        for (int frame = 0; frame < 16 && _deferredQueued; frame++) _NotifyDeferred();
    }

    // The state each step must have reached: the engine works on the live play; every collector was read for it;
    // the touch was accepted and reached the engine's log.
    private bool PerfEngineOnPlay() { return AdjLive() && perfEngine.GetPassCount() > 0; }
    private bool PerfAllRead(int collectors) { return perfReceiver.GetReadCount() >= collectors; }
    private bool PerfTouchAccepted() { return perfReceiver.GetResultCount(MatchEventReceiverBehaviour.ResultAccepted) == 1 && perfEngine.GetEventLogCount() == 1; }
}
