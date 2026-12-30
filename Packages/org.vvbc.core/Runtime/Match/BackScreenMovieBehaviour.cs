using TMPro;
using Tsukimi;
using UnityEngine;
using VRC.SDK3.Rendering;
using VRC.SDKBase;
using VRC.Udon;

// The movies on the screens in centre field (docs/development/back-screen-movies.md): a hit, a strikeout, a
// run and a walk on the lower screen, and who is up or pitches; play ball, the change of sides, a home run and the end of the game on
// the centre screen, over the boards. Local on every client: it follows the applied rulings
// (UmpireCallBehaviour), the match state and the ball, and sends nothing. A client that joins later shows
// nothing of the past.
//
// A movie is one flat mesh and its texts, moved by their shader from the time since the movie started. This
// Behaviour writes the texts, switches the movie's object on, sets the start time once and switches the object
// off at its end; nothing runs in between.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BackScreenMovieBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BackScreenMovieBehaviour", "none" };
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
    public const int MovieNone = -1;
    // The lower screen.
    public const int MovieHit = 0;
    public const int MovieStrikeout = 1;
    public const int MovieRun = 2;
    public const int MovieWalk = 3;
    // The centre screen.
    public const int MoviePlayBall = 4;
    public const int MovieChange = 5;
    public const int MovieHomeRun = 6;
    public const int MovieFinal = 7;
    public const int MovieDraw = 8;
    // The lower screen as well: who is up, who pitches.
    public const int MovieBatter = 9;
    public const int MoviePitcher = 10;
    public const int MovieCount = 11;

    public const int ScreenLower = 0;
    public const int ScreenCentre = 1;

    // The texts a movie writes, "+ team" where both teams have one.
    public const int LabelHitName = 0;
    public const int LabelHitInfo = 1;
    public const int LabelStrikeoutName = 2;
    public const int LabelStrikeoutSpeed = 3;
    public const int LabelWalkName = 4;
    public const int LabelWalkInfo = 5;
    public const int LabelRunGain = 6;
    public const int LabelRunWord = 7;
    public const int LabelRunTeam = 8;         // + team
    public const int LabelRunStands = 10;      // + team: runs that stay
    public const int LabelRunBefore = 12;      // + team: rolls out
    public const int LabelRunAfter = 14;       // + team: rolls in
    public const int LabelPlayTeam = 16;       // + team
    public const int LabelChangeInning = 18;   // in the middle of an inning
    public const int LabelChangeBefore = 19;   // after an inning: rolls out
    public const int LabelChangeAfter = 20;    // rolls in
    public const int LabelChangeAtBat = 21;
    public const int LabelChangeNext = 22;
    public const int LabelChangeTeam = 23;     // + team
    public const int LabelChangeRuns = 25;     // + team
    public const int LabelHomeRunName = 27;
    public const int LabelHomeRunKind = 28;
    public const int LabelFinalWinner = 29;
    public const int LabelFinalWinnerRuns = 30;
    public const int LabelFinalLoser = 31;
    public const int LabelFinalLoserRuns = 32;
    public const int LabelFinalResult = 33;    // the loser's runs beside the winner's at the end
    public const int LabelDrawTeam = 34;       // + team
    public const int LabelDrawRuns = 36;       // + team
    public const int LabelCount = 38;

    // x, y: when the movie on the lower / centre screen started, in _Time.y (Time.timeSinceLevelLoad).
    // z, w: whose movie it is (RosterRules.TeamAway / TeamHome): the shader takes that team's colours.
    public const string StartGlobal = "_UdonBackScreenMovieStart";
    // The LED bands of the stadium (StadiumLedBand.shader): x what they show (Band*), y when it started,
    // z whose it is. The centre screen's movie goes before the lower one's; a hit and a walk leave them alone.
    public const string BandGlobal = "_UdonStadiumEvent";
    public const int BandNone = 0;
    public const int BandPlayBall = 1;
    public const int BandHomeRun = 2;
    public const int BandRun = 3;
    public const int BandStrikeout = 4;
    public const int BandChange = 5;
    public const int BandFinal = 6;
    public const int BandDraw = 7;

    // The change of sides and the end of the game wait this long: the play's last call and the board come first.
    private const float BreakDelaySeconds = 1.5f;
    // Runs wait this long: a home run's ruling can arrive after the score it made.
    private const float RunDelaySeconds = 0.5f;
    // An event delayed until a time can come a little before it.
    private const float TimeSlack = 0.02f;
    // One strikeout can come as two rulings (the strike, then the catch).
    private const float StrikeoutGuardSeconds = 3f;
    // The runs of a finished game count up from here for one second.
    private const float CountUpAtSeconds = 2.1f;
    private const float CountUpStepSeconds = 0.125f;
    // A quiet dot between two words (the font has none).
    private const string Dot = " <voffset=0.22em>.</voffset> ";
    private const int NextBatters = 3;
    // An introduction waits this long: the call comes first, and the day's record of the play that just ended.
    private const float IntroDelaySeconds = 1f;
    // While the batted ball is loose nothing tells when it is picked up: looked at again this often.
    private const float IntroRetrySeconds = 0.5f;
    private const int Intros = (1 << MovieBatter) | (1 << MoviePitcher);

    [Header("References")]
    [Tooltip("The match: its state (runs, hits, half inning, end) and its change notifications.")]
    public MatchControllerBehaviour match;
    [Tooltip("Batting order and positions.")]
    public RosterManagerBehaviour roster;
    [Tooltip("The synced team names. Unset = AWAY / HOME.")]
    public MatchTeamMetadataBehaviour teamNames;
    [Tooltip("The team colours (the shader reads them by itself; here for the scored runs). Unset = scoredColor.")]
    public StadiumColorsBehaviour colors;

    [Tooltip("Who is up and who pitches: writes the texts and the picture of an introduction. Unset = none are shown.")]
    public BackScreenIntroSourceBehaviour intros;

    [Header("Movies (VVBC > Match > Build Back Screen Movies)")]
    [Tooltip("One object per movie (Movie* constants), off while it does not play.")]
    public GameObject[] movies = new GameObject[0];
    [Tooltip("Length of each movie.")]
    public float[] seconds = new float[0];
    [Tooltip("The texts the movies write (Label* constants).")]
    public TextMeshPro[] labels = new TextMeshPro[0];
    [Tooltip("The change movie's inning column in the middle of an inning (the arrow turns down).")]
    public GameObject changeMiddle;
    [Tooltip("The change movie's inning column after an inning (the arrow turns up, the number moves on).")]
    public GameObject changeAfter;
    [Tooltip("Run movie: the team that scored, without team colours.")]
    public Color scoredColor = new Color(1f, 211f / 255f, 110f / 255f);
    [Tooltip("Run movie: the other team.")]
    public Color otherColor = Color.white;

    // ---- What plays ----
    private int _lower = MovieNone;
    private int _centre = MovieNone;
    private float _lowerEnds;
    private float _centreEnds;
    // Movies waiting to start, one bit each.
    private int _due;
    private bool _advanceQueued;
    private float _breakAt;
    private float _runsAt;
    private Vector4 _starts;
    // Whose movie Prepare wrote; Home where it is nobody's (a draw, a home run in practice).
    private int _team = RosterRules.TeamHome;
    private int _startId;
    private bool _startIdKnown;
    private Vector4 _band;
    private int _bandId;
    private int _bandMovie = MovieNone;
    private readonly int[] _shown = new int[MovieCount];

    // ---- The match as the movies know it ----
    private int[] _state;
    private bool _known;
    private int _phase;
    private int _halves;
    private int _serial;
    private int _corrections;
    // Runs and hits whose movie was shown, per team.
    private readonly int[] _runs = new int[RosterRules.TeamCount];
    private readonly int[] _hits = new int[RosterRules.TeamCount];
    // Both teams' runs when the last pitch was thrown: a home run's count from there.
    private int _runsAtPitch;

    // ---- What the movies are about ----
    // The batter of the newest fair ball until it is a hit or the next pitch is thrown.
    private int _fairBatter;
    private int _hitBatter;
    private int _walkBatter;
    private int _homeRunBatter;
    // The batter of the newest fair ball until the next pitch is thrown, also once its hit is counted.
    private int _lastHitter;
    // The newest pitch: who threw it by hand (0 = nobody) and how fast.
    private int _pitcher;
    private int _pitchKmh;
    private float _strikeoutAt = -100f;
    // The plate appearance, its batter and the pitcher of a half inning that were introduced (or passed over) last.
    private int _introPa, _introBatter, _introHalf, _introPitcher;
    private float _introAt;
    private int _countWinner;
    private int _countLoser;

    // ---- Diagnostics (tests, the simulation) ----
    public int GetLowerMovie() { return _lower; }
    public int GetCentreMovie() { return _centre; }
    public int GetShownCount(int movie) { return movie >= 0 && movie < MovieCount ? _shown[movie] : 0; }
    public int GetDueMovies() { return _due; }
    public int GetBandEvent() { return (int)_band.x; }
    public int GetBandTeam() { return (int)_band.z; }
    public int GetMovieTeam(int screen) { return (int)(screen == ScreenLower ? _starts.z : _starts.w); }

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
        for (int i = 0; i < movies.Length; i++) if (movies[i] != null && movies[i].activeSelf) movies[i].SetActive(false);
        if (colors != null) colors.Prepare();
        if (match == null) return;
        match.AddDeferredChangeListener((UdonBehaviour)(Component)this, true);
        if (roster != null && intros != null) roster.AddChangeListener((UdonBehaviour)(Component)this);
        _OnMatchChanged();
    }

    // ---- The match state (runs, hits, half innings, the end) ----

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
        Look(Refresh(), Time.timeSinceLevelLoad);
    }

    // Another pitcher changes the roster alone.
#if VVBC_PROFILING
    public void _OnRosterChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnRosterChanged(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnRosterChanged()
#else
    public void _OnRosterChanged()
#endif
    {
        if (_known && Refresh()) LookForIntros(true, _halves, Time.timeSinceLevelLoad);
    }

    // Reads the state; false without a match in play (practice, or nothing known yet).
    public bool Refresh()
    {
        if (match == null || !match.adjReady || match.adjPractice) return false;
        if (_state == null) _state = new int[MatchRules.Length];
        return match.CopyEffectiveState(_state) && _state[MatchRules.FieldMode] == MatchRules.FieldMatch;
    }

    // What changed since the last look. The first look at a match, and one after the umpire corrected it,
    // only remember.
    public void Look(bool playing, float now)
    {
        if (!playing)
        {
            _known = false;
            DropIntros();
            return;
        }
        int[] m = _state;
        int phase = m[MatchRules.Phase];
        int halves = m[MatchRules.Inning] * 2 + m[MatchRules.Half];
        LookForIntros(_known && m[MatchRules.MatchSerial] == _serial, halves, now);
        bool follows = _known && m[MatchRules.MatchSerial] == _serial && m[MatchRules.CorrectionRevision] == _corrections;
        bool wasPlaying = _phase == MatchRules.PhaseInProgress;
        bool later = halves > _halves;
        _known = true;
        _serial = m[MatchRules.MatchSerial];
        _corrections = m[MatchRules.CorrectionRevision];
        _phase = phase;
        _halves = halves;
        if (!follows)
        {
            RememberScore();
            _runsAtPitch = TotalRuns();
            return;
        }
        if (wasPlaying && phase == MatchRules.PhaseEnded)
        {
            // The end takes the place of a change that waits.
            _due &= ~(1 << MovieChange);
            DueAfterBreak(m[MatchRules.Result] == MatchRules.ResultTie ? MovieDraw : MovieFinal, now);
        }
        else if (wasPlaying && phase == MatchRules.PhaseInProgress && later) DueAfterBreak(MovieChange, now);
        if (_centre == MovieHomeRun)
        {
            // The score came after the ruling of the home run that made it.
            SetText(LabelHomeRunKind, HomeRunKind(RunsSincePitch()));
            RememberScore();
            return;
        }
        LookForHit();
        if ((_due & (1 << MovieRun)) != 0) return;
        for (int team = 0; team < RosterRules.TeamCount; team++)
        {
            if (MatchRules.TeamRuns(m, team) <= _runs[team]) continue;
            _runsAt = now + RunDelaySeconds;
            Due(MovieRun);
            return;
        }
    }

    // Who is to be introduced: a pitcher when a half inning begins or another one takes the mound, a batter once per
    // plate appearance and again when the umpire puts another one there. The first look only remembers.
    public void LookForIntros(bool follows, int halves, float now)
    {
        if (_state[MatchRules.Phase] != MatchRules.PhaseInProgress)
        {
            DropIntros();
            return;
        }
        int pitcher = PitcherInRoster();
        int batter = _state[MatchRules.PaBatter];
        int pa = _state[MatchRules.PaId];
        bool newPitcher = pitcher > 0 && (halves != _introHalf || pitcher != _introPitcher);
        bool newBatter = batter > 0 && (pa != _introPa || batter != _introBatter);
        if (pitcher > 0)
        {
            _introHalf = halves;
            _introPitcher = pitcher;
        }
        if (batter > 0)
        {
            _introPa = pa;
            _introBatter = batter;
        }
        if (!follows || intros == null || (!newPitcher && !newBatter)) return;
        _introAt = now + IntroDelaySeconds;
        if (newPitcher) Due(MoviePitcher);
        if (newBatter) Due(MovieBatter);
    }

    // No match in play: nobody is introduced any more.
    public void DropIntros()
    {
        _introPa = 0;
        _introBatter = 0;
        _introHalf = 0;
        _introPitcher = 0;
        _due &= ~Intros;
        if (_lower == MovieBatter || _lower == MoviePitcher) Stop(ScreenLower);
    }

    // The next pitch can come: the batting order moves on while the batted ball is still in play.
    public bool PlayIsOver()
    {
        if (match == null || !match.IsLive()) return true;
        if (!match.IsAcceptingPitch()) return false;
        MatchBallQueryBehaviour ball = match.ballQuery;
        return ball == null || !ball.BallBattedFlight() || ball.HasConfirmedHold();
    }

    // Both teams' runs in the state read last.
    public int TotalRuns()
    {
        return MatchRules.TeamRuns(_state, RosterRules.TeamAway) + MatchRules.TeamRuns(_state, RosterRules.TeamHome);
    }

    // What the board gained since the last pitch.
    public int RunsSincePitch() { return _known ? TotalRuns() - _runsAtPitch : 0; }

    // The runs and hits of the state read last have had their movies.
    public void RememberScore()
    {
        for (int team = 0; team < RosterRules.TeamCount; team++)
        {
            _runs[team] = MatchRules.TeamRuns(_state, team);
            _hits[team] = _state[MatchRules.Hits + team];
        }
    }

    // A hit counted for the batter of a fair ball (the board's H): the state and the ruling come in any order.
    public void LookForHit()
    {
        if (_fairBatter <= 0 || !_known) return;
        for (int team = 0; team < RosterRules.TeamCount; team++)
        {
            int hits = _state[MatchRules.Hits + team];
            if (hits <= _hits[team]) continue;
            _hits[team] = hits;
            _hitBatter = _fairBatter;
            _fairBatter = 0;
            Due(MovieHit);
            return;
        }
    }

    // ---- Rulings (UmpireCallBehaviour: each applied one once, recent ones only) ----

    public void OnRuling(int code, int result, int outcome, int arg, int player)
    {
        Ruled(code, result, outcome, arg, player, match != null && match.adjPractice, Time.timeSinceLevelLoad);
    }

    public void Ruled(int code, int result, int outcome, int arg, int player, bool practice, float now)
    {
        // A home run is told by the presentation (_OnHomeRun, right after this ruling).
        if (PlayRules.IsHomeRunAward(code, result, arg))
        {
            _homeRunBatter = player;
            return;
        }
        if (code == PlayRules.JudgeFairBall && result == PlayRules.ResultApplied) _lastHitter = player;
        if (practice) return;
        if (result != PlayRules.ResultApplied && result != PlayRules.ResultEndsLive && result != PlayRules.ResultAppliedFromPending) return;
        int ended = PlayEvents.OutcomePaResult(outcome);
        if (code == PlayRules.JudgeStrikeoutCaught || ended == PlayRules.PaStrikeout)
        {
            if (now - _strikeoutAt < StrikeoutGuardSeconds) return;
            _strikeoutAt = now;
            Due(MovieStrikeout);
        }
        else if (ended == PlayRules.PaWalk)
        {
            _walkBatter = player;
            Due(MovieWalk);
        }
        else if (code == PlayRules.JudgeFairBall)
        {
            _fairBatter = player;
            LookForHit();
        }
    }

    // The first live play of a match (UmpireCallBehaviour, with the PLAY BALL call).
    public void OnPlayBall()
    {
        Due(MoviePlayBall);
    }

    // The home run presentation (MatchPresentationBehaviour.homeRunReceivers): automatic, or the umpire's HOMER button.
#if VVBC_PROFILING
    public void _OnHomeRun()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnHomeRun();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnHomeRun()
#else
    public void _OnHomeRun()
#endif
    {
        if (_centre != MovieHomeRun) Due(MovieHomeRun);
    }

    // ---- The ball (BackScreenMovieBallAdapterBehaviour) ----

    // A pitch was thrown: every movie ends, and nothing waits any longer.
    public void OnPitch(int pitcher, int kmh)
    {
        _pitcher = pitcher;
        _pitchKmh = kmh;
        _fairBatter = 0;
        _homeRunBatter = 0;
        _lastHitter = 0;
        _due = 0;
        if (_known)
        {
            RememberScore();
            _runsAtPitch = TotalRuns();
        }
        Stop(ScreenLower);
        Stop(ScreenCentre);
    }

    // ---- What plays when ----

    public static int ScreenOf(int movie) { return movie >= MoviePlayBall && movie <= MovieDraw ? ScreenCentre : ScreenLower; }

    // Looked at in the next frame, when everything of this change has been read (_Advance).
    public void Due(int movie)
    {
        _due |= 1 << movie;
        if (_advanceQueued) return;
        _advanceQueued = true;
        SendCustomEventDelayedFrames(nameof(_Advance), 1);
    }

    public void DueAfterBreak(int movie, float now)
    {
        _breakAt = now + BreakDelaySeconds;
        Due(movie);
    }

#if VVBC_PROFILING
    public void _Advance()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Advance();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Advance()
#else
    public void _Advance()
#endif
    {
        _advanceQueued = false;
        float now = Time.timeSinceLevelLoad;
        Advance(now);
        float wait = WaitOf(_due, now);
        if ((_due & Intros) != 0 && _lower == MovieNone && _centre == MovieNone)
        {
            float rest = Mathf.Max(_introAt - now, IntroRetrySeconds);
            if (wait <= 0f || rest < wait) wait = rest;
        }
        if (wait > 0f) SendCustomEventDelayedSeconds(nameof(_Advance), wait);
    }

    // Ends what is over and starts what is due.
    public void Advance(float now)
    {
        if (_lower != MovieNone && now >= _lowerEnds - TimeSlack) Stop(ScreenLower);
        if (_centre != MovieNone && now >= _centreEnds - TimeSlack) Stop(ScreenCentre);
        if (_due == 0) return;
        // The centre first: a home run is also its hit and its runs.
        int movie = NextCentre(_due, _centre, now >= _breakAt - TimeSlack);
        if (movie != MovieNone) Play(movie, now);
        movie = NextLower(_due, _lower, now >= _runsAt - TimeSlack);
        if (movie == MovieNone && (_due & Intros) != 0 && now >= _introAt - TimeSlack && PlayIsOver()) movie = NextIntro(_due, _lower, _centre);
        if (movie != MovieNone) Play(movie, now);
    }

    // How long until a movie that is due may start for its time alone; 0 = none waits for one. (A movie that
    // waits for the one on its screen is looked at again when that one ends.)
    public float WaitOf(int due, float now)
    {
        float wait = 0f;
        if ((due & (1 << MovieRun)) != 0 && now < _runsAt - TimeSlack) wait = _runsAt - now;
        int afterBreak = (1 << MovieChange) | (1 << MovieFinal) | (1 << MovieDraw);
        if ((due & afterBreak) != 0 && now < _breakAt - TimeSlack && (wait <= 0f || _breakAt - now < wait)) wait = _breakAt - now;
        return wait;
    }

    // A strikeout and a walk take the screen at once; a hit, then the runs it brought, wait for it.
    public static int NextLower(int due, int playing, bool runsRested)
    {
        if ((due & (1 << MovieStrikeout)) != 0) return MovieStrikeout;
        if ((due & (1 << MovieWalk)) != 0) return MovieWalk;
        if (playing != MovieNone) return MovieNone;
        if ((due & (1 << MovieHit)) != 0) return MovieHit;
        if ((due & (1 << MovieRun)) != 0 && runsRested) return MovieRun;
        return MovieNone;
    }

    // The introductions come after everything else, on both screens: the pitcher, then the batter.
    public static int NextIntro(int due, int lower, int centre)
    {
        if (lower != MovieNone || centre != MovieNone || (due & ~Intros) != 0) return MovieNone;
        if ((due & (1 << MoviePitcher)) != 0) return MoviePitcher;
        if ((due & (1 << MovieBatter)) != 0) return MovieBatter;
        return MovieNone;
    }

    // A home run and play ball take the screen at once; the end and a change wait for it, and for the break.
    public static int NextCentre(int due, int playing, bool rested)
    {
        if ((due & (1 << MovieHomeRun)) != 0) return MovieHomeRun;
        if ((due & (1 << MoviePlayBall)) != 0) return MoviePlayBall;
        if (playing != MovieNone || !rested) return MovieNone;
        if ((due & (1 << MovieFinal)) != 0) return MovieFinal;
        if ((due & (1 << MovieDraw)) != 0) return MovieDraw;
        if ((due & (1 << MovieChange)) != 0) return MovieChange;
        return MovieNone;
    }

    public void Play(int movie, float now)
    {
        _due &= ~(1 << movie);
        if (!Prepare(movie)) return;
        float length = movie < seconds.Length ? seconds[movie] : 0f;
        Take(movie, now, length);
        Begin(movie, length);
    }

    // The movie has its screen from now on.
    public void Take(int movie, float now, float length)
    {
        int screen = ScreenOf(movie);
        Stop(screen);
        // A home run is its batter's hit and its runs.
        if (movie == MovieHomeRun)
        {
            _due &= ~((1 << MovieHit) | (1 << MovieRun));
            Stop(ScreenLower);
        }
        if (screen == ScreenLower)
        {
            _lower = movie;
            _lowerEnds = now + length;
            _starts.x = now;
            _starts.z = _team;
        }
        else
        {
            _centre = movie;
            _centreEnds = now + length;
            _starts.y = now;
            _starts.w = _team;
        }
        _shown[movie]++;
        TakeBands(movie, now);
    }

    // The bands follow the movie that starts, but one on the lower screen leaves those of the centre alone.
    public void TakeBands(int movie, float now)
    {
        int shows = BandOf(movie);
        if (shows == BandNone || (ScreenOf(movie) == ScreenLower && _centre != MovieNone)) return;
        _bandMovie = movie;
        _band.x = shows;
        _band.y = now;
        _band.z = _team;
    }

    public static int BandOf(int movie)
    {
        switch (movie)
        {
            case MoviePlayBall: return BandPlayBall;
            case MovieHomeRun: return BandHomeRun;
            case MovieRun: return BandRun;
            case MovieStrikeout: return BandStrikeout;
            case MovieChange: return BandChange;
            case MovieFinal: return BandFinal;
            case MovieDraw: return BandDraw;
        }
        return BandNone;
    }

    // Kept small: these calls can run other code.
    public void Begin(int movie, float length)
    {
        if (!_startIdKnown)
        {
            _startIdKnown = true;
            _startId = VRCShader.PropertyToID(StartGlobal);
            _bandId = VRCShader.PropertyToID(BandGlobal);
        }
        VRCShader.SetGlobalVector(_startId, _starts);
        VRCShader.SetGlobalVector(_bandId, _band);
        if (movie < movies.Length && movies[movie] != null) movies[movie].SetActive(true);
        SendCustomEventDelayedSeconds(nameof(_Advance), length);
        if (movie == MovieFinal || movie == MovieDraw) SendCustomEventDelayedSeconds(nameof(_CountUp), CountUpAtSeconds);
    }

    public void Stop(int screen)
    {
        int movie = screen == ScreenLower ? _lower : _centre;
        if (movie == MovieNone) return;
        if (screen == ScreenLower) _lower = MovieNone; else _centre = MovieNone;
        if (movie == _bandMovie)
        {
            _bandMovie = MovieNone;
            _band.x = BandNone;
            if (_startIdKnown) VRCShader.SetGlobalVector(_bandId, _band);
        }
        if (movie < movies.Length && movies[movie] != null) movies[movie].SetActive(false);
    }

    // ---- The texts ----

    // Writes the texts of a movie from what is known now; false = there is nothing to show.
    public bool Prepare(int movie)
    {
        _team = RosterRules.TeamHome;
        switch (movie)
        {
            case MovieHit:
                ShowHit(NameOf(_hitBatter), InfoOf(_hitBatter));
                return true;
            case MovieStrikeout:
                ShowStrikeout(NameOf(_pitcher > 0 ? _pitcher : PitcherInRoster()), _pitcher > 0 ? _pitchKmh : 0);
                return true;
            case MovieWalk:
                ShowWalk(NameOf(_walkBatter), InfoOf(_walkBatter));
                return true;
            case MovieBatter: return PrepareIntro(_introBatter, false);
            case MoviePitcher: return PrepareIntro(_introPitcher, true);
            case MovieRun: return PrepareRun();
            case MoviePlayBall:
                ShowPlayBall(TeamName(RosterRules.TeamAway), TeamName(RosterRules.TeamHome));
                return true;
            case MovieChange: return PrepareChange();
            case MovieHomeRun:
                PrepareHomeRun();
                return true;
            case MovieFinal:
            case MovieDraw:
                return PrepareEnd();
        }
        return false;
    }

    // Whose colours a movie of the read state wears: the team at bat, the winner; Home where it is nobody's.
    public int TeamOf(int movie, bool practice)
    {
        if (practice) return RosterRules.TeamHome;
        if (movie == MovieChange || movie == MovieHomeRun) return MatchRules.OffenseTeam(_state);
        if (movie == MovieFinal && _state[MatchRules.Result] != MatchRules.ResultHomeWin) return RosterRules.TeamAway;
        return RosterRules.TeamHome;
    }

    // The one who is there now, whoever it was when this fell due.
    private bool PrepareIntro(int player, bool pitching)
    {
        if (player <= 0 || intros == null || !Refresh()) return false;
        _team = pitching ? MatchRules.DefenseTeam(_state) : MatchRules.OffenseTeam(_state);
        return intros.Show(player, pitching, _state[MatchRules.MatchSerial]);
    }

    private bool PrepareRun()
    {
        if (!Refresh()) return false;
        int away = MatchRules.TeamRuns(_state, RosterRules.TeamAway);
        int home = MatchRules.TeamRuns(_state, RosterRules.TeamHome);
        int awayBefore = _runs[RosterRules.TeamAway];
        int homeBefore = _runs[RosterRules.TeamHome];
        _runs[RosterRules.TeamAway] = away;
        _runs[RosterRules.TeamHome] = home;
        // A run can be taken back before its movie starts.
        if (away <= awayBefore && home <= homeBefore) return false;
        _team = home > homeBefore ? RosterRules.TeamHome : RosterRules.TeamAway;
        ShowRun(TeamName(RosterRules.TeamAway), TeamName(RosterRules.TeamHome), awayBefore, away, homeBefore, home);
        return true;
    }

    private bool PrepareChange()
    {
        if (!Refresh()) return false;
        int inning = _state[MatchRules.Inning];
        int half = _state[MatchRules.Half];
        int team = MatchRules.OffenseTeam(_state);
        _team = TeamOf(MovieChange, false);
        ShowChange(inning, half, TeamName(team), NextUp(team, _state[MatchRules.Cursor + team]),
            TeamName(RosterRules.TeamAway), TeamName(RosterRules.TeamHome),
            MatchRules.TeamRuns(_state, RosterRules.TeamAway), MatchRules.TeamRuns(_state, RosterRules.TeamHome));
        return true;
    }

    // Whose home run it is: the award's batter; without an award (the umpire's button) the batter of the
    // last fair ball, since the next one is up as soon as that is ruled. 0 = neither is known.
    public int HomeRunHitter() { return _homeRunBatter > 0 ? _homeRunBatter : _lastHitter; }

    // How many runs it brought is what the board gained since the pitch (the score can still be on its way: Look);
    // without a match (practice) nothing is said of it.
    private void PrepareHomeRun()
    {
        int gained = 0;
        int batter = HomeRunHitter();
        if (Refresh())
        {
            gained = RunsSincePitch();
            _team = TeamOf(MovieHomeRun, false);
            if (batter <= 0) batter = _state[MatchRules.PaBatter];
            RememberScore();
        }
        _homeRunBatter = 0;
        _fairBatter = 0;
        ShowHomeRun(NameOf(batter), InfoOf(batter), HomeRunKind(gained));
    }

    private bool PrepareEnd()
    {
        if (!Refresh()) return false;
        int away = MatchRules.TeamRuns(_state, RosterRules.TeamAway);
        int home = MatchRules.TeamRuns(_state, RosterRules.TeamHome);
        int result = _state[MatchRules.Result];
        _team = TeamOf(result == MatchRules.ResultTie ? MovieDraw : MovieFinal, false);
        if (result == MatchRules.ResultTie) ShowDraw(TeamName(RosterRules.TeamAway), TeamName(RosterRules.TeamHome), away, home);
        else if (result == MatchRules.ResultHomeWin) ShowFinal(TeamName(RosterRules.TeamHome), TeamName(RosterRules.TeamAway), home, away);
        else ShowFinal(TeamName(RosterRules.TeamAway), TeamName(RosterRules.TeamHome), away, home);
        return true;
    }

    // Shared with the Editor's preview (BackScreenMovieBuilder).

    public void ShowHit(string batter, string info)
    {
        SetText(LabelHitName, batter);
        SetText(LabelHitInfo, info);
    }

    public void ShowStrikeout(string pitcher, int kmh)
    {
        SetText(LabelStrikeoutName, pitcher);
        SetText(LabelStrikeoutSpeed, kmh > 0 ? kmh + " km/h" : "");
    }

    public void ShowWalk(string batter, string info)
    {
        SetText(LabelWalkName, batter);
        SetText(LabelWalkInfo, info);
    }

    public void ShowRun(string awayName, string homeName, int awayBefore, int away, int homeBefore, int home)
    {
        int gained = Mathf.Max(0, away - awayBefore) + Mathf.Max(0, home - homeBefore);
        SetText(LabelRunGain, "+" + gained);
        SetText(LabelRunWord, gained == 1 ? "RUN" : "RUNS");
        ShowRunRow(RosterRules.TeamAway, awayName, awayBefore, away);
        ShowRunRow(RosterRules.TeamHome, homeName, homeBefore, home);
    }

    private void ShowRunRow(int team, string teamName, int before, int runs)
    {
        bool scored = runs > before;
        Color color = !scored ? otherColor : colors != null ? colors.shown[team * TeamColorRules.RoleCount + TeamColorRules.RoleAccent] : scoredColor;
        SetText(LabelRunTeam + team, teamName);
        SetText(LabelRunStands + team, scored ? "" : runs.ToString());
        SetText(LabelRunBefore + team, scored ? before.ToString() : "");
        SetText(LabelRunAfter + team, scored ? runs.ToString() : "");
        SetColor(LabelRunTeam + team, color);
        SetColor(LabelRunBefore + team, color);
        SetColor(LabelRunAfter + team, color);
    }

    public void ShowPlayBall(string awayName, string homeName)
    {
        SetText(LabelPlayTeam + RosterRules.TeamAway, awayName);
        SetText(LabelPlayTeam + RosterRules.TeamHome, homeName);
    }

    // inning, half: the half inning that begins.
    public void ShowChange(int inning, int half, string atBat, string next, string awayName, string homeName, int away, int home)
    {
        bool middle = half == MatchRules.HalfBottom;
        SetText(LabelChangeInning, inning.ToString());
        SetText(LabelChangeBefore, (inning - 1).ToString());
        SetText(LabelChangeAfter, inning.ToString());
        SetText(LabelChangeAtBat, atBat);
        SetText(LabelChangeNext, next);
        SetText(LabelChangeTeam + RosterRules.TeamAway, awayName);
        SetText(LabelChangeTeam + RosterRules.TeamHome, homeName);
        SetText(LabelChangeRuns + RosterRules.TeamAway, away.ToString());
        SetText(LabelChangeRuns + RosterRules.TeamHome, home.ToString());
        if (changeMiddle != null) changeMiddle.SetActive(middle);
        if (changeAfter != null) changeAfter.SetActive(!middle);
    }

    public void ShowHomeRun(string batter, string info, string kind)
    {
        SetText(LabelHomeRunName, HomeRunBatter(batter, info));
        SetText(LabelHomeRunKind, kind);
    }

    public void ShowFinal(string winner, string loser, int winnerRuns, int loserRuns)
    {
        SetText(LabelFinalWinner, winner);
        SetText(LabelFinalLoser, loser);
        SetText(LabelFinalResult, loserRuns.ToString());
        _countWinner = winnerRuns;
        _countLoser = loserRuns;
        ShowCount(LabelFinalWinnerRuns, LabelFinalLoserRuns, 0f);
    }

    public void ShowDraw(string awayName, string homeName, int away, int home)
    {
        SetText(LabelDrawTeam + RosterRules.TeamAway, awayName);
        SetText(LabelDrawTeam + RosterRules.TeamHome, homeName);
        _countWinner = away;
        _countLoser = home;
        ShowCount(LabelDrawRuns + RosterRules.TeamAway, LabelDrawRuns + RosterRules.TeamHome, 0f);
    }

    // The runs of a finished game count up, a few times a second for one second.
#if VVBC_PROFILING
    public void _CountUp()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_CountUp();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_CountUp()
#else
    public void _CountUp()
#endif
    {
        if (_centre != MovieFinal && _centre != MovieDraw) return;
        float t = Time.timeSinceLevelLoad - _starts.y;
        CountAt(_centre, t);
        if (t < CountUpAtSeconds + 1f) SendCustomEventDelayedSeconds(nameof(_CountUp), CountUpStepSeconds);
    }

    public void CountAt(int movie, float t)
    {
        float part = CountPart(t);
        if (movie == MovieFinal) ShowCount(LabelFinalWinnerRuns, LabelFinalLoserRuns, part);
        else ShowCount(LabelDrawRuns + RosterRules.TeamAway, LabelDrawRuns + RosterRules.TeamHome, part);
    }

    public static float CountPart(float t)
    {
        float left = 1f - Mathf.Clamp01(t - CountUpAtSeconds);
        return 1f - left * left * left * left;
    }

    private void ShowCount(int first, int second, float part)
    {
        SetText(first, Mathf.RoundToInt(_countWinner * part).ToString());
        SetText(second, Mathf.RoundToInt(_countLoser * part).ToString());
    }

    public static string HomeRunKind(int runs)
    {
        if (runs == 1) return "SOLO HOMER";
        if (runs == 2 || runs == 3) return runs + "-RUN HOMER";
        return runs == 4 ? "GRAND SLAM" : "";
    }

    // The name, and quieter beside it the order and position. A name is shown as it is, whatever it contains.
    public static string HomeRunBatter(string batter, string info)
    {
        string text = "<noparse>" + batter + "</noparse>";
        if (info.Length > 0) text += "<space=44><size=62><color=#93A5A6><voffset=13.7>"
            + info.Replace(Dot, " <voffset=27.3>.<voffset=13.7> ") + "</voffset></color></size>";
        return text;
    }

    public static string BattingInfo(int order, int role)
    {
        string place = order >= RosterRules.FirstOrder && order <= RosterRules.LastOrder ? "BATTING " + order : "";
        string position = RosterRules.RoleName(role);
        if (place.Length == 0 || position.Length == 0) return place + position;
        return place + Dot + position;
    }

    public static string NextBatter(int order, string batter)
    {
        return "<color=#93A5A6>" + order + "</color><space=16><noparse>" + batter + "</noparse>";
    }

    // The next batters of a team from its cursor row on; rows without a player are passed over.
    private string NextUp(int team, int row)
    {
        string text = "";
        if (roster == null || !roster.IsRosterReady() || !RosterRules.ValidRow(row)) return text;
        int found = 0;
        for (int i = 0; i < RosterRules.OrderCount && found < NextBatters; i++)
        {
            int order = (row + i) % RosterRules.OrderCount + RosterRules.FirstOrder;
            string batter = NameOf(roster.GetPlayerAtOrder(team, order));
            if (batter.Length == 0) continue;
            text += (found > 0 ? "<space=62>" : "") + NextBatter(order, batter);
            found++;
        }
        return text;
    }

    private string NameOf(int playerId)
    {
        if (playerId <= 0) return "";
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(playerId);
        return Utilities.IsValid(player) ? player.displayName : "";
    }

    private string InfoOf(int playerId)
    {
        if (playerId <= 0 || roster == null || !roster.IsRosterReady()) return "";
        return BattingInfo(roster.GetOrderOfPlayer(playerId), roster.GetRoleOfPlayer(playerId));
    }

    private int PitcherInRoster()
    {
        if (roster == null || !roster.IsRosterReady() || !Refresh()) return 0;
        return roster.GetPlayerAtRole(MatchRules.DefenseTeam(_state), RosterRules.RoleP);
    }

    private string TeamName(int team)
    {
        if (teamNames != null) return teamNames.GetTeamName(team);
        return team == RosterRules.TeamAway ? "AWAY" : "HOME";
    }

    private void SetText(int label, string value)
    {
        if (label < labels.Length && labels[label] != null) labels[label].text = value;
    }

    // The alpha of a text's colour is its row in the motion table: it stays.
    private void SetColor(int label, Color color)
    {
        if (label >= labels.Length || labels[label] == null) return;
        color.a = labels[label].color.a;
        labels[label].color = color;
    }
}
