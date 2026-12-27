using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;

// The play record (docs/development/play-record.md), on the `PlayRecord` child of
// VVBCPlayerObjectTemplate: when an umpire corrects a call, or asks by hand, the clients concerned
// send what they saw of that play to the umpire's client, which writes it to its log. Only the local
// player's object works on a client; its owner never changes, so an event to the Owner reaches that
// one player. Nothing is synced and nothing here is read by the rules.
//
// Three parts:
// - the swing judge check: 0.5 s after a pitch, whether UmpirePitchReporterBehaviour noticed it;
// - the answer: a request is encoded from the public trace and event fields of the Behaviours that
//   keep them (PlayRecordRules), a few rows a frame, and sent in parts;
// - the collection, on the umpire's client: whom to ask, what came, one log line per part.
// Nothing runs between pitches but these, so an idle player costs one short event per pitch.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public partial class PlayRecordBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "PlayRecordBehaviour", "novariablesync" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
    // Counts an outermost call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(bool sampled)
    {
        _vvbcDepth++;
        if (_vvbcDepth > 1) return -1.0;
        _vvbcStats[8] += 1.0;
        _vvbcWeight = 1.0;
        if (sampled)
        {
            double count = _vvbcStats[13] + 1.0;
            _vvbcStats[13] = count;
            if (((int)count & 15) != 1) return -1.0;
            _vvbcWeight = 16.0;
        }
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(double start)
    {
        _vvbcDepth--;
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        _vvbcStats[9] += 1.0;
        _vvbcStats[10] += elapsed;
        _vvbcStats[11] += elapsed * _vvbcWeight;
        if (elapsed > _vvbcStats[12]) _vvbcStats[12] = elapsed;
        if (_vvbcStats[1] == 0.0)
        {
            // First period: spread the flushes of Behaviours that start in the same frame.
            _vvbcStats[0] = start;
            _vvbcStats[1] = now + 10.0 + (now * 100000.0) % 10.0;
        }
        else if (now >= _vvbcStats[1])
        {
            // Log one frame later, outside every measured interval.
            _vvbcStats[1] = now + 10.0;
            SendCustomEventDelayedFrames(nameof(_VvbcFlush), 1);
        }
    }
    // Writes one CPU line for the component (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        double calls = _vvbcStats[8];
        if (calls > 0.0)
        {
            Debug.Log("[VVBC-PROF] type=CPU" + head + " calls=" + (int)calls + " samples=" + (int)_vvbcStats[9]
                + " total_ms=" + VvbcFixed(_vvbcStats[11] * 1000.0, 3)
                + " avg_us=" + VvbcFixed(_vvbcStats[11] / calls * 1000000.0, 1)
                + " max_us=" + VvbcFixed(_vvbcStats[12] * 1000000.0, 1));
            for (int k = 8; k < 13; k++) _vvbcStats[k] = 0.0;
        }
        _vvbcStats[0] = now;
        _vvbcStats[1] = now + 10.0;
    }
    // Culture-independent fixed-point text (a client locale may use a decimal comma).
    private static string VvbcFixed(double value, int digits)
    {
        long scale = digits >= 3 ? 1000L : digits == 2 ? 100L : 10L;
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * scale + 0.5);
        long whole = scaled / scale;
        string fraction = ((int)(scaled - whole * scale)).ToString();
        while (fraction.Length < digits) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }
#endif
    public const float JudgeCheckSeconds = 0.5f;
    public const float AskSpacingSeconds = 0.25f;
    public const float PartSpacingSeconds = 0.5f;
    // One player's requests are answered at most this often.
    public const float AnswerEverySeconds = 5f;
    // The MatchManager's owner sends the most of all clients: its answer waits this long for the play to end.
    public const float OwnerWaitSeconds = 30f;
    // An answer that could not be sent by now is dropped; the umpire stops waiting a little later.
    public const float AnswerGiveUpSeconds = 55f;
    public const float CollectSeconds = 60f;
    private const int RowsPerFrame = 4;
    private const int PitchCapacity = 4;
    private const int MaxTargets = 90;
    private const int MaxStopped = 8;

    public const int StateNone = 0;
    public const int StateCollecting = 1;
    public const int StateDone = 2;

    // Why a player refused (words of a part 0 of 0).
    public const int RefusedBusy = 1;
    public const int RefusedTooSoon = 2;

    private MatchControllerBehaviour _match;
    private BallBehaviour _ball;
    private AutomaticKnockBehaviour _knock;
    private UmpirePitchReporterBehaviour _judge;
    private bool _bound, _knockSought;

    // ---- For the Record page, on the local player's object ----
    [HideInInspector] public int collectState;
    [HideInInspector] public bool collectManual;
    [HideInInspector] public int collectPitcher, collectNumber;
    [HideInInspector] public int collectTargets, collectComplete, collectRefused;
    // Players whose swing judge stopped, told to the umpire's client by those players (ids).
    [HideInInspector] public int[] stoppedIds = new int[MaxStopped];
    [HideInInspector] public int stoppedCount;
    // This client's own swing judge stopped.
    [HideInInspector] public bool judgeStopped;

    // The last pitches this client saw (an umpire's collection picks one).
    private readonly double[] _pitchTimes = new double[PitchCapacity];
    private readonly int[] _pitchPitchers = new int[PitchCapacity];
    private readonly int[] _pitchNumbers = new int[PitchCapacity];
    private readonly int[] _pitchBatters = new int[PitchCapacity];
    private int _pitchNext;
    // This Behaviour's own events (Clogged, JudgeStopped).
    private readonly double[] _ownSeen = new double[PlayRecordEvents.Capacity];
    private readonly int[] _ownData = new int[PlayRecordEvents.Capacity * PlayRecordEvents.Stride];
    private int _ownCount;

    // ---- Start ----

#if VVBC_PROFILING
    void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        if (Networking.IsOwner(gameObject)) _Bind();
    }

    // The match comes from this player's own event collector, which the scene connects, and the ball
    // from the match. A scene without them keeps no records.
    public void _Bind()
    {
        if (_bound) return;
        PlayerEventCollectorBehaviour collector = ContactLookup.LocalCollector();
        if (collector == null)
        {
            SendCustomEventDelayedSeconds(nameof(_Bind), 2f);
            return;
        }
        _bound = true;
        _match = collector.match;
        if (_match == null || _match.ballQuery == null) return;
        MatchBallQueryAdapterBehaviour adapter = _match.ballQuery.GetComponent<MatchBallQueryAdapterBehaviour>();
        _ball = adapter != null ? adapter.ball : null;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        _match.correctionListener = self;
        if (_ball != null) _ball.RegisterPresentationListener(self);
    }

    // ---- Pitches and the swing judge check ----

#if VVBC_PROFILING
    public void _OnBallPitchReleased()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallPitchReleased();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallPitchReleased()
#else
    public void _OnBallPitchReleased()
#endif
    {
        NotePitch(_ball.releasedPitchPitcher, _ball.releasedPitchNumber, _ball.releasedPitchServerTime, _match.AdjBatterId());
        SendCustomEventDelayedSeconds(nameof(_CheckJudge), JudgeCheckSeconds);
    }

    private void NotePitch(int pitcher, int number, double release, int batter)
    {
        if (pitcher <= 0 || number <= 0) return;
        for (int i = 0; i < PitchCapacity; i++)
            if (_pitchPitchers[i] == pitcher && _pitchNumbers[i] == number) return;
        _pitchPitchers[_pitchNext] = pitcher;
        _pitchNumbers[_pitchNext] = number;
        _pitchTimes[_pitchNext] = release;
        _pitchBatters[_pitchNext] = batter;
        _pitchNext = (_pitchNext + 1) % PitchCapacity;
    }

    // A Behaviour that stopped with an exception answers no event any more, but its fields can be read.
#if VVBC_PROFILING
    public void _CheckJudge()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_CheckJudge();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_CheckJudge()
#else
    public void _CheckJudge()
#endif
    {
        if (Networking.IsClogged) RecordOwn(PlayRecordEvents.Clogged, _ball.releasedPitchNumber);
        if (_judge == null)
        {
            if (_ball.pitchFactListener == null) return;
            _judge = _ball.pitchFactListener.GetComponent<UmpirePitchReporterBehaviour>();
            if (_judge == null) return;
        }
        if (!_judge.gameObject.activeInHierarchy) return;
        if (!MissedPitch(_judge.noticedPitcher, _judge.noticedNumber, _ball.releasedPitchPitcher, _ball.releasedPitchNumber)) return;
        RecordOwn(PlayRecordEvents.JudgeStopped, _ball.releasedPitchNumber);
        if (!judgeStopped)
        {
            judgeStopped = true;
            Debug.LogWarning("[VVBC-EVT] {\"fmt\":1,\"comp\":\"record\",\"ev\":\"record.judgeStopped\",\"sv\":1,\"obs\":" + LocalId() +
                ",\"pitcher\":" + _ball.releasedPitchPitcher + ",\"pitch\":" + _ball.releasedPitchNumber +
                ",\"noticed\":" + _judge.noticedNumber + "} the swing judge stopped: rejoin to be judged again");
        }
        // Every pitch, so an umpire who took over later hears of it too.
        _TellUmpire();
    }

    // The ball's last pitch and the judge's come from the same notice, so they differ only when the
    // judge did not run it. A pitch without a lineage (number 0) tells nothing.
    private static bool MissedPitch(int noticedPitcher, int noticedNumber, int pitcher, int number)
    {
        return number > 0 && (noticedPitcher != pitcher || noticedNumber != number);
    }

    public void _TellUmpire()
    {
        VRCPlayerApi[] players = VRCPlayerApi.GetPlayers(new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()]);
        for (int i = 0; i < players.Length; i++)
        {
            if (!Utilities.IsValid(players[i]) || !_match.IsUmpire(players[i].playerId)) continue;
            PlayRecordBehaviour record = PlayRecordRules.ForPlayer(players[i]);
            if (record != null) record.SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(JudgeStopped));
        }
    }

    // On the umpire's client: the sender's swing judge stopped.
    [NetworkCallable(maxEventsPerSecond: 2)]
    public void JudgeStopped()
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        if (Utilities.IsValid(caller)) NoteStopped(caller.playerId);
    }

    private void NoteStopped(int id)
    {
        for (int i = 0; i < stoppedCount; i++) if (stoppedIds[i] == id) return;
        // Past the list the oldest is dropped.
        if (stoppedCount == MaxStopped)
        {
            for (int i = 1; i < MaxStopped; i++) stoppedIds[i - 1] = stoppedIds[i];
            stoppedCount--;
        }
        stoppedIds[stoppedCount] = id;
        stoppedCount++;
    }

    private void RecordOwn(int kind, int number)
    {
        int at = _ownCount % PlayRecordEvents.Capacity;
        _ownSeen[at] = Time.timeAsDouble;
        int data = at * PlayRecordEvents.Stride;
        _ownData[data] = kind;
        _ownData[data + 1] = LocalId();
        _ownData[data + 2] = number;
        _ownData[data + 3] = 0;
        _ownCount++;
    }

    private int LocalId()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        return Utilities.IsValid(local) ? local.playerId : 0;
    }

    private AutomaticKnockBehaviour Knock()
    {
        if (_knockSought) return _knock;
        _knockSought = true;
        GameObject found = GameObject.Find(KnockName);
        if (found != null) _knock = found.GetComponentInChildren<AutomaticKnockBehaviour>(true);
        return _knock;
    }
    // The scene's name of the automatic knock (AutomaticKnock.prefab).
    public const string KnockName = "AutomaticKnock";
}
