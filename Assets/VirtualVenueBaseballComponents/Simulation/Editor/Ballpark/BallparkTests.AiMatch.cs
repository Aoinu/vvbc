using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // F8: a match played by players and AI fielders together (ai-fielders.md, Phase 2), with the
    // AI fielders' default duty (IF EMPTY: every position of the defense nobody registered at).
    // Six players: Away has P (the remote player), LF and 1B (the master, who is also the umpire),
    // Home has P, SS and CF; everything else in the field is an AI actor of the team on defense.
    // Operation, movement and the per-step checks are F5's (BallparkTests.Match.cs); on top of
    // them every client's confirmed holders are followed in order, and the plan rows it saw.
    //
    // Top 1 (Home fields: AI C, 1B, 2B, 3B, LF, RF)
    //  #1 A-P strikes out: the AI catcher catches every pitch and throws it back to the P.
    //  #2 A-LF grounds to the AI third baseman, who throws to the AI first baseman: out; the ball
    //     comes back to the P.
    //  #3 A-1B grounds to the player at short, who throws to the AI first baseman: the third out.
    // Bottom 1 (Away fields: AI C, 2B, 3B, SS, CF, RF)
    //  #4 H-P grounds to the AI shortstop, whose throw the player at first lets go by: the AI
    //     backing first up fetches it, the runner is safe, the ball comes back to the P.
    //  #5 H-SS grounds to the AI second baseman: to the AI shortstop on second, on to the player
    //     at first: a double play.
    //  #6 H-CF walks.
    //  #7 H-P hits deep to left-centre; the runner from first goes for third once the AI
    //     outfielder has the ball, which comes in to the AI third baseman on the bag, who tags
    //     the runner: the third out.
    // Top 2 (Home fields)
    //  #8 A-P singles deep to right: the AI right fielder's ball comes back through the AI relay
    //     man (the second baseman) to the P, an AI outfielder backing the ball up.
    //  #9 The runner is caught off first on a pitch: the AI catcher throws to the player covering
    //     second, who throws to the AI first baseman, who runs the runner down and tags them.
    //  #10 A-LF singles deep to right as #8.
    //  #11 A-1B flies out to the AI right fielder; the runner, off first at the catch, is put
    //     out at first before they are back (through the relay man): the third out.
    public partial class BallparkTests
    {
        [Category("AiMatch"), ScenarioSeconds(3000)] public IEnumerator F8_S1_AiMatch_PlayersAndAiFieldersPlayTogether() => AiMatch();

        const int Role3B = 4, RoleLF = 6, RoleRF = 8;
        const int AiKindBackup = 8, AiKindRelay = 9, AiKindChase = 10;

        static int AiId(int team, int role) => AiActorBase + team * 10 + role;
        static int AiRowSlot(int packed) => (packed & 63) - 1;

        Vector3[] aiStations;
        Vector3 leftAt;
        // Per client since AiWatch: the confirmed holders in order (the first entry is the holder
        // at the watch), and the plan rows seen as role * 16 + kind.
        Dictionary<int, List<(int holder, double time)>> aiHeld;
        Dictionary<int, HashSet<int>> aiKinds;
        // The host's tags (the director's own count) and when the master saw each.
        int aiTagsSeen;
        readonly List<double> aiTagTimes = new List<double>();

        void AiWatch()
        {
            double now = Networking.GetServerTimeInSeconds();
            aiHeld = Clients.ToDictionary(id => id, id => new List<(int, double)> { (Holder(id), now) });
            aiKinds = Clients.ToDictionary(id => id, id => new HashSet<int>());
            aiTagsSeen = (int)AiDirector(LocalId).GetProgramVariable("tags");
            aiTagTimes.Clear();
            aiCursor = Clients.ToDictionary(id => id, id => 1);
        }
        // Where AwaitHeld goes on looking, per client: after the hold it found last (a hold that is
        // already over when the scenario gets to await it still counts).
        Dictionary<int, int> aiCursor;

        // Every frame (TickMatch).
        void SampleAiMatch()
        {
            if (aiHeld == null) return;
            double now = Networking.GetServerTimeInSeconds();
            foreach (var id in Clients)
            {
                if (!aiHeld.TryGetValue(id, out var seen)) continue;
                int holder = Holder(id);
                if (seen[seen.Count - 1].holder != holder)
                {
                    seen.Add((holder, now));
                    if (id == LocalId) Record("the master sees the ball's holder", "-", $"{holder} at {now:0.000}, ball {MainBall(id).transform.position}, plan {AiPlan(id)}");
                }
                var director = AiDirector(id);
                for (int r = 0; r < AiRows; r++)
                {
                    int packed = (int)Call(director, "GetRow", r);
                    if (packed != 0) aiKinds[id].Add((r + 1) * 16 + AiRowKind(packed));
                }
            }
            int tags = (int)AiDirector(LocalId).GetProgramVariable("tags");
            for (; aiTagsSeen < tags; aiTagsSeen++) aiTagTimes.Add(now);
            string plan = AiPlan(LocalId);
            if (plan != aiPlanSeen)
            {
                aiPlanSeen = plan;
                Record("the host's plan", "-", $"{plan} at {now:0.000}");
            }
        }
        string aiPlanSeen;

        int[] HeldSeen(int id) => aiHeld[id].Skip(1).Where(e => e.holder != 0).Select(e => e.holder).ToArray();

        // The next hold by somebody the expectation accepts, seen by every client: who, and when
        // the master saw it.
        int heldBy;
        double heldAt;

        IEnumerator AwaitHeld(string label, Func<int, bool> who, double timeoutSeconds = 20)
        {
            var from = aiCursor;
            heldBy = 0;
            heldAt = 0;
            yield return Await(label, () =>
            {
                if (heldBy == 0)
                {
                    var hit = aiHeld[LocalId].Skip(from[LocalId]).Where(e => e.holder != 0 && who(e.holder)).ToArray();
                    if (hit.Length == 0) return false;
                    heldBy = hit[0].holder;
                    heldAt = hit[0].time;
                }
                return Clients.All(id => aiHeld[id].Skip(from[id]).Any(e => e.holder == heldBy));
            }, () => $"holders {string.Join(" | ", Clients.Select(id => id + ": " + string.Join(",", aiHeld[id].Select(e => e.holder))))}; plan {AiPlan(LocalId)}; ball {MainBall(LocalId).transform.position}", timeoutSeconds);
            aiCursor = Clients.ToDictionary(id => id, id => aiHeld[id].FindIndex(from[id], e => e.holder == heldBy) + 1);
            Record(label, "-", $"{heldBy} at {heldAt:0.000}");
        }

        bool IsAiFielder(int id) => IsAiActorId(id) && id / 10 == AiId(Defense, 0) / 10;

        // Every client saw the ball go through these hands, in this order, since AiWatch.
        void ExpectHolders(string name, string expected, params Func<int, bool>[] hands)
        {
            foreach (var id in Clients)
            {
                var held = HeldSeen(id);
                bool ok = held.Length == hands.Length && Enumerable.Range(0, held.Length).All(i => hands[i](held[i]));
                Record($"{name}: player {id} saw the ball held by", expected, string.Join(",", held));
                if (!ok) playFindings.Add($"{name}: player {id} saw the ball held by {string.Join(",", held)}, expected {expected}");
            }
        }

        // Every client saw the ball start with `first`, pass only through AI fielders and come to
        // `last` (what follows it, the return to the P, is not looked at).
        void ExpectChain(string name, string expected, Func<int, bool> first, Func<int, bool> last, params int[] through)
        {
            foreach (var id in Clients)
            {
                var all = HeldSeen(id);
                // An AI that had the ball for a moment before the player who fielded it (both got
                // to it at once and the player's catch stood) is recorded, not failed.
                int start = Math.Max(0, Array.FindIndex(all, h => first(h)));
                if (start > 0 && all.Take(start).All(IsAiFielder))
                    Record($"{name}: player {id} saw an AI with the ball before the fielder (a contested catch)", "-", string.Join(",", all.Take(start)));
                else start = 0;
                var held = all.Skip(start).ToArray();
                int end = held.Length >= 2 ? Array.FindIndex(held, 1, h => last(h)) : -1;
                bool ok = held.Length >= 2 && first(held[0]) && end >= 1 && held.Skip(1).Take(end - 1).All(IsAiFielder)
                    && through.All(t => held.Skip(1).Take(end - 1).Contains(t));
                Record($"{name}: player {id} saw the ball held by", expected, string.Join(",", all));
                if (!ok) playFindings.Add($"{name}: player {id} saw the ball held by {string.Join(",", held)}, expected {expected}");
            }
        }

        // Every client saw the AI of a role (or of any of them) with a row of the kind.
        void ExpectKind(string name, string what, int kind, params int[] roles)
        {
            foreach (var id in Clients)
            {
                var seen = roles.Where(role => aiKinds[id].Contains(role * 16 + kind)).ToArray();
                Record($"{name}: player {id} saw {what}", "role " + string.Join(" or ", roles), seen.Length == 0 ? "none" : string.Join(",", seen));
                if (seen.Length == 0) playFindings.Add($"{name}: player {id} never saw {what} (rows seen {string.Join(",", aiKinds[id].OrderBy(x => x).Select(x => x / 16 + ":" + x % 16))})");
            }
        }

        // The AI actors of the team on defense, on every client: exactly these roles have a row.
        IEnumerator AiLineup(string name, int team, params int[] roles)
        {
            Func<int, string> lineup = id => string.Join(",", Enumerable.Range(0, AiRows).Select(r => AiRowSlot((int)Call(AiDirector(id), "GetRow", r))));
            string expected = string.Join(",", Enumerable.Range(1, AiRows).Select(role => roles.Contains(role) ? team * 10 + role : -1));
            yield return SoftAwait(() => Clients.All(id => lineup(id) == expected), Settle(condition));
            foreach (var id in Clients)
            {
                Record($"{name}: player {id}'s AI fielders (slots by role, C to RF)", expected, lineup(id));
                if (lineup(id) != expected) failures.Add($"{name}: player {id} has the AI fielders {lineup(id)}, expected {expected}");
            }
            var bodies = (Component[])aiDirector.GetProgramVariable("bodies");
            foreach (int role in roles)
            {
                var body = bodies[team * 10 + role];
                bool shown = body && body.gameObject.activeInHierarchy;
                float off = shown ? Flat(body.transform.position - aiStations[role]).magnitude : -1f;
                Record($"{name}: the body of AI role {role}", "shown", shown ? $"shown, {off:0.0} m from its station" : "hidden");
                if (!shown) failures.Add($"{name}: the body of AI role {role} of team {team} is not shown on the master");
            }
        }

        // A player takes a ball coming through the air (an AI's throw): the glove waits where the
        // flight passes the player, read again from the player's own copy as it comes.
        IEnumerator Receive(string label, int to, Action<double> received, double timeoutSeconds = 15)
        {
            var ball = MainBall(to);
            var body = ball.GetComponent<Rigidbody>();
            float magnus = (float)MainBall(LocalId).GetProgramVariable("magnusCoefficient");
            float drag = Drag;
            double time = 0;
            string glove = "not moved";
            yield return Await(label, () =>
            {
                if (time == 0 && Equals(ball.GetProgramVariable("flying"), true) && !body.isKinematic && Flat(body.velocity).sqrMagnitude > 1f)
                {
                    var me = PositionOf(to);
                    Vector3 p0 = body.position, along = Flat(body.velocity).normalized;
                    float reach = Vector3.Dot(Flat(me - p0), along);
                    if (reach > 0f)
                    {
                        var (meet, _, _) = Fly(p0, body.velocity, drag, (q, _) => Vector3.Dot(Flat(q - p0), along) >= reach || q.y < home.y + 0.2f, 5f, body.angularVelocity, magnus);
                        if (Flat(meet - me).magnitude < 2.5f)
                        {
                            Hands(to, meet);
                            glove = meet.ToString("F2");
                        }
                    }
                }
                if (time == 0 && HoldsOnOwnClient(to)) time = Networking.GetServerTimeInSeconds();
                return time > 0;
            }, () => $"receiver {PositionOf(to)}, glove {glove}, ball {ball.transform.position} v {body.velocity} flying {ball.GetProgramVariable("flying")}, holders {Holders()}, plan {AiPlan(LocalId)}", timeoutSeconds);
            yield return AgreeHolder(label, to);
            Hands(to, PositionOf(to) + Vector3.up * 1.2f);
            Record($"{label} at", "-", time.ToString("0.000"));
            received(time);
        }

        // A player's throw from the bare hand at a base (Relay's throwing half): nobody of the
        // scenario's players receives it.
        IEnumerator HumanThrow(string label, int from, Vector3 target)
        {
            var start = PositionOf(from);
            Face(from, target);
            yield return BallInHand(from, $"{label}: player {from} takes the ball in the throwing hand");
            var direction = Flat(target - start).normalized;
            pose.Set(Player(from), HumanBodyBones.Head, start + Vector3.up * 1.6f, Quaternion.LookRotation(direction));
            var back = start + Vector3.up * 1.6f - direction * 0.6f;
            Hands(from, back);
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
            Hands(from, PositionOf(from) + Vector3.up * 1.2f);
        }

        // A called pitch with an AI catcher: it catches the pitch and, once no runner moves,
        // throws the ball back to the P, who takes it. Calls and count as Take.
        IEnumerator AiTake(string name, bool strike)
        {
            var w = OpenStep();
            int balls = want[St.Balls], strikes = want[St.Strikes];
            int aiCatcher = AiId(Defense, RoleC);
            AiWatch();
            yield return Deliver(name, strike, false, null, _ => { });
            yield return AwaitHeld($"{name}: the AI catcher catches the pitch", h => h == aiCatcher, 8);
            double caught = heldAt;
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
                o.calls = new[] { (CallStrikeThree, crossingTime, crossingTime), (CallOut, caught - 0.3, caught) };
                o.strikeoutOut = true;
                o.effects = new[] { (EffectOut, batter) };
                WantOut();
            }
            // The return comes playReturnSeconds after the catch, also while a walked batter is
            // still on the way to first: the P takes it first (its hands rest 1.2 m up after the
            // pitch, below the return throw's 1.6 m, so an unwatched return goes by).
            yield return Receive($"{name}: P takes the AI catcher's return", pitcher, _ => { });
            if (moves.Count > 0) yield return Reach($"{name}: the runners reach their bases", moves.Select(m => m.player).ToArray());
            ExpectHolders(name, "the AI catcher, then P", h => h == aiCatcher, h => h == pitcher);
            // The AI catcher neither steps onto the plate nor runs after a leading runner (#27, #33).
            float catcherOff = Flat(AiFeet(Defense, RoleC) - home).magnitude;
            Record($"{name}: the AI catcher after the pitch", "between 1.5 m and 4 m from the plate", $"{catcherOff:0.00} m");
            if (catcherOff < 1.5f || catcherOff > 4f) playFindings.Add($"{name}: the AI catcher is {catcherOff:0.00} m from the plate after a taken pitch");
            yield return CloseStep(name, w, o);
        }

        // ---------------------------------------------------------------- setting up

        IEnumerator SetUpAiMatch()
        {
            aiFielders = true;
            condition = Net.Agreement;
            yield return Connect(Net.Agreement);
            foreach (var name in new[] { "VVBC Away LF", "VVBC Home P", "VVBC Home SS", "VVBC Home CF" })
                yield return AddPuppet(name);
            OfferBroadcastView();
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning, Settle(condition));
            a1 = LocalId; a2 = RemoteId;
            a3 = extraPuppets[0].Player.playerId;
            h1 = extraPuppets[1].Player.playerId; h2 = extraPuppets[2].Player.playerId; h3 = extraPuppets[3].Player.playerId;
            Record("roles", "-", $"umpire and Away 1B {a1}; Away P {a2}, LF {a3}; Home P {h1}, SS {h2}, CF {h3}; the other fielders are AI");

            ReadField();
            second = first + third - home;
            var zones = (UdonBehaviour[])BaseTouch(LocalId).GetProgramVariable("zones");
            bagCenter = Enumerable.Range(0, 4).Select(b => (Vector3)Call(zones[b], "GetBoxCenter")).ToArray();
            bagGround = bagCenter.Select(Ground).ToArray();
            var plate = Plate;
            moundAt = Ground(Object("ManualPitchMound/MoundCenter").transform.position);
            catcherAt = Ground(plate.position - Flat(plate.forward).normalized * 1.3f);
            firstAt = bagGround[1] + Flat(bagGround[2] - bagGround[1]).normalized * 0.6f;
            centerAt = Ground(home + CenterField * 52f);
            leftAt = Ground(home + (CenterField * 0.5f + Flat(third - home).normalized).normalized * 62f);
            aiDirector = SceneProgram("AiDirectorBehaviour");
            // The director's own stations (the catcher's is derived from the plate).
            aiStations = Enumerable.Range(0, ((Transform[])aiDirector.GetProgramVariable("stations")).Length).Select(r => Ground((Vector3)Call(aiDirector, "GetStation", r))).ToArray();
            var shortBetween = Vector3.Lerp(bagGround[2], bagGround[3], 0.45f);
            shortAt = Ground(shortBetween + Flat(shortBetween - home).normalized * 3f);
            Record("field", "-", $"mound {moundAt}, 1B {firstAt}, SS {shortAt}, LF {leftAt}, CF {centerAt}; AI stations 3B {aiStations[Role3B]}, 2B {aiStations[Role2B]}, RF {aiStations[RoleRF]}");
            Assert.That((bool)Call(AiDirector(LocalId), "IsHost") && Clients.Count(id => (bool)Call(AiDirector(id), "IsHost")) == 1, "the master is the director's only host");

            displays = CountDisplays();
            runnerDisplays = BaseRunnerDisplays();
            boards = Scoreboards();

            // The batting order is the registration order: Away P, LF, 1B; Home P, SS, CF.
            var lineup = new[]
            {
                (a2, TeamAway, RoleP), (a3, TeamAway, RoleLF), (a1, TeamAway, Role1B),
                (h1, TeamHome, RoleP), (h2, TeamHome, RoleSS), (h3, TeamHome, RoleCF),
            };
            foreach (var (id, team, role) in lineup)
            {
                yield return Register(id, team, role);
                teamOf[id] = team;
                roleOf[id] = role;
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
            AiWatch();

            yield return Await("the master is the umpire", () => (bool)Call(Match(LocalId), "IsLocalUmpire"), null, Settle(condition));
            var w = OpenStep();
            Call(At("VVBCMainMenu/Menu/Logic/FieldModeMenu", "FieldModeMenuBehaviour"), "_SetMatch");
            yield return Await("MATCH: every client is in match mode", () => Clients.All(c => (bool)Call(Match(c), "IsMatchMode")), null, Settle(condition));
            want = StateOf(LocalId);
            wantLive = false;
            Assert.AreEqual(St.NotStarted, want[St.Phase], "the match has not started");
            yield return CloseStep("#0 MATCH", w, new StepOutcome());
        }

        void HomeDefends()
        {
            Place(h1, moundAt, home);
            Place(h2, shortAt, home);
            Place(h3, centerAt, home);
            pitcher = h1;
            catcher = 0;
        }

        void AwayDefends()
        {
            Place(a2, moundAt, home);
            Place(a1, firstAt, home, bagCenter[1]);
            Place(a3, leftAt, home);
            pitcher = a2;
            catcher = 0;
        }

        // ---------------------------------------------------------------- the game

        IEnumerator AiMatch()
        {
            using (pose = new ScenarioPose())
            {
                try
                {
                    yield return SetUpAiMatch();
                    yield return AiTopFirst();
                    yield return AiBottomFirst();
                    yield return AiTopSecond();
                    yield return AiMatchEnd();
                }
                finally
                {
                    StopRunners();
                    displayTracks = null;
                    aiHeld = null;
                }
            }
            Finish();
        }

        // FAIR for a ball an infielder fields: at the fielding, or as the ball passes a base before it.
        (int, double, double) FieldedFair(double fielded)
        {
            double at = pastBaseTime > 0 && pastBaseTime < fielded ? pastBaseTime : fielded;
            return (CallFair, at - 0.3, at);
        }

        IEnumerator AiTopFirst()
        {
            HomeDefends();
            ToBench(TeamAway, a3, a1);
            yield return Up(a2);
            yield return ReturnByUmpire("#0 Ball to P (Home) before the first PLAY");
            double started = Networking.GetServerTimeInSeconds();
            yield return PlayBall("#0 PLAY: the match starts");
            yield return WatchLineups("#0", started);
            yield return AiLineup("#0 Home fields", TeamHome, RoleC, Role1B, Role2B, Role3B, RoleLF, RoleRF);
            int ai1B = AiId(TeamHome, Role1B), aiC = AiId(TeamHome, RoleC);

            // #1 A-P strikes out looking.
            for (int i = 1; i <= 3; i++) yield return AiTake($"#1 A-P pitch {i}", true);

            // #2 A-LF: grounder to the AI third baseman, thrown to the AI first baseman.
            yield return Up(a3);
            var w = OpenStep();
            AiWatch();
            yield return Hit("#2 A-LF pitch 1", GrounderAt(aiStations[Role3B], 22f));
            yield return LeaveBox(a3);
            Go(a3, BagAt(1), 3.5f, bagCenter[1]);
            yield return AwaitHeld("#2 an AI fielder fields the grounder", h => IsAiFielder(h) && h != aiC && h != ai1B, 15);
            double fielded = heldAt;
            int fielder = heldBy;
            yield return AwaitHeld("#2 the AI first baseman holds the throw", h => h == ai1B, 15);
            double atFirst = heldAt;
            Assert.That(!Touches(a3, 1), "#2: the batter-runner is not on first before the throw");
            var onBag = AiFeet(TeamHome, Role1B);
            Record("#2 the AI first baseman's feet from the bag", "within 0.5 m", Flat(onBag - bagGround[1]).magnitude.ToString("0.00"));
            yield return Reach("#2 the batter-runner arrives", a3);
            double returned = 0;
            yield return Receive("#2 P takes the AI first baseman's return", pitcher, t => returned = t);
            Record("#2 the return to P after the out", "2 s or more after the play is over", $"{returned - atFirst:0.00} s");
            if (returned - atFirst < 1.9) playFindings.Add($"#2: the ball came back to P {returned - atFirst:0.00} s after the out at first (2 s wanted)");
            ExpectHolders("#2", "an AI infielder, the AI first baseman, P", h => h == fielder, h => h == ai1B, h => h == pitcher);
            WantOut();
            yield return CloseStep("#2 A-LF out at first, AI to AI", w, new StepOutcome
            {
                calls = new[] { FieldedFair(fielded), (CallOut, atFirst - 0.3, atFirst) },
                crowd = new[] { Either(CrowdApplause) },
                effects = new[] { (EffectOut, a3) },
            });
            Go(a3, Bench(TeamAway, 2), RunSpeed);

            // #3 A-1B (the master): grounder to the player at short, who throws to the AI first baseman.
            yield return Up(a1);
            w = OpenStep();
            AiWatch();
            yield return Hit("#3 A-1B pitch 1", GrounderAt(shortAt, 22f));
            yield return Field("#3 SS fields the grounder", h2, false, t => fielded = t);
            Go(LocalId, BagAt(1), RunSpeed, bagCenter[1]);
            yield return HumanThrow("#3 SS throws to first", h2, bagCenter[1] + Vector3.up * 1.2f);
            yield return AwaitHeld("#3 the AI first baseman holds the player's throw", h => h == ai1B, 15);
            atFirst = heldAt;
            Assert.That(!Touches(LocalId, 1), "#3: the batter-runner is not on first before the throw");
            yield return Reach("#3 the batter-runner arrives", LocalId);
            ExpectChain("#3", "SS, the AI first baseman", h => h == h2, h => h == ai1B);
            WantOut();
            yield return CloseStep("#3 A-1B out at first, player to AI: change of sides", w, new StepOutcome
            {
                calls = new[] { FieldedFair(fielded), (CallOut, atFirst - 0.3, atFirst) },
                crowd = new[] { Either(CrowdApplause) },
                effects = new[] { (EffectOut, a1) },
            });
            yield return WatchBreak("#3", w.opened, w.wantBefore, h1);
        }

        Vector3 AiFeet(int team, int role) => ((Vector3[])AiDirector(LocalId).GetProgramVariable("actorFeet"))[team * 10 + role];

        IEnumerator AiBottomFirst()
        {
            StopRunners();
            AwayDefends();
            ToBench(TeamHome, h2, h3);
            yield return Up(h1);
            yield return ReturnByUmpire("#3 Ball to P (Away) after the change of sides");
            yield return PlayBall("#4 PLAY");
            yield return AiLineup("#4 Away fields", TeamAway, RoleC, Role2B, Role3B, RoleSS, RoleCF, RoleRF);
            int aiC = AiId(TeamAway, RoleC), aiSS = AiId(TeamAway, RoleSS), ai2B = AiId(TeamAway, Role2B), ai3B = AiId(TeamAway, Role3B);

            // #4 H-P: grounder to the AI shortstop; the player at first lets the throw go by and
            // the AI backing the base up fetches it.
            var w = OpenStep();
            AiWatch();
            double fielded = 0;
            // The first baseman does not put the glove up for this throw.
            Hands(LocalId, PositionOf(LocalId) + Vector3.up * 3f);
            yield return Hit("#4 H-P pitch 1", GrounderAt(aiStations[RoleSS], 22f));
            Hands(LocalId, PositionOf(LocalId) + Vector3.up * 3f);
            yield return LeaveBox(h1);
            Go(h1, BagAt(1), 4.5f, bagCenter[1]);
            yield return AwaitHeld("#4 an AI infielder fields the grounder", h => h == aiSS || h == ai3B, 15);
            fielded = heldAt;
            int fielder = heldBy;
            yield return Await("#4 the AI infielder throws", () => Holder(LocalId) == 0, Holders, 10);
            // The player steps off the throw's line, toward the mound.
            Go(LocalId, firstAt + Flat(moundAt - firstAt).normalized * 5f, RunSpeed);
            yield return AwaitHeld("#4 an AI fielder fetches the throw that went by", h => IsAiFielder(h) && h != fielder, 45);
            int fetched = heldBy;
            yield return Reach("#4 the batter-runner and the first baseman arrive", h1, LocalId);
            yield return Receive("#4 P takes the return", pitcher, _ => { }, 25);
            // A ball fetched more than 29 m from the mound (the foul ground behind first) comes in
            // by the AI covering the base ahead of the runner (#26); from the infield it goes
            // straight to the P. Only AI fielders in between, the fetcher among them.
            ExpectChain("#4", "the AI infielder, the AI who fetched the throw, (the AI covering second,) P", h => h == fielder, h => h == pitcher, fetched);
            ExpectKind("#4", "an AI fielder back first up", AiKindBackup, Role2B, Role3B, RoleSS, RoleCF, RoleRF);
            WantHit(TeamHome); // no error counted for the throw that went by
            WantBases(h1, 0, 0);
            yield return CloseStep("#4 H-P safe at first: the throw went by, the back-up fetched it", w, new StepOutcome { calls = new[] { FieldedFair(fielded) }, crowd = new[] { Either(CrowdCheerSmall) } });
            Go(LocalId, firstAt, RunSpeed, bagCenter[1]);
            yield return Reach("#4 the first baseman is back on the bag", LocalId);
            Face(LocalId, home);

            // #5 H-SS: grounder to the AI second baseman: second (the AI shortstop), then first
            // (the master).
            yield return Up(h2);
            w = OpenStep();
            AiWatch();
            double atSecond = 0, atFirst = 0;
            yield return Hit("#5 H-SS pitch 1", GrounderAt(aiStations[Role2B], 22f));
            yield return LeaveBox(h2);
            Go(h2, BagAt(1), 3f, bagCenter[1]);
            Go(h1, BagAt(2), 3.5f, bagCenter[2]);
            yield return AwaitHeld("#5 the AI second baseman fields the grounder", h => h == ai2B, 15);
            fielded = heldAt;
            yield return AwaitHeld("#5 the AI shortstop holds the throw on second", h => h == aiSS, 15);
            atSecond = heldAt;
            Assert.That(!Touches(h1, 2), "#5: the runner is not on second before the throw");
            yield return Receive("#5 the first baseman takes the AI shortstop's throw", LocalId, t => atFirst = t);
            Assert.That(!Touches(h2, 1), "#5: the batter-runner is not on first before the throw");
            yield return Reach("#5 the runners arrive", h1, h2);
            ExpectHolders("#5", "the AI second baseman, the AI shortstop, the first baseman", h => h == ai2B, h => h == aiSS, h => h == LocalId);
            WantOut();
            WantOut();
            WantBases(0, 0, 0);
            yield return CloseStep("#5 H-SS double play, AI to AI to player", w, new StepOutcome
            {
                calls = new[] { FieldedFair(fielded), (CallOut, atSecond - 0.3, atSecond), (CallOut, atFirst, atFirst) },
                effects = new[] { (EffectOut, h1), (EffectOut, h2) },
                crowd = new[] { Either(CrowdCheerLarge) },
            });
            yield return ReturnByThrow("#5 1B returns the ball to P", LocalId);
            ToBench(TeamHome, h1, h2);

            // #6 H-CF walks.
            yield return Up(h3);
            for (int i = 1; i <= 4; i++) yield return AiTake($"#6 H-CF pitch {i}", false);

            // #7 H-P: a hit deep to left-centre, out of the player's reach in left; the runner
            // holds second until the AI centre fielder has the ball, then goes for third: the
            // ball comes in (through the relay man) to the AI third baseman, who waits on the
            // bag and tags the runner.
            yield return Up(h1);
            w = OpenStep();
            AiWatch();
            var gap = home + (CenterField * 0.97f + Flat(third - home).normalized * 0.26f).normalized * 75f;
            yield return Hit("#7 H-P pitch 1", FlyTo(gap, 12f));
            yield return LeaveBox(h1);
            Go(h1, BagAt(1), RunSpeed, bagCenter[1]);
            Go(h3, BagAt(2), RunSpeed, bagCenter[2]);
            yield return AwaitFair("#7");
            yield return AwaitHeld("#7 an AI outfielder fields the hit", h => h == AiId(TeamAway, RoleCF) || h == AiId(TeamAway, RoleRF), 40);
            int outfielder = heldBy;
            yield return Reach("#7 the runners are on first and second", h1, h3);
            Go(h3, BagAt(3), 3.5f, bagCenter[3]);
            yield return AwaitHeld("#7 the AI third baseman holds the ball on third", h => h == ai3B, 25);
            Assert.That(!Touches(h3, 3), "#7: the runner is not on third before the ball");
            yield return Await("#7 the AI third baseman tags the runner", () => aiTagTimes.Count > 0,
                () => $"runner {PositionOf(h3)}, AI 3B {AiFeet(TeamAway, Role3B)}, plan {AiPlan(LocalId)}", 20);
            double tagged = aiTagTimes[0];
            ExpectChain("#7", "the AI outfielder, the relay man (and the infield), the AI third baseman", h => h == outfielder, h => h == ai3B, aiSS);
            WantHit(TeamHome);
            WantOut();
            yield return CloseStep("#7 H-P hit to left-centre, the runner tagged out at third by an AI: change of sides", w, new StepOutcome
            {
                calls = new[] { FairCall(), (CallOut, tagged - 0.3, tagged) },
                effects = new[] { (EffectOut, h3) },
                tags = new[] { tagged - 0.3 },
                aiTags = true,
                crowd = new[] { Either(CrowdCheerSmall), Either(CrowdSurprise) },
            });
            Record("#7 AI tags", "1 or more", aiTagTimes.Count.ToString());
            yield return WatchBreak("#7", w.opened, w.wantBefore, a2);
        }

        IEnumerator AiTopSecond()
        {
            StopRunners();
            HomeDefends();
            ToBench(TeamAway, a3, a1);
            yield return Up(a2);
            yield return ReturnByUmpire("#7 Ball to P (Home) after the change of sides");
            yield return PlayBall("#8 PLAY");
            yield return AiLineup("#8 Home fields", TeamHome, RoleC, Role1B, Role2B, Role3B, RoleLF, RoleRF);
            int ai1B = AiId(TeamHome, Role1B), ai2B = AiId(TeamHome, Role2B), aiC = AiId(TeamHome, RoleC);
            int aiLF = AiId(TeamHome, RoleLF), aiRF = AiId(TeamHome, RoleRF);
            var deepRight = Vector3.Lerp(home, aiStations[RoleRF], 0.62f);

            // #8 A-P: single deep to right; the ball comes back through the relay man.
            yield return DeepSingle("#8", a2, deepRight, aiRF, ai2B);

            // #9 The runner is caught off first on a pitch (a ball): AI C to the player covering
            // second, to the AI first baseman, who runs the runner down.
            yield return Up(a3);
            var w = OpenStep();
            AiWatch();
            Go(h2, BagAt(2), FielderSpeed, bagCenter[2]);
            yield return Reach("#9 SS covers second", h2);
            Face(h2, home);
            // The runner's lead, then off on the pitch.
            Go(a2, Vector3.Lerp(bagGround[1], bagGround[2], 0.6f), 3f);
            yield return Reach("#9 the runner leads off first", a2);
            // Waiting for the pitch with a runner on first: the AI first baseman holds them on the bag (#34).
            yield return Await("#9 the AI first baseman holds the runner on first", () => Flat(AiFeet(TeamHome, Role1B) - bagGround[1]).magnitude < 1f,
                () => $"AI 1B {AiFeet(TeamHome, Role1B)}, first base {bagGround[1]}, plan {AiPlan(LocalId)}", 15);
            yield return Deliver("#9 A-LF pitch 1", false, false, null, _ => { });
            // Most of the way to second when the catcher decides (a runner nearer first is
            // thrown behind).
            var between = Vector3.Lerp(bagGround[1], bagGround[2], 0.8f);
            Go(a2, between, RunSpeed);
            yield return AwaitHeld("#9 the AI catcher catches the pitch", h => h == aiC, 8);
            yield return Await("#9 the AI catcher throws", () => Holder(LocalId) == 0, Holders, 10);
            Go(a2, BagAt(1), 5f, bagCenter[1]);
            double atSecond = 0;
            yield return Receive("#9 SS takes the AI catcher's throw on second", h2, t => atSecond = t);
            Assert.That(!Touches(a2, 1) && !Touches(a2, 2), "#9: the runner is between the bases when SS has the ball");
            yield return HumanThrow("#9 SS throws to first", h2, bagCenter[1] + Vector3.up * 1.2f);
            Go(a2, BagAt(2), 2.5f, bagCenter[2]);
            Go(h2, shortAt, FielderSpeed);
            yield return AwaitHeld("#9 the AI first baseman holds the player's throw", h => h == ai1B, 15);
            Record("#9 the runner when the AI first baseman has the ball", "-", $"{PositionOf(a2)}, the host reads {Player(a2).GetPosition()} v {Player(a2).GetVelocity()}, AI 1B {AiFeet(TeamHome, Role1B)}");
            yield return Await("#9 the AI first baseman tags the runner", () => aiTagTimes.Count > 0,
                () => $"runner {PositionOf(a2)} (the host reads {Player(a2).GetPosition()} v {Player(a2).GetVelocity()}), AI 1B {AiFeet(TeamHome, Role1B)}, plan {AiPlan(LocalId)}, holders {Holders()}", 30);
            double tagged = aiTagTimes[0];
            StopRunners();
            yield return Receive("#9 P takes the return", pitcher, _ => { }, 25);
            ExpectHolders("#9", "the AI catcher, SS, the AI first baseman, P", h => h == aiC, h => h == h2, h => h == ai1B, h => h == pitcher);
            ExpectKind("#9", "the AI first baseman run at the runner", AiKindChase, Role1B);
            WantOut();
            WantCount(1, 0);
            WantBases(0, 0, 0);
            yield return CloseStep("#9 the runner run down between first and second, tagged by an AI", w, new StepOutcome
            {
                calls = new[] { (CallBall, crossingTime, crossingTime), (CallOut, tagged - 0.3, tagged) },
                effects = new[] { (EffectOut, a2) },
                tags = new[] { tagged - 0.3 },
                aiTags = true,
                crowd = new[] { Either(CrowdSurprise) },
            });
            Go(a2, Bench(TeamAway, 2), RunSpeed);
            Record("#9 AI tags", "1 or more", aiTagTimes.Count.ToString());

            // #10 A-LF: single deep to right again.
            yield return DeepSingle("#10", a3, deepRight, aiRF, ai2B);

            // #11 A-1B (the master): fly out to the AI right fielder; the runner went on the hit
            // and is put out at first before they are back.
            yield return Up(a1);
            w = OpenStep();
            AiWatch();
            yield return Hit("#11 A-1B pitch 1", FlyTo(aiStations[RoleRF], 38f));
            Go(a3, Vector3.Lerp(bagGround[1], bagGround[2], 0.6f), RunSpeed);
            yield return AwaitHeld("#11 the AI right fielder catches the fly", h => h == aiRF, 20);
            double caught = heldAt;
            Record("#11 the master's ball before the catch", "never on the ground", groundTime > 0 && groundTime < caught - 0.2 ? $"on the ground at {groundTime:0.000}" : "in the air");
            Go(a3, BagAt(1), 1.2f, bagCenter[1]);
            yield return AwaitHeld("#11 the AI first baseman holds the ball on first", h => h == ai1B, 25);
            double atFirst = heldAt;
            Assert.That(!Touches(a3, 1), "#11: the runner is not back on first before the ball");
            ExpectChain("#11", "the AI right fielder, (the relay man,) the AI first baseman", h => h == aiRF, h => h == ai1B);
            WantOut();
            WantOut();
            yield return CloseStep("#11 A-1B fly out to an AI, the runner out at first before the retouch: change of sides", w, new StepOutcome
            {
                calls = new[] { (CallOut, caught - 0.3, caught), (CallOut, atFirst - 0.3, atFirst) },
                effects = new[] { (EffectOut, a1), (EffectOut, a3) },
                crowd = new[] { Either(CrowdApplause, CrowdCheerLarge), Either(CrowdCheerLarge) },
            });
            StopRunners();
            yield return WatchBreak("#11", w.opened, w.wantBefore, h2);
        }

        // A single deep to right with nobody out there but the AI: the right fielder fields it,
        // the ball goes to the relay man and from there to the P; the batter stays on first.
        IEnumerator DeepSingle(string number, int hitter, Vector3 spot, int aiRF, int aiRelay)
        {
            if (batter != hitter) yield return Up(hitter);
            var w = OpenStep();
            AiWatch();
            yield return Hit($"{number} pitch", FlyTo(spot, 12f));
            yield return LeaveBox(hitter);
            Go(hitter, BagAt(1), RunSpeed, bagCenter[1]);
            yield return AwaitFair(number);
            yield return AwaitHeld($"{number} the AI right fielder fields the ball", h => h == aiRF, 30);
            var fieldedAt = AiFeet(TeamHome, RoleRF);
            Record($"{number} fielded", "in the outfield, more than 30 m from second", $"{Flat(fieldedAt - bagGround[2]).magnitude:0.0} m from second, {Flat(fieldedAt - home).magnitude:0.0} m from home");
            yield return AwaitHeld($"{number} the AI relay man holds the outfielder's throw", h => h == aiRelay, 25);
            var relayAt = AiFeet(TeamHome, Role2B);
            Record($"{number} the relay man", "between the ball and second", $"{Flat(relayAt - fieldedAt).magnitude:0.0} m from the outfielder, {Flat(relayAt - bagGround[2]).magnitude:0.0} m from second");
            yield return Receive($"{number} P takes the relay man's throw", pitcher, _ => { }, 25);
            yield return Reach($"{number} the batter-runner is on first", hitter);
            // Nobody played on them: the base is theirs forceSafeWaitSeconds (5 s) after the touch.
            yield return Await($"{number} the batter-runner is given first", () => Clients.All(id => StateOf(id)[St.Runners] == hitter),
                () => string.Join(" | ", Clients.Select(id => id + ": " + StateKey(StateOf(id)))), 15);
            ExpectHolders(number, "the AI right fielder, the AI relay man, P", h => h == aiRF, h => h == aiRelay, h => h == pitcher);
            ExpectKind(number, "the relay man line up", AiKindRelay, Role2B);
            ExpectKind(number, "an AI outfielder back the ball up", AiKindBackup, RoleLF, RoleRF);
            WantHit(TeamAway);
            want[St.Runners] = hitter;
            WantCount(0, 0);
            yield return CloseStep($"{number} single deep to right, back through the relay man", w, new StepOutcome { calls = new[] { FairCall() }, crowd = new[] { Either(CrowdCheerSmall) } });
        }

        // The end: one plan everywhere, decided by the host alone.
        IEnumerator AiMatchEnd()
        {
            yield return SoftAwait(() => Clients.Select(AiPlan).Distinct().Count() == 1, Settle(condition));
            foreach (var id in Clients)
            {
                int decisions = (int)AiDirector(id).GetProgramVariable("decisions");
                int tags = (int)AiDirector(id).GetProgramVariable("tags");
                bool host = id == LocalId;
                Record($"player {id} plan / decisions / tags", $"{AiPlan(LocalId)} / {(host ? ">0 / 2 or more" : "0 / 0")}", $"{AiPlan(id)} / {decisions} / {tags}");
                if (AiPlan(id) != AiPlan(LocalId)) failures.Add($"player {id} ends with another plan than the host: {AiPlan(id)}");
                if (host ? decisions == 0 : decisions != 0 || tags != 0) failures.Add($"only the host decides and tags (player {id}: {decisions} decisions, {tags} tags)");
            }
            yield return TodayRecordAgrees();
        }
    }
}
