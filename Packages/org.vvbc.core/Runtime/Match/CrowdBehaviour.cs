using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The crowd of the ballpark (docs/development/crowd-audio.md): a looping murmur whose excitement
// follows the game (two layers on stand emitters), short reactions to plays, the umpire's manual
// effects and short organ interludes at breaks. One neutral crowd: a reaction is the same whoever
// benefits. Local only: every client derives everything from the synced match state, the rulings
// UmpireCallBehaviour forwards (OnRuling, OnTime), the ball events CrowdBallAdapterBehaviour
// forwards (OnPitchReleased, OnBattedFlight, OnBallThrow) and the umpire's effects MatchPresentationBehaviour
// forwards (PlayReaction). Nothing is synced; a late joiner hears the ambient level of the current
// state and nothing of the past.
//
// Practice (or no match): the ambient murmur only, at the practice level. No per-frame work: the
// state is read once per match change, and the fade loop (_Fade) runs only while a volume moves.
// Clips, volumes and tuning come from the scene's VVBCConfigRoot (crowd*), read at Start.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class CrowdBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "CrowdBehaviour", "none" };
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

    // Reactions (crowd-audio.md#clip-categories).
    public const int ReactionNone = 0;
    // The cheer at the contact: CheerLarge's clips for a strong hit, else CheerSmall's.
    public const int ReactionContact = 1;
    public const int ReactionCheerSmall = 2;
    public const int ReactionCheerLarge = 3;
    public const int ReactionHomeRun = 4;
    public const int ReactionSigh = 5;
    public const int ReactionApplause = 6;
    public const int ReactionSurprise = 7;
    public const int ReactionBoo = 8;
    public const int ReactionGameEnd = 9;
    public const int ReactionCount = 10;

    // Organ interludes (crowd-audio.md#interludes-d8).
    public const int MomentNone = 0;
    public const int MomentHalfInning = 1;
    public const int MomentTime = 2;
    public const int MomentGameStart = 3;
    public const int MomentGameEnd = 4;
    public const int MomentStrikeout = 5;
    public const int MomentHomeRun = 6;
    public const int MomentWalk = 7;
    public const int MomentCount = 8;

    // The menu's sound settings (CrowdSoundSettingsBehaviour), found by name at Start.
    public const string SettingsName = "VVBCSoundSettings";
    private const string ConfigRootName = "VVBCConfigRoot";

    private const float FadeStep = 0.1f;
    private const float DuckSeconds = 0.3f;
    private const float ReactionCrossfadeSeconds = 0.2f;
    private const float OrganCrossfadeSeconds = 0.5f;
    // A playing reaction keeps lower ones out for this long (home run and game end: to its end); its
    // tail gives way to the next play's reaction.
    private const float ReactionHoldSeconds = 5f;
    // A result reaction plays over the contact cheer (or a long cheer's tail), which steps back over this time.
    private const float ContactOverlapSeconds = 1.5f;
    // The ambient rises at a batted ball and comes back after its play over these times.
    private const float PlayRiseSeconds = 0.5f;
    private const float PlayReleaseSeconds = 3.5f;
    // The defence's pitcher holding the ball this long ends a batted-ball play.
    private const float PitcherHoldSeconds = 1.5f;
    // A strikeout's reaction and organ sting start this long after its ruling.
    private const float StrikeoutDelaySeconds = 1.5f;

    [Tooltip("The match (its state and change notifications).")]
    public MatchControllerBehaviour match;
    [Tooltip("Ambient Base loops, one per stand emitter (1B side, 3B side).")]
    public AudioSource[] ambientBaseSources = new AudioSource[0];
    [Tooltip("Ambient Excited loops, one per stand emitter, in the same order.")]
    public AudioSource[] ambientExcitedSources = new AudioSource[0];
    [Tooltip("The two reaction voices (cross-fade A / B).")]
    public AudioSource[] reactionSources = new AudioSource[0];
    [Tooltip("The two organ voices (cross-fade A / B).")]
    public AudioSource[] organSources = new AudioSource[0];
    [Tooltip("VVBC AudioSources the voice probe counts (crowd-audio.md#measurement-on-device).")]
    public AudioSource[] voiceProbeSources = new AudioSource[0];

    // ---- Situation (read by other Behaviours: the cheer-song selection) ----
    [HideInInspector] public float tension;
    [HideInInspector] public bool matchPlaying;
    [HideInInspector] public bool interludeActive;
    [HideInInspector] public int inning;
    [HideInInspector] public int half;
    [HideInInspector] public int outs;
    [HideInInspector] public int runnerMask;
    [HideInInspector] public int batterId;

    // ---- Configuration (VVBCConfigRoot crowd*; the defaults apply without a root) ----
    private AudioClip _ambientBaseClip;
    private AudioClip _ambientExcitedClip;
    private float _baseQuiet = 0.25f;
    private float _baseLoud = 0.4f;
    private float _excitedMax = 0.5f;
    private float _ambientFadeSeconds = 2f;
    private float _duckFactor = 0.63f;
    private AudioClip[] _cheerSmallClips = new AudioClip[0];
    private AudioClip[] _cheerLargeClips = new AudioClip[0];
    private AudioClip[] _homeRunClips = new AudioClip[0];
    private AudioClip[] _sighClips = new AudioClip[0];
    private AudioClip[] _applauseClips = new AudioClip[0];
    private AudioClip[] _surpriseClips = new AudioClip[0];
    private AudioClip[] _booClips = new AudioClip[0];
    private AudioClip[] _gameEndClips = new AudioClip[0];
    // Surprise, Sigh and Boo are background reactions: quiet, under the ambient's own lift.
    private readonly float[] _reactionVolume = { 0f, 1f, 1f, 1f, 1f, 0.3f, 1f, 0.3f, 0.3f, 1f };
    // The ambient lift of a background reaction, by kind: gain at its peak (dB), pitch at its
    // peak (percent), release (s). Attack: LiftAttack; a boo holds while its clip plays.
    private readonly float[] _liftDb = { 0f, 0f, 0f, 0f, 0f, 2f, 0f, 3f, 2f, 0f };
    private readonly float[] _liftPitch = { 0f, 0f, 0f, 0f, 0f, -4f, 0f, 4f, -3f, 0f };
    private readonly float[] _liftRelease = { 0f, 0f, 0f, 0f, 0f, 2f, 0f, 1.5f, 1f, 0f };
    private float _wBase = 0.1f;
    private float _wLate = 0.2f;
    private float _wClose = 0.2f;
    private float _wRunners = 0.25f;
    private float _wCount = 0.1f;
    private float _wTwoOuts = 0.1f;
    private float _wWalkOff = 0.2f;
    private float _betweenInningsLevel = 0.3f;
    private float _preGameLevel = 0.2f;
    private float _postGameLevel = 0.7f;
    private float _postGameSeconds = 30f;
    private float _practiceLevel = 0.1f;
    private float _strongHitMinSpeedKmh = 120f;
    private float _strongHitMinAngle = 5f;
    private float _strongHitMaxAngle = 50f;
    private float _bigFlyMinAngle = 15f;
    private float _pickoffRadius = 2.5f;
    private AudioClip[] _organHalfInningClips = new AudioClip[0];
    private AudioClip[] _organTimeClips = new AudioClip[0];
    private AudioClip[] _organGameStartClips = new AudioClip[0];
    private AudioClip[] _organGameEndClips = new AudioClip[0];
    private readonly float[] _organVolume = { 0f, 1f, 1f, 1f, 1f, 1f, 1f, 1f };
    private AudioClip[] _organStrikeoutClips = new AudioClip[0];
    private AudioClip[] _organHomeRunClips = new AudioClip[0];
    // A break interlude asked for while a strikeout / home-run sting plays starts when it ends.
    private int _deferredMoment;
    private int _deferredSeed;
    // Set by ReactionForRuling for a strikeout (batter out); the play that had its sting.
    private bool _strikeoutCue;
    // Set by ReactionForRuling for a walk (an intentional one too, no hit by pitch).
    private bool _walkCue;
    private int _strikeoutPlay;
    // The strikeout waiting for its reaction (StrikeoutDelaySeconds): when it plays, the highest
    // reaction held for it, whether its sting plays too.
    private bool _strikeoutWaiting;
    private double _strikeoutAt;
    private int _strikeoutReaction;
    private bool _strikeoutSting;
    private float _organFadeSeconds = 1f;

    // ---- Personal volumes (CrowdSoundSettingsBehaviour) ----
    private float _volAmbient = 1f;
    private float _volReactions = 1f;
    private float _volOrgan = 1f;

    // ---- Match following ----
    private int[] _state;
    private bool _followScheduled;
    private bool _primed;
    private bool _live;
    private int _phase;
    private int _paId;
    private int _matchSerial;
    private bool _betweenInnings;
    private bool _postGame;

    // ---- Ambient ----
    private float _baseVolume;
    private float _baseTarget;
    private float _excitedVolume;
    private float _excitedTarget;
    private float _duck = 1f;
    private float _duckTarget = 1f;
    private bool _songDuck;
    private bool _fading;
    // The running lift (a background reaction): its kind, time since it started, hold, envelope.
    private int _liftKind;
    private float _liftTime;
    private float _liftHold;
    private float _liftEnvelope;
    private float _liftPeakGain = 1f;

    // ---- Reactions ----
    private int _pending;
    private bool _flushScheduled;
    private int _slot;
    private int _currentKind;
    private double _reactionEndsAt;
    private double _reactionHoldsUntil;
    // The newest batted ball: a strong hit (its contact cheer is large), and one of those hit high
    // enough to be a big fly (its catch is cheered large).
    private bool _strongHit;
    private bool _bigFly;
    // A batted-ball play (crowd-audio.md#batted-ball-play): the ambient stays excited from the
    // contact until the defence's pitcher holds the ball, the ball is dead or the next pitch is
    // ruled, at most playMaxSeconds. Public: the ball adapter reports holders only meanwhile.
    [HideInInspector] public bool playExcited;
    private double _playEndsAt;
    private bool _pitcherHolds;
    private int _holdSerial;
    private bool _ambientReleasing;
    private float _playLevel = 1f;
    private float _playMaxSeconds = 20f;
    private readonly float[] _slotVolume = new float[2];
    private readonly float[] _slotTarget = new float[2];
    private readonly float[] _slotRate = new float[2];
    private readonly int[] _lastClip = new int[ReactionCount];
    private int _played;
    private int _dropped;

    // ---- Rulings of the newest play ----
    private int _rulingPlay;
    private int _fairBatter;
    private int _reachBase;
    private int _playOuts;
    // The score at the last ruling: a walk that came with a run forced it in.
    private int _runsSeen;

    // ---- Pickoffs ----
    private int _pickoffPa = -1;
    private int _pickoffCount;

    // ---- Organ ----
    private int _organSlot;
    private int _organMoment;
    private double _organEndsAt;
    private double _organStartedAt = -1.0;
    private int _organSeed;
    private readonly float[] _organSlotVolume = new float[2];
    private readonly float[] _organSlotTarget = new float[2];
    private readonly float[] _organSlotRate = new float[2];
    private int _interludes;

    // ---- Diagnostics ----
    private bool _started;
    private string _probeReaction = "";

    public int GetPlayedCount() { return _played; }
    public int GetDroppedCount() { return _dropped; }
    public int GetCurrentReaction() { return _currentKind; }
    public int GetPendingReaction() { return _pending; }
    public int GetInterludeCount() { return _interludes; }
    public int GetInterludeMoment() { return _organMoment; }
    public int GetPickoffCount() { return _pickoffCount; }
    public float GetBaseTarget() { return _baseTarget; }
    public float GetExcitedTarget() { return _excitedTarget; }
    public float GetDuckTarget() { return _duckTarget; }
    public int GetLiftKind() { return _liftKind; }
    public float GetLiftEnvelope() { return _liftEnvelope; }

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
        _started = true;
        LoadConfig();
        StartAmbient();
        GameObject settingsObject = GameObject.Find(SettingsName);
        if (settingsObject != null)
        {
            CrowdSoundSettingsBehaviour settings = settingsObject.GetComponent<CrowdSoundSettingsBehaviour>();
            if (settings != null) settings.RegisterCrowd(this);
        }
        if (match != null) match.AddChangeListener((UdonBehaviour)(Component)this);
        _OnMatchChanged();
    }

    // ---- Settings ----

    // From CrowdSoundSettingsBehaviour (0..1 each), at registration and at every change.
    public void ApplyVolumes(float ambient, float reactions, float organ)
    {
        _volAmbient = Mathf.Clamp01(ambient);
        _volReactions = Mathf.Clamp01(reactions);
        _volOrgan = Mathf.Clamp01(organ);
        ApplyAmbient();
        ApplyReactionVolumes();
        ApplyOrganVolumes();
    }

    // The cheer-song hand-over (crowd-audio.md#cheer-song-hand-over): the murmur steps back while a
    // song plays.
    public void _DuckForSong(bool on)
    {
        _songDuck = on;
        UpdateDuck();
    }

    // ---- Following the match ----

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
        // Read once on the next frame, like the umpire calls: the changes of one pass arrive together.
        if (_followScheduled) return;
        _followScheduled = true;
        SendCustomEventDelayedFrames(nameof(_FollowMatch), 1);
    }

#if VVBC_PROFILING
    public void _FollowMatch()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_FollowMatch();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_FollowMatch()
#else
    public void _FollowMatch()
#endif
    {
        _followScheduled = false;
        if (match == null || !match.IsMatchReady()) return;
        if (_state == null) _state = new int[MatchRules.Length];
        bool playing = match.IsMatchMode() && !match.IsPracticeActive() && match.CopyEffectiveState(_state);
        bool live = playing && match.IsLive();
        int regulation = match.regulationInnings;
        Follow(playing, live, regulation);
    }

    // The match state is in _state (when playing). Detects the transitions the crowd reacts to and
    // sets the ambient targets. The first look only remembers (a late joiner hears no past).
    public void Follow(bool playing, bool live, int regulation)
    {
        int[] m = _state;
        int newPhase = playing ? m[MatchRules.Phase] : MatchRules.PhaseNotStarted;
        int newInning = playing ? m[MatchRules.Inning] : 0;
        int newHalf = playing ? m[MatchRules.Half] : 0;
        int newPa = playing ? m[MatchRules.PaId] : 0;
        bool wasPlaying = matchPlaying;
        bool primed = _primed;
        _primed = true;
        if (!primed && playing) _runsSeen = TotalRuns();
        if (primed && playing && wasPlaying)
        {
            if (_phase == MatchRules.PhaseNotStarted && newPhase == MatchRules.PhaseInProgress)
                StartInterlude(MomentGameStart, m[MatchRules.MatchSerial]);
            else if (_phase == MatchRules.PhaseInProgress && newPhase == MatchRules.PhaseEnded)
            {
                QueueBreak(ReactionGameEnd);
                _postGame = true;
                SendCustomEventDelayedSeconds(nameof(_PostGameDecay), _postGameSeconds);
            }
            else if (newPhase == MatchRules.PhaseInProgress && (newInning != inning || newHalf != half)
                && newInning * 2 + newHalf > inning * 2 + half)
            {
                // The half inning ended (third out, or a half the umpire moved on).
                QueueBreak(ReactionApplause);
                _betweenInnings = true;
                StartInterlude(MomentHalfInning, newInning * 2 + newHalf);
            }
        }
        if (newPhase != MatchRules.PhaseEnded) _postGame = false;
        if (!live && _live) EndPlay(false);
        if (live && !_live)
        {
            _betweenInnings = false;
            // Play resumes: an interlude of a break ends early (the game's start and end play out).
            _deferredMoment = MomentNone;
            if (interludeActive && !PlaysOut(_organMoment)) EndInterludeEarly();
        }
        if (!playing) _betweenInnings = false;
        matchPlaying = playing;
        _live = live;
        _phase = newPhase;
        if (playing)
        {
            _matchSerial = m[MatchRules.MatchSerial];
            inning = newInning;
            half = newHalf;
            outs = m[MatchRules.Outs];
            runnerMask = (m[MatchRules.Runners] != 0 ? 1 : 0) | (m[MatchRules.Runners + 1] != 0 ? 2 : 0) | (m[MatchRules.Runners + 2] != 0 ? 4 : 0);
            batterId = m[MatchRules.PaBatter];
        }
        else
        {
            inning = 0;
            half = 0;
            outs = 0;
            runnerMask = 0;
            batterId = 0;
        }
        if (newPa != _paId)
        {
            _paId = newPa;
            _pickoffCount = 0;
        }
        tension = LevelFor(playing, newPhase, regulation);
        SetAmbientTargets(playExcited ? Mathf.Max(tension, _playLevel) : tension);
    }

    // The ambient level of the current state (crowd-audio.md#tension-0-1).
    public float LevelFor(bool playing, int phase, int regulation)
    {
        if (!playing) return _practiceLevel;
        if (phase == MatchRules.PhaseNotStarted) return _preGameLevel;
        if (phase == MatchRules.PhaseEnded) return _postGame ? _postGameLevel : _preGameLevel;
        if (_betweenInnings && !_live) return _betweenInningsLevel;
        int[] m = _state;
        return Tension(m[MatchRules.Inning], m[MatchRules.Half], m[MatchRules.Outs], m[MatchRules.Balls], m[MatchRules.Strikes],
            MatchRules.TeamRuns(m, RosterRules.TeamAway), MatchRules.TeamRuns(m, RosterRules.TeamHome), runnerMask, regulation);
    }

    // The game's tension (0..1) from the weights. runners: bit 0 = 1B, 1 = 2B, 2 = 3B.
    public float Tension(int atInning, int atHalf, int outCount, int balls, int strikes, int awayRuns, int homeRuns, int runners, int regulation)
    {
        int last = regulation > 0 ? regulation : 9;
        float late = atInning >= last ? 1f : atInning <= last - 3 ? 0f : (atInning - (last - 3)) / 3f;
        int difference = awayRuns > homeRuns ? awayRuns - homeRuns : homeRuns - awayRuns;
        float close = difference <= 1 ? 1f : difference <= 3 ? 0.5f : 0f;
        bool scoring = (runners & 6) != 0;
        float onBase = scoring ? 1f : (runners & 1) != 0 ? 0.4f : 0f;
        float count = strikes == 2 ? (balls == 3 ? 1f : 0.5f) : 0f;
        float twoOuts = outCount == 2 && scoring ? 1f : 0f;
        int runnersOn = (runners & 1) + ((runners >> 1) & 1) + ((runners >> 2) & 1);
        float walkOff = atHalf == MatchRules.HalfBottom && atInning >= last && homeRuns <= awayRuns
            && awayRuns - homeRuns <= runnersOn + 1 ? 1f : 0f;
        return Mathf.Clamp01(_wBase + _wLate * late + _wClose * close + _wRunners * onBase + _wCount * count
            + _wTwoOuts * twoOuts + _wWalkOff * walkOff);
    }

#if VVBC_PROFILING
    public void _PostGameDecay()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_PostGameDecay();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_PostGameDecay()
#else
    public void _PostGameDecay()
#endif
    {
        if (!_postGame) return;
        _postGame = false;
        if (matchPlaying && _phase == MatchRules.PhaseEnded) SetAmbientTargets(_preGameLevel);
    }

    // ---- Ambient ----

    private void StartAmbient()
    {
        StartLoops(ambientBaseSources, _ambientBaseClip);
        StartLoops(ambientExcitedSources, _ambientExcitedClip);
    }

    private void StartLoops(AudioSource[] sources, AudioClip clip)
    {
        if (sources == null || clip == null) return;
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source == null) continue;
            source.clip = clip;
            source.loop = true;
            source.playOnAwake = false;
            source.volume = 0f;
            // A random start per emitter, so the two sides never phase.
            source.timeSamples = Random.Range(0, Mathf.Max(1, clip.samples));
            source.Play();
        }
    }

    public void SetAmbientTargets(float level)
    {
        _baseTarget = Mathf.Lerp(_baseQuiet, _baseLoud, level);
        _excitedTarget = level <= 0.3f ? 0f : _excitedMax * (level - 0.3f) / 0.7f;
        StartFade();
    }

    private void UpdateDuck()
    {
        // A background reaction lifts the ambient instead of ducking it.
        // The contact cheer rises with the ambient: no duck either.
        bool reaction = _currentKind != ReactionNone && _currentKind != ReactionContact && !IsBackground(_currentKind);
        _duckTarget = reaction || interludeActive || _songDuck ? _duckFactor : 1f;
        StartFade();
    }

    private void ApplyAmbient()
    {
        float scale = _duck * _volAmbient * (1f + (_liftPeakGain - 1f) * _liftEnvelope);
        SetVolumes(ambientBaseSources, _baseVolume * scale);
        SetVolumes(ambientExcitedSources, _excitedVolume * scale);
        float pitch = 1f + _liftPitch[_liftKind] * 0.01f * _liftEnvelope;
        SetPitches(ambientBaseSources, pitch);
        SetPitches(ambientExcitedSources, pitch);
    }

    private static void SetPitches(AudioSource[] sources, float pitch)
    {
        if (sources == null) return;
        for (int i = 0; i < sources.Length; i++)
            if (sources[i] != null) sources[i].pitch = pitch;
    }

    private static void SetVolumes(AudioSource[] sources, float volume)
    {
        if (sources == null) return;
        for (int i = 0; i < sources.Length; i++)
            if (sources[i] != null) sources[i].volume = volume;
    }

    // ---- Fades ----

    private void StartFade()
    {
        if (_fading || !_started) return;
        _fading = true;
        SendCustomEventDelayedSeconds(nameof(_Fade), FadeStep);
    }

#if VVBC_PROFILING
    public void _Fade()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Fade();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Fade()
#else
    public void _Fade()
#endif
    {
        bool moving = StepFades(FadeStep);
        ApplyAmbient();
        ApplyReactionVolumes();
        ApplyOrganVolumes();
        StopSilentSlots();
        if (moving) SendCustomEventDelayedSeconds(nameof(_Fade), FadeStep);
        else _fading = false;
    }

    // Moves every value toward its target by one step; true while any is still moving.
    public bool StepFades(float dt)
    {
        float seconds = playExcited ? PlayRiseSeconds : _ambientReleasing ? PlayReleaseSeconds : _ambientFadeSeconds;
        float ambientStep = dt / Mathf.Max(0.05f, seconds);
        _baseVolume = Mathf.MoveTowards(_baseVolume, _baseTarget, ambientStep);
        _excitedVolume = Mathf.MoveTowards(_excitedVolume, _excitedTarget, ambientStep);
        if (_ambientReleasing && _baseVolume == _baseTarget && _excitedVolume == _excitedTarget) _ambientReleasing = false;
        _duck = Mathf.MoveTowards(_duck, _duckTarget, dt / DuckSeconds);
        bool moving = _baseVolume != _baseTarget || _excitedVolume != _excitedTarget || _duck != _duckTarget;
        if (_liftKind != ReactionNone)
        {
            _liftTime += dt;
            float attack = LiftAttack(_liftKind);
            _liftEnvelope = LiftEnvelope(_liftTime, attack, _liftHold, _liftRelease[_liftKind]);
            if (_liftTime >= attack + _liftHold + _liftRelease[_liftKind])
            {
                _liftKind = ReactionNone;
                _liftEnvelope = 0f;
            }
            moving = true;
        }
        for (int i = 0; i < 2; i++)
        {
            _slotVolume[i] = Mathf.MoveTowards(_slotVolume[i], _slotTarget[i], dt * _slotRate[i]);
            _organSlotVolume[i] = Mathf.MoveTowards(_organSlotVolume[i], _organSlotTarget[i], dt * _organSlotRate[i]);
            if (_slotVolume[i] != _slotTarget[i] || _organSlotVolume[i] != _organSlotTarget[i]) moving = true;
        }
        return moving;
    }

    private void StopSilentSlots()
    {
        for (int i = 0; i < 2; i++)
        {
            if (_slotTarget[i] == 0f && _slotVolume[i] == 0f && i < reactionSources.Length && reactionSources[i] != null && reactionSources[i].isPlaying)
                reactionSources[i].Stop();
            if (_organSlotTarget[i] == 0f && _organSlotVolume[i] == 0f && i < organSources.Length && organSources[i] != null && organSources[i].isPlaying)
                organSources[i].Stop();
        }
    }

    // ---- Ambient lift (background reactions) ----

    public static bool IsBackground(int kind)
    {
        return kind == ReactionSurprise || kind == ReactionSigh || kind == ReactionBoo;
    }

    // Seconds the lift takes to reach its peak: a gasp is sudden, a sigh sinks in.
    public static float LiftAttack(int kind)
    {
        switch (kind)
        {
            case ReactionSurprise: return 0.15f;
            case ReactionSigh: return 0.6f;
            case ReactionBoo: return 0.3f;
        }
        return 0.2f;
    }

    // 0 to 1 over the attack, 1 through the hold, back to 0 over the release.
    public static float LiftEnvelope(float t, float attack, float hold, float release)
    {
        if (t <= 0f) return 0f;
        if (t < attack) return t / attack;
        if (t < attack + hold) return 1f;
        if (release <= 0f) return 0f;
        return Mathf.Clamp01(1f - (t - attack - hold) / release);
    }

    public void StartLift(int kind, float hold)
    {
        if (!IsBackground(kind) || (_liftDb[kind] == 0f && _liftPitch[kind] == 0f)) return;
        _liftKind = kind;
        _liftTime = 0f;
        _liftHold = hold;
        _liftPeakGain = Mathf.Pow(10f, _liftDb[kind] / 20f);
        StartFade();
    }

    // ---- Reactions ----

    public static int Priority(int kind)
    {
        switch (kind)
        {
            case ReactionHomeRun: case ReactionGameEnd: return 4;
            case ReactionCheerLarge: case ReactionBoo: return 3;
            case ReactionCheerSmall: case ReactionApplause: case ReactionSigh: return 2;
            case ReactionSurprise: case ReactionContact: return 1;
        }
        return 0;
    }

    // The umpire's effects (manual = a press: plays in practice too, D3) and the home-run
    // presentation (automatic: in every mode, D2; other automatic reactions: matches only).
    public void PlayReaction(int kind, bool manual)
    {
        if (!manual && !matchPlaying && kind != ReactionHomeRun) return;
        Queue(kind);
        // The home-run organ, automatic or the umpire's button, in every mode (other interludes: matches only).
        if (kind == ReactionHomeRun) StartInterlude(MomentHomeRun, _paId);
    }

    // Reactions found in one pass (rulings read together) play once, on the next frame: the highest one.
    public void Queue(int kind)
    {
        if (kind <= ReactionNone || kind >= ReactionCount) return;
        if (Priority(kind) >= Priority(_pending)) _pending = kind;
        if (_flushScheduled) return;
        _flushScheduled = true;
        SendCustomEventDelayedFrames(nameof(_FlushReactions), 1);
    }

#if VVBC_PROFILING
    public void _FlushReactions()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_FlushReactions();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_FlushReactions()
#else
    public void _FlushReactions()
#endif
    {
        _flushScheduled = false;
        int kind = _pending;
        _pending = ReactionNone;
        if (kind != ReactionNone) StartReaction(kind, Time.timeAsDouble);
    }

    // How long a reaction of this kind keeps lower ones out.
    public static float HoldSeconds(int kind, float length)
    {
        return Priority(kind) >= Priority(ReactionHomeRun) ? length : Mathf.Min(length, ReactionHoldSeconds);
    }

    // A result plays over the contact cheer, and the next play's reaction over a long cheer's tail:
    // both step back slowly. Other reactions cross-fade.
    public static float StepBackSeconds(int kind, bool tail)
    {
        return kind == ReactionContact || tail ? ContactOverlapSeconds : ReactionCrossfadeSeconds;
    }

    // Starts a reaction on the free voice, cross-fading the playing one out. A playing reaction of
    // a higher priority is kept for its hold (the new one is dropped); the contact cheer always plays, and
    // gives way to anything.
    public bool StartReaction(int kind, double now)
    {
        bool playing = _currentKind != ReactionNone && now < _reactionEndsAt;
        if (playing && now < _reactionHoldsUntil && kind != ReactionContact && _currentKind != ReactionContact && Priority(kind) < Priority(_currentKind))
        {
            _dropped++;
            return false;
        }
        // The contact cheer shares its clips with the cheers (never the same one twice in a row).
        int cheer = kind != ReactionContact ? kind : _strongHit ? ReactionCheerLarge : ReactionCheerSmall;
        AudioClip clip = PickClip(cheer);
        if (clip == null)
        {
            _dropped++;
            return false;
        }
        _played++;
        int old = _slot;
        _slot = 1 - _slot;
        _slotTarget[old] = 0f;
        _slotRate[old] = 1f / StepBackSeconds(_currentKind, playing && now >= _reactionHoldsUntil);
        float volume = _reactionVolume[cheer];
        _slotVolume[_slot] = volume;
        _slotTarget[_slot] = volume;
        _slotRate[_slot] = 1f / ReactionCrossfadeSeconds;
        _currentKind = kind;
        _reactionEndsAt = now + clip.length;
        _reactionHoldsUntil = now + HoldSeconds(kind, clip.length);
        PlaySlot(clip);
        UpdateDuck();
        if (IsBackground(kind)) StartLift(kind, kind == ReactionBoo ? clip.length : 0f);
        SendCustomEventDelayedSeconds(nameof(_ReactionDone), clip.length + 0.05f);
        if (kind == ReactionCheerLarge || kind == ReactionHomeRun || kind == ReactionGameEnd) BeginProbe(kind);
        if (kind == ReactionGameEnd) SendCustomEventDelayedSeconds(nameof(_StartGameEndInterlude), clip.length);
        return true;
    }

    // Kept out of StartReaction: the AudioSource calls stay in a method with few locals.
    public void PlaySlot(AudioClip clip)
    {
        if (_slot >= reactionSources.Length) return;
        AudioSource source = reactionSources[_slot];
        if (source == null) return;
        source.Stop();
        source.clip = clip;
        source.volume = _slotVolume[_slot] * _volReactions;
        source.Play();
    }

    private void ApplyReactionVolumes()
    {
        for (int i = 0; i < 2 && i < reactionSources.Length; i++)
            if (reactionSources[i] != null) reactionSources[i].volume = _slotVolume[i] * _volReactions;
    }

#if VVBC_PROFILING
    public void _ReactionDone()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ReactionDone();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ReactionDone()
#else
    public void _ReactionDone()
#endif
    {
        ReactionDone(Time.timeAsDouble);
    }

    // A later reaction scheduled its own end: only the last one's end counts.
    public void ReactionDone(double now)
    {
        if (_currentKind == ReactionNone || now < _reactionEndsAt) return;
        _currentKind = ReactionNone;
        UpdateDuck();
    }

    private void FadeContact()
    {
        _slotTarget[_slot] = 0f;
        _slotRate[_slot] = 1f;
        _currentKind = ReactionNone;
        UpdateDuck();
    }

    private AudioClip PickClip(int kind)
    {
        AudioClip[] clips = ClipsFor(kind);
        if (clips == null || clips.Length == 0) return null;
        int index = 0;
        if (clips.Length > 1)
        {
            // Never the same one twice in a row.
            index = Random.Range(0, clips.Length - 1);
            if (index >= _lastClip[kind]) index++;
        }
        _lastClip[kind] = index;
        return clips[index];
    }

    private AudioClip[] ClipsFor(int kind)
    {
        switch (kind)
        {
            case ReactionCheerSmall: return _cheerSmallClips;
            case ReactionCheerLarge: return _cheerLargeClips;
            case ReactionHomeRun: return _homeRunClips;
            case ReactionSigh: return _sighClips;
            case ReactionApplause: return _applauseClips;
            case ReactionSurprise: return _surpriseClips;
            case ReactionBoo: return _booClips;
            case ReactionGameEnd: return _gameEndClips;
        }
        return null;
    }

    // ---- Rulings (forwarded by UmpireCallBehaviour: once per event, recent ones only) ----

    public void OnRuling(int playId, int code, int result, int outcome, int arg, int player)
    {
        // The umpire's calls and the crowd both read a match change on the next frame, in the order
        // they registered (Start order, not the same on every client): the change that came with
        // this ruling is followed first, so its runs are known (a forced-in run has no ruling of its own).
        if (_followScheduled) _FollowMatch();
        if (!matchPlaying) return;
        _strikeoutCue = false;
        _walkCue = false;
        int reaction = ReactionForRuling(playId, code, result, outcome, arg, player);
        if (_strikeoutCue) HoldStrikeout(reaction, playId, Time.timeAsDouble);
        else if (reaction != ReactionNone) Queue(reaction);
        if (_walkCue) StartWalkOrgan(playId, player);
        if (playExcited && RulingEndsPlay(code, result)) EndPlay(code == PlayRules.JudgeFoul);
    }

    // A strikeout reacts StrikeoutDelaySeconds after its ruling: the reaction and the sting together.
    // The change of sides or the game's end it makes waits with it, also when this pass followed
    // that one first (this frame's pending reaction and interlude).
    public void HoldStrikeout(int reaction, int playId, double now)
    {
        if (!_strikeoutWaiting)
        {
            _strikeoutWaiting = true;
            _strikeoutAt = now + StrikeoutDelaySeconds;
            _strikeoutReaction = ReactionNone;
            _strikeoutSting = false;
            SendCustomEventDelayedSeconds(nameof(_PlayStrikeout), StrikeoutDelaySeconds);
        }
        HoldReaction(reaction);
        if (_pending == ReactionApplause || _pending == ReactionGameEnd)
        {
            HoldReaction(_pending);
            _pending = ReactionNone;
        }
        if (interludeActive && _organMoment == MomentHalfInning && _organStartedAt == now)
        {
            _deferredMoment = _organMoment;
            _deferredSeed = _organSeed;
            _organSlotVolume[_organSlot] = 0f;
            EndInterludeEarly();
            ApplyOrganVolumes();
        }
        if (playId != _strikeoutPlay)
        {
            _strikeoutPlay = playId;
            _strikeoutSting = true;
        }
    }

    private void HoldReaction(int kind)
    {
        if (Priority(kind) >= Priority(_strikeoutReaction)) _strikeoutReaction = kind;
    }

    // The reaction of a change of sides or the game's end: with the strikeout that made it.
    public void QueueBreak(int kind)
    {
        if (_strikeoutWaiting) HoldReaction(kind);
        // The third out's applause goes on: the change of sides does not start it again.
        else if (kind != ReactionApplause || _currentKind != ReactionApplause) Queue(kind);
    }

#if VVBC_PROFILING
    public void _PlayStrikeout()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_PlayStrikeout();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_PlayStrikeout()
#else
    public void _PlayStrikeout()
#endif
    {
        PlayStrikeout(Time.timeAsDouble);
    }

    public void PlayStrikeout(double now)
    {
        if (!_strikeoutWaiting || now < _strikeoutAt - 0.05) return;
        _strikeoutWaiting = false;
        if (!matchPlaying)
        {
            _deferredMoment = MomentNone;
            return;
        }
        Queue(_strikeoutReaction);
        if (_strikeoutSting && StartInterlude(MomentStrikeout, _strikeoutPlay)) return;
        // No sting: the break's interlude that waited starts now (a running sting starts it at its end).
        int deferred = _deferredMoment;
        if (deferred == MomentNone || interludeActive) return;
        _deferredMoment = MomentNone;
        StartInterlude(deferred, _deferredSeed);
    }

    // The reaction to one applied ruling (crowd-audio.md#triggers). Keeps what the newest play's
    // earlier rulings told: the batter-runner of a fair ball, how far they got, the outs made.
    public int ReactionForRuling(int playId, int code, int result, int outcome, int arg, int player)
    {
        if (result != PlayRules.ResultApplied && result != PlayRules.ResultEndsLive && result != PlayRules.ResultAppliedFromPending) return ReactionNone;
        // The state is followed before the rulings that made it: a run already counted that the
        // last ruling had not seen came with this one.
        int runs = TotalRuns();
        bool runCame = runs > _runsSeen;
        _runsSeen = runs;
        // A home run is the home-run presentation's (MatchPresentationBehaviour._PlayHomeRun).
        if (PlayRules.IsHomeRunAward(code, result, arg)) return ReactionNone;
        // A live play spans plate appearances: what one pitch led to (its batter-runner, its
        // outs) starts again at the next pitch, so an out of an earlier plate appearance makes
        // no double play. A caught strikeout's catch belongs to the strike before it.
        if (playId != _rulingPlay || IsPitchRuling(code))
        {
            _rulingPlay = playId;
            _fairBatter = 0;
            _reachBase = 0;
            _playOuts = 0;
        }
        int paResult = PlayEvents.OutcomePaResult(outcome);
        switch (code)
        {
            case PlayRules.JudgeBall:
            case PlayRules.JudgeWalk:
                if (paResult != PlayRules.PaWalk) return ReactionNone;
                _walkCue = true;
                // A walk with the bases loaded forces a run in (no JudgeRunScored is logged for it).
                return runCame ? ReactionCheerLarge : ReactionCheerSmall;
            case PlayRules.JudgeCalledStrike:
            case PlayRules.JudgeSwingingStrike:
            case PlayRules.JudgeFoulTip:
            case PlayRules.JudgeFoul:
                if (paResult != PlayRules.PaStrikeout) return ReactionNone;
                _strikeoutCue = true;
                return OutMade(ReactionApplause);
            case PlayRules.JudgeStrikeoutCaught:
                _strikeoutCue = true;
                return OutMade(ReactionApplause);
            case PlayRules.JudgeCatch: return OutMade(_bigFly ? ReactionCheerLarge : ReactionApplause);
            case PlayRules.JudgeTagOut: return OutMade(ReactionSurprise);
            case PlayRules.JudgeForceOut: return OutMade(ReactionApplause);
            case PlayRules.JudgeAppealOut:
            case PlayRules.RulingOut:
                return OutMade(ReactionNone);
            case PlayRules.JudgeFairBall:
                _fairBatter = player;
                return ReactionNone;
            case PlayRules.JudgeForceSafe:
            case PlayRules.JudgeForceAdvance:
            case PlayRules.JudgeRunnerAdvance:
                return Reached(player, arg);
            case PlayRules.JudgeTagSafe:
                int reached = Reached(player, arg);
                return reached != ReactionNone ? reached : ReactionSurprise;
            case PlayRules.JudgeRunScored: return ReactionCheerLarge;
            case PlayRules.JudgeHitByPitch: return runCame ? ReactionCheerLarge : ReactionSurprise;
            case PlayRules.RulingError: return ReactionSigh;
        }
        return ReactionNone;
    }

    // The next pitch (or this batted ball's foul) ends the batted-ball play; its fair ball does not.
    public static bool RulingEndsPlay(int code, int result)
    {
        if (result != PlayRules.ResultApplied && result != PlayRules.ResultEndsLive && result != PlayRules.ResultAppliedFromPending) return false;
        return code != PlayRules.JudgeFairBall && IsPitchRuling(code);
    }

    public int TotalRuns()
    {
        if (_state == null) return 0;
        return MatchRules.TeamRuns(_state, RosterRules.TeamAway) + MatchRules.TeamRuns(_state, RosterRules.TeamHome);
    }

    // The rulings that start a pitch's outcome.
    public static bool IsPitchRuling(int code)
    {
        switch (code)
        {
            case PlayRules.JudgeBall:
            case PlayRules.JudgeCalledStrike:
            case PlayRules.JudgeSwingingStrike:
            case PlayRules.JudgeFoulTip:
            case PlayRules.JudgeFoul:
            case PlayRules.JudgeFairBall:
            case PlayRules.JudgeWalk:
            case PlayRules.JudgeHitByPitch:
                return true;
        }
        return false;
    }

    // The second out of one pitch's play is a double play.
    private int OutMade(int reaction)
    {
        _playOuts++;
        return _playOuts == 2 ? ReactionCheerLarge : reaction;
    }

    // The fair ball's batter-runner reached a base: a single cheers small, an extra-base hit large.
    private int Reached(int player, int baseIndex)
    {
        if (player <= 0 || player != _fairBatter || baseIndex <= _reachBase || baseIndex > 3) return ReactionNone;
        int before = _reachBase;
        _reachBase = baseIndex;
        if (baseIndex >= 2 && before < 2) return ReactionCheerLarge;
        if (baseIndex == 1 && before == 0) return ReactionCheerSmall;
        return ReactionNone;
    }

    // A walk's organ, with its cheer. The seed is the ruling's own (its play and its batter), the
    // same on every client: a live play can hold several walks.
    public void StartWalkOrgan(int playId, int batter)
    {
        if (match != null && WalkOrganPlays(match.regulationInnings)) StartInterlude(MomentWalk, playId + batter % 1000);
    }

    // Not when the walk forced in the winning run: the game's end has its own cheer and organ.
    public bool WalkOrganPlays(int regulation)
    {
        return _state != null && _phase != MatchRules.PhaseEnded && !GameFlowRules.WalkOff(_state, regulation);
    }

    // A play committed by Time (UmpireCallBehaviour, with the TIME call). A walk's piece goes on.
    public void OnTime(int playId)
    {
        if (interludeActive && _organMoment == MomentWalk) return;
        StartInterlude(MomentTime, playId);
    }

    // ---- Ball events (forwarded by CrowdBallAdapterBehaviour) ----

    // A pitch was released: a walk's organ ends (the play stays live after a walk, so its next live
    // play is no end), also one still waiting for a sting.
    public void OnPitchReleased()
    {
        if (_deferredMoment == MomentWalk) _deferredMoment = MomentNone;
        if (interludeActive && _organMoment == MomentWalk) EndInterludeEarly();
    }

    // A batted flight started: exit speed (km/h), launch angle (degrees above the horizon) and
    // whether it heads into fair territory. A fair one is cheered at once, a strong hit large and
    // any other small, and starts the batted-ball play; its result reacts again.
    public void OnBattedFlight(float speedKmh, float angleDegrees, bool fair)
    {
        if (!matchPlaying) return;
        _strongHit = fair && IsStrongHit(speedKmh, angleDegrees);
        _bigFly = _strongHit && angleDegrees >= _bigFlyMinAngle;
        if (!fair) return;
        Queue(ReactionContact);
        if (_live) StartPlay(Time.timeAsDouble);
    }

    // A hard liner or a big fly: the contact cheer is CheerLarge.
    public bool IsStrongHit(float speedKmh, float angleDegrees)
    {
        return speedKmh >= _strongHitMinSpeedKmh && angleDegrees >= _strongHitMinAngle && angleDegrees <= _strongHitMaxAngle;
    }

    public void StartPlay(double now)
    {
        playExcited = true;
        _pitcherHolds = false;
        _playEndsAt = now + _playMaxSeconds;
        SetAmbientTargets(Mathf.Max(tension, _playLevel));
        SendCustomEventDelayedSeconds(nameof(_PlayTimeout), _playMaxSeconds);
    }

    // foul: the batted ball went foul; its contact cheer fades out.
    public void EndPlay(bool foul)
    {
        if (foul && _currentKind == ReactionContact) FadeContact();
        if (!playExcited) return;
        playExcited = false;
        _pitcherHolds = false;
        _ambientReleasing = true;
        SetAmbientTargets(tension);
    }

#if VVBC_PROFILING
    public void _PlayTimeout()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_PlayTimeout();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_PlayTimeout()
#else
    public void _PlayTimeout()
#endif
    {
        PlayTimeout(Time.timeAsDouble);
    }

    public void PlayTimeout(double now)
    {
        if (playExcited && now >= _playEndsAt - 0.05) EndPlay(false);
    }

    // The confirmed ball holder changed during a batted-ball play (the ball adapter): the
    // defence's pitcher holding it for PitcherHoldSeconds ends the play (a pitcher fielding a
    // comebacker and throwing on does not).
    public void OnBallHolder(int holder)
    {
        if (!playExcited) return;
        _pitcherHolds = IsDefensePitcher(holder);
        if (!_pitcherHolds) return;
        _holdSerial++;
        SendCustomEventDelayedSeconds(nameof(_CheckPitcherHold), PitcherHoldSeconds);
    }

    public bool IsDefensePitcher(int holder)
    {
        if (holder <= 0 || match == null) return false;
        int defense = half == MatchRules.HalfTop ? RosterRules.TeamHome : RosterRules.TeamAway;
        return holder == match.GetSnapshotRolePlayer(RosterRules.RoleSlot(defense, RosterRules.RoleP));
    }

#if VVBC_PROFILING
    public void _CheckPitcherHold()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_CheckPitcherHold();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_CheckPitcherHold()
#else
    public void _CheckPitcherHold()
#endif
    {
        // Only the newest hold's check counts: an earlier one was followed by another holder.
        if (--_holdSerial > 0) return;
        if (_pitcherHolds) EndPlay(false);
    }

    // An accepted throw (not a pitch) published distance metres (horizontal) from the pitching
    // plate. A pickoff is the defence's pitcher's (D4).
    public void OnBallThrow(int publisher, float distance)
    {
        if (!matchPlaying || !_live || runnerMask == 0 || distance > _pickoffRadius || publisher <= 0 || match == null) return;
        int defense = half == MatchRules.HalfTop ? RosterRules.TeamHome : RosterRules.TeamAway;
        if (publisher != match.GetSnapshotRolePlayer(RosterRules.RoleSlot(defense, RosterRules.RoleP))) return;
        if (CountPickoff(distance)) Queue(ReactionBoo);
    }

    // A pickoff during a live match play with a runner on: the second one of a plate appearance
    // and every later one boos (D4).
    public bool CountPickoff(float distance)
    {
        if (!matchPlaying || !_live || runnerMask == 0 || distance > _pickoffRadius) return false;
        if (_pickoffPa != _paId)
        {
            _pickoffPa = _paId;
            _pickoffCount = 0;
        }
        _pickoffCount++;
        return _pickoffCount >= 2;
    }

    // ---- Organ interludes ----

    // Matches only, except the home-run sting: the home-run presentation plays in every mode (D2).
    public bool StartInterlude(int moment, int seed)
    {
        if (!matchPlaying && moment != MomentHomeRun) return false;
        AudioClip[] clips = OrganClipsFor(moment);
        if (clips == null || clips.Length == 0) return false;
        if (DeferInterlude(moment, seed, Time.timeAsDouble)) return true;
        AudioClip clip = clips[PickSeeded(seed, moment, clips.Length)];
        if (clip == null) return false;
        _interludes++;
        int old = _organSlot;
        _organSlot = 1 - _organSlot;
        _organSlotTarget[old] = 0f;
        _organSlotRate[old] = 1f / OrganCrossfadeSeconds;
        float volume = _organVolume[moment];
        _organSlotVolume[_organSlot] = volume;
        _organSlotTarget[_organSlot] = volume;
        _organSlotRate[_organSlot] = 1f / OrganCrossfadeSeconds;
        _organMoment = moment;
        if (!IsSting(moment)) _deferredMoment = MomentNone;
        _organSeed = seed;
        _organStartedAt = Time.timeAsDouble;
        _organEndsAt = _organStartedAt + clip.length;
        interludeActive = true;
        PlayOrgan(clip);
        UpdateDuck();
        SendCustomEventDelayedSeconds(nameof(_OrganDone), clip.length + 0.05f);
        return true;
    }

    public static bool IsSting(int moment)
    {
        return moment == MomentStrikeout || moment == MomentHomeRun;
    }

    // The game's start and end play to their end, also when play resumes.
    public static bool PlaysOut(int moment)
    {
        return moment == MomentGameStart || moment == MomentGameEnd;
    }

    // A break interlude (half inning, Time, game start / end) asked for while a sting still
    // plays, or a strikeout waits for its own, waits for it: the third-out strikeout plays its
    // sting, then the change.
    public bool DeferInterlude(int moment, int seed, double now)
    {
        if (IsSting(moment)) return false;
        if (!_strikeoutWaiting && (!interludeActive || !IsSting(_organMoment) || now >= _organEndsAt)) return false;
        _deferredMoment = moment;
        _deferredSeed = seed;
        return true;
    }

    // The same clip on every client: the pick is seeded from the synced state, not random.
    public static int PickSeeded(int seed, int moment, int count)
    {
        if (count <= 1) return 0;
        int value = (seed * 7919 + moment * 104729) % count;
        return value < 0 ? value + count : value;
    }

    public void PlayOrgan(AudioClip clip)
    {
        if (_organSlot >= organSources.Length) return;
        AudioSource source = organSources[_organSlot];
        if (source == null) return;
        source.Stop();
        source.clip = clip;
        source.volume = _organSlotVolume[_organSlot] * _volOrgan;
        source.Play();
    }

    private void ApplyOrganVolumes()
    {
        for (int i = 0; i < 2 && i < organSources.Length; i++)
            if (organSources[i] != null) organSources[i].volume = _organSlotVolume[i] * _volOrgan;
    }

    public void EndInterludeEarly()
    {
        _organSlotTarget[_organSlot] = 0f;
        _organSlotRate[_organSlot] = 1f / Mathf.Max(0.05f, _organFadeSeconds);
        interludeActive = false;
        _organEndsAt = 0.0;
        UpdateDuck();
    }

#if VVBC_PROFILING
    public void _OrganDone()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OrganDone();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OrganDone()
#else
    public void _OrganDone()
#endif
    {
        if (!interludeActive || Time.timeAsDouble < _organEndsAt) return;
        interludeActive = false;
        int deferred = _deferredMoment;
        _deferredMoment = MomentNone;
        if (deferred != MomentNone && StartInterlude(deferred, _deferredSeed)) return;
        UpdateDuck();
    }

#if VVBC_PROFILING
    public void _StartGameEndInterlude()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_StartGameEndInterlude();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_StartGameEndInterlude()
#else
    public void _StartGameEndInterlude()
#endif
    {
        if (matchPlaying && _phase == MatchRules.PhaseEnded) StartInterlude(MomentGameEnd, _matchSerial);
    }

    private AudioClip[] OrganClipsFor(int moment)
    {
        switch (moment)
        {
            case MomentHalfInning: return _organHalfInningClips;
            case MomentTime: case MomentWalk: return _organTimeClips;
            case MomentGameStart: return _organGameStartClips;
            case MomentGameEnd: return _organGameEndClips;
            case MomentStrikeout: return _organStrikeoutClips;
            case MomentHomeRun: return _organHomeRunClips;
        }
        return null;
    }

    // ---- Voice probe (crowd-audio.md#measurement-on-device) ----

    private void BeginProbe(int kind)
    {
        if (!_started) return;
        _probeReaction = ReactionName(kind);
        Probe("start");
        SendCustomEventDelayedSeconds(nameof(_ProbeLater), 1f);
    }

#if VVBC_PROFILING
    public void _ProbeLater()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ProbeLater();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ProbeLater()
#else
    public void _ProbeLater()
#endif
    {
        Probe("later");
    }

    // One [VVBC-EVT] line: how many of the watched VVBC voices play, and how many of those are virtual.
    public void Probe(string at)
    {
        int playing = 0;
        int virtualCount = 0;
        int watched = 0;
        for (int i = 0; i < voiceProbeSources.Length; i++)
        {
            AudioSource source = voiceProbeSources[i];
            if (source == null) continue;
            watched++;
            if (!source.isPlaying) continue;
            playing++;
            if (source.isVirtual) virtualCount++;
        }
        VRCPlayerApi local = Networking.LocalPlayer;
        int observer = Utilities.IsValid(local) ? local.playerId : 0;
        Debug.Log("[VVBC-EVT] {\"fmt\":1,\"comp\":\"crowd\",\"ev\":\"crowd.voice.probe\",\"sv\":1,\"rt\":" + EvtFixed(Time.realtimeSinceStartupAsDouble)
            + ",\"st\":" + EvtFixed(Networking.GetServerTimeInSeconds()) + ",\"obs\":" + observer + ",\"reaction\":\"" + _probeReaction
            + "\",\"at\":\"" + at + "\",\"watched\":" + watched + ",\"playing\":" + playing + ",\"virtual\":" + virtualCount + "}");
    }

    public static string ReactionName(int kind)
    {
        switch (kind)
        {
            case ReactionContact: return "Contact";
            case ReactionCheerSmall: return "CheerSmall";
            case ReactionCheerLarge: return "CheerLarge";
            case ReactionHomeRun: return "HomeRun";
            case ReactionSigh: return "Sigh";
            case ReactionApplause: return "Applause";
            case ReactionSurprise: return "Surprise";
            case ReactionBoo: return "Boo";
            case ReactionGameEnd: return "GameEnd";
        }
        return "None";
    }

    // Culture-independent fixed point with three decimals.
    public static string EvtFixed(double value)
    {
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * 1000.0 + 0.5);
        long whole = scaled / 1000L;
        string fraction = ((int)(scaled - whole * 1000L)).ToString();
        while (fraction.Length < 3) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }

    // ---- Configuration ----

    // Once, at Start. The root sits outside this folder, so its values are read by name; a value
    // the root does not hold keeps the default.
    private void LoadConfig()
    {
        GameObject rootObject = GameObject.Find(ConfigRootName);
        if (rootObject == null) return;
        UdonBehaviour config = (UdonBehaviour)rootObject.GetComponent(typeof(UdonBehaviour));
        if (config == null) return;
        _ambientBaseClip = (AudioClip)config.GetProgramVariable("crowdAmbientBaseClip");
        _ambientExcitedClip = (AudioClip)config.GetProgramVariable("crowdAmbientExcitedClip");
        _baseQuiet = ConfigFloat(config, "crowdAmbientBaseQuietVolume", _baseQuiet);
        _baseLoud = ConfigFloat(config, "crowdAmbientBaseLoudVolume", _baseLoud);
        _excitedMax = ConfigFloat(config, "crowdAmbientExcitedMaxVolume", _excitedMax);
        _ambientFadeSeconds = ConfigFloat(config, "crowdAmbientFadeSeconds", _ambientFadeSeconds);
        _duckFactor = ConfigFloat(config, "crowdDuckVolume", _duckFactor);
        _cheerSmallClips = ConfigClips(config, "crowdCheerSmallClips");
        _cheerLargeClips = ConfigClips(config, "crowdCheerLargeClips");
        _homeRunClips = ConfigClips(config, "crowdHomeRunClips");
        _sighClips = ConfigClips(config, "crowdSighClips");
        _applauseClips = ConfigClips(config, "crowdApplauseClips");
        _surpriseClips = ConfigClips(config, "crowdSurpriseClips");
        _booClips = ConfigClips(config, "crowdBooClips");
        _gameEndClips = ConfigClips(config, "crowdGameEndClips");
        _reactionVolume[ReactionCheerSmall] = ConfigFloat(config, "crowdCheerSmallVolume", 1f);
        _reactionVolume[ReactionCheerLarge] = ConfigFloat(config, "crowdCheerLargeVolume", 1f);
        _reactionVolume[ReactionHomeRun] = ConfigFloat(config, "crowdHomeRunVolume", 1f);
        _reactionVolume[ReactionSigh] = ConfigFloat(config, "crowdSighVolume", 0.3f);
        _reactionVolume[ReactionApplause] = ConfigFloat(config, "crowdApplauseVolume", 1f);
        _reactionVolume[ReactionSurprise] = ConfigFloat(config, "crowdSurpriseVolume", 0.3f);
        _reactionVolume[ReactionBoo] = ConfigFloat(config, "crowdBooVolume", 0.3f);
        _reactionVolume[ReactionGameEnd] = ConfigFloat(config, "crowdGameEndVolume", 1f);
        LoadLift(config, ReactionSurprise, "crowdSurprise");
        LoadLift(config, ReactionSigh, "crowdSigh");
        LoadLift(config, ReactionBoo, "crowdBoo");
        _wBase = ConfigFloat(config, "crowdTensionBase", _wBase);
        _wLate = ConfigFloat(config, "crowdTensionLate", _wLate);
        _wClose = ConfigFloat(config, "crowdTensionClose", _wClose);
        _wRunners = ConfigFloat(config, "crowdTensionRunners", _wRunners);
        _wCount = ConfigFloat(config, "crowdTensionCount", _wCount);
        _wTwoOuts = ConfigFloat(config, "crowdTensionTwoOuts", _wTwoOuts);
        _wWalkOff = ConfigFloat(config, "crowdTensionWalkOff", _wWalkOff);
        _betweenInningsLevel = ConfigFloat(config, "crowdTensionBetweenInnings", _betweenInningsLevel);
        _preGameLevel = ConfigFloat(config, "crowdTensionPreGame", _preGameLevel);
        _postGameLevel = ConfigFloat(config, "crowdTensionPostGame", _postGameLevel);
        _postGameSeconds = ConfigFloat(config, "crowdTensionPostGameSeconds", _postGameSeconds);
        _practiceLevel = ConfigFloat(config, "crowdTensionPractice", _practiceLevel);
        _strongHitMinSpeedKmh = ConfigFloat(config, "crowdStrongHitMinSpeedKmh", _strongHitMinSpeedKmh);
        _strongHitMinAngle = ConfigFloat(config, "crowdStrongHitMinAngle", _strongHitMinAngle);
        _strongHitMaxAngle = ConfigFloat(config, "crowdStrongHitMaxAngle", _strongHitMaxAngle);
        _bigFlyMinAngle = ConfigFloat(config, "crowdBigFlyMinAngle", _bigFlyMinAngle);
        _playLevel = ConfigFloat(config, "crowdPlayLevel", _playLevel);
        _playMaxSeconds = ConfigFloat(config, "crowdPlayMaxSeconds", _playMaxSeconds);
        _pickoffRadius = ConfigFloat(config, "crowdPickoffMoundRadius", _pickoffRadius);
        _organHalfInningClips = ConfigClips(config, "crowdOrganHalfInningClips");
        _organTimeClips = ConfigClips(config, "crowdOrganTimeClips");
        _organGameStartClips = ConfigClips(config, "crowdOrganGameStartClips");
        _organGameEndClips = ConfigClips(config, "crowdOrganGameEndClips");
        _organStrikeoutClips = ConfigClips(config, "crowdOrganStrikeoutClips");
        _organHomeRunClips = ConfigClips(config, "crowdOrganHomeRunClips");
        _organVolume[MomentHalfInning] = ConfigFloat(config, "crowdOrganHalfInningVolume", 1f);
        _organVolume[MomentTime] = ConfigFloat(config, "crowdOrganTimeVolume", 1f);
        _organVolume[MomentWalk] = _organVolume[MomentTime];
        _organVolume[MomentGameStart] = ConfigFloat(config, "crowdOrganGameStartVolume", 1f);
        _organVolume[MomentGameEnd] = ConfigFloat(config, "crowdOrganGameEndVolume", 1f);
        _organVolume[MomentStrikeout] = ConfigFloat(config, "crowdOrganStrikeoutVolume", 1f);
        _organVolume[MomentHomeRun] = ConfigFloat(config, "crowdOrganHomeRunVolume", 1f);
        _organFadeSeconds = ConfigFloat(config, "crowdOrganFadeSeconds", _organFadeSeconds);
    }

    private void LoadLift(UdonBehaviour config, int kind, string prefix)
    {
        _liftDb[kind] = ConfigFloat(config, prefix + "LiftDb", _liftDb[kind]);
        _liftPitch[kind] = ConfigFloat(config, prefix + "LiftPitch", _liftPitch[kind]);
        _liftRelease[kind] = ConfigFloat(config, prefix + "LiftSeconds", _liftRelease[kind]);
    }

    private static float ConfigFloat(UdonBehaviour config, string name, float fallback)
    {
        object value = config.GetProgramVariable(name);
        return value != null ? (float)value : fallback;
    }

    private static AudioClip[] ConfigClips(UdonBehaviour config, string name)
    {
        object value = config.GetProgramVariable(name);
        return value != null ? (AudioClip[])value : new AudioClip[0];
    }
}
