using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClientSimNet;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // F5: an official match on the main field, played from the first PLAY to the walk-off in one
    // Play Mode (clientsim-simulation.md, "F5 正式試合"). Eight players: the master is the umpire
    // and Away's leadoff batter and first baseman; seven puppets play Away P, C, SS and Home P, C,
    // 1B, SS. Every situation comes from the game itself; once they are covered the umpire moves
    // the game to the bottom of the ninth and it is played to its end.
    //
    // Operation as players do it: the roster through the Main Menu's RosterPanel, the field mode
    // through FieldModeMenu, the umpire's PLAY, TIME, Ball to P, H/E corrections and inning through
    // the UmpireConsole's buttons, the pitcher's own recall through the mound's Recall Ball switch (pitcher mode:
    // the mound trigger and the VR flag are supplied for the puppet). A pitch is the Ball's hand
    // pitch API from P's own client, 140 km/h from about 17 m and 1.8 m; the API refuses a held
    // ball, so P lets the ball go from a still hand just before it (a test bridge, not checked).
    //
    // Movement: during play puppets run with NetSimPuppet.GoTo and the master with ClientSim's own
    // movement input (its controller's input, driven from here); teleports only reposition players
    // while nothing is in play or between plate appearances, and the trigger state they need (the
    // batter box, the mound) is checked after them. Feet follow the body; hands are free.
    //
    // Checked on every client at every step: the umpire's calls and their timing, the OUT/SAFE
    // effects, the tag contact feedback (count, timing, its sound and particles), the home-run
    // presentation, engine reviews (any review fails), the committed match state, live/dead and the
    // roster lock, the automatic gloves, both P's pitch counts; and, every frame, both screens'
    // count and base lamps, both InningScoreboards and the umpire's console score (master only):
    // each must only show what the committed state (the master's, the MatchManager Owner) showed,
    // in order and within the call timing, and end equal to it. A failed step is recorded; when it
    // leaves the state off the scenario's, the umpire corrects it through the console and the game
    // goes on. Only a broken precondition (a catch, a throw, a touch, a live start) ends the case.
    public partial class BallparkTests
    {
        [Category("Match"), ScenarioSeconds(3600)] public IEnumerator F5_S1_OfficialMatch() => OfficialMatch();

        // MatchRules: the state's fields and values.
        static class St
        {
            public const int Revision = 0, Phase = 1, Inning = 2, Half = 3, Outs = 4, Balls = 5, Strikes = 6, Hits = 7, Errors = 9,
                Runners = 15, Attention = 20, Result = 21, Walks = 22, InningRuns = 24, MaxInnings = 30, Length = 94;
            public const int NotStarted = 0, InProgress = 1, Ended = 2, Top = 0, Bottom = 1, HomeWin = 2, Virtual = -1;
        }

        // UmpireConsoleBehaviour.Act*, MatchEditRules.Op* / Stat* / Count*, UmpireCallBehaviour.Call*, RosterRules.Role*.
        const int ActSelectCell = 3, ActStatPlus = 4, ActStatMinus = 5, ActPlay = 13, ActTime = 24, ActBallToPitcher = 14, ActAuthority = 16, ConsoleInnings = 12;
        const int OpAddRuns = 1, OpSelectHalf = 2, OpAddStat = 3, OpSetCount = 4, OpSetRunner = 6, OpClearAttention = 9;
        const int StatHits = 0, StatErrors = 1, StatWalks = 2;
        const int CountBalls = 0, CountStrikes = 1, CountOuts = 2;
        const int CallPlay = 1, CallTime = 9, CallPlayBall = 12;
        const int RoleC = 1, RoleSS = 5, RoleCF = 7, RoleDH = 9, RoleCount = 10;

        const float RunSpeed = 6f;

        // ---------------------------------------------------------------- the scenario's state

        int a1, a2, a3, a4, h1, h2, h3, h4;
        int pitcher, catcher, batter;
        readonly Dictionary<int, int> teamOf = new Dictionary<int, int>(), roleOf = new Dictionary<int, int>();
        // Per P: the pitches thrown (the pitch counts every client must show) and the last hand pitch number.
        readonly Dictionary<int, int> pitchesThrown = new Dictionary<int, int>();
        // The committed state the scenario expects (MatchRules layout; the order cursor is not compared).
        int[] want;
        bool wantLive;
        Vector3[] bagCenter, bagGround;
        Vector3 moundAt, catcherAt, firstAt, shortAt, centerAt;
        UdonBehaviour[] boards;
        readonly Dictionary<int, UdonBehaviour> gloveOf = new Dictionary<int, UdonBehaviour>();

        UdonBehaviour UmpireConsole(int id) => At("VVBCMainMenu/Menu/Logic/UmpireConsole", "UmpireConsoleBehaviour", id);
        UdonBehaviour MoundOf(int id) => At("ManualPitchMound", "ManualPitchBehaviour", id);
        UdonBehaviour PitchPanel(int id) => At("VVBCMainMenu/Menu/Logic/ManualPitchPanel", "ManualPitchPanelBehaviour", id);
        UdonBehaviour RecallSwitch(int id) => At("ManualPitchMound/RecallSwitch", "MoundRecallSwitchBehaviour", id);
        UdonBehaviour PlateGrip(int id) => At("ManualPitchMound/PlateGrip", "ReleasePlateGripBehaviour", id);
        Transform Plate => (Transform)Call(MainZone(LocalId), "PlateTransform");

        static UdonBehaviour[] Scoreboards() => SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(r => r.GetComponentsInChildren<UdonBehaviour>(true))
            .Where(u => u.programSource && u.programSource.name == "InningScoreboardBehaviour").ToArray();

        int[] StateOf(int id)
        {
            var s = new int[St.Length];
            Call(Match(id), "CopyEffectiveState", s);
            return s;
        }

        bool Live(int id) => (bool)Call(Match(id), "IsLive");
        int Holder(int id) => (int)Call(MainBall(id), "ConfirmedHolderId");
        string Holders() => string.Join("/", Clients.Select(c => Holder(c)));
        int Offense => want[St.Half] == St.Top ? TeamAway : TeamHome;
        int Defense => 1 - Offense;

        static int RunsIn(int[] m, int team, int inning) => m[St.InningRuns + team * St.MaxInnings + inning - 1];
        static int TeamRuns(int[] m, int team) => Enumerable.Range(1, St.MaxInnings).Sum(i => RunsIn(m, team, i));
        static bool InningReached(int[] m, int team, int inning) =>
            inning < m[St.Inning] || (inning == m[St.Inning] && (team == TeamAway || m[St.Half] == St.Bottom));

        // The fields every client must show as the scenario expects (the order cursor and the revision aside).
        static string StateKey(int[] s)
        {
            string Runs(int team) => string.Join(",", Enumerable.Range(1, 9).Select(i => RunsIn(s, team, i)));
            return $"phase {s[St.Phase]} {(s[St.Half] == St.Top ? "top" : "bottom")} {s[St.Inning]}, outs {s[St.Outs]}, count {s[St.Balls]}-{s[St.Strikes]}, " +
                $"bases {s[St.Runners]}/{s[St.Runners + 1]}/{s[St.Runners + 2]}, runs A[{Runs(TeamAway)}] H[{Runs(TeamHome)}] ({TeamRuns(s, TeamAway)}-{TeamRuns(s, TeamHome)}), " +
                $"H {s[St.Hits]}-{s[St.Hits + 1]}, E {s[St.Errors]}-{s[St.Errors + 1]}, BB {s[St.Walks]}-{s[St.Walks + 1]}, result {s[St.Result]}, attention {s[St.Attention]}";
        }

        // ---------------------------------------------------------------- the expected state

        void WantCount(int balls, int strikes) { want[St.Balls] = balls; want[St.Strikes] = strikes; }
        void WantBases(int r1, int r2, int r3) { want[St.Runners] = r1; want[St.Runners + 1] = r2; want[St.Runners + 2] = r3; }
        void WantRun(int team, int runs = 1) => want[St.InningRuns + team * St.MaxInnings + want[St.Inning] - 1] += runs;

        void WantHalf(int inning, int half)
        {
            want[St.Inning] = inning;
            want[St.Half] = half;
            want[St.Outs] = 0;
            WantCount(0, 0);
            WantBases(0, 0, 0);
        }

        // An out; the third one ends the half (the engine's DeadThreeOuts commits the change of sides).
        void WantOut()
        {
            want[St.Outs]++;
            WantCount(0, 0);
            if (want[St.Outs] < 3) return;
            if (want[St.Half] == St.Top) WantHalf(want[St.Inning], St.Bottom);
            else WantHalf(want[St.Inning] + 1, St.Top);
            wantLive = false;
        }

        // A walk: the batter to first and every forced runner one base on; returns the runners' moves
        // (base 4 = home).
        List<(int player, int to)> WantWalk(int walker)
        {
            int r1 = want[St.Runners], r2 = want[St.Runners + 1], r3 = want[St.Runners + 2];
            var moves = new List<(int, int)>();
            if (r1 != 0)
            {
                if (r2 != 0)
                {
                    if (r3 != 0) { moves.Add((r3, 4)); WantRun(Offense); }
                    moves.Add((r2, 3));
                    r3 = r2;
                }
                moves.Add((r1, 2));
                r2 = r1;
            }
            moves.Add((walker, 1));
            WantBases(walker, r2, r3);
            WantCount(0, 0);
            want[St.Walks + Offense]++;
            return moves;
        }

        // ---------------------------------------------------------------- every frame: runners, displays, tag feedback

        // Players running on the field: a puppet by GoTo, the master by ClientSim's movement input.
        readonly Dictionary<int, Vector3> runTarget = new Dictionary<int, Vector3>();
        readonly Dictionary<int, Vector3?> runFeet = new Dictionary<int, Vector3?>();
        Component simController;
        FieldInfo simInput, simWalking;
        MethodInfo simLook;

        // Each display on each client, and the committed state's own version of it (the master's).
        class DisplayTrack
        {
            public string name, kind;
            public Func<string> read;
            public string last;
            public int matched = -1;
        }
        List<DisplayTrack> displayTracks;
        readonly Dictionary<string, List<(string value, double time)>> truth = new Dictionary<string, List<(string, double)>>();
        readonly List<(double time, string finding)> displayFindings = new List<(double, string)>();
        // Per client: each tag contact feedback it played, whether its sound and its particles started.
        Dictionary<int, List<(double time, bool sound, bool particles)>> tagShown;
        Dictionary<int, int> tagShownSeen;

        // OUT / SAFE are called for plays only: a tag, or a fielder holding the ball on a force base
        // (automatic-umpire.md, umpire calls; decided 2026-12-08). A runner nobody played on (a clean
        // hit, the forced runners after a force out elsewhere) is ruled safe without a call.


        // Expected (agreed 2026-12-08, not yet in the product): while a batted ball is in play and
        // its batter-runner is not yet ruled, P is not in pitcher mode (the mound's trigger is off),
        // so a release there is a throw, never a pitch. P's own client's play and mound decide it.
        // Indices mirror PlayRules (Live 1, BattedBall 28, RunnerSlots 78) and RunnerRules
        // (Stride 8, Base 4, Status 7, StatusActive 1, HomePlate 0).
        readonly HashSet<int> pitcherModeReported = new HashSet<int>();

        bool BatterRunnerOpen(int client)
        {
            var p = Match(client).GetProgramVariable("_play") as int[];
            if (p == null || p.Length < 78 + 4 * 8 || p[1] != 1 || p[28] != 1) return false;
            for (int slot = 0; slot < 4; slot++)
                if (p[78 + slot * 8 + 7] == 1 && p[78 + slot * 8 + 4] == 0) return true;
            return false;
        }

        void CheckPitcherModeOff()
        {
            if (onMound == 0 || MoundState(onMound) == ManualInactive || !BatterRunnerOpen(onMound)) return;
            int play = (int)Call(Match(onMound), "GetPlayId");
            if (!pitcherModeReported.Add(play)) return;
            playFindings.Add($"P {onMound} is in pitcher mode (state {MoundState(onMound)}) while the batter-runner of play {play} is not ruled");
        }

        // Diagnostics: each engine's open adjudication in the last live frame before a commit (an
        // engine still deciding at the commit flags AttentionUnresolvedRuling).
        bool watchEngine, watchedLive;
        string lastLiveEngine;

        void WatchEngineAtCommit()
        {
            if (!watchEngine) return;
            bool live = Live(LocalId);
            if (live) lastLiveEngine = string.Join(" ", Clients.Select(c => $"{c}: open {Call(Engine(c), "HasOpenAdjudication")} cand {Engine(c).GetProgramVariable("_candKind")}"));
            else if (watchedLive)
            {
                Record("engines in the last live frame", "-", lastLiveEngine);
                watchEngine = false;
            }
            watchedLive = live;
        }

        void TickMatch()
        {
            DriveRunners();
            SampleAiMatch();
            TickOwnerGround();
            WatchEngineAtCommit();
            CheckPitcherModeOff();
            TickBroadcast();
            if (displayTracks == null) return;
            double now = Networking.GetServerTimeInSeconds();
            var master = Match(LocalId);
            bool ready = (bool)Call(master, "IsMatchReady");
            var m = StateOf(LocalId);
            bool practice = (bool)Call(master, "IsPracticeActive");
            int phase = ready ? m[St.Phase] : St.NotStarted;
            bool active = ready && (phase == St.InProgress || practice);
            // The lamps clamp as CountDisplayBehaviour.Show does (three balls, two strikes, two outs).
            Observe("count", active ? $"{Mathf.Clamp((int)Call(master, "GetShownBalls"), 0, 3)}-{Mathf.Clamp((int)Call(master, "GetShownStrikes"), 0, 2)}-{Mathf.Clamp((int)Call(master, "GetShownOuts"), 0, 2)}" : "0-0-0", now);
            int mask = 0;
            if (active) for (int b = 1; b <= 3; b++) if ((int)Call(master, "GetShownRunnerOnBase", b) != 0) mask |= 1 << (b - 1);
            Observe("bases", MaskName(mask), now);
            Observe("board", TruthBoard(m, ready, (int)Call(master, "GetInningsToShow")), now);
            Observe("console", TruthConsole(m, ready), now);
            foreach (var track in displayTracks)
            {
                string shown = track.read();
                if (shown == track.last) continue;
                track.last = shown;
                Follow(track, shown, now);
            }
            foreach (var id in Clients)
            {
                var feedback = TagFeedback(id);
                int played = (int)Call(feedback, "GetPlayedCount");
                if (played == tagShownSeen[id]) continue;
                var sound = feedback.GetProgramVariable("sound") as AudioSource;
                var particles = feedback.GetProgramVariable("effect") as ParticleSystem;
                for (int i = tagShownSeen[id]; i < played; i++)
                    tagShown[id].Add((now, sound && sound.isPlaying && sound.clip, particles && particles.particleCount > 0));
                tagShownSeen[id] = played;
            }
        }

        void Observe(string kind, string value, double now)
        {
            if (!truth.TryGetValue(kind, out var list)) truth[kind] = list = new List<(string, double)>();
            if (list.Count == 0 || list[list.Count - 1].value != value) list.Add((value, now));
        }

        // A display may only show what the committed state showed, not before it did (beyond the
        // early slack), not late, and never an older value after a newer one.
        void Follow(DisplayTrack track, string shown, double now)
        {
            var list = truth[track.kind];
            int found = -1;
            for (int i = list.Count - 1; i >= Math.Max(0, track.matched); i--)
                if (list[i].value == shown && list[i].time <= now + EarlySlack) { found = i; break; }
            if (found < 0)
            {
                displayFindings.Add((now, $"{track.name} showed [{shown}], which the committed state did not show then (current [{list[list.Count - 1].value}])"));
                return;
            }
            if (now - list[found].time > Late(condition))
                displayFindings.Add((now, $"{track.name} showed [{shown}] {now - list[found].time:0.000} s after the committed state"));
            track.matched = found;
        }

        static PropertyInfo textProperty;

        static string TextOf(UnityEngine.Object label)
        {
            if (!label) return "";
            textProperty = textProperty ?? label.GetType().GetProperty("text");
            return (string)textProperty.GetValue(label);
        }

        static string Texts(UdonBehaviour vm, string field, IEnumerable<int> indices)
        {
            var labels = vm.GetProgramVariable(field) as UnityEngine.Object[];
            return string.Join(",", indices.Select(i => labels != null && i < labels.Length ? TextOf(labels[i]) : "?"));
        }

        static readonly int[] NineColumns = Enumerable.Range(0, 9).ToArray();

        // InningScoreboardBehaviour.Draw's output: the nine inning cells per team, R/H/E/B, the current
        // inning's column and the team at bat (innings past nine never come up here).
        static string ReadBoard(UdonBehaviour board) =>
            $"A {Texts(board, "awayInnings", NineColumns)} | H {Texts(board, "homeInnings", NineColumns)} | " +
            $"RHEB {Texts(board, "awayTotals", new[] { 0, 1, 2, 3 })} / {Texts(board, "homeTotals", new[] { 0, 1, 2, 3 })} | " +
            $"current {Call(board, "GetCurrentColumn")} | offense {Call(board, "GetOffenseShown")}";

        static string TruthBoard(int[] m, bool ready, int toShow)
        {
            int phase = ready ? m[St.Phase] : St.NotStarted;
            bool started = phase != St.NotStarted, inProgress = phase == St.InProgress;
            int current = started ? Mathf.Clamp(m[St.Inning], 1, St.MaxInnings) : 1;
            bool homeNotNeeded = phase == St.Ended && m[St.Half] == St.Top && m[St.Result] == St.HomeWin && TeamRuns(m, TeamHome) > TeamRuns(m, TeamAway);
            string Cell(int team, int inning)
            {
                if (!started) return "";
                if (team == TeamHome && homeNotNeeded && inning == current) return "X";
                int runs = RunsIn(m, team, inning);
                return !InningReached(m, team, inning) && runs == 0 ? "" : runs.ToString();
            }
            string Totals(int team) => started ? $"{TeamRuns(m, team)},{m[St.Hits + team]},{m[St.Errors + team]},{m[St.Walks + team]}" : ",,,";
            string Row(int team) => string.Join(",", NineColumns.Select(c => Cell(team, c + 1)));
            return $"A {Row(TeamAway)} | H {Row(TeamHome)} | RHEB {Totals(TeamAway)} / {Totals(TeamHome)} | " +
                $"current {(inProgress ? current - 1 : -1)} | offense {(inProgress ? (m[St.Half] == St.Top ? TeamAway : TeamHome) : -1)}";
        }

        // UmpireConsoleBehaviour.DrawScore / DrawOrders (master only: the console draws on the umpire's page).
        static string ReadConsole(UdonBehaviour console)
        {
            var cells = NineColumns.Concat(NineColumns.Select(c => ConsoleInnings + c)).ToArray();
            var images = console.GetProgramVariable("cellImages") as Image[];
            var on = (Color)console.GetProgramVariable("currentCellColor");
            int current = images == null ? -2 : Array.FindIndex(images, i => i && i.color == on);
            return $"cells {Texts(console, "cellTexts", cells)} | R {Texts(console, "runsTotals", new[] { 0, 1 })} | " +
                $"H/E/BB {Texts(console, "statTexts", Enumerable.Range(0, 6))} | P {Texts(console, "pitchCountTexts", new[] { 0, 1 })} | current {current}";
        }

        string TruthConsole(int[] m, bool ready)
        {
            string Cell(int team, int inning)
            {
                int runs = RunsIn(m, team, inning);
                return ready && (InningReached(m, team, inning) || runs > 0) ? runs.ToString() : "";
            }
            string cells = string.Join(",", NineColumns.Select(c => Cell(TeamAway, c + 1)).Concat(NineColumns.Select(c => Cell(TeamHome, c + 1))));
            string runsText = string.Join(",", new[] { TeamAway, TeamHome }.Select(t => ready ? TeamRuns(m, t).ToString() : ""));
            string stats = string.Join(",", new[] { TeamAway, TeamHome }.SelectMany(t => new[] { St.Hits + t, St.Errors + t, St.Walks + t })
                .Select(i => ready ? m[i].ToString() : ""));
            string counts = string.Join(",", new[] { TeamAway, TeamHome }.Select(t =>
            {
                int p = (int)Call(Roster(LocalId), "GetPlayerAtRole", t, RoleP);
                return p > 0 ? Call(Match(LocalId), "GetPitchCount", p).ToString() : "-";
            }));
            bool started = ready && m[St.Phase] != St.NotStarted;
            int current = started && m[St.Inning] <= ConsoleInnings ? (m[St.Half] == St.Top ? TeamAway : TeamHome) * ConsoleInnings + m[St.Inning] - 1 : -1;
            return $"cells {cells} | R {runsText} | H/E/BB {stats} | P {counts} | current {current}";
        }

        void StartTracks()
        {
            displayTracks = new List<DisplayTrack>();
            foreach (var id in Clients)
            {
                int c = id;
                for (int d = 0; d < displays.Length; d++)
                {
                    var display = displays[d];
                    displayTracks.Add(new DisplayTrack { name = $"player {c} {display.transform.parent.name} count", kind = "count", read = () => LampCount(In(display, c)) });
                }
                foreach (var display in runnerDisplays)
                    displayTracks.Add(new DisplayTrack { name = $"player {c} {display.transform.parent.name} bases", kind = "bases", read = () => MaskName(LampMask(In(display, c))) });
                foreach (var board in boards)
                    displayTracks.Add(new DisplayTrack { name = $"player {c} {board.transform.parent.name} scoreboard", kind = "board", read = () => ReadBoard(In(board, c)) });
            }
            var console = UmpireConsole(LocalId);
            displayTracks.Add(new DisplayTrack { name = "the umpire's console", kind = "console", read = () => ReadConsole(console) });
            tagShown = Clients.ToDictionary(id => id, id => new List<(double, bool, bool)>());
            tagShownSeen = Clients.ToDictionary(id => id, id => (int)Call(TagFeedback(id), "GetPlayedCount"));
            TickMatch();
        }

        // ---------------------------------------------------------------- moving players

        void FindMasterController()
        {
            var type = typeof(VRC.SDK3.ClientSim.ClientSimPlayerController);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var player = Networking.LocalPlayer.gameObject ? Networking.LocalPlayer.gameObject.GetComponent<VRC.SDK3.ClientSim.ClientSimPlayer>() : null;
            simController = player ? player.GetPlayerController() : null;
            var all = Resources.FindObjectsOfTypeAll(type).Cast<Component>().Where(c => c.gameObject.scene.IsValid()).ToArray();
            simInput = type.GetField("_prevInput", flags);
            simWalking = type.GetField("_isWalking", flags);
            simLook = type.GetMethod("LookTowardsPoint");
            Assert.That(simController && simInput != null && simWalking != null && simLook != null,
                $"ClientSim's player controller and its movement input (player {(player ? player.name : "none")}, controller {(simController ? simController.name : "none")}, " +
                $"controllers in the scenes: {string.Join(", ", all.Select(c => $"{c.name} active {c.gameObject.activeInHierarchy}"))}, " +
                $"fields {simInput != null}/{simWalking != null}/{simLook != null})");
            Record("master movement", "ClientSim movement input", $"{simController.name}, run speed {Networking.LocalPlayer.GetRunSpeed()} m/s");
        }

        // The master's movement input for this frame: forward toward a point (running), or none.
        // ClientSim's controller reads the axes each Update and moves in the next FixedUpdate; the
        // Udon side gets InputMoveVertical when the axis changes (ClientSimUdonInput), which VVBC's
        // Locomotion needs to accelerate. Both go to the master's own world only.
        void MasterInput(bool run, Vector3 toward)
        {
            // ClientSim's pause menu drops the movement input. It is ClientSim's own UI, not the
            // world's, and it cannot be closed here (ClientSimMenu waits for a stacked camera that
            // the simulation never readies): the controller is told the menu is closed.
            var menuOpen = simController.GetType().GetField("_menuIsOpen", BindingFlags.Instance | BindingFlags.NonPublic);
            if (run && Equals(menuOpen?.GetValue(simController), true)) menuOpen.SetValue(simController, false);
            if (run) simLook.Invoke(simController, new object[] { toward });
            simWalking.SetValue(simController, !run);
            simInput.SetValue(simController, run ? Vector2.up : Vector2.zero);
            float axis = run ? 1f : 0f;
            if (axis == sentMoveAxis) return;
            sentMoveAxis = axis;
            var registered = (Dictionary<string, HashSet<UdonBehaviour>>)typeof(UdonManager)
                .GetField("_inputUdonBehaviours", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(UdonManager.Instance);
            if (!registered.TryGetValue(UdonManager.UDON_MOVE_VERTICAL, out var targets)) return;
            var scene = SceneManager.GetActiveScene();
            foreach (var target in targets.Where(t => t && t.enabled && t.gameObject.scene == scene).ToArray())
                target.RunInputEvent(UdonManager.UDON_MOVE_VERTICAL, new VRC.Udon.Common.UdonInputEventArgs(axis, VRC.Udon.Common.HandType.LEFT));
        }

        float sentMoveAxis;

        // Runs a player to a point: a puppet at the given speed, the master at its own run speed.
        // feet: where its feet go on arrival (a bag), else on the ground where it stops.
        void Go(int id, Vector3 to, float speed, Vector3? feet = null)
        {
            runTarget[id] = to;
            runFeet[id] = feet;
            if (id != LocalId)
            {
                var puppet = PuppetOf(id);
                puppet.speed = speed;
                puppet.GoTo(to);
            }
        }

        bool Running(int id) => runTarget.ContainsKey(id);

        void DriveRunners()
        {
            foreach (var id in runTarget.Keys.ToArray())
            {
                var to = runTarget[id];
                var at = PositionOf(id);
                bool there = Flat(to - at).magnitude < (id == LocalId ? 0.35f : 0.08f);
                if (id == LocalId) MasterInput(!there, to);
                SetFeet(id, at);
                // A runner's hands go with it: posed bones are world positions, and a runner who
                // pitched earlier would otherwise leave its hands on the mound, where P's held ball
                // "tags" them (TagContactDetector reads the runners' hand bones).
                if (teamOf.TryGetValue(id, out int team) && team != Defense) Hands(id, at + Vector3.up * 1.2f);
                if (!there) continue;
                if (runFeet[id].HasValue) SetFeet(id, runFeet[id].Value);
                runTarget.Remove(id);
            }
        }

        IEnumerator Reach(string label, params int[] ids)
        {
            yield return Await(label, () => ids.All(id => !Running(id)),
                () => string.Join(", ", ids.Select(id => $"player {id} at {PositionOf(id)}{(Running(id) ? $" running to {runTarget[id]}" : "")}")) +
                    (ids.Contains(LocalId) ? "; " + MasterMotion() : ""), 40);
        }

        // Why ClientSim's controller may drop the movement input (FixedUpdate): an open menu, death,
        // a station that forbids moving, Immobilize.
        string ControllerState()
        {
            object F(object target, string name) => target?.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(target);
            object Call0(object target, string name, params object[] args) => target?.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == args.Length)?.Invoke(target, args);
            var stations = F(simController, "_stationManager");
            var locomotion = F(simController, "_playerLocomotionData");
            return $"menu {F(simController, "_menuIsOpen")} dead {F(simController, "_isDead")} canMove {Call0(stations, "CanPlayerMove", 1f)} locked {Call0(stations, "IsLockedInStation")} " +
                $"immobilized {Call0(locomotion, "GetImmobilized")} grounded {((CharacterController)F(simController, "_characterController"))?.isGrounded} at {simController.transform.position}";
        }

        // The master's movement inputs as the controller and the Udon locomotion see them.
        string MasterMotion()
        {
            var local = Networking.LocalPlayer;
            var registered = (Dictionary<string, HashSet<UdonBehaviour>>)typeof(UdonManager)
                .GetField("_inputUdonBehaviours", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(UdonManager.Instance);
            registered.TryGetValue(UdonManager.UDON_MOVE_VERTICAL, out var targets);
            var scene = SceneManager.GetActiveScene();
            string listeners = targets == null ? "none" : string.Join(", ", targets.Where(t => t && t.gameObject.scene == scene)
                .Select(t => $"{t.name} enabled {t.enabled} y {t.GetProgramVariable("_y")} applied {t.GetProgramVariable("_applied")} active {t.GetProgramVariable("_active")}"));
            return $"input {simInput.GetValue(simController)} walking {simWalking.GetValue(simController)} sent {sentMoveAxis}, velocity {local.GetVelocity()}, " +
                $"run {local.GetRunSpeed()} walk {local.GetWalkSpeed()}, {ControllerState()}, listeners [{listeners}]";
        }

        void StopRunners()
        {
            foreach (var id in runTarget.Keys.ToArray())
                if (id != LocalId) PuppetOf(id).GoTo(PuppetOf(id).SimPosition);
            runTarget.Clear();
            if (simController) MasterInput(false, Vector3.zero);
        }

        // Turns a standing player toward a point without moving it.
        void Face(int id, Vector3 point)
        {
            if (id == LocalId) { simLook.Invoke(simController, new object[] { point }); return; }
            var puppet = PuppetOf(id);
            var look = Flat(point - puppet.SimPosition);
            if (look.sqrMagnitude > 0.01f) puppet.Teleport(puppet.SimPosition, Quaternion.LookRotation(look));
        }

        // Repositioning while nothing is in play: a teleport, the feet on the ground, hands ready.
        void Place(int id, Vector3 at, Vector3 look, Vector3? feet = null)
        {
            runTarget.Remove(id);
            MovePlayer(id, at, look);
            SetFeet(id, feet ?? at);
            Hands(id, at + Vector3.up * 1.2f);
        }

        static Vector3 Ground(Vector3 point)
        {
            return Physics.Raycast(point + Vector3.up * 3f, Vector3.down, out var hit, 10f, ~0, QueryTriggerInteraction.Ignore) ? hit.point : point;
        }

        Vector3 Bench(int team, int index) =>
            Ground(home + OutsideLine(team == TeamAway ? third : first, team == TeamAway ? first : third, 35f) * 14f
                + OutsideLine(team == TeamAway ? third : first, team == TeamAway ? first : third, 125f) * (1.5f * index));

        Vector3 Chest(int id) => PositionOf(id) + Vector3.up * 1.3f;

        // ---------------------------------------------------------------- the batter box and the mound

        // The batter steps in (a teleport between plate appearances). A previous batter put out at
        // the plate (a fly out, a strikeout) walks out of the box first: the box stays theirs until
        // their exit.
        IEnumerator Up(int id)
        {
            int previous = batterId;
            if (previous != 0 && previous != id && Clients.Any(c => Equals(MainZone(c).GetProgramVariable("occupantPlayerId"), previous)))
            {
                if (previous == LocalId) Place(previous, Bench(teamOf[previous], 0), home);
                yield return LeaveBox(previous);
            }
            batter = batterId = id;
            yield return EnterBox(id);
        }

        // The batter leaves the box: the master's own capsule raises the exit; a puppet has none,
        // so its box gets the exit event VRChat sends on its own client.
        IEnumerator LeaveBox(int id)
        {
            if (id != LocalId)
            {
                MainBox(id).RunEvent("_onPlayerTriggerExit", ("player", Player(id)));
            }
            yield return Await($"player {id} left the main box", () => Clients.All(c => !Equals(MainZone(c).GetProgramVariable("occupantPlayerId"), id)),
                () => string.Join(" | ", Clients.Select(c => $"{c}: {MainZone(c).GetProgramVariable("occupantPlayerId")}")), Settle(condition));
        }

        // P's pitcher mode on its own client (manual-pitching.md, "Pitcher mode"): the mound's
        // trigger entry and the VR flag a puppet lacks; the glove is the roster's automatic one.
        IEnumerator EnterMound(int id)
        {
            var mound = MoundOf(id);
            PoseOnMound(id);
            NetSim.Instance.RunOnClient(PuppetOf(id), mound.gameObject, _ => mound.RunEvent("_onPlayerTriggerEnter", ("player", Player(id))));
            Assert.That(mound.TryGetProgramVariable("_vr", out _), "ManualPitchBehaviour's VR flag");
            mound.SetProgramVariable("_vr", true);
            NetSim.Instance.RunOnClient(PuppetOf(id), mound.gameObject, _ => Call(mound, "Evaluate"));
            yield return Await($"player {id} is in pitcher mode on the mound", () => MoundState(id) != ManualInactive,
                () => $"state {MoundState(id)}, in mound {mound.GetProgramVariable("_inMound")}, glove {gloveOf[id].GetProgramVariable("equipped")}", 10);
        }

        IEnumerator LeaveMound(int id)
        {
            var mound = MoundOf(id);
            NetSim.Instance.RunOnClient(PuppetOf(id), mound.gameObject, _ => mound.RunEvent("_onPlayerTriggerExit", ("player", Player(id))));
            yield return Await($"player {id} left pitcher mode", () => MoundState(id) == ManualInactive, null, 10);
        }

        // ManualPitchBehaviour.State*.
        const int ManualInactive = 0, ManualTargeting = 1, ManualLockedReady = 3;
        readonly HashSet<int> plateSet = new HashSet<int>();
        int onMound;

        int MoundState(int id) => (int)MoundOf(id).GetProgramVariable("state");

        Vector3 MoundForward => Flat(Plate.position - moundAt).normalized;

        // P's chest and head as they stand on the mound, facing the plate.
        void PoseOnMound(int id)
        {
            var at = PositionOf(id);
            pose.Set(Player(id), HumanBodyBones.Chest, at + Vector3.up * 1.35f, Quaternion.LookRotation(MoundForward));
            pose.Set(Player(id), HumanBodyBones.Head, at + Vector3.up * 1.6f, Quaternion.LookRotation(MoundForward));
        }

        // The defense's P takes the mound: the previous P leaves it, the new one enters pitcher
        // mode, sets the release plate once on the mound (grabs the plate's grip, moves it and
        // holds the trigger of the holding hand) and waits for its default course (the zone's
        // centre). The grip's pickup events are raised on the pitcher's own client, as its
        // VRCPickup sends them.
        IEnumerator TakeMound(int id)
        {
            if (onMound != 0 && onMound != id && MoundState(onMound) != ManualInactive) yield return LeaveMound(onMound);
            onMound = id;
            if (MoundState(id) == ManualInactive) yield return EnterMound(id);
            var mound = MoundOf(id);
            if (!plateSet.Contains(id))
            {
                var grip = PlateGrip(id);
                yield return Await($"player {id}'s plate grip is shown", () => grip.gameObject.activeInHierarchy,
                    () => $"state {MoundState(id)}, status {mound.GetProgramVariable("statusText")}", 5);
                var forward = MoundForward;
                var right = Vector3.Cross(Vector3.up, forward);
                var hand = moundAt + forward * 1.0f + Vector3.up * 1.7f + right * 0.35f;
                pose.Set(Player(id), HumanBodyBones.RightHand, hand, Quaternion.LookRotation(forward));
                Call(grip, "_onPickup");
                yield return Await($"player {id} moves the release plate", () => Equals(mound.GetProgramVariable("_adjusting"), true),
                    () => $"status {mound.GetProgramVariable("statusText")}", 5);
                grip.transform.position = hand;
                yield return null;
                Call(grip, "_onPickupUseDown");
                yield return Await($"player {id}'s release plate is set", () => Equals(Call(mound, "HasCalibratedRelease"), true) && !Equals(mound.GetProgramVariable("_adjusting"), true),
                    () => $"status {mound.GetProgramVariable("statusText")}, restored {mound.GetProgramVariable("_restored")}", 5);
                Call(grip, "_onPickupUseUp");
                plateSet.Add(id);
                var release = (Vector3)Call(mound, "FixedRelease");
                Record($"player {id} set the release plate", hand.ToString("F2"), $"release point {release.ToString("F2")}");
                Assert.Less(Vector3.Distance(hand, release), 0.01f, $"player {id}'s plate stands where the grip was held");
                Hands(id, PositionOf(id) + Vector3.up * 1.2f);
            }
            yield return Await($"player {id}'s default course is solved", () => Equals(mound.GetProgramVariable("_defaultReady"), true),
                () => $"state {MoundState(id)}, solving {mound.GetProgramVariable("_defaultSolving")}, status {mound.GetProgramVariable("statusText")}", 15);
        }

        // A trigger of the player's own controller, as VRChat sends InputUse on its client.
        void UseTrigger(int id, VRC.Udon.Common.HandType hand, bool down)
        {
            var mound = MoundOf(id);
            NetSim.Instance.RunOnClient(PuppetOf(id), mound.gameObject, _ =>
                mound.RunInputEvent(UdonManager.UDON_INPUT_USE, new VRC.Udon.Common.UdonInputEventArgs(down, hand)));
        }

        // ---------------------------------------------------------------- one step's window

        class StepWindow
        {
            public double opened;
            public Dictionary<int, int> heard, effects, reviews, tags, presented;
            // The crowd's counts (BallparkTests.Crowd.cs) and the expected state before the step.
            public Dictionary<int, int> reactions, drops, organ, lifts;
            public int[] wantBefore;
            // The movies shown so far (BallparkTests.Movies.cs) and the umpire's corrections.
            public Dictionary<int, int> movies;
            public int corrections;
        }

        class StepOutcome
        {
            public (int call, double earliest, double deciding)[] calls = new (int, double, double)[0];
            public (int kind, int player)[] effects = new (int, int)[0];
            public double[] tags = new double[0];
            // An AI tags in this step: one feedback for each tag the host counted by the step's end, not only the
            // first. It goes on after the runner until the umpire's OUT, about half a second later, and tags one who
            // got out of its reach in between once more (ai-fielders.md#tags).
            public bool aiTags;
            public bool homeRun;
            public double homeRunTime;
            public int homeRunBatter;
            public string expectedFailure;
            // A caught strikeout: the OUT that follows its STRIKE THREE is said by that call when it
            // is queued behind it (UmpireCallBehaviour.Enqueue), or played after it otherwise; its
            // timing then follows the STRIKE THREE heard, not the catch.
            public bool strikeoutOut;
            // The crowd: reactions that must play (a group: any one of its kinds) and reactions
            // that may also play, besides those ExpectCrowd derives from the step's state change.
            public int[][] crowd = new int[0][];
            public int[] crowdMay = new int[0];
            public int[] organ = new int[0];
            // The back screen movies ExpectMovies cannot derive from the step's state change.
            public int[] movies;
        }

        StepWindow OpenStep() => new StepWindow
        {
            opened = Networking.GetServerTimeInSeconds(),
            heard = Clients.ToDictionary(id => id, id => heard[id].Count),
            effects = Clients.ToDictionary(id => id, id => effectsShown[id].Count),
            reviews = Clients.ToDictionary(id => id, id => (int)Call(Engine(id), "GetNoteTotal")),
            tags = Clients.ToDictionary(id => id, id => tagShown[id].Count),
            presented = Clients.ToDictionary(id => id, id => presentations[id].Count),
            reactions = Clients.ToDictionary(id => id, id => crowdReactions[id].Count),
            drops = Clients.ToDictionary(id => id, id => crowdDrops[id].Count),
            organ = Clients.ToDictionary(id => id, id => crowdOrgan[id].Count),
            lifts = Clients.ToDictionary(id => id, id => crowdLifts[id].Count),
            wantBefore = want?.ToArray(),
            movies = Clients.ToDictionary(id => id, id => moviesShown[id].Count),
            corrections = CorrectionsNow(),
        };

        string CallsSince(int id, StepWindow w) => string.Join(" ", heard[id].Skip(w.heard[id]).Select(c => CallName(c.value)));

        bool GloveAsExpected(int client, int player, out string shown)
        {
            bool on = Equals(In(gloveOf[player], client).GetProgramVariable("equipped"), true);
            shown = on ? "on" : "off";
            if (want[St.Phase] != St.InProgress) return true;
            bool expected = teamOf[player] == Defense && roleOf[player] != RoleDH;
            // Unequipping waits while the ball is in the glove (roster-glove-equipment.md).
            return on == expected || (!expected && on && Holder(client) == player);
        }

        IEnumerator CloseStep(string name, StepWindow w, StepOutcome o)
        {
            string wantCalls = string.Join(" ", o.calls.Select(c => CallName(c.call)));
            string foldedCalls = o.strikeoutOut ? string.Join(" ", o.calls.Take(o.calls.Length - 1).Select(c => CallName(c.call))) : wantCalls;
            Func<int, bool> callsAsExpected = id => { string got = CallsSince(id, w); return got == wantCalls || got == foldedCalls; };
            string wantKey = StateKey(want);
            double last = o.calls.Select(c => c.deciding).Concat(o.tags).Concat(new[] { o.homeRunTime, w.opened }).Max();
            var players = teamOf.Keys.ToArray();
            Func<bool> settled = () => Clients.All(id => callsAsExpected(id) && StateKey(StateOf(id)) == wantKey && Live(id) == wantLive &&
                tagShown[id].Count - w.tags[id] >= o.tags.Length && players.All(p => GloveAsExpected(id, p, out _)) &&
                pitchesThrown.All(kv => Equals(Call(Match(id), "GetPitchCount", kv.Key), kv.Value)));
            yield return SoftAwait(settled, last - Networking.GetServerTimeInSeconds() + Late(condition) + 5);
            var crowdExpected = ExpectCrowd(w, o);
            double crowdWait = CrowdWaitSeconds(crowdExpected);
            if (crowdWait > 0) yield return SoftAwait(() => CrowdHeard(w, crowdExpected), crowdWait);
            var moviesExpected = ExpectMovies(w, o);
            if (moviesExpected.Count > 0) yield return SoftAwait(() => MoviesSeen(w, moviesExpected), MovieWaitSeconds);
            yield return AwaitSeconds(1.5);
            if (o.aiTags) o.tags = aiTagTimes.Select(t => t - 0.3).ToArray();

            var verdicts = new List<string>();
            foreach (var id in Clients)
            {
                if (!callsAsExpected(id)) verdicts.Add($"player {id} called [{CallsSince(id, w)}]");
                var state = StateOf(id);
                if (StateKey(state) != wantKey) verdicts.Add($"player {id} state {StateKey(state)}");
                if (Live(id) != wantLive) verdicts.Add($"player {id} {(Live(id) ? "live" : "dead")}");
                bool locked = (bool)Call(Roster(id), "IsLiveLocked");
                if (locked != wantLive) verdicts.Add($"player {id} roster {(locked ? "locked" : "unlocked")} while {(wantLive ? "live" : "dead")}");
                foreach (var p in players)
                    if (!GloveAsExpected(id, p, out string shown)) verdicts.Add($"player {id} sees player {p}'s glove {shown}");
                foreach (var kv in pitchesThrown)
                {
                    int count = (int)Call(Match(id), "GetPitchCount", kv.Key);
                    if (count != kv.Value) verdicts.Add($"player {id} counts {count} pitches for P {kv.Key}, thrown {kv.Value}");
                }
                string reviews = ReviewsSince(id, w.reviews[id]);
                if (reviews.Length > 0) verdicts.Add($"player {id} engine notes {reviews}");
            }
            verdicts.AddRange(playFindings);
            playFindings.Clear();
            verdicts.AddRange(CheckTimedCalls(o.calls, w.heard, o.strikeoutOut));
            verdicts.AddRange(CheckEffects(o.effects, w.effects));
            verdicts.AddRange(CheckTags(o.tags, w.tags));
            verdicts.AddRange(CheckPresentation(o.homeRun, o.homeRunTime, o.homeRunTime, w.presented, out string presented));
            verdicts.AddRange(CheckCrowd(w, crowdExpected, out string crowdLine));
            verdicts.AddRange(CheckMovies(w, moviesExpected, o.homeRunBatter, out string movieLine));
            verdicts.AddRange(displayFindings.Where(f => f.time >= w.opened).Select(f => f.finding).Distinct().Take(12));
            foreach (var track in displayTracks)
            {
                string now = truth[track.kind].Last().value;
                if (track.last != now) verdicts.Add($"{track.name} still shows [{track.last}], committed [{now}]");
            }

            double reference = o.calls.Length > 0 ? o.calls[0].deciding : w.opened;
            string line = $"{name}: expect [{wantCalls}]" +
                (o.effects.Length > 0 ? " + " + string.Join(", ", o.effects.Select(e => $"{(e.kind == EffectOut ? "OUT" : "SAFE")} on {e.player}")) : "") +
                (o.tags.Length > 0 ? " + tag feedback" : "") + (o.homeRun ? " + home-run presentation" : "") +
                $", {wantKey}, {(wantLive ? "live" : "dead")}; " +
                string.Join(" | ", Clients.Select(id => $"{id}: [{CallsTimed(id, w.heard[id], reference)}] " +
                    $"tag [{string.Join(" ", tagShown[id].Skip(w.tags[id]).Select(t => $"{t.time - reference:+0.000;-0.000}{(t.sound ? "" : " silent")}{(t.particles ? "" : " no particles")}"))}]")) +
                (o.homeRun ? presented : "") + crowdLine + movieLine +
                (o.expectedFailure != null ? $" (expected to fail: {o.expectedFailure})" : "") +
                " -> " + (verdicts.Count == 0 ? "ok" : "FAIL " + string.Join("; ", verdicts));
            result.steps.Add(line);
            Record($"{name} verdict", "ok", verdicts.Count == 0 ? "ok" : string.Join("; ", verdicts));
            if (verdicts.Count > 0) failures.Add(line);
            Save();
            if (Clients.Any(id => StateKey(StateOf(id)) != wantKey || Live(id) != wantLive)) yield return Recover(name);
        }

        // strikeoutOut: the last call is a caught strikeout's OUT (StepOutcome.strikeoutOut), due
        // within FollowingCallSeconds of the STRIKE THREE heard before it, or folded into it.
        IEnumerable<string> CheckTimedCalls((int call, double earliest, double deciding)[] expected, Dictionary<int, int> before, bool strikeoutOut = false)
        {
            for (int i = 0; i < expected.Length; i++)
            {
                var times = new List<double>();
                foreach (var id in Clients)
                {
                    var calls = heard[id].Skip(before[id]).ToArray();
                    if (calls.Length <= i || calls[i].value != expected[i].call) continue;
                    double t = calls[i].serverTime;
                    times.Add(t);
                    if (t < expected[i].earliest - EarlySlack)
                        yield return $"player {id} called {CallName(calls[i].value)} {expected[i].earliest - t:0.000} s before its event";
                    if (strikeoutOut && i == expected.Length - 1 && i > 0)
                    {
                        if (t - calls[i - 1].serverTime > FollowingCallSeconds)
                            yield return $"player {id} called {CallName(calls[i].value)} {t - calls[i - 1].serverTime:0.000} s after {CallName(calls[i - 1].value)}";
                    }
                    else if (t > expected[i].deciding + Late(condition))
                        yield return $"player {id} called {CallName(calls[i].value)} {t - expected[i].deciding:0.000} s after its event";
                }
                if (times.Count > 1 && times.Max() - times.Min() > Spread(condition))
                    yield return $"the clients' {CallName(expected[i].call)} calls are {times.Max() - times.Min():0.000} s apart";
            }
        }

        // Exactly the expected OUT / SAFE effects on every client, each over its player.
        IEnumerable<string> CheckEffects((int kind, int player)[] expected, Dictionary<int, int> before)
        {
            string Key(int kind, int player) => $"{(kind == EffectOut ? "OUT" : kind == EffectSafe ? "SAFE" : "kind " + kind)} on {player}";
            string want = string.Join(", ", expected.Select(e => Key(e.kind, e.player)).OrderBy(k => k));
            foreach (var id in Clients)
            {
                var shown = effectsShown[id].Skip(before[id]).ToArray();
                string got = string.Join(", ", shown.Select(e => Key(e.kind, e.player)).OrderBy(k => k));
                if (got != want) yield return $"player {id} showed effects [{got}]";
                foreach (var e in shown.Where(e => !(e.distance <= 1.5f)))
                    yield return $"player {id}: the {Key(e.kind, e.player)} effect was {e.distance:0.00} m from the player";
            }
        }

        // One tag contact feedback per tag on every client, with its sound and particles, not before
        // the fielder's contact, not late, close together. A step without a scripted tag may show one
        // incidental tag (a held ball touching a runner standing on a base is that runner's first tag of
        // the play, which plays the effect; the ruling is checked by the calls), never more.
        IEnumerable<string> CheckTags(double[] expected, Dictionary<int, int> before)
        {
            var firsts = new List<double>();
            foreach (var id in Clients)
            {
                var shown = tagShown[id].Skip(before[id]).ToArray();
                if (expected.Length == 0 && shown.Length <= 1) continue;
                if (shown.Length != expected.Length) yield return $"player {id} played the tag feedback {shown.Length} time(s), expected {expected.Length}";
                for (int i = 0; i < Math.Min(shown.Length, expected.Length); i++)
                {
                    if (i == 0) firsts.Add(shown[i].time);
                    if (!shown[i].sound) yield return $"player {id}'s tag feedback played no sound";
                    if (!shown[i].particles) yield return $"player {id}'s tag feedback emitted no particles";
                    if (shown[i].time < expected[i] - EarlySlack) yield return $"player {id} played the tag feedback {expected[i] - shown[i].time:0.000} s before the contact";
                    if (shown[i].time > expected[i] + Late(condition)) yield return $"player {id} played the tag feedback {shown[i].time - expected[i]:0.000} s after the contact";
                }
            }
            if (firsts.Count > 1 && firsts.Max() - firsts.Min() > Spread(condition))
                yield return $"the clients' tag feedback is {firsts.Max() - firsts.Min():0.000} s apart";
        }

        // ---------------------------------------------------------------- the umpire's corrections

        // A step left the state off the scenario's: the umpire takes TIME, corrects the committed
        // state through the console to the scenario's and, when the game was to go on live, PLAY.
        IEnumerator Recover(string name)
        {
            var console = UmpireConsole(LocalId);
            Record($"{name}: umpire correction", StateKey(want), StateKey(StateOf(LocalId)));
            failures.Add($"{name}: the umpire corrected the state to the scenario's (was {StateKey(StateOf(LocalId))})");
            if (Live(LocalId))
            {
                Call(console, "Press", ActTime, 0);
                yield return Await($"{name}: correction TIME", () => Clients.All(c => !Live(c)), null, Settle(condition));
            }
            for (int round = 0; round < 3; round++)
            {
                var s = StateOf(LocalId);
                if (StateKey(s) == StateKey(want)) break;
                var edits = new List<(int op, int a, int b, int c)>();
                if (s[St.Inning] != want[St.Inning] || s[St.Half] != want[St.Half]) edits.Add((OpSelectHalf, want[St.Inning], want[St.Half], 0));
                else
                {
                    if (s[St.Outs] != want[St.Outs]) edits.Add((OpSetCount, CountOuts, want[St.Outs], 0));
                    if (s[St.Balls] != want[St.Balls]) edits.Add((OpSetCount, CountBalls, want[St.Balls], 0));
                    if (s[St.Strikes] != want[St.Strikes]) edits.Add((OpSetCount, CountStrikes, want[St.Strikes], 0));
                    for (int b = 0; b < 3; b++)
                        if (s[St.Runners + b] != want[St.Runners + b]) edits.Add((OpSetRunner, b + 1, want[St.Runners + b], 0));
                }
                for (int team = 0; team < 2; team++)
                {
                    for (int inning = 1; inning <= St.MaxInnings; inning++)
                    {
                        int diff = RunsIn(want, team, inning) - RunsIn(s, team, inning);
                        for (int k = 0; k < Math.Abs(diff); k++) edits.Add((OpAddRuns, team, inning, Math.Sign(diff)));
                    }
                    foreach (var (stat, index) in new[] { (StatHits, St.Hits), (StatErrors, St.Errors), (StatWalks, St.Walks) })
                    {
                        int diff = want[index + team] - s[index + team];
                        for (int k = 0; k < Math.Abs(diff); k++) edits.Add((OpAddStat, stat, team, Math.Sign(diff)));
                    }
                }
                if (s[St.Attention] != 0) edits.Add((OpClearAttention, 0, 0, 0));
                foreach (var e in edits) Call(console, "Queue", e.op, e.a, e.b, e.c);
                Record($"{name}: correction edits", "-", string.Join(", ", edits));
                yield return Await($"{name}: corrections answered", () => (int)Call(console, "GetQueuedCount") == 0 && (int)Call(console, "GetOutstandingSequence") == 0,
                    () => $"rejection {Call(console, "GetLastRejection")}", Settle(condition));
                yield return AwaitSeconds(1.0);
            }
            yield return Await($"{name}: every client shows the corrected state", () => Clients.All(c => StateKey(StateOf(c)) == StateKey(want)),
                () => string.Join(" | ", Clients.Select(c => $"{c}: {StateKey(StateOf(c))}")), Settle(condition));
            if (wantLive)
            {
                if (pitcher != 0 && Holder(LocalId) != pitcher)
                {
                    Call(console, "Press", ActBallToPitcher, 0);
                    yield return Await($"{name}: correction Ball to P", () => Clients.All(c => Holder(c) == pitcher), Holders, Settle(condition));
                }
                Call(console, "Press", ActPlay, 0);
                yield return Await($"{name}: correction PLAY", () => Clients.All(c => Live(c)),
                    () => $"start rejection {Call(Match(LocalId), "GetLastStartRejection")}", Settle(condition));
            }
            yield return AwaitSeconds(1.0);
        }

        // ---------------------------------------------------------------- the umpire's buttons

        IEnumerator Press(string label, int action, int index, Func<bool> done)
        {
            var console = UmpireConsole(LocalId);
            Call(console, "Press", action, index);
            yield return Await(label, done, () => $"rejection {Call(console, "GetLastRejection")} ({Call(console, "LastRejectionText")}), " +
                $"start rejection {Call(Match(LocalId), "GetLastStartRejection")}, {StateKey(StateOf(LocalId))}", Settle(condition));
        }

        IEnumerator PlayBall(string name)
        {
            var w = OpenStep();
            yield return Press($"{name}: the umpire presses PLAY", ActPlay, 0, () => Clients.All(c => Live(c)));
            double start = (double)Call(Match(LocalId), "GetPlayStartServerTime");
            // The first play of the match is called PLAY BALL.
            int call = want[St.Phase] == St.NotStarted ? CallPlayBall : CallPlay;
            if (want[St.Phase] == St.NotStarted) { want[St.Phase] = St.InProgress; want[St.Inning] = 1; want[St.Half] = St.Top; }
            wantLive = true;
            yield return CloseStep(name, w, new StepOutcome { calls = new[] { (call, start, start) } });
        }

        // gameEnd: the TIME that commits the walk-off (want already says Ended): the GameEnd
        // reaction, then its organ, and the movie of the end.
        IEnumerator UmpireTime(string name, bool gameEnd = false)
        {
            var w = OpenStep();
            double dead = 0;
            yield return Press($"{name}: the umpire presses TIME", ActTime, 0, () =>
            {
                if (dead == 0 && !Live(LocalId)) dead = Networking.GetServerTimeInSeconds();
                return Clients.All(c => !Live(c));
            });
            wantLive = false;
            var o = new StepOutcome { calls = new[] { (CallTime, dead, dead) } };
            if (gameEnd) { o.crowd = new[] { Either(CrowdGameEnd) }; o.organ = new[] { OrganGameEnd }; o.movies = new[] { MovieFinal }; }
            yield return CloseStep(name, w, o);
        }

        // The engine counts a hit when the batter is given first base or more on a fair ball.
        void WantHit(int team) => want[St.Hits + team]++;

        // The console's ± beside H and E, for what the umpire sees otherwise.
        IEnumerator CorrectStat(int team, int stat, int by, string name)
        {
            var w = OpenStep();
            int at = (stat == StatHits ? St.Hits : St.Errors) + team;
            want[at] += by;
            int value = want[at];
            yield return Press($"{name}: the umpire corrects the total", by > 0 ? ActStatPlus : ActStatMinus, team * 3 + stat, () => Clients.All(c => StateOf(c)[at] == value));
            yield return CloseStep(name, w, new StepOutcome());
        }

        // ---------------------------------------------------------------- the ball back to P

        // ② The umpire's Ball to P while the ball is dead: it goes into the defense P's glove.
        IEnumerator ReturnByUmpire(string name)
        {
            var w = OpenStep();
            yield return Press($"{name}: the umpire presses Ball to P", ActBallToPitcher, 0, () => Clients.All(c => Holder(c) == pitcher));
            yield return CloseStep(name, w, new StepOutcome());
        }

        // ③ P's own Ball → Glove with the mound's Recall Ball world switch, in pitcher mode; the play
        // is not stopped.
        IEnumerator ReturnByRecall(string name)
        {
            var w = OpenStep();
            if (MoundState(pitcher) == ManualInactive) yield return TakeMound(pitcher);
            Call(RecallSwitch(pitcher), "_interact");
            yield return Await($"{name}: P's recall puts the ball in P's glove", () => Clients.All(c => Holder(c) == pitcher), Holders, Settle(condition));
            yield return CloseStep(name, w, new StepOutcome());
        }

        // ① The fielder holding the ball throws it to P. After an umpire correction the ball is
        // already P's (the correction's Ball to P): nothing to throw.
        IEnumerator ReturnByThrow(string name, int from)
        {
            if (Clients.All(c => Holder(c) == pitcher))
            {
                Record($"{name}: skipped", "-", "P already holds the ball");
                yield break;
            }
            var w = OpenStep();
            double thrown = Networking.GetServerTimeInSeconds();
            yield return Relay(name, from, pitcher, Chest(pitcher), _ => { });
            Hands(pitcher, PositionOf(pitcher) + Vector3.up * 1.2f);
            yield return CloseStep(name, w, new StepOutcome());
            NoStealOnAir(name, thrown);
        }

        // ---------------------------------------------------------------- pitches

        // The ball's flight with the Ball's drag, from a point, until 'stop'.
        // With a spin, the Magnus term too (BallAerodynamics.Acceleration; the spin taken as constant).
        static (Vector3 position, Vector3 velocity, float seconds) Fly(Vector3 p, Vector3 v, float drag, Func<Vector3, Vector3, bool> stop, float maxSeconds,
            Vector3 spin = default, float magnus = 0f)
        {
            float dt = Time.fixedDeltaTime, t = 0f;
            while (t < maxSeconds && !stop(p, v))
            {
                v += (Physics.gravity - drag * v.magnitude * v + magnus * Vector3.Cross(spin, v)) * dt;
                p += v * dt;
                t += dt;
            }
            return (p, v, t);
        }

        float Drag => (float)MainBall(LocalId).GetProgramVariable("dragCoefficient");

        // The arm's speed through the release plate: the top of the mound's arm speed curve
        // (20 m/s = the pitcher's whole limit, 120 km/h for the 4-Seam without a Ball Speed perk).
        const float ArmSpeed = 20f;

        // A ball's course: locked with the glove hand's trigger while P looks at a point 0.6 m
        // outside the plate on the side away from the batter, at the zone's middle height.
        IEnumerator LockBallCourse(string name, int id)
        {
            var zone = MainZone(LocalId);
            var plate = Plate;
            float height = ((float)Call(zone, "EffectiveTop") + (float)Call(zone, "EffectiveBottom")) * 0.5f;
            var box = Object(MainRig + "/HomePlate/BatterBoxLeft").GetComponentsInChildren<BoxCollider>(true).First().bounds.center;
            float away = Vector3.Dot(box - plate.position, plate.right) > 0f ? -1f : 1f;
            var target = plate.position + Vector3.up * height + plate.right * (0.6f * away);
            var head = PositionOf(id) + Vector3.up * 1.6f;
            pose.Set(Player(id), HumanBodyBones.Head, head, Quaternion.LookRotation(target - head));
            yield return AwaitSeconds(0.4);
            UseTrigger(id, VRC.Udon.Common.HandType.LEFT, true);
            yield return null;
            UseTrigger(id, VRC.Udon.Common.HandType.LEFT, false);
            yield return Await($"{name}: P locks the ball's course", () => MoundState(id) == ManualLockedReady,
                () => $"state {MoundState(id)}, status {MoundOf(id).GetProgramVariable("statusText")}", 10);
            PoseOnMound(id);
        }

        // P pitches by hand through the mound (manual-pitching.md, "Release"): in pitcher mode, the
        // ball in the throwing hand, the hand crosses the release plate at its centre toward the
        // plate at ArmSpeed and lets go at once (an Ideal release: score 100, no control error).
        // A strike goes to the default course (the zone's centre), a ball to a locked course.
        // Then the batter hits it, or C catches it, or nobody.
        IEnumerator Deliver(string name, bool strike, bool catches, Vector3? batted, Action<double> caught)
        {
            if (matchPerks != null) NobodyInTheMatchIsAssisted(name, matchPerks);
            int p = pitcher;
            var mound = MoundOf(p);
            yield return Await($"{name}: P holds the ball on every client", () => Clients.All(c => Holder(c) == p), Holders, Settle(condition));
            yield return Await($"{name}: the play accepts a pitch", () => (bool)Call(Match(LocalId), "IsAcceptingPitch"),
                () => $"live {Live(LocalId)}, attention {Call(Match(LocalId), "GetAttention")}, pending {Call(Match(LocalId), "GetPendingRulingCount")}", Settle(condition));
            if (MoundState(p) == ManualInactive || onMound != p) yield return TakeMound(p);
            if (!strike) yield return LockBallCourse(name, p);
            else yield return Await($"{name}: P's default course is ready", () => MoundState(p) == ManualTargeting && Equals(mound.GetProgramVariable("_defaultReady"), true),
                () => $"state {MoundState(p)}, status {mound.GetProgramVariable("statusText")}", 10);
            yield return TakeInHand(p, $"{name}: P takes the ball in the throwing hand");
            if (catcher != 0) Hands(catcher, catches && !batted.HasValue ? catcherAt + Vector3.up * 0.9f + MoundForward * 0.3f : catcherAt + Vector3.up * 2.6f);

            var centre = (Vector3)Call(mound, "FixedRelease");
            var forward = MoundForward;
            var rotation = Quaternion.LookRotation(forward);
            ResetFlight();
            // ManualPitch joins two controller samples only when they are at most 0.1 s apart; a
            // simulation frame can be longer, and a swing whose crossing falls in such a gap is not
            // seen. The hand then goes back behind the plate and swings again.
            bool Crossed() => Equals(mound.GetProgramVariable("_crossed"), true);
            int swings = 0;
            while (!Crossed() && swings < 5)
            {
                swings++;
                pose.Set(Player(p), HumanBodyBones.RightHand, centre - forward * 2.4f, rotation);
                yield return AwaitSeconds(0.3);
                float start = Time.time;
                pose.Move(Player(p), HumanBodyBones.RightHand, () => new Pose(centre + forward * (ArmSpeed * (Time.time - start) - 2.4f), rotation));
                yield return SoftAwait(Crossed, 0.4);
            }
            Assert.That(Crossed(), $"{name}: P's hand crosses the release plate ({swings} swings, state {MoundState(p)})");
            if (swings > 1) Record($"{name}: P's swings", "1", $"{swings} (a frame gap over 0.1 s hid the earlier crossings)");
            int batterFlight = (int)MainBall(batterId).GetProgramVariable("flightSequence");
            Release(p);
            pose.Set(Player(p), HumanBodyBones.RightHand, PositionOf(p) + Vector3.up * 1.2f, Quaternion.identity);
            bool pitched = Equals(mound.GetProgramVariable("debugRecognized"), true);
            var velocity = (Vector3)mound.GetProgramVariable("releaseVelocity");
            Record($"{name}: P {p}'s release", strike ? "strike (default course)" : "ball (locked course)",
                $"{(pitched ? "pitch" : "throw")} ({mound.GetProgramVariable("debugReason")}), {velocity.magnitude * 3.6f:0} km/h from {mound.GetProgramVariable("releasePosition")}");
            Assert.That(pitched, $"{name}: P's release is recognized as a pitch ({mound.GetProgramVariable("debugReason")})");
            pitchesThrown[p]++;
            int number = pitchesThrown[p];
            if (batted.HasValue)
            {
                yield return Contact(number, Step.FairGrounder, NormalLead, batted.Value, afterSequence: batterFlight);
                yield break;
            }
            if (catcher == 0 || !catches)
            {
                yield return Await($"{name}: the pitch crosses the plate on the master's client", () => crossingTime > 0, null, 5);
                yield break;
            }
            var catcherBall = MainBall(catcher);
            var catcherBody = catcherBall.GetComponent<Rigidbody>();
            float drag = Drag;
            double time = 0;
            // C's copy starts its flight when the pitch reaches C's client, caught up to the
            // release time: it may already be at the plate. The glove waits from the release on
            // where P's pitch will be 0.9 m behind the plate (P's release, drag and Magnus).
            // The pitch's spin (Magnus) moves it by tenths of a metre over the flight: every prediction includes it.
            var pitchSpin = (Vector3)mound.GetProgramVariable("releaseSpin");
            float magnus = (float)MainBall(LocalId).GetProgramVariable("magnusCoefficient");
            var plateNow = Plate;
            var (predicted, _, _) = Fly((Vector3)mound.GetProgramVariable("releasePosition"), velocity, drag,
                (q, _) => Vector3.Dot(q - plateNow.position, plateNow.forward) <= -0.9f, 3f,
                pitchSpin, magnus);
            Hands(catcher, predicted);
            bool passed = false;
            var trace = new List<string> { $"glove {predicted.ToString("F2")}" };
            // The glove waits where C's copy of the pitch will be 0.9 m behind the plate (drag
            // and Magnus, predicted again each frame from the flight so far): a 30 m/s pitch moves about a
            // metre a frame, too far for a hand that follows it.
            yield return Await($"{name}: C catches the pitch", () =>
            {
                var position = catcherBody.position;
                if (trace.Count < 40) trace.Add($"{Time.time:0.00}: ball {position.ToString("F2")} v {catcherBody.velocity.magnitude:0.0} flying {catcherBall.GetProgramVariable("flying")} origin {catcherBall.GetProgramVariable("_flightOrigin")} grounded {Call(catcherBall, "FlightGrounded")} hold {Call(catcherBall, "LocalHoldState")}");
                var plateAt = Plate.position;
                var toward = Plate.forward;
                bool pitchFlight = (bool)Call(catcherBall, "PitchFlightUnsettled") && !(bool)Call(catcherBall, "BattedFlight");
                if (time == 0 && pitchFlight && Vector3.Dot(position - plateAt, toward) > -0.9f)
                {
                    var (meet, _, _) = Fly(position, catcherBody.velocity, drag, (q, _) => Vector3.Dot(q - plateAt, toward) <= -0.9f, 2f, pitchSpin, magnus);
                    predicted = meet;
                    if (Flat(meet - catcherAt).magnitude < 3.5f) { Hands(catcher, meet); trace.Add($"glove {meet.ToString("F2")}"); }
                }
                else if (!passed && pitchFlight && Vector3.Dot(position - plateAt, toward) <= -0.9f)
                {
                    passed = true;
                    Record($"{name}: C's copy of the pitch passes 0.9 m behind the plate", $"glove at {predicted}", $"ball at {position}, v {catcherBody.velocity}");
                }
                if (time == 0 && HoldsOnOwnClient(catcher)) time = Networking.GetServerTimeInSeconds();
                return time > 0;
            }, () => $"ball {catcherBall.transform.position}, catcher {PositionOf(catcher)}, holders {Holders()}; trace {string.Join(" / ", trace)}", 6);
            Hands(catcher, catcherAt + Vector3.up * 1.0f);
            yield return AgreeHolder(name, catcher);
            yield return Await($"{name}: the pitch crossed the plate on the master's client", () => crossingTime > 0, null, 5);
            caught(time);
        }

        // Findings of a play that do not stop it (e.g. a client that never shows the catch);
        // the step's verdict reports them.
        readonly List<string> playFindings = new List<string>();

        // Every client shows the holder: a finding when one does not within the settle time.
        IEnumerator AgreeHolder(string name, int holder)
        {
            yield return SoftAwait(() => Clients.All(c => Holder(c) == holder), Settle(condition));
            var missing = Clients.Where(c => Holder(c) != holder).ToArray();
            if (missing.Length == 0) yield break;
            string BallState(int c)
            {
                var ball = MainBall(c);
                var h = History(ball);
                string entries = string.Join("; ", Enumerable.Range(0, Math.Min(3, h.count))
                    .Select(i => $"[{string.Join(",", h.fields.Skip(i * 9).Take(9))}] at {h.times[i]:0.000}"));
                return $"player {c}: holder {Holder(c)}, mode {Call(ball, "ConfirmedHoldMode")}, held {Call(ball, "IsHeld")}, " +
                    $"pitch flight {Call(ball, "PitchFlightUnsettled")}, at {ball.transform.position}, history {entries}, {SyncState(c)}";
            }
            string finding = $"{name}: player {holder} holds the ball, but {string.Join(", ", missing.Select(c => "player " + c))} never show it " +
                $"({string.Join(" | ", missing.Select(BallState))})";
            playFindings.Add(finding);
            Record($"{name}: holder agreement", $"player {holder} everywhere", finding);
        }

        // BallBehaviour's accepted snapshot and pending/candidate state on a client, for findings.
        string SyncState(int c)
        {
            var ball = MainBall(c);
            object V(string n) => ball.GetProgramVariable(n);
            var used = (bool[])V("_candidateUsed");
            var seq = (int[])V("_candidateSequence");
            var pub = (int[])V("_candidatePublisherId");
            var kind = (int[])V("_candidateKind");
            string candidates = used == null ? "?" : string.Join(",", Enumerable.Range(0, used.Length).Where(i => used[i]).Select(i => $"#{seq[i]} k{kind[i]} by {pub[i]}"));
            return $"accepted #{V("_acceptedSequence")} k{V("_acceptedKind")} hold {V("_acceptedHold")}/{V("_acceptedHolderId")} by {V("_acceptedPublisherId")}, " +
                $"maxSeen {V("_maxSeenSequence")}, deferred {V("_catchDeferred")}/{V("_catchDeferredPublisher")}, pending {V("_pending")}, loss {V("_lossSuspected")}, " +
                $"lastRemoteOwner {V("_lastRemoteOwner")}, owner {Networking.GetOwner(ball.gameObject)?.playerId}, localPitch {V("_hasLocalPitch")}, handPitchWaiting {V("_handPitchWaiting")}, " +
                $"flying {V("flying")} origin {V("_flightOrigin")} v {ball.GetComponent<Rigidbody>().velocity} kinematic {ball.GetComponent<Rigidbody>().isKinematic}, hitWait {V("pitchCatchHitWaitSeconds")}, " +
                $"candidates [{candidates}]" + (used == null ? "" : string.Concat(Enumerable.Range(0, used.Length).Where(i => used[i]).Select(i => $" at {((Vector3[])V("_candidatePosition"))[i]} t {((double[])V("_candidateServerTime"))[i]:0.000}"))) + $", now {Networking.GetServerTimeInSeconds():0.000}";
        }

        // ---------------------------------------------------------------- fielding

        const float FielderSpeed = 7f;

        // The fielder takes the batted ball on its own client: it runs toward the ball's path (a
        // fly: under the point where it comes down to chest height) and its hands meet the ball
        // once it is close.
        IEnumerator Field(string label, int id, bool fly, Action<double> held, double timeout = 15)
        {
            var ball = MainBall(id);
            var body = ball.GetComponent<Rigidbody>();
            var puppet = id == LocalId ? null : PuppetOf(id);
            if (puppet) puppet.speed = FielderSpeed;
            float drag = Drag;
            double time = 0, fielderGround = 0;
            yield return Await(label, () =>
            {
                var position = body.position;
                var velocity = body.velocity;
                var me = PositionOf(id);
                if (fielderGround == 0 && time == 0 && Equals(Call(ball, "BattedFlight"), true) && Equals(Call(ball, "FlightGrounded"), true))
                    fielderGround = Networking.GetServerTimeInSeconds();
                if (time == 0 && (bool)Call(ball, "BattedFlight"))
                {
                    if (fly)
                    {
                        // The batted ball's spin lifts or sinks it (Magnus), as the Ball flies it.
                        var (meet, _, _) = Fly(position, velocity, drag, (q, v) => v.y < 0f && q.y <= me.y + CatchHeight, 15f,
                            body.angularVelocity, (float)MainBall(LocalId).GetProgramVariable("magnusCoefficient"));
                        if (puppet) puppet.GoTo(new Vector3(meet.x, me.y, meet.z) + Flat(velocity).normalized * 0.3f);
                        Hands(id, Flat(meet - me).magnitude < 2.5f ? meet : me + Vector3.up * 1.2f);
                    }
                    else
                    {
                        // A grounder moves a metre or two per frame: the glove waits on its path in
                        // front of the fielder rather than following where it was.
                        var flat = Flat(velocity);
                        bool waiting = false;
                        if (flat.magnitude > 0.5f)
                        {
                            var direction = flat.normalized;
                            float ahead = Vector3.Dot(Flat(me - position), direction);
                            if (ahead > 0f)
                            {
                                var onPath = new Vector3(position.x, me.y, position.z) + direction * ahead;
                                if (puppet) puppet.GoTo(onPath);
                                if (Flat(onPath - me).magnitude < 3f && ahead < 15f)
                                {
                                    Hands(id, new Vector3(onPath.x, Mathf.Clamp(position.y, me.y + 0.1f, me.y + 1f), onPath.z) - direction * 0.5f);
                                    waiting = true;
                                }
                            }
                        }
                        else if (puppet) puppet.GoTo(new Vector3(position.x, me.y, position.z));
                        if (!waiting && Flat(position - me).magnitude < 3f) Hands(id, position);
                    }
                }
                if (time == 0 && HoldsOnOwnClient(id)) time = Networking.GetServerTimeInSeconds();
                return time > 0;
            }, () => $"ball {body.position} v {body.velocity}, fielder {PositionOf(id)}, holders {Holders()}", timeout);
            yield return AgreeHolder(label, id);
            if (puppet) puppet.GoTo(puppet.SimPosition);
            Hands(id, PositionOf(id) + Vector3.up * 1.2f);
            Record($"{label} at", "-", $"{time:0.000}{(groundTime > 0 ? $", the master's ball touched the ground at {groundTime:0.000}" : "")}" +
                $"{(fielderGround > 0 ? $", the fielder's ball at {fielderGround:0.000}" : "")}");
            held(time);
        }

        // C picks up a pitch it did not catch, wherever it went.
        IEnumerator Retrieve(string label, int id, Action<double> held)
        {
            var ball = MainBall(id);
            var body = ball.GetComponent<Rigidbody>();
            var puppet = PuppetOf(id);
            puppet.speed = FielderSpeed;
            double time = 0;
            yield return Await(label, () =>
            {
                var position = body.position;
                var me = PositionOf(id);
                bool behind = Vector3.Dot(position - Plate.position, Plate.forward) < 0f;
                if (time == 0 && behind)
                {
                    puppet.GoTo(new Vector3(position.x, me.y, position.z) + Flat(me - position).normalized * 0.4f);
                    if (Flat(position - me).magnitude < 1.5f) Hands(id, position);
                }
                if (time == 0 && HoldsOnOwnClient(id)) time = Networking.GetServerTimeInSeconds();
                return time > 0;
            }, () => $"ball {body.position} v {body.velocity}, catcher {PositionOf(id)}, holders {Holders()}", 25);
            yield return AgreeHolder(label, id);
            puppet.GoTo(puppet.SimPosition);
            Hands(id, PositionOf(id) + Vector3.up * 1.2f);
            held(time);
        }

        // The holder takes the ball into the bare hand: a puppet through ClientSim Net's pickup,
        // the master through its ClientSim hand.
        IEnumerator BallInHand(int id, string label)
        {
            if (id != LocalId) { yield return TakeInHand(id, label); yield break; }
            var ball = MainBall(LocalId);
            if (!(Equals(Call(ball, "ConfirmedHoldMode"), 2) && Holder(LocalId) == LocalId))
                typeof(VRC.SDK3.ClientSim.ClientSimPlayerHand).GetMethod("Pickup", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(MasterHand(), new object[] { ball.GetComponent<VRC.SDK3.ClientSim.ClientSimPickupHelper>() });
            yield return Await(label, () => Clients.All(c => Equals(Call(MainBall(c), "ConfirmedHoldMode"), 2) && Holder(c) == id),
                () => string.Join(" | ", Clients.Select(c => $"{c}: holder {Holder(c)} mode {Call(MainBall(c), "ConfirmedHoldMode")}")), Settle(condition));
        }

        static VRC.SDK3.ClientSim.ClientSimPlayerHand MasterHand() =>
            Resources.FindObjectsOfTypeAll<VRC.SDK3.ClientSim.ClientSimPlayerHand>().Where(h => h.gameObject.scene.IsValid())
                .First(h => typeof(VRC.SDK3.ClientSim.ClientSimPlayerHand).GetField("handType", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(h).ToString().IndexOf("right", StringComparison.OrdinalIgnoreCase) >= 0);

        void LetGo(int id)
        {
            if (id != LocalId) { Release(id); return; }
            var ball = MainBall(LocalId);
            int releaseCount = (int)ball.GetProgramVariable("releaseCount");
            MasterHand().ForceDrop();
            Assert.AreEqual(releaseCount + 1, ball.GetProgramVariable("releaseCount"), "the master's release accepted once");
        }

        // A throw from the bare hand (ThrowAim reads the hand's swing toward the receiver); the
        // receiver's glove waits where the throw passes it (drag included) and meets the ball there.
        // A throw to P (who stands on no base) aims in player mode (fielding-system.md, "player
        // mode"): the thrower holds the glove hand's Grip in VR, so ThrowAim offers the players
        // wearing a glove instead of the bases.
        IEnumerator Relay(string label, int from, int to, Vector3 target, Action<double> received, Action released = null)
        {
            var start = PositionOf(from);
            Face(from, target);
            yield return BallInHand(from, $"{label}: player {from} takes the ball in the throwing hand");
            var aim = MainBall(from).GetProgramVariable("throwAim") as UdonBehaviour;
            bool playerMode = to == pitcher && aim != null;
            if (playerMode)
            {
                aim.SetProgramVariable("_vr", true);
                GripGloveHand(from, aim, true);
            }
            var direction = Flat(target - start).normalized;
            pose.Set(Player(from), HumanBodyBones.Head, start + Vector3.up * 1.6f, Quaternion.LookRotation(direction));
            var back = start + Vector3.up * 1.6f - direction * 0.6f;
            Hands(from, back);
            Hands(to, target);
            yield return AwaitSeconds(0.3);
            float swingStart = Time.time;
            while (Time.time - swingStart < 0.15f)
            {
                Hands(from, back + direction * (ThrowArmSpeed * (Time.time - swingStart)));
                Tick();
                yield return null;
            }
            LetGo(from);
            RecordRelease(0, from, direction);
            if (playerMode)
            {
                Assert.That((int)aim.GetProgramVariable("selectedTarget") >= (int)Call(aim, "TargetCount"),
                    $"{label}: player {from}'s throw aims at a player in player mode (target {aim.GetProgramVariable("selectedTarget")}, player mode {aim.GetProgramVariable("_playerMode")})");
                GripGloveHand(from, aim, false);
            }
            released?.Invoke();
            var body = MainBall(from).GetComponent<Rigidbody>();
            Vector3 p0 = body.position, v0 = body.velocity;
            // The launch may only be applied at the next physics step: ThrowAim's decided velocity.
            if (v0.sqrMagnitude < 0.01f && aim != null) v0 = (Vector3)aim.GetProgramVariable("releaseVelocity");
            var along = Flat(v0).sqrMagnitude > 0.01f ? Flat(v0).normalized : direction;
            float reach = Vector3.Dot(Flat(target - p0), along);
            // The throw's backspin lifts it (Magnus): ThrowAim's release spin with the Ball's coefficient.
            var spin = aim != null ? (Vector3)aim.GetProgramVariable("releaseSpin") : Vector3.zero;
            var (meet, _, seconds) = Fly(p0, v0, Drag, (q, _) => Vector3.Dot(Flat(q - p0), along) >= reach || q.y < home.y + 0.2f, 5f,
                spin, (float)MainBall(LocalId).GetProgramVariable("magnusCoefficient"));
            Hands(to, meet);
            Record($"{label}: player {to} waits for the throw", "-", $"glove at {meet}, {seconds:0.00} s after the release");
            var receiverBall = MainBall(to);
            var glove = In(gloveOf[to], to);
            var receiverBody = receiverBall.GetComponent<Rigidbody>();
            float magnus = (float)MainBall(LocalId).GetProgramVariable("magnusCoefficient");
            var trace = new List<string>();
            double time = 0;
            yield return Await($"{label}: player {to} catches the throw", () =>
            {
                // The glove stays where the throw passes (a throw moves about 3 m a frame here: a
                // glove following the ball is always behind it). While the throw is still far, the
                // receiver reads its flight as it comes, as a fielder does with a long lob.
                if (time == 0 && Equals(receiverBall.GetProgramVariable("flying"), true) && !receiverBody.isKinematic &&
                    Vector3.Distance(receiverBody.position, meet) > 6f && Flat(receiverBody.velocity).sqrMagnitude > 1f)
                {
                    var q0 = receiverBody.position;
                    var (seen, _, _) = Fly(q0, receiverBody.velocity, Drag, (q, _) => Vector3.Dot(Flat(q - meet), along) >= 0f || q.y < home.y + 0.2f, 5f,
                        receiverBody.angularVelocity, magnus);
                    meet = seen;
                    Hands(to, meet);
                }
                if (trace.Count < 30) trace.Add($"{Time.time:0.00}: ball {receiverBall.transform.position.ToString("F2")} flying {receiverBall.GetProgramVariable("flying")} " +
                    $"glove {glove.transform.position.ToString("F2")} catch {((glove.GetProgramVariable("catchTrigger") as Component) ? ((Component)glove.GetProgramVariable("catchTrigger")).transform.position.ToString("F2") : "?")} " +
                    $"left hand {Player(to).GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position.ToString("F2")} mount {glove.GetProgramVariable("_mountValid")} trigger {Call(glove, "CatchTriggerEnabled")} holds {Call(glove, "HoldsBall")}");
                if (time == 0 && HoldsOnOwnClient(to)) time = Networking.GetServerTimeInSeconds();
                return time > 0;
            }, () => $"receiver {PositionOf(to)}, ball {receiverBall.transform.position}, holders {Holders()}; trace {string.Join(" / ", trace)}", 10);
            yield return AgreeHolder($"{label}: player {to} catches the throw", to);
            Hands(to, PositionOf(to) + Vector3.up * 1.2f);
            Record($"{label}: player {to} holds the throw", "-", time.ToString("0.000"));
            received(time);
        }

        // The Grip of the hand that does not hold the ball (the left), as VRChat sends InputGrab on
        // the thrower's client.
        void GripGloveHand(int id, UdonBehaviour aim, bool down)
        {
            var args = new VRC.Udon.Common.UdonInputEventArgs(down, VRC.Udon.Common.HandType.LEFT);
            if (id == LocalId) aim.RunInputEvent(UdonManager.UDON_INPUT_GRAB, args);
            else NetSim.Instance.RunOnClient(PuppetOf(id), aim.gameObject, _ => aim.RunInputEvent(UdonManager.UDON_INPUT_GRAB, args));
            Assert.AreEqual(down, aim.GetProgramVariable("_playerMode"), $"player {id}'s ThrowAim player mode");
        }

        // The holder steps beside the runner and touches it with the ball; the fielder's client
        // detects the contact. The hands come away afterwards.
        IEnumerator TagRunner(string label, int tagger, int runner, Action<double> tagged)
        {
            var detector = TagDetector(tagger);
            int contacts = (int)Call(detector, "GetContactCount"), releases = (int)Call(detector, "GetReleaseCount");
            var side = Flat(PositionOf(tagger) - PositionOf(runner));
            var beside = PositionOf(runner) + (side.sqrMagnitude > 0.01f ? side.normalized : Vector3.right) * 0.6f;
            if (Flat(beside - PositionOf(tagger)).magnitude > 0.2f)
            {
                Go(tagger, beside, 5f);
                yield return Reach($"{label}: player {tagger} steps beside the runner", tagger);
            }
            double time = 0;
            yield return Await($"{label}: player {tagger} tags player {runner}", () =>
            {
                Hands(tagger, PositionOf(runner) + Vector3.up * 0.8f);
                if (time == 0 && (int)Call(detector, "GetContactCount") > contacts) time = Networking.GetServerTimeInSeconds();
                return time > 0;
            }, () => $"armed {Call(detector, "IsArmed")}, contacts {Call(detector, "GetContactCount")}, holder {Holder(tagger)}, runner {PositionOf(runner)}", 10);
            Hands(tagger, PositionOf(tagger) + Vector3.up * 3f);
            yield return Await($"{label}: player {tagger}'s tag released", () => (int)Call(detector, "GetReleaseCount") > releases, null, 5);
            Hands(tagger, PositionOf(tagger) + Vector3.up * 1.2f);
            tagged(time);
        }

        bool Touches(int id, int baseIndex) => ((int)Call(BaseTouch(id), "GetTouchMask") & (1 << baseIndex)) != 0;

        // Base b's bag (0 home ... 3 third), on the ground.
        Vector3 BagAt(int b) => bagGround[b];

        // A runner's legs from base to base (4 = home), touching each bag on the way.
        IEnumerator RunBases(string label, int id, int from, int to, float speed)
        {
            for (int b = from + 1; b <= to; b++)
            {
                int bag = b % 4;
                Go(id, BagAt(bag), speed, bagCenter[bag]);
                yield return Reach($"{label}: player {id} reaches base {bag}", id);
            }
        }

        // ---------------------------------------------------------------- plate appearances

        // A called pitch (no swing): C catches it. Calls, count and outs follow the rules; a walk
        // moves the forced runners.
        IEnumerator Take(string name, bool strike)
        {
            var w = OpenStep();
            double caught = 0;
            int balls = want[St.Balls], strikes = want[St.Strikes];
            yield return Deliver(name, strike, true, null, t => caught = t);
            var o = new StepOutcome();
            var moves = new List<(int player, int to)>();
            if (!strike && balls < 3) { o.calls = new[] { (CallBall, crossingTime, crossingTime) }; WantCount(balls + 1, strikes); }
            else if (!strike)
            {
                o.calls = new[] { (CallWalk, crossingTime, crossingTime) };
                int[] from = { want[St.Runners], want[St.Runners + 1], want[St.Runners + 2] };
                moves = WantWalk(batter);
                if (batter != LocalId) yield return LeaveBox(batter);
                foreach (var (player, to) in moves)
                {
                    int at = player == batter ? 0 : Array.IndexOf(from, player) + 1;
                    StartCoroutineRun(player, at, to);
                }
            }
            else if (strikes < 2) { o.calls = new[] { (CallStrike, crossingTime, crossingTime) }; WantCount(balls, strikes + 1); }
            else
            {
                o.calls = new[] { (CallStrikeThree, crossingTime, crossingTime), (CallOut, caught, caught) };
                o.strikeoutOut = true;
                o.effects = new[] { (EffectOut, batter) };
                WantOut();
            }
            if (moves.Count > 0) yield return Reach($"{name}: the runners reach their bases", moves.Select(m => m.player).ToArray());
            yield return CloseStep(name, w, o);
        }

        // The forced runners' one-base moves run together: each one's leg to its next bag.
        void StartCoroutineRun(int player, int from, int to)
        {
            int bag = to % 4;
            Go(player, BagAt(bag), RunSpeed, bagCenter[bag]);
        }

        // The pitch is hit: the batter's client applies the contact at once.
        IEnumerator Hit(string name, Vector3 batted)
        {
            yield return Deliver(name, true, false, batted, _ => { });
        }

        // Where a batted ball from the plate comes down to chest height at 'spot', for a launch angle.
        Vector3 FlyTo(Vector3 spot, float degrees)
        {
            var from = Plate.position + Vector3.up * 0.9f;
            var direction = Flat(spot - from);
            float distance = direction.magnitude, drag = Drag, low = 5f, high = 70f;
            for (int i = 0; i < 30; i++)
            {
                float mid = (low + high) * 0.5f;
                var (at, _, _) = Fly(from, Launch(direction, mid, degrees), drag, (q, v) => v.y < 0f && q.y <= home.y + CatchHeight, 20f);
                if (Flat(at - from).magnitude < distance) low = mid; else high = mid;
            }
            return Launch(direction, (low + high) * 0.5f, degrees);
        }

        Vector3 GrounderAt(Vector3 spot, float speed) => Flat(spot - Plate.position).normalized * speed + Vector3.down * 3f;

        // The FAIR of a ball nobody fields: its landing or its passing a base, whichever first.
        (int, double, double) FairCall() =>
            (CallFair, Min(groundTime, pastBaseTime), Math.Max(groundTime, pastBaseTime));

        IEnumerator AwaitFair(string name)
        {
            yield return Await($"{name}: the ball lands fair or passes a base", () => groundTime > 0 || pastBaseTime > 0,
                () => $"ground {groundTime:0.000}, past a base {pastBaseTime:0.000}, at {trackedBall.transform.position}", 20);
            yield return AwaitSeconds(0.5);
        }

        // ---------------------------------------------------------------- setting up

        IEnumerator SetUpMatch()
        {
            condition = Net.Agreement;
            yield return Connect(Net.Agreement);
            foreach (var name in new[] { "VVBC Away C", "VVBC Away SS", "VVBC Home P", "VVBC Home C", "VVBC Home 1B", "VVBC Home SS" })
                yield return AddPuppet(name);
            OfferBroadcastView();
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning, Settle(condition));
            a1 = LocalId; a2 = RemoteId;
            a3 = extraPuppets[0].Player.playerId; a4 = extraPuppets[1].Player.playerId;
            h1 = extraPuppets[2].Player.playerId; h2 = extraPuppets[3].Player.playerId;
            h3 = extraPuppets[4].Player.playerId; h4 = extraPuppets[5].Player.playerId;
            Record("roles", "-", $"umpire and Away 1B {a1}; Away P {a2}, C {a3}, SS {a4}; Home P {h1}, C {h2}, 1B {h3}, SS {h4}");

            ReadField();
            second = first + third - home;
            var zones = (UdonBehaviour[])BaseTouch(LocalId).GetProgramVariable("zones");
            bagCenter = Enumerable.Range(0, 4).Select(b => (Vector3)Call(zones[b], "GetBoxCenter")).ToArray();
            bagGround = bagCenter.Select(Ground).ToArray();
            Record("bags", "home, 1B, 2B, 3B", string.Join(", ", zones.Select((z, b) => $"{z.name} {bagCenter[b]}")));
            var plate = Plate;
            moundAt = Ground(Object("ManualPitchMound/MoundCenter").transform.position);
            catcherAt = Ground(plate.position - Flat(plate.forward).normalized * 1.3f);
            firstAt = bagGround[1] + Flat(bagGround[2] - bagGround[1]).normalized * 0.6f;
            var shortBetween = Vector3.Lerp(bagGround[2], bagGround[3], 0.45f);
            shortAt = Ground(shortBetween + Flat(shortBetween - home).normalized * 3f);
            centerAt = Ground(home + CenterField * 52f);
            Record("field", "-", $"mound {moundAt}, C {catcherAt}, 1B {firstAt}, SS {shortAt}, CF {centerAt}");

            displays = CountDisplays();
            runnerDisplays = BaseRunnerDisplays();
            boards = Scoreboards();
            Assert.AreEqual(2, displays.Length, "the screens' CountDisplays");
            Assert.AreEqual(2, runnerDisplays.Length, "the screens' BaseRunnerDisplays");
            Assert.AreEqual(2, boards.Length, "the InningScoreboards");
            Record("scoreboards", "back screen, backstop", string.Join(", ", boards.Select(b => b.transform.parent.name + "/" + b.name)));

            yield return SomeComeFromTheTutorial();

            // The roster, each on its own client's panel; the batting order is the registration order.
            var lineup = new[]
            {
                (a1, TeamAway, Role1B), (a2, TeamAway, RoleP), (a3, TeamAway, RoleC), (a4, TeamAway, RoleSS),
                (h1, TeamHome, RoleP), (h2, TeamHome, RoleC), (h3, TeamHome, Role1B), (h4, TeamHome, RoleSS),
            };
            foreach (var (id, team, role) in lineup)
            {
                yield return Register(id, team, role);
                teamOf[id] = team;
                roleOf[id] = role;
            }
            foreach (var team in new[] { TeamAway, TeamHome })
            {
                var order = lineup.Where(l => l.Item2 == team).Select(l => l.Item1).ToArray();
                for (int i = 0; i < order.Length; i++)
                {
                    int id = order[i], row = i + 1;
                    yield return Await($"player {id} bats {row} for team {team} on every client", () => Clients.All(c => Equals(Call(Roster(c), "GetPlayerAtOrder", team, row), id)),
                        () => string.Join(" | ", Clients.Select(c => $"{c}: {Call(Roster(c), "GetPlayerAtOrder", team, row)}")), Settle(condition));
                }
            }
            foreach (var id in lineup.Select(l => l.Item1))
            {
                yield return Await($"player {id} glove VM started", () =>
                {
                    var roots = Networking.GetPlayerObjects(Player(id));
                    return roots != null && roots.Any(g => g) && PlayerProgram(Player(id), "GloveBehaviour").TryGetProgramVariable("equipped", out _);
                });
                gloveOf[id] = PlayerProgram(Player(id), "GloveBehaviour");
            }
            foreach (var p in new[] { a2, h1 }) pitchesThrown[p] = 0;
            OwnThrowAims();
            FindMasterController();

            tagFeedback = Clients.ToDictionary(id => id, id => new List<double>());
            tagFeedbackSeen = Clients.ToDictionary(id => id, id => (int)Call(TagFeedback(id), "GetPlayedCount"));
            batterId = LocalId;
            StartObserving();
            Call(UmpireConsole(LocalId), "_OnPageShown");
            StartTracks();

            yield return Await("the master is the umpire", () => (bool)Call(Match(LocalId), "IsLocalUmpire"), null, Settle(condition));
            var w = OpenStep();
            Call(At("VVBCMainMenu/Menu/Logic/FieldModeMenu", "FieldModeMenuBehaviour"), "_SetMatch");
            yield return Await("MATCH: every client is in match mode", () => Clients.All(c => (bool)Call(Match(c), "IsMatchMode")), null, Settle(condition));
            want = StateOf(LocalId);
            wantLive = false;
            Assert.AreEqual(St.NotStarted, want[St.Phase], "the match has not started");
            yield return CloseStep("#0 MATCH", w, new StepOutcome());
        }

        // ---------------------------------------------------------------- the fields

        void HomeFields(bool withCatcher)
        {
            Place(h1, moundAt, home);
            Place(h3, firstAt, home, bagCenter[1]);
            Place(h4, shortAt, home);
            Place(h2, withCatcher ? catcherAt : Bench(TeamHome, 1), withCatcher ? moundAt : home);
            pitcher = h1;
            catcher = withCatcher ? h2 : 0;
        }

        void AwayFields(bool withCatcher)
        {
            Place(a2, moundAt, home);
            Place(a1, firstAt, home, bagCenter[1]);
            Place(a4, shortAt, home);
            Place(a3, withCatcher ? catcherAt : Bench(TeamAway, 1), withCatcher ? moundAt : home);
            pitcher = a2;
            catcher = withCatcher ? a3 : 0;
        }

        void ToBench(int team, params int[] ids)
        {
            for (int i = 0; i < ids.Length; i++) Place(ids[i], Bench(team, i + 2), home);
        }

        void CatcherIn(bool present)
        {
            int c = teamOf[pitcher] == TeamHome ? h2 : a3;
            Place(c, present ? catcherAt : Bench(teamOf[c], 1), present ? moundAt : home);
            catcher = present ? c : 0;
        }

        // ---------------------------------------------------------------- the game

        IEnumerator OfficialMatch()
        {
            using (pose = new ScenarioPose())
            {
                try
                {
                    yield return SetUpMatch();
                    yield return TopFirst();
                    yield return BottomFirst();
                    yield return TopSecond();
                    yield return BottomSecond();
                    yield return BottomNinth();
                }
                finally
                {
                    StopRunners();
                    displayTracks = null;
                }
            }
            Finish();
        }

        IEnumerator TopFirst()
        {
            HomeFields(true);
            ToBench(TeamAway, a2, a3, a4);
            yield return Up(a1);
            yield return ReturnByUmpire("#0 Ball to P (H1) before the first PLAY");
            double started = Networking.GetServerTimeInSeconds();
            yield return PlayBall("#0 PLAY: the match starts");
            yield return WatchLineups("#0", started);

            // #1 A1: ball, called strike (C returns each to P), a foul grounder outside the third-base line.
            yield return Take("#1 A1 pitch 1", false);
            yield return ReturnByThrow("#1 C returns the ball to P", h2);
            yield return Take("#1 A1 pitch 2", true);
            yield return ReturnByThrow("#1 C returns the ball to P", h2);
            var w = OpenStep();
            yield return Hit("#1 A1 pitch 3", OutsideLine(third, first, 4f) * 15f + Vector3.down * 3f);
            yield return Await("#1: the foul grounder crosses the line, then passes third base or stops",
                () => foulTime > 0 && (pastBaseTime > 0 || stopTime > 0), () => $"foul {foulTime:0.000}, past {pastBaseTime:0.000}, stop {stopTime:0.000}", 25);
            WantCount(1, 2);
            wantLive = false;
            yield return CloseStep("#1 A1 foul grounder (dead ball)", w, new StepOutcome { calls = new[] { (CallFoul, foulTime, Min(pastBaseTime, stopTime)) } });
            yield return ReturnByRecall("#1 P's Ball → Glove after the foul");
            yield return PlayBall("#1 PLAY after the foul");

            // #2 A1 walks: three more balls.
            for (int i = 4; i <= 6; i++)
            {
                yield return Take($"#2 A1 pitch {i}", false);
                yield return ReturnByThrow("#2 C returns the ball to P", h2);
            }

            // #3 A2: grounder to SS, who steps on second (A1 forced) and throws to first (A2 forced).
            yield return Up(a2);
            w = OpenStep();
            double fielded = 0, atSecond = 0, atFirst = 0;
            yield return Hit("#3 A2 pitch 1", GrounderAt(shortAt, 22f));
            yield return LeaveBox(a2);
            Go(a2, BagAt(1), 4.5f, bagCenter[1]);
            yield return Field("#3 SS fields the grounder", h4, false, t => fielded = t);
            Go(LocalId, BagAt(2), RunSpeed, bagCenter[2]);
            Go(h4, BagAt(2), FielderSpeed, bagCenter[2]);
            yield return Reach("#3 SS steps on second", h4);
            yield return Await("#3 SS's client touches second", () => Touches(h4, 2), null, 5);
            atSecond = Networking.GetServerTimeInSeconds();
            Assert.That(!Touches(LocalId, 2), "#3: A1 is not on second before SS");
            yield return Relay("#3 SS throws to first", h4, h3, Chest(h3), t => atFirst = t);
            Assert.That(!Touches(a2, 1), "#3: A2 is not on first before the throw");
            yield return Reach("#3 the runners arrive", LocalId, a2);
            WantOut();
            WantOut();
            WantBases(0, 0, 0);
            yield return CloseStep("#3 A2 double play", w, new StepOutcome
            {
                calls = new[] { (CallFair, fielded, fielded), (CallOut, atSecond, atSecond), (CallOut, atFirst, atFirst) },
                effects = new[] { (EffectOut, a1), (EffectOut, a2) },
                crowd = new[] { Either(CrowdCheerLarge) },
            });
            yield return ReturnByThrow("#3 1B returns the ball to P", h3);
            Go(a2, Bench(TeamAway, 2), RunSpeed);

            // #4 A3: foul fly caught by 1B: the third out, the change of sides.
            yield return Up(a3);
            w = OpenStep();
            double caught = 0;
            yield return Hit("#4 A3 pitch 1", FlyTo(home + OutsideFirstLine(14f) * 22f, 68f));
            yield return Field("#4 1B catches the foul fly", h3, true, t => caught = t);
            WantOut();
            yield return CloseStep("#4 A3 foul fly out, change of sides", w, new StepOutcome
            {
                calls = new[] { (CallOut, caught, caught) },
                effects = new[] { (EffectOut, a3) },
                crowd = new[] { Either(CrowdApplause, CrowdCheerLarge) },
            });
            yield return WatchBreak("#4", w.opened, w.wantBefore, h1);
        }

        IEnumerator BottomFirst()
        {
            StopRunners();
            AwayFields(false);
            ToBench(TeamHome, h2, h3, h4);
            yield return Up(h1);
            yield return ReturnByUmpire("#4 Ball to P (A2) after the change of sides");
            yield return PlayBall("#5 PLAY");

            // #5 H1: liner into the empty left field, on to second.
            var w = OpenStep();
            var left = (CenterField + Flat(third - home).normalized).normalized;
            yield return Hit("#5 H1 pitch 1", Launch(left, 32f, 14f));
            yield return LeaveBox(h1);
            yield return AwaitFair("#5");
            yield return RunBases("#5 H1", h1, 0, 2, RunSpeed);
            WantHit(TeamHome);
            WantBases(0, h1, 0);
            WantCount(0, 0);
            yield return CloseStep("#5 H1 liner to left, on second", w, new StepOutcome
            {
                calls = new[] { FairCall() },
                crowd = new[] { Either(CrowdCheerLarge) },
                crowdMay = new[] { CrowdCheerSmall },
            });
            yield return UmpireTime("#5 umpire TIME");
            yield return ReturnByUmpire("#5 Ball to P (A2)");
            // The umpire sees a misplay in it: the hit off, an error on.
            yield return CorrectStat(TeamHome, StatHits, -1, "#5 umpire H-1");
            yield return CorrectStat(TeamAway, StatErrors, 1, "#5 umpire E+1");
            yield return PlayBall("#5 PLAY");

            // #6 H2: grounder to SS, thrown to 1B (the master); H1 to third; the fielder's TIME.
            yield return Up(h2);
            w = OpenStep();
            double fielded = 0, atFirst = 0;
            yield return Hit("#6 H2 pitch 1", GrounderAt(shortAt, 22f));
            yield return LeaveBox(h2);
            Go(h2, BagAt(1), 4.5f, bagCenter[1]);
            Go(h1, BagAt(3), RunSpeed, bagCenter[3]);
            yield return Field("#6 SS fields the grounder", a4, false, t => fielded = t);
            yield return Relay("#6 SS throws to first", a4, LocalId, Chest(LocalId), t => atFirst = t);
            Assert.That(!Touches(h2, 1), "#6: H2 is not on first before the throw");
            yield return Reach("#6 the runners arrive", h1, h2);
            WantOut();
            WantBases(0, 0, h1);
            yield return CloseStep("#6 H2 out at first, H1 to third", w, new StepOutcome
            {
                calls = new[] { (CallFair, fielded, fielded), (CallOut, atFirst, atFirst) },
                crowd = new[] { Either(CrowdApplause) },
                effects = new[] { (EffectOut, h2) },
            });
            w = OpenStep();
            double dead = 0;
            Call(Match(LocalId), "_SubmitTime");
            yield return Await("#6 the fielder's TIME is accepted", () =>
            {
                if (dead == 0 && !Live(LocalId)) dead = Networking.GetServerTimeInSeconds();
                return Clients.All(c => !Live(c));
            }, () => $"live {string.Join("/", Clients.Select(c => Live(c)))}", Settle(condition));
            wantLive = false;
            yield return CloseStep("#6 the fielder's TIME (1B holds the ball, the runner on third)", w, new StepOutcome { calls = new[] { (CallTime, dead, dead) } });
            yield return ReturnByThrow("#6 1B returns the ball to P during TIME", LocalId);
            ToBench(TeamHome, h2);

            // #7 TIME: A4 moves from SS to CF.
            yield return ChangeRole("#7 A4 SS → CF", a4, TeamAway, RoleCF, centerAt);
            yield return PlayBall("#8 PLAY");
            yield return CheckSnapshotRole("#8", a4, TeamAway, RoleCF);

            // #8 H3: fly to CF; H1 tags up from third and scores.
            yield return Up(h3);
            w = OpenStep();
            double caught = 0;
            yield return Hit("#8 H3 pitch 1", FlyTo(centerAt, 35f));
            yield return LeaveBox(h3);
            Go(h3, BagAt(1), RunSpeed, bagCenter[1]);
            yield return Field("#8 CF catches the fly", a4, true, t => caught = t);
            Go(h1, BagAt(0), 7f, bagCenter[0]);
            yield return Reach("#8 H1 tags up and reaches home", h1);
            yield return Reach("#8 H3 reaches first", h3);
            WantOut();
            WantBases(0, 0, 0);
            WantRun(TeamHome);
            yield return CloseStep("#8 H3 fly out to CF, H1 tags up and scores", w, new StepOutcome
            {
                calls = new[] { (CallOut, caught, caught) },
                effects = new[] { (EffectOut, h3) },
                crowd = new[] { Either(CrowdApplause, CrowdCheerLarge) },
                expectedFailure = "tag-up adjudication is not implemented: the engine reviews a runner moving after a caught fly",
            });
            yield return ReturnByThrow("#8 CF returns the ball to P", a4);
            Go(h1, Bench(TeamHome, 2), RunSpeed);
            Go(h3, Bench(TeamHome, 3), RunSpeed);

            // #9 H4: called strikeout, C catches every pitch.
            CatcherIn(true);
            yield return Up(h4);
            double lastPitch = 0;
            int[] before = null;
            for (int i = 1; i <= 3; i++)
            {
                lastPitch = Networking.GetServerTimeInSeconds();
                before = want.ToArray();
                yield return Take($"#9 H4 pitch {i}", true);
                if (i < 3) yield return ReturnByThrow("#9 C returns the ball to P", a3);
            }
            yield return WatchBreak("#9", lastPitch, before, a4);
        }

        // A position change during TIME on the player's own roster panel, then the move there.
        IEnumerator ChangeRole(string name, int id, int team, int role, Vector3 at)
        {
            var w = OpenStep();
            int revision = (int)Call(Roster(LocalId), "GetRevision");
            var panel = RosterPanel(id);
            // Both teams are on the page: the button of the team's role (team * 10 + role).
            panel.SendCustomEvent("_Role" + (team * 10 + role));
            yield return Await($"{name}: every client has the new role", () => Clients.All(c =>
                Equals(Call(Roster(c), "GetRoleOfPlayer", id), role) && (int)Call(Roster(c), "GetRevision") > revision),
                () => string.Join(" | ", Clients.Select(c => $"{c}: role {Call(Roster(c), "GetRoleOfPlayer", id)} revision {Call(Roster(c), "GetRevision")}")), Settle(condition));
            yield return Await($"{name}: every client has the same roster revision", () => Clients.Select(c => (int)Call(Roster(c), "GetRevision")).Distinct().Count() == 1, null, Settle(condition));
            roleOf[id] = role;
            Place(id, at, home);
            yield return CloseStep(name, w, new StepOutcome());
        }

        // The live play's roster snapshot has the role on every client.
        IEnumerator CheckSnapshotRole(string name, int id, int team, int role)
        {
            int slot = team * RoleCount + role;
            var verdicts = Clients.Where(c => (int)Call(Match(c), "GetSnapshotRoleSlot", id) != slot)
                .Select(c => $"player {c} snapshot slot {Call(Match(c), "GetSnapshotRoleSlot", id)}").ToList();
            string line = $"{name}: player {id}'s role in the live play's snapshot, slot {slot} -> " + (verdicts.Count == 0 ? "ok" : "FAIL " + string.Join("; ", verdicts));
            result.steps.Add(line);
            if (verdicts.Count > 0) failures.Add(line);
            Save();
            yield break;
        }

        IEnumerator TopSecond()
        {
            StopRunners();
            HomeFields(false);
            ToBench(TeamAway, LocalId, a2, a3);
            yield return Up(a4);
            yield return ReturnByUmpire("#9 Ball to P (H1) after the change of sides");
            yield return PlayBall("#10 PLAY");

            // #10 A4: grounder through the right side into the empty right field; P's own recall.
            var w = OpenStep();
            var right = Quaternion.AngleAxis(Vector3.SignedAngle(Flat(first - home), CenterField, Vector3.up) * 0.35f, Vector3.up) * Flat(first - home).normalized;
            yield return Hit("#10 A4 pitch 1", right * 24f + Vector3.down * 3f);
            yield return LeaveBox(a4);
            Go(a4, BagAt(1), RunSpeed, bagCenter[1]);
            yield return Await("#10: the grounder passes the bases' distance", () => pastBaseTime > 0, () => $"at {trackedBall.transform.position}", 20);
            yield return Reach("#10 A4 reaches first", a4);
            WantHit(TeamAway);
            WantBases(a4, 0, 0);
            WantCount(0, 0);
            yield return CloseStep("#10 A4 single to right", w, new StepOutcome
            {
                calls = new[] { (CallFair, pastBaseTime, pastBaseTime) },
                crowd = new[] { Either(CrowdCheerSmall) },
            });
            yield return ReturnByRecall("#10 P's Ball → Glove while live");

            // #11 Pickoff: the runner gets back first; the tag on the bag only shows the contact.
            var lead2 = bagGround[1] + Flat(bagGround[2] - bagGround[1]).normalized * 2f;
            Go(a4, lead2, 3f);
            yield return Reach("#11 A4 leads off", a4);
            w = OpenStep();
            double tagged = 0;
            yield return Relay("#11 P throws to first", h1, h3, Chest(h3), _ => { }, () => Go(a4, BagAt(1), 7f, bagCenter[1]));
            yield return Reach("#11 A4 is back on first", a4);
            yield return Await("#11 A4's client touches first", () => Touches(a4, 1), null, 5);
            yield return TagRunner("#11", h3, a4, t => tagged = t);
            Assert.That(Touches(a4, 1), "#11: A4 stayed on first");
            // The first pickoff of the plate appearance plays nothing (crowd-audio.md D4); a tag on a runner
            // back on the bag is no ruling.
            yield return CloseStep("#11 pickoff, the runner back first", w, new StepOutcome { tags = new[] { tagged } });
            Place(h3, firstAt, home, bagCenter[1]);
            yield return ReturnByThrow("#11 1B returns the ball to P", h3);

            // #12 Pickoff: the runner caught off first.
            var lead3 = bagGround[1] + Flat(bagGround[2] - bagGround[1]).normalized * 3f;
            Go(a4, lead3, 3f, lead3);
            yield return Reach("#12 A4 leads off", a4);
            yield return Await("#12 A4's client is off first", () => !Touches(a4, 1), null, 5);
            w = OpenStep();
            yield return Relay("#12 P throws to first", h1, h3, Chest(h3), _ => { });
            yield return TagRunner("#12", h3, a4, t => tagged = t);
            WantOut();
            WantBases(0, 0, 0);
            yield return CloseStep("#12 pickoff, the runner tagged out", w, new StepOutcome
            {
                calls = new[] { (CallOut, tagged, tagged) },
                effects = new[] { (EffectOut, a4) },
                tags = new[] { tagged },
                // The second pickoff of the plate appearance boos; the tag out's surprise gives way to it.
                crowd = new[] { Either(CrowdBoo) },
                crowdMay = new[] { CrowdSurprise },
            });
            Go(a4, Bench(TeamAway, 4), RunSpeed);
            Place(h3, firstAt, home, bagCenter[1]);
            yield return ReturnByThrow("#12 1B returns the ball to P", h3);

            // #13 A1 (the master): called third strike not caught, first base empty: safe at first.
            CatcherIn(true);
            yield return Up(LocalId);
            for (int i = 1; i <= 2; i++)
            {
                yield return Take($"#13 A1 pitch {i}", true);
                yield return ReturnByThrow("#13 C returns the ball to P", h2);
            }
            yield return DroppedThirdStrike("#13 A1 pitch 3", LocalId, safe: true);
            yield return ReturnByThrow("#13 1B returns the ball to P", h3);

            // #14 A2: home run to center, A1 scores ahead of A2.
            CatcherIn(false);
            yield return Up(a2);
            w = OpenStep();
            exitTime = 0;
            watchEngine = true; watchedLive = false;
            yield return Hit("#14 A2 pitch 1", Launch(CenterField, HomeRunSpeed, 30f));
            yield return SoftAwait(FindExit, 15);
            if (exitTime == 0) { playFindings.Add("#14: no umpire engine recorded the ball leaving the field"); exitTime = Networking.GetServerTimeInSeconds(); }
            WantRun(TeamAway, 2);
            WantHit(TeamAway);
            WantBases(0, 0, 0);
            WantCount(0, 0);
            wantLive = false;
            yield return CloseStep("#14 A2 home run to center", w, new StepOutcome { homeRun = true, homeRunTime = exitTime, homeRunBatter = a2 });
            // Both round the bases: the broadcast follows A2 until he is home.
            yield return LeaveBox(a2);
            for (int b = 1; b <= 4; b++)
            {
                if (b < 4) Go(LocalId, BagAt((b + 1) % 4), RunSpeed, bagCenter[(b + 1) % 4]);
                Go(a2, BagAt(b % 4), TrotSpeed, bagCenter[b % 4]);
                yield return Reach($"#14 A2 trots to base {b % 4}", LocalId, a2);
                if (b == 3) ToBench(TeamAway, LocalId);
            }
            yield return WatchHomeRun("#14", w.opened, a2);
            ToBench(TeamAway, LocalId, a2);
            yield return ReturnByUmpire("#14 Ball to P (H1)");
            yield return PlayBall("#15 PLAY");

            // #15 A3: infield fly caught by 1B.
            yield return Up(a3);
            w = OpenStep();
            double caught = 0;
            var infield = bagGround[1] + Flat(home - bagGround[1]).normalized * 6f + Flat(bagGround[2] - bagGround[1]).normalized * 2f;
            yield return Hit("#15 A3 pitch 1", FlyTo(infield, 72f));
            yield return LeaveBox(a3);
            yield return Field("#15 1B catches the infield fly", h3, true, t => caught = t);
            WantOut();
            yield return CloseStep("#15 A3 infield fly out", w, new StepOutcome
            {
                calls = new[] { (CallOut, caught, caught) },
                effects = new[] { (EffectOut, a3) },
                crowd = new[] { Either(CrowdApplause, CrowdCheerLarge) },
                crowdMay = new[] { CrowdCheerLarge },
            });
            Place(a3, Bench(TeamAway, 3), home);
            Go(h3, firstAt, RunSpeed, bagCenter[1]);
            yield return Reach("#15 1B back at first", h3);
            yield return ReturnByThrow("#15 1B returns the ball to P", h3);

            // #16 A4: called third strike not caught with two outs: C throws to first, the third out.
            CatcherIn(true);
            yield return Up(a4);
            for (int i = 1; i <= 2; i++)
            {
                yield return Take($"#16 A4 pitch {i}", true);
                yield return ReturnByThrow("#16 C returns the ball to P", h2);
            }
            double thirdOut = Networking.GetServerTimeInSeconds();
            var before = want.ToArray();
            yield return DroppedThirdStrike("#16 A4 pitch 3", a4, safe: false);
            yield return WatchBreak("#16", thirdOut, before, h1);
        }

        // The third strike passes C (its glove stays away); the batter runs to first and C, having
        // picked the ball up, throws there: after the batter-runner's touch (safe) or before (out).
        IEnumerator DroppedThirdStrike(string name, int runner, bool safe)
        {
            var w = OpenStep();
            yield return Deliver(name, true, false, null, _ => { });
            double crossing = crossingTime;
            if (runner != LocalId) yield return LeaveBox(runner);
            Go(runner, BagAt(1), safe ? RunSpeed : 3.5f, bagCenter[1]);
            double picked = 0, received = 0, touched = 0;
            yield return Retrieve($"{name}: C picks up the ball", h2, t => picked = t);
            if (safe)
            {
                yield return Reach($"{name}: the batter-runner reaches first", runner);
                yield return Await($"{name}: the batter-runner's client touches first", () => Touches(runner, 1), null, 5);
                touched = Networking.GetServerTimeInSeconds();
            }
            yield return Relay($"{name}: C throws to first", h2, h3, Chest(h3), t => received = t);
            if (!safe) Assert.That(!Touches(runner, 1), $"{name}: the batter-runner is not on first before the throw");
            yield return Reach($"{name}: the batter-runner arrives", runner);
            var o = new StepOutcome();
            if (safe)
            {
                o.calls = new[] { (CallStrikeThree, crossing, crossing), (CallSafe, touched, received) };
                o.effects = new[] { (EffectSafe, runner) };
                WantCount(0, 0);
                WantBases(runner, want[St.Runners + 1], want[St.Runners + 2]);
            }
            else
            {
                o.calls = new[] { (CallStrikeThree, crossing, crossing), (CallOut, received, received) };
                o.effects = new[] { (EffectOut, runner) };
                WantOut();
            }
            yield return CloseStep(name + (safe ? ": uncaught third strike, safe at first" : ": uncaught third strike, out at first"), w, o);
        }

        IEnumerator BottomSecond()
        {
            StopRunners();
            AwayFields(true);
            ToBench(TeamHome, h2, h3, h4);
            yield return ChangeRole("#17 A4 CF → SS", a4, TeamAway, RoleSS, shortAt);
            yield return Up(h1);
            yield return ReturnByUmpire("#17 Ball to P (A2)");
            yield return PlayBall("#18 PLAY");
            yield return CheckSnapshotRole("#18", a4, TeamAway, RoleSS);

            // #18 H1-H4 walk; the fourth forces H1 home.
            var plates = new (int batter, string pitches)[] { (h1, "BBBB"), (h2, "BSBFBB"), (h3, "BBSBB"), (h4, "BBBB") };
            foreach (var (walker, pitches) in plates)
            {
                if (walker != h1) yield return Up(walker);
                for (int i = 0; i < pitches.Length; i++)
                {
                    string name = $"#18 H{Array.IndexOf(new[] { h1, h2, h3, h4 }, walker) + 1} pitch {i + 1}";
                    if (pitches[i] == 'F')
                    {
                        var w = OpenStep();
                        yield return Hit(name, OutsideLine(third, first, 4f) * 15f + Vector3.down * 3f);
                        yield return Await($"{name}: the foul grounder crosses the line, then passes third base or stops",
                            () => foulTime > 0 && (pastBaseTime > 0 || stopTime > 0), () => $"foul {foulTime:0.000}", 25);
                        WantCount(want[St.Balls], Math.Min(2, want[St.Strikes] + 1));
                        wantLive = false;
                        yield return CloseStep(name + " foul grounder (dead ball)", w, new StepOutcome { calls = new[] { (CallFoul, foulTime, Min(pastBaseTime, stopTime)) } });
                        yield return ReturnByRecall("#18 P's Ball → Glove after the foul");
                        yield return PlayBall("#18 PLAY after the foul");
                        continue;
                    }
                    yield return Take(name, pitches[i] == 'S');
                    yield return ReturnByThrow("#18 C returns the ball to P", a3);
                }
            }

            // #19 H1: comebacker to P, thrown home: H2 forced at home.
            ToBench(TeamHome, h1);
            yield return Up(h1);
            var w19 = OpenStep();
            double fielded = 0, atHome = 0;
            var comebacker = Flat(moundAt - Plate.position).normalized;
            yield return Hit("#19 H1 pitch 1", comebacker * 14f + Vector3.down * 2f);
            yield return LeaveBox(h1);
            Go(h1, BagAt(1), RunSpeed, bagCenter[1]);
            Go(h4, BagAt(2), RunSpeed, bagCenter[2]);
            Go(h3, BagAt(3), RunSpeed, bagCenter[3]);
            Go(h2, BagAt(0), 3f, bagCenter[0]);
            yield return Field("#19 P fields the comebacker", a2, false, t => fielded = t);
            Go(a3, BagAt(0), 4f, bagCenter[0]);
            yield return Reach("#19 C steps on home", a3);
            yield return Relay("#19 P throws home", a2, a3, Chest(a3), t => atHome = t);
            // P's release on the mound is taken as a pitch (pitcher mode, the finding above): the
            // throw comes late and H2 may be home first. Recorded, not a precondition.
            if (Touches(h2, 0)) playFindings.Add("#19: H2 was home before P's throw reached C");
            yield return Reach("#19 the runners arrive", h1, h2, h3, h4);
            WantOut();
            WantBases(h1, h4, h3);
            yield return CloseStep("#19 H1 comebacker, force out at home", w19, new StepOutcome
            {
                calls = new[] { (CallFair, fielded, fielded), (CallOut, atHome, atHome) },
                crowd = new[] { Either(CrowdApplause) },
                effects = new[] { (EffectOut, h2) },
                crowdMay = new[] { CrowdCheerSmall },
            });
            Place(a3, catcherAt, moundAt);
            yield return ReturnByThrow("#19 C returns the ball to P", a3);

            // #20 H2: called strikeout; the next batter H3 stands on third: a virtual runner there.
            ToBench(TeamHome, h2);
            yield return Up(h2);
            for (int i = 1; i <= 3; i++)
            {
                if (i == 3) WantBases(h1, h4, St.Virtual);
                yield return Take($"#20 H2 pitch {i}", true);
                yield return ReturnByThrow("#20 C returns the ball to P", a3);
            }

            // #21 H3 (from third, now virtual there): grounder to SS, out at first: the third out.
            yield return Up(h3);
            var w21 = OpenStep();
            double atFirst = 0;
            yield return Hit("#21 H3 pitch 1", GrounderAt(shortAt, 22f));
            yield return LeaveBox(h3);
            Go(h3, BagAt(1), 4.5f, bagCenter[1]);
            yield return Field("#21 SS fields the grounder", a4, false, t => fielded = t);
            yield return Relay("#21 SS throws to first", a4, LocalId, Chest(LocalId), t => atFirst = t);
            Assert.That(!Touches(h3, 1), "#21: H3 is not on first before the throw");
            yield return Reach("#21 H3 arrives", h3);
            WantOut();
            yield return CloseStep("#21 H3 out at first, the virtual runner left on third", w21, new StepOutcome
            {
                calls = new[] { (CallFair, fielded, fielded), (CallOut, atFirst, atFirst) },
                crowd = new[] { Either(CrowdApplause) },
                effects = new[] { (EffectOut, h3) },
            });
            yield return WatchBreak("#21", w21.opened, w21.wantBefore, LocalId);

            // #22 The umpire moves the game to the bottom of the ninth.
            var w22 = OpenStep();
            WantHalf(9, St.Bottom);
            yield return Press("#22 the umpire selects the bottom of the ninth", ActSelectCell, TeamHome * ConsoleInnings + 8,
                () => Clients.All(c => StateOf(c)[St.Inning] == 9 && StateOf(c)[St.Half] == St.Bottom));
            yield return CloseStep("#22 umpire correction to the bottom of the ninth", w22, new StepOutcome());
        }

        IEnumerator BottomNinth()
        {
            StopRunners();
            AwayFields(false);
            ToBench(TeamHome, h1, h2, h3);
            yield return Up(h4);
            yield return ReturnByUmpire("#22 Ball to P (A2)");
            yield return PlayBall("#23 PLAY");

            // #23 H4: into the empty right-center gap, on to second.
            var w = OpenStep();
            var gap = (CenterField + Flat(first - home).normalized).normalized;
            yield return Hit("#23 H4 pitch 1", Launch(gap, 34f, 16f));
            yield return LeaveBox(h4);
            yield return AwaitFair("#23");
            yield return RunBases("#23 H4", h4, 0, 2, RunSpeed);
            WantHit(TeamHome);
            WantBases(0, h4, 0);
            WantCount(0, 0);
            yield return CloseStep("#23 H4 double to right-center", w, new StepOutcome
            {
                calls = new[] { FairCall() },
                crowd = new[] { Either(CrowdCheerLarge) },
                crowdMay = new[] { CrowdCheerSmall },
            });
            yield return UmpireTime("#23 umpire TIME");
            yield return ReturnByUmpire("#23 Ball to P (A2)");
            yield return PlayBall("#23 PLAY");

            // #24 H1: single into the empty left field; H4 scores: the walk-off.
            yield return Up(h1);
            w = OpenStep();
            var left = (CenterField + Flat(third - home).normalized).normalized;
            yield return Hit("#24 H1 pitch 1", Launch(left, 30f, 10f));
            yield return LeaveBox(h1);
            Go(h1, BagAt(1), RunSpeed, bagCenter[1]);
            yield return AwaitFair("#24");
            yield return RunBases("#24 H4", h4, 2, 4, 7f);
            yield return Reach("#24 H1 reaches first", h1);
            WantHit(TeamHome);
            WantRun(TeamHome);
            WantBases(h1, 0, 0);
            WantCount(0, 0);
            yield return CloseStep("#24 H1 single to left, H4 scores: walk-off", w, new StepOutcome
            {
                calls = new[] { FairCall() },
                crowd = new[] { Either(CrowdCheerSmall) },
            });

            // The walk-off ends the game at the play's commit (match-state.md, "End of the game");
            // unlike the third out no dead ball comes by itself: the umpire's TIME commits it.
            result.steps.Add("#24 (info) the walk-off run leaves the play live until the umpire's TIME (no automatic dead ball as after a third out)");
            want[St.Phase] = St.Ended;
            want[St.Result] = St.HomeWin;
            WantBases(0, 0, 0); // GameFlowRules.EndGame clears the bases with the count
            double ended = Networking.GetServerTimeInSeconds();
            yield return UmpireTime("#24 umpire TIME: the walk-off ends the game", gameEnd: true);
            yield return WatchFinal("#24", ended);

            // After the game: the automatic gloves are released on every player's own client.
            var released = teamOf.Keys.Where(p => Equals(Call(In(gloveOf[p], p), "IsAutomaticEquipment"), true)).ToArray();
            string line = "#24 the automatic gloves are released after the game -> " + (released.Length == 0 ? "ok" : $"FAIL still automatic for {string.Join(", ", released)}");
            result.steps.Add(line);
            if (released.Length > 0) failures.Add(line);

            // Open question (info only): can the umpire still correct the hits after the game?
            int hits = StateOf(LocalId)[St.Hits + TeamHome];
            Call(UmpireConsole(LocalId), "Press", ActStatPlus, TeamHome * 3 + StatHits);
            yield return AwaitSeconds(3.0);
            result.steps.Add($"#24 (info) H+1 after the game: Home hits {hits} -> {StateOf(LocalId)[St.Hits + TeamHome]}, " +
                $"rejection {Call(UmpireConsole(LocalId), "GetLastRejection")} ({Call(UmpireConsole(LocalId), "LastRejectionText")})");
            Save();
        }
    }
}
