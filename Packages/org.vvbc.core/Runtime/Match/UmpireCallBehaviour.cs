using TMPro;
using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Umpire calls, heard and seen on every client (docs/development/automatic-umpire.md#umpire-calls).
// The calls follow the rulings the MatchController has applied (the live play's log, the commit's
// end reason, a new live play), never a physical event: a tag contact alone never says OUT. The
// PlayState is already synced, so nothing more is sent: each client turns the same applied
// rulings into the same calls. Each call is played once per ruling event id; a client that joins
// later, or receives a ruling long after it happened, plays nothing of the past.
//
// Clips and volumes come from the scene's VVBCConfigRoot (umpire.*), read on the first call
// (docs/development/config-system.md). A call without a clip still shows its text.
//
// An OUT or SAFE is also shown over the player it was about (callEffect,
// docs/development/automatic-umpire.md#call-effects) as soon as it is read, not when its turn to be
// heard comes: the queue below can hold it back or drop it, the effect never waits.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class UmpireCallBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "UmpireCallBehaviour", "none" };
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
    public const int CallNone = 0;
    public const int CallPlay = 1;
    public const int CallBall = 2;
    public const int CallStrike = 3;
    public const int CallStrikeThree = 4;
    public const int CallFoul = 5;
    public const int CallFair = 6;
    public const int CallOut = 7;
    public const int CallSafe = 8;
    public const int CallTime = 9;
    public const int CallWalk = 10;
    public const int CallHitByPitch = 11;
    public const int CallCount = 12;

    [Header("References")]
    [Tooltip("The MatchController (calls follow its applied rulings).")]
    public MatchControllerBehaviour match;
    [Tooltip("AudioSource the calls play from. Unset = text only.")]
    public AudioSource audioSource;
    [Tooltip("Calls are heard the same everywhere (2D: no distance fall-off, no direction). Off = a 3D source at callPosition.")]
    public bool twoDimensional = true;
    [Tooltip("Where the calls are heard from in 3D (the AudioSource moves there). Unset = where it is.")]
    public Transform callPosition;
    [Tooltip("Text showing the last call (optional).")]
    public TextMeshProUGUI callText;
    [Tooltip("Plays the home run presentation when a home run award is applied (no umpire call). Optional.")]
    public MatchPresentationBehaviour presentation;
    [Tooltip("Shows OUT / SAFE over the player each such call was about. Optional.")]
    public UmpireCallEffectBehaviour callEffect;
    [Tooltip("The crowd: hears every applied ruling and the plays Time ends (crowd-audio.md). Optional.")]
    public CrowdBehaviour crowd;

    [Header("Timing")]
    [Tooltip("A ruling older than this (server time) when it arrives is not called. Default 3.")]
    public float maxCallAgeSeconds = 3f;
    [Tooltip("Shortest time between two calls; later calls wait their turn, and never start before the previous clip has ended. Default 0.7.")]
    public float callSpacingSeconds = 0.7f;
    [Tooltip("How long the call text stays. Default 2.")]
    public float textSeconds = 2f;

    // Event ids already called (play, source, seq), the last MaxSeen.
    private const int MaxSeen = 48;
    private readonly int[] _seenPlay = new int[MaxSeen];
    private readonly int[] _seenSource = new int[MaxSeen];
    private readonly int[] _seenSeq = new int[MaxSeen];
    private int _seenNext;
    private bool _primed;
    private int _lastLivePlayId;
    private int _lastCommittedSeen;
    // Calls waiting for their turn (by priority when full).
    private const int MaxQueue = 4;
    private readonly int[] _queue = new int[MaxQueue];
    private int _queueCount;
    private bool _playing;
    private float _lastCallTime = -100f;
    // The time the last call needs before the next may start: its clip's length, at least the spacing.
    private float _lastCallLength;
    private int _textSerial;
    private bool _listening;

    // From VVBCConfigRoot (umpire.*). A missing clip shows the text only; StrikeThree and Walk
    // without their own clip use the Strike and Ball clip and volume.
    private bool _configLoaded;
    private AudioClip playClip;
    private AudioClip ballClip;
    private AudioClip strikeClip;
    private AudioClip strikeThreeClip;
    private AudioClip foulClip;
    private AudioClip fairClip;
    private AudioClip outClip;
    private AudioClip safeClip;
    private AudioClip timeClip;
    private AudioClip walkClip;
    private AudioClip hitByPitchClip;
    private float playVolume = 1f;
    private float ballVolume = 1f;
    private float strikeVolume = 1f;
    private float strikeThreeVolume = 1f;
    private float foulVolume = 1f;
    private float fairVolume = 1f;
    private float outVolume = 1f;
    private float safeVolume = 1f;
    private float timeVolume = 1f;
    private float walkVolume = 1f;
    private float hitByPitchVolume = 1f;

    // ---- Diagnostics ----
    private int _played;
    private int _skippedOld;
    private int _effects;
    private int _skippedDuplicate;
    private int _dropped;
    private int _lastCall;

    public int GetPlayedCount() { return _played; }
    public int GetSkippedOldCount() { return _skippedOld; }
    public int GetEffectCount() { return _effects; }
    public int GetSkippedDuplicateCount() { return _skippedDuplicate; }
    public int GetDroppedCount() { return _dropped; }
    public int GetLastCall() { return _lastCall; }
    public int GetQueuedCount() { return _queueCount; }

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
        if (audioSource != null && twoDimensional) audioSource.spatialBlend = 0f;
        if (match != null && !_listening)
        {
            _listening = true;
            match.AddChangeListener((UdonBehaviour)GetComponent(typeof(UdonBehaviour)));
        }
    }

    public static string CallName(int call)
    {
        switch (call)
        {
            case CallPlay: return "PLAY!";
            case CallBall: return "BALL";
            case CallStrike: return "STRIKE!";
            case CallStrikeThree: return "STRIKE THREE!";
            case CallFoul: return "FOUL BALL";
            case CallFair: return "FAIR BALL";
            case CallOut: return "OUT!";
            case CallSafe: return "SAFE!";
            case CallTime: return "TIME!";
            case CallWalk: return "BALL FOUR";
            case CallHitByPitch: return "HIT BY PITCH";
        }
        return "";
    }

    // Outs and safes first, then the pitch calls, then the rest (when the queue is full).
    public static int Priority(int call)
    {
        switch (call)
        {
            case CallOut: case CallSafe: case CallStrikeThree: return 3;
            case CallBall: case CallStrike: case CallFoul: case CallFair: case CallWalk: case CallHitByPitch: return 2;
        }
        return 1;
    }

    // The call of one applied ruling, from its logged outcome (PlayEvents.LogOutcome: what that
    // ruling did when it was applied), never from the state of a later time: rulings that
    // arrive together are each called as they happened (a ball that ended the plate appearance
    // with a walk is ball four, a strike that left a third strike open is strike three).
    public static int CallFor(int code, int result, int outcome)
    {
        if (result != PlayRules.ResultApplied && result != PlayRules.ResultEndsLive && result != PlayRules.ResultAppliedFromPending) return CallNone;
        switch (code)
        {
            case PlayRules.JudgeBall: return PlayEvents.OutcomePaResult(outcome) == PlayRules.PaWalk ? CallWalk : CallBall;
            case PlayRules.JudgeCalledStrike:
            case PlayRules.JudgeSwingingStrike:
            case PlayRules.JudgeFoulTip:
                return (outcome & PlayEvents.OutcomeStrikeoutPending) != 0 || PlayEvents.OutcomePaResult(outcome) == PlayRules.PaStrikeout
                    ? CallStrikeThree : CallStrike;
            // A bunt foul with two strikes ended the plate appearance as a strikeout.
            case PlayRules.JudgeFoul: return PlayEvents.OutcomePaResult(outcome) == PlayRules.PaStrikeout ? CallStrikeThree : CallFoul;
            case PlayRules.JudgeFairBall: return CallFair;
            case PlayRules.JudgeWalk: return CallWalk;
            case PlayRules.JudgeHitByPitch: return CallHitByPitch;
            case PlayRules.JudgeStrikeoutCaught:
            case PlayRules.JudgeCatch:
            case PlayRules.JudgeForceOut:
            case PlayRules.JudgeTagOut:
            case PlayRules.JudgeAppealOut:
            case PlayRules.RulingOut: return CallOut;
            case PlayRules.JudgeForceSafe:
            case PlayRules.JudgeTagSafe: return CallSafe;
        }
        return CallNone;
    }

    // The effect of a call (UmpireCallEffectBehaviour.Kind*): OUT for an out, and for strike three
    // when the strikeout itself ended the plate appearance (the batter is out with it); SAFE for a
    // safe. An open third strike is no out yet: its out comes with the catch ruling.
    public static int EffectFor(int call, int outcome)
    {
        if (call == CallOut) return UmpireCallEffectBehaviour.KindOut;
        if (call == CallSafe) return UmpireCallEffectBehaviour.KindSafe;
        if (call == CallStrikeThree && PlayEvents.OutcomePaResult(outcome) == PlayRules.PaStrikeout) return UmpireCallEffectBehaviour.KindOut;
        return UmpireCallEffectBehaviour.KindNone;
    }

    // ---- Following the controller ----

#if VVBC_PROFILING
    public void _OnMatchChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnMatchChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnMatchChanged()
#else
    public void _OnMatchChanged()
#endif
    {
        // Read on the next frame, once: the rulings one pass applies on the Owner (a home run's
        // FAIR and its award) each notify, and are read together like a received sync.
        if (_followScheduled) return;
        _followScheduled = true;
        SendCustomEventDelayedFrames(nameof(_FollowChanges), 1);
    }

    private bool _followScheduled;

#if VVBC_PROFILING
    public void _FollowChanges()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_FollowChanges();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_FollowChanges()
#else
    public void _FollowChanges()
#endif
    {
        _followScheduled = false;
        if (match == null || !match.IsMatchReady()) return;
        Follow(Networking.GetServerTimeInSeconds());
    }

    // Reads what is new since the last look: a new live play (Play), its applied rulings, and the
    // commit of the play (Time). The first look only remembers what is there (a late joiner).
    // The age of a play start or ruling, folded (Follow / FollowPlay).
    private double _age;

    // Folds _age (docs/development/server-time.md); one copy instead of one per inlined caller.
    public void FoldAge()
    {
        if (_age >= ServerTimeRules.HalfPeriod) _age -= ServerTimeRules.Period;
        else if (_age < -ServerTimeRules.HalfPeriod) _age += ServerTimeRules.Period;
    }

    public void Follow(double serverNow)
    {
        bool live = match.AdjLive();
        int livePlay = live ? match.AdjPlayId() : 0;
        int committed = match.AdjLastCommittedPlayId();
        if (!_primed)
        {
            _primed = true;
            _lastLivePlayId = livePlay;
            _lastCommittedSeen = committed;
            RememberAll();
            return;
        }
        bool practice = match.IsPracticeActive();
        if (live && livePlay != _lastLivePlayId)
        {
            _lastLivePlayId = livePlay;
            // Practice plays begin by themselves at every pitch: no PLAY call for them.
            if (!practice)
            {
                // Ages fold by hand into a field (docs/development/server-time.md): a local would be
                // saved around every call into the controller here.
                _age = serverNow - match.AdjPlayStartServerTime();
                FoldAge();
                if (_age <= maxCallAgeSeconds) Enqueue(CallPlay);
            }
        }
        _practice = practice;
        int plays = match.AdjHistoryPlayCount();
        // The newest plays only: the live one, and the one just committed.
        for (int index = Mathf.Min(plays, 2) - 1; index >= 0; index--) FollowPlay(index, serverNow);
        if (committed != _lastCommittedSeen)
        {
            _lastCommittedSeen = committed;
            int index = live ? 1 : 0;
            if (index < plays && match.AdjHistoryPlayField(index, MatchControllerBehaviour.HistoryPlayId) == committed)
            {
                int reason = match.AdjHistoryPlayField(index, MatchControllerBehaviour.HistoryEndReason);
                if (reason == PlayRules.DeadTime || reason == PlayRules.DeadForcedTime)
                {
                    Enqueue(CallTime);
                    if (crowd != null) ForwardTime(committed);
                }
            }
        }
        PlayNext();
    }

    private void FollowPlay(int index, double serverNow)
    {
        int playId = match.AdjHistoryPlayField(index, MatchControllerBehaviour.HistoryPlayId);
        int entries = match.AdjHistoryEntryCount(index);
        // Oldest first, so rulings received together are called in the order they happened.
        for (int e = entries - 1; e >= 0; e--)
        {
            int source = match.AdjHistoryEntry(index, e, PlayEvents.LogSource);
            int seq = match.AdjHistoryEntry(index, e, PlayEvents.LogSeq);
            if (Seen(playId, source, seq)) { continue; }
            Remember(playId, source, seq);
            _age = serverNow - match.AdjHistoryEntryTime(index, e);
            FoldAge();
            if (_age > maxCallAgeSeconds) { _skippedOld++; continue; }
            int code = match.AdjHistoryEntry(index, e, PlayEvents.LogCode);
            int result = match.AdjHistoryEntry(index, e, PlayEvents.LogResult);
            int outcome = match.AdjHistoryEntry(index, e, PlayEvents.LogOutcome);
            if (crowd != null) ForwardRuling(playId, code, result, outcome, match.AdjHistoryEntry(index, e, PlayEvents.LogArg), match.AdjHistoryEntry(index, e, PlayEvents.LogPlayer));
            // A home run has no call: every client plays the home run presentation instead.
            if (PlayRules.IsHomeRunAward(code, result, match.AdjHistoryEntry(index, e, PlayEvents.LogArg)))
            {
                if (presentation != null) presentation._PlayHomeRun();
                continue;
            }
            int call = CallFor(code, result, outcome);
            if (call == CallNone) continue;
            // The FAIR an out-of-play home run rules first (at the hit time) comes with its award: a
            // home run has no call, not even FAIR.
            if (call == CallFair && HomeRunAfter(index, e)) continue;
            int effect = EffectFor(call, outcome);
            if (effect != UmpireCallEffectBehaviour.KindNone && callEffect != null) ShowEffect(effect, match.AdjHistoryEntry(index, e, PlayEvents.LogPlayer));
            Enqueue(call);
            // Practice: a third strike is the out itself: STRIKE THREE, then OUT.
            if (_practice && call == CallStrikeThree && PlayEvents.OutcomePaResult(outcome) == PlayRules.PaStrikeout) EnqueueOutAfterStrikeThree();
        }
    }

    // A home-run award among the entries of the play after entry e (newer entries have lower indices).
    private bool HomeRunAfter(int index, int e)
    {
        for (int later = e - 1; later >= 0; later--)
        {
            if (PlayRules.IsHomeRunAward(match.AdjHistoryEntry(index, later, PlayEvents.LogCode), match.AdjHistoryEntry(index, later, PlayEvents.LogResult),
                    match.AdjHistoryEntry(index, later, PlayEvents.LogArg))) return true;
        }
        return false;
    }

    // Kept out of FollowPlay: a call into another Behaviour saves the locals of the method it is in.
    private void ShowEffect(int effect, int playerId)
    {
        _effects++;
        callEffect.Show(effect, playerId);
    }

    // The crowd's forwarders: public, so the call into the crowd saves only their own locals, not
    // FollowPlay's (a private helper would be inlined back).
    public void ForwardRuling(int playId, int code, int result, int outcome, int arg, int player)
    {
        crowd.OnRuling(playId, code, result, outcome, arg, player);
    }

    public void ForwardTime(int playId)
    {
        crowd.OnTime(playId);
    }

    private void RememberAll()
    {
        int plays = match.AdjHistoryPlayCount();
        for (int index = 0; index < plays && index < 2; index++)
        {
            int playId = match.AdjHistoryPlayField(index, MatchControllerBehaviour.HistoryPlayId);
            int entries = match.AdjHistoryEntryCount(index);
            for (int e = 0; e < entries; e++)
                Remember(playId, match.AdjHistoryEntry(index, e, PlayEvents.LogSource), match.AdjHistoryEntry(index, e, PlayEvents.LogSeq));
        }
    }

    public bool Seen(int playId, int source, int seq)
    {
        for (int i = 0; i < MaxSeen; i++)
            if (_seenSeq[i] == seq && _seenSource[i] == source && _seenPlay[i] == playId && seq > 0) { _skippedDuplicate++; return true; }
        return false;
    }

    public void Remember(int playId, int source, int seq)
    {
        _seenPlay[_seenNext] = playId;
        _seenSource[_seenNext] = source;
        _seenSeq[_seenNext] = seq;
        _seenNext = (_seenNext + 1) % MaxSeen;
    }

    // ---- Queue and playback ----

    private bool _practice;

    // The OUT that follows a practice strikeout's STRIKE THREE (Enqueue folds it into the strike).
    public void EnqueueOutAfterStrikeThree()
    {
        if (_queueCount >= MaxQueue) { _dropped++; return; }
        _queue[_queueCount++] = CallOut;
    }

    public void Enqueue(int call)
    {
        if (call <= CallNone || call >= CallCount) return;
        // Strike three then the out of the same strikeout: one call says it.
        if (call == CallOut && _queueCount > 0 && _queue[_queueCount - 1] == CallStrikeThree) return;
        if (_queueCount >= MaxQueue)
        {
            int lowest = 0;
            for (int i = 1; i < _queueCount; i++) if (Priority(_queue[i]) < Priority(_queue[lowest])) lowest = i;
            if (Priority(_queue[lowest]) >= Priority(call)) { _dropped++; return; }
            for (int i = lowest; i < _queueCount - 1; i++) _queue[i] = _queue[i + 1];
            _queueCount--;
            _dropped++;
        }
        _queue[_queueCount++] = call;
    }

    private void PlayNext()
    {
        if (_playing || _queueCount == 0) return;
        float wait = CallGap() - (Time.time - _lastCallTime);
        if (wait > 0f)
        {
            _playing = true;
            SendCustomEventDelayedSeconds(nameof(_PlayQueued), wait);
            return;
        }
        PlayCall(Dequeue());
        if (_queueCount > 0)
        {
            _playing = true;
            SendCustomEventDelayedSeconds(nameof(_PlayQueued), Mathf.Max(0.05f, CallGap()));
        }
    }

    // Calls never overlap: the next one waits for the spacing and for the clip just played.
    public float CallGap() { return Mathf.Max(callSpacingSeconds, _lastCallLength); }

    public static float ClipSeconds(float length, float pitch)
    {
        if (!(length > 0f)) return 0f;
        return pitch > 0.01f ? length / pitch : length;
    }

#if VVBC_PROFILING
    public void _PlayQueued()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_PlayQueued();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_PlayQueued()
#else
    public void _PlayQueued()
#endif
    {
        _playing = false;
        PlayNext();
    }

    public int Dequeue()
    {
        if (_queueCount == 0) return CallNone;
        int call = _queue[0];
        for (int i = 0; i < _queueCount - 1; i++) _queue[i] = _queue[i + 1];
        _queueCount--;
        return call;
    }

    private void PlayCall(int call)
    {
        if (call == CallNone) return;
        _lastCall = call;
        _lastCallTime = Time.time;
        _played++;
        if (audioSource != null) LoadConfig();
        AudioClip clip = ClipFor(call);
        _lastCallLength = 0f;
        if (audioSource != null && clip != null)
        {
            if (!twoDimensional && callPosition != null) audioSource.transform.position = callPosition.position;
            audioSource.PlayOneShot(clip, VolumeFor(call));
            _lastCallLength = ClipSeconds(clip.length, audioSource.pitch);
        }
        if (callText != null)
        {
            callText.text = CallName(call);
            _textSerial++;
            SendCustomEventDelayedSeconds(nameof(_ClearText), Mathf.Max(0.1f, textSeconds));
        }
    }

#if VVBC_PROFILING
    public void _ClearText()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ClearText();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ClearText()
#else
    public void _ClearText()
#endif
    {
        if (callText != null && Time.time - _lastCallTime >= textSeconds - 0.05f) callText.text = "";
    }

    // Once, before the first call. The root sits outside this folder, so its values are read by
    // name; a value the root does not hold keeps the default.
    private void LoadConfig()
    {
        if (_configLoaded) return;
        _configLoaded = true;
        GameObject rootObject = GameObject.Find(ConfigRootName);
        if (rootObject == null) return;
        UdonBehaviour config = (UdonBehaviour)rootObject.GetComponent(typeof(UdonBehaviour));
        if (config == null) return;
        playClip = (AudioClip)config.GetProgramVariable("umpirePlayClip");
        ballClip = (AudioClip)config.GetProgramVariable("umpireBallClip");
        strikeClip = (AudioClip)config.GetProgramVariable("umpireStrikeClip");
        strikeThreeClip = (AudioClip)config.GetProgramVariable("umpireStrikeThreeClip");
        foulClip = (AudioClip)config.GetProgramVariable("umpireFoulClip");
        fairClip = (AudioClip)config.GetProgramVariable("umpireFairClip");
        outClip = (AudioClip)config.GetProgramVariable("umpireOutClip");
        safeClip = (AudioClip)config.GetProgramVariable("umpireSafeClip");
        timeClip = (AudioClip)config.GetProgramVariable("umpireTimeClip");
        walkClip = (AudioClip)config.GetProgramVariable("umpireWalkClip");
        hitByPitchClip = (AudioClip)config.GetProgramVariable("umpireHitByPitchClip");
        playVolume = ConfigFloat(config, "umpirePlayVolume", playVolume);
        ballVolume = ConfigFloat(config, "umpireBallVolume", ballVolume);
        strikeVolume = ConfigFloat(config, "umpireStrikeVolume", strikeVolume);
        strikeThreeVolume = ConfigFloat(config, "umpireStrikeThreeVolume", strikeThreeVolume);
        foulVolume = ConfigFloat(config, "umpireFoulVolume", foulVolume);
        fairVolume = ConfigFloat(config, "umpireFairVolume", fairVolume);
        outVolume = ConfigFloat(config, "umpireOutVolume", outVolume);
        safeVolume = ConfigFloat(config, "umpireSafeVolume", safeVolume);
        timeVolume = ConfigFloat(config, "umpireTimeVolume", timeVolume);
        walkVolume = ConfigFloat(config, "umpireWalkVolume", walkVolume);
        hitByPitchVolume = ConfigFloat(config, "umpireHitByPitchVolume", hitByPitchVolume);
    }

    private const string ConfigRootName = "VVBCConfigRoot";

    private static float ConfigFloat(UdonBehaviour config, string name, float fallback)
    {
        object value = config.GetProgramVariable(name);
        return value != null ? (float)value : fallback;
    }

    private AudioClip ClipFor(int call)
    {
        switch (call)
        {
            case CallPlay: return playClip;
            case CallBall: return ballClip;
            case CallStrike: return strikeClip;
            case CallStrikeThree: return strikeThreeClip != null ? strikeThreeClip : strikeClip;
            case CallFoul: return foulClip;
            case CallFair: return fairClip;
            case CallOut: return outClip;
            case CallSafe: return safeClip;
            case CallTime: return timeClip;
            case CallWalk: return walkClip != null ? walkClip : ballClip;
            case CallHitByPitch: return hitByPitchClip;
        }
        return null;
    }

    private float VolumeFor(int call)
    {
        switch (call)
        {
            case CallPlay: return playVolume;
            case CallBall: return ballVolume;
            case CallStrike: return strikeVolume;
            case CallStrikeThree: return strikeThreeClip != null ? strikeThreeVolume : strikeVolume;
            case CallFoul: return foulVolume;
            case CallFair: return fairVolume;
            case CallOut: return outVolume;
            case CallSafe: return safeVolume;
            case CallTime: return timeVolume;
            case CallWalk: return walkClip != null ? walkVolume : ballVolume;
            case CallHitByPitch: return hitByPitchVolume;
        }
        return 1f;
    }
}
