using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ClientSimNet;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // F4: practice-mode fielding on the main field, played as one continuous scenario: force and
    // tag plays at first base and a caught fly, each ruled by the practice umpire (practice-umpire.md).
    //
    // Roles: the master bats and runs; three remote players field as P, 1B and 2B. The roster
    // registers them (defense Home: P, 1B, 2B; offense Away: the batter as P) through the Main
    // Menu's roster panel, ready for the official-match cases; practice itself ignores the roster,
    // so the fielders take their gloves from the glove locker. Every play starts with a hand pitch
    // by P (the Ball's pitch API with P's lineage) that the batter's client hits at once
    // (ApplyContactResult from the ball's own history, as in F1).
    //
    // Fielders catch with ScenarioPose hands (the glove), take the ball into the bare hand with a
    // VRCPickup Grab and throw it with a Drop. A remote player touches a base with a foot bone; the
    // master runner moves by teleport, its feet following, and touches with the player capsule and
    // its feet.
    //
    // Every step is checked on every client: the umpire's calls in order and their timing against
    // the deciding event, the OUT/SAFE effect (kind, player, distance), the tag contact feedback
    // (count and timing), both screens' base-runner lamps followed every frame (a lamp that lights
    // even for a frame where it must not is a failure), the practice count staying 0-0-0 on both
    // screens and no engine review. A failed check is recorded and the scenario goes on; a broken
    // precondition (a catch, a throw, a touch the scenario needs) ends it.
    public partial class BallparkTests
    {
        const int CallSafe = 8;
        const int EffectSafe = 2;
        const int TeamAway = 0, TeamHome = 1;
        const int RoleP = 0, Role1B = 2, Role2B = 3;

        [Category("Fielding"), ScenarioSeconds(900)] public IEnumerator F4_S1_PracticeFielding_MasterBats() => PracticeFielding(Net.Agreement);
        [Category("Fielding"), ScenarioSeconds(1080)] public IEnumerator F4_S2_PracticeFielding_MasterBats() => PracticeFielding(Net.Latency);

        // ---------------------------------------------------------------- the scenario's state

        int pitcherId, firstBasemanId, secondBasemanId;
        UdonBehaviour[] runnerDisplays;
        Vector3 second, firstBag, firstReceive, runnerOnFirst, secondBasemanSpot, pitcherSpot;
        // The master runner's teleport walk (TickFielding), and where its feet are.
        Vector3? runnerTarget;
        float runnerSpeed;
        Vector3 runnerFeet;
        // Per client: the tag contact feedback played (count rising) and when.
        Dictionary<int, List<double>> tagFeedback;
        Dictionary<int, int> tagFeedbackSeen;
        // Per client and screen: the base-runner lamps as a 1B/2B/3B mask whenever they change.
        Dictionary<(int client, int display), List<(int mask, double serverTime)>> baseLamps;

        UdonBehaviour TagFeedback(int id) => At("MatchManager/TagContactFeedback", "TagContactFeedbackBehaviour", id);
        UdonBehaviour TagDetector(int id) => At("MatchManager/TagDetector", "TagContactDetectorBehaviour", id);
        UdonBehaviour BaseTouch(int id) => At("Bases", "BaseTouchDetectorBehaviour", id);
        UdonBehaviour RosterPanel(int id) => At("VVBCMainMenu/Menu/Logic/RosterPanel", "RosterPanelBehaviour", id);

        static UdonBehaviour[] BaseRunnerDisplays() => SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(r => r.GetComponentsInChildren<UdonBehaviour>(true))
            .Where(u => u.programSource && u.programSource.name == "BaseRunnerDisplayBehaviour").ToArray();

        // The bases a display's diamonds show occupied: bit 0 = 1B, 1 = 2B, 2 = 3B.
        static int LampMask(UdonBehaviour display)
        {
            var images = (Image[])display.GetProgramVariable("bases");
            var on = (Color)display.GetProgramVariable("occupied");
            int mask = 0;
            for (int i = 0; i < images.Length; i++)
                if (images[i] && images[i].color == on) mask |= 1 << i;
            return mask;
        }

        static string MaskName(int mask) => mask == 0 ? "none" : string.Join("+", new[] { "1B", "2B", "3B" }.Where((_, i) => (mask & (1 << i)) != 0));

        // ---------------------------------------------------------------- observers (every frame)

        void TickFielding()
        {
            if (tagFeedback == null) return;
            double now = Networking.GetServerTimeInSeconds();
            if (runnerTarget.HasValue) WalkRunner();
            CarryHeldBall();
            foreach (var id in Clients)
            {
                int played = (int)Call(TagFeedback(id), "GetPlayedCount");
                if (played != tagFeedbackSeen[id])
                {
                    for (int i = tagFeedbackSeen[id]; i < played; i++) tagFeedback[id].Add(now);
                    tagFeedbackSeen[id] = played;
                    var at = (Vector3)Call(TagFeedback(id), "GetLastPosition");
                    var near = Clients.Select(c => (c, d: Vector3.Distance(Flat(PositionOf(c)), Flat(at)))).Where(p => p.d < 3f).OrderBy(p => p.d)
                        .Select(p => $"{p.c} {p.d:0.0} m");
                    Record($"player {id} plays the tag contact feedback", "-", $"{now:0.000} at {at.ToString("F2")}, near {string.Join(", ", near)}");
                }
            }
        }

        // Per client and screen, the base-runner lamps whenever they change (F1 and F4).
        void TickBaseLamps()
        {
            double now = Networking.GetServerTimeInSeconds();
            foreach (var id in Clients)
            {
                for (int d = 0; d < runnerDisplays.Length; d++)
                {
                    int mask = LampMask(In(runnerDisplays[d], id));
                    if (!baseLamps.TryGetValue((id, d), out var list)) baseLamps[(id, d)] = list = new List<(int, double)>();
                    if (list.Count == 0 || list[list.Count - 1].mask != mask)
                    {
                        list.Add((mask, now));
                        if (list.Count > 1) Record($"player {id} {runnerDisplays[d].transform.parent.name} base lamps", "-", $"{MaskName(mask)} at {now:0.000}");
                    }
                }
            }
        }

        // VRChat's pickup system keeps a ball held in the hand at that hand on the holder's own
        // client. ClientSim Net moves only the master's copy for a puppet (NetSimPuppet.LateUpdate),
        // so the puppet's own copy, the one its release and its tag use, is carried here.
        void CarryHeldBall()
        {
            foreach (var puppet in new[] { remote }.Concat(extraPuppets))
            {
                if (puppet == null) continue;
                int id = puppet.Player.playerId;
                var ball = MainBall(id);
                if (!Equals(Call(ball, "LocalHoldState"), 2)) continue;
                var hand = Player(id).GetBonePosition(HumanBodyBones.RightHand);
                ball.transform.position = hand;
                var body = ball.GetComponent<Rigidbody>();
                if (body) body.position = hand;
            }
        }

        // The runner moves toward its target at its speed, one teleport per frame, its feet with it.
        void WalkRunner()
        {
            var position = PositionOf(LocalId);
            var to = runnerTarget.Value;
            var flat = Flat(to - position);
            float step = runnerSpeed * Time.deltaTime;
            var next = flat.magnitude <= step ? to : position + flat.normalized * step;
            next.y = to.y;
            MovePlayer(LocalId, next, next + (flat.sqrMagnitude > 0.0001f ? flat : Flat(first - home)));
            if (next == to) runnerTarget = null;
            SetFeet(LocalId, next);
        }

        void SetFeet(int id, Vector3 position)
        {
            if (id == LocalId) runnerFeet = position;
            pose.Set(Player(id), HumanBodyBones.LeftFoot, position, Quaternion.identity);
            pose.Set(Player(id), HumanBodyBones.RightFoot, position, Quaternion.identity);
        }

        IEnumerator RunTo(string label, Vector3 target, float speed, Vector3? feet = null)
        {
            runnerTarget = target;
            runnerSpeed = speed;
            yield return Await(label, () => runnerTarget == null, () => $"runner {PositionOf(LocalId)}", 30);
            if (feet.HasValue) SetFeet(LocalId, feet.Value);
        }

        // ---------------------------------------------------------------- setting up

        IEnumerator SetUpFielding(Net net)
        {
            condition = net;
            yield return Connect(net);
            yield return AddPuppet("VVBC First Base");
            yield return AddPuppet("VVBC Second Base");
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning, Settle(net));
            batterId = LocalId;
            pitcherId = otherId = RemoteId;
            firstBasemanId = extraPuppets[0].Player.playerId;
            secondBasemanId = extraPuppets[1].Player.playerId;
            Record("roles", "-", $"batter-runner {batterId}, P {pitcherId}, 1B {firstBasemanId}, 2B {secondBasemanId}");

            ReadField();
            second = first + third - home;
            var zones = (UdonBehaviour[])BaseTouch(LocalId).GetProgramVariable("zones");
            firstBag = (Vector3)Call(zones[1], "GetBoxCenter");
            var firstGround = new Vector3(firstBag.x, first.y, firstBag.z);
            // The runner stands on first past the bag along the line, a foot on it; 1B takes the throw
            // on the infield side of the bag, a foot on it: their bodies stay a metre apart.
            runnerOnFirst = firstGround + Flat(first - home).normalized * 0.5f;
            firstReceive = firstGround + Flat(second - first).normalized * 0.6f;
            secondBasemanSpot = home + Flat((first + second) * 0.5f - home) * 0.9f;
            // Off the pitch's line (P's own hand pitch leaves from 16 m), toward first.
            pitcherSpot = home + CenterField * 14f + Flat(first - third).normalized * 1.5f;
            Record("field", "-", $"home {home}, 1B {first} (bag {firstBag}), 2B {second}, 2B fielder {secondBasemanSpot}, P fielder {pitcherSpot}");

            displays = CountDisplays();
            runnerDisplays = BaseRunnerDisplays();
            Record("base-runner displays", "2", runnerDisplays.Length + ": " + string.Join(", ", runnerDisplays.Select(d => d.transform.parent.name + "/" + d.name)));
            Assert.AreEqual(2, displays.Length, "the screens' CountDisplays");
            Assert.AreEqual(2, runnerDisplays.Length, "the screens' BaseRunnerDisplays");

            // Defense Home: P, 1B, 2B; offense Away: the batter (as P). Each on its own client's panel.
            yield return Register(pitcherId, TeamHome, RoleP);
            yield return Register(firstBasemanId, TeamHome, Role1B);
            yield return Register(secondBasemanId, TeamHome, Role2B);
            yield return Register(batterId, TeamAway, RoleP);

            MovePlayer(pitcherId, pitcherSpot, home);
            MovePlayer(firstBasemanId, firstReceive, secondBasemanSpot);
            MovePlayer(secondBasemanId, secondBasemanSpot, home);
            foreach (var id in new[] { pitcherId, firstBasemanId, secondBasemanId }) yield return EquipGlove(id);
            OwnThrowAims();
            ReadyHands();

            tagFeedback = Clients.ToDictionary(id => id, id => new List<double>());
            tagFeedbackSeen = Clients.ToDictionary(id => id, id => (int)Call(TagFeedback(id), "GetPlayedCount"));
            baseLamps = new Dictionary<(int, int), List<(int, double)>>();
            StartObserving();
        }

        // The roster panel's button of the team's role on the player's own client.
        IEnumerator Register(int id, int team, int role)
        {
            var panel = RosterPanel(id);
            yield return Await($"player {id} roster ready", () => Clients.All(c => Equals(Call(Roster(c), "IsRosterReady"), true)), null, Settle(condition));
            // Both teams are on the page: the button of the team's role (team * 10 + role).
            panel.SendCustomEvent("_Role" + (team * 10 + role));
            yield return Await($"player {id} registered as team {team} role {role} on every client",
                () => Clients.All(c => Equals(Call(Roster(c), "GetPlayerAtRole", team, role), id)),
                () => string.Join(" | ", Clients.Select(c => $"{c}: {Call(Roster(c), "GetPlayerAtRole", team, role)}")), Settle(condition));
        }

        IEnumerator EquipGlove(int id)
        {
            UdonBehaviour glove = null;
            yield return Await($"player {id} glove VM started", () =>
            {
                var roots = Networking.GetPlayerObjects(Player(id));
                if (roots == null || !roots.Any(g => g)) return false;
                glove = In(PlayerProgram(Player(id), "GloveBehaviour"), id);
                return glove && glove.TryGetProgramVariable("equipped", out _);
            });
            Call(At("VVBCMainMenu/Menu/Logic/GloveLocker", "GloveLockerBehaviour", id), "ToggleEquip");
            yield return Await($"player {id} equipped the glove from the locker", () =>
                Equals(glove.GetProgramVariable("equipped"), true) && Equals(glove.GetProgramVariable("catchReady"), true));
        }

        // BallBehaviour finds ThrowAim with GameObject.Find, which ClientSim Net does not map to a
        // remote client's world: every remote copy of the Ball would aim with the master's ThrowAim
        // (its markers and arm samples from the master's player). In VRChat each client finds its
        // own; each remote copy is given its own world's ThrowAim here.
        void OwnThrowAims()
        {
            var aim = MainBall(LocalId).GetProgramVariable("throwAim") as UdonBehaviour;
            Assert.That(aim, "the master's Ball has a ThrowAim");
            foreach (var id in Clients.Where(id => id != LocalId))
            {
                var own = In(aim, id);
                MainBall(id).SetProgramVariable("throwAim", own);
                Record($"player {id}'s Ball aims with its own ThrowAim", "-", own.transform.root.name + "/" + own.name);
            }
        }

        // Every fielder at its place, hands ready: 1B with a foot on the bag.
        void ReadyHands()
        {
            MovePlayer(pitcherId, pitcherSpot, home);
            MovePlayer(firstBasemanId, firstReceive, secondBasemanSpot);
            MovePlayer(secondBasemanId, secondBasemanSpot, home);
            Hands(pitcherId, pitcherSpot + Vector3.up * 1.2f);
            Hands(firstBasemanId, firstReceive + Vector3.up * 1.2f);
            Hands(secondBasemanId, secondBasemanSpot + Vector3.up * 1.2f);
            SetFeet(firstBasemanId, firstBag);
            SetFeet(pitcherId, pitcherSpot);
            SetFeet(secondBasemanId, secondBasemanSpot);
        }

        // ---------------------------------------------------------------- one step's window

        class Window
        {
            public Dictionary<int, int> heard, effects, reviews, feedback;
            public Dictionary<(int, int), int> countLamps, baseLamps;
            public int maskBefore;
        }

        Window Open()
        {
            return new Window
            {
                heard = Clients.ToDictionary(id => id, id => heard[id].Count),
                effects = Clients.ToDictionary(id => id, id => effectsShown[id].Count),
                reviews = Clients.ToDictionary(id => id, id => (int)Call(Engine(id), "GetNoteTotal")),
                feedback = Clients.ToDictionary(id => id, id => tagFeedback[id].Count),
                countLamps = lamps.ToDictionary(kv => kv.Key, kv => kv.Value.Count),
                baseLamps = baseLamps.ToDictionary(kv => kv.Key, kv => kv.Value.Count),
                maskBefore = LampMask(runnerDisplays[0]),
            };
        }

        // What a step expects: the calls with their deciding events, the effect (0 = none) on the
        // runner, the tag feedback's event (0 = none), and the lamps after it (they start from the
        // mask shown before; any other mask in between fails, and a change may not precede 'lampEvent').
        struct Expected
        {
            public (int call, double deciding)[] calls;
            public int effect;
            public double tag;
            public int maskAfter;
            public double lampEvent;
        }

        IEnumerator Close(string name, Window w, Expected e)
        {
            string want = string.Join(" ", e.calls.Select(c => CallName(c.call)));
            string Calls(int id) => string.Join(" ", heard[id].Skip(w.heard[id]).Select(c => CallName(c.value)));
            double last = e.calls.Select(c => c.deciding).Concat(new[] { e.tag }).Max();
            Func<bool> settled = () => Clients.All(id => Calls(id) == want && Screens(id) == "0-0-0" &&
                runnerDisplays.All(d => LampMask(In(d, id)) == e.maskAfter) &&
                (e.tag == 0 || tagFeedback[id].Count > w.feedback[id]));
            if (e.calls.Length == 0) yield return AwaitSeconds(last - Networking.GetServerTimeInSeconds() + Late(condition) + 1.5);
            else
            {
                yield return SoftAwait(settled, last - Networking.GetServerTimeInSeconds() + Late(condition) + 5);
                yield return AwaitSeconds(1.5);
            }

            var verdicts = new List<string>();
            foreach (var id in Clients)
            {
                if (Calls(id) != want) verdicts.Add($"player {id} called [{Calls(id)}]");
                if (Count(id) != "0-0-0") verdicts.Add($"player {id} count {Count(id)}");
                if (Screens(id) != "0-0-0") verdicts.Add($"player {id} screens {Screens(id)}");
            }
            verdicts.AddRange(CheckCallsTimed(e.calls, w.heard));
            verdicts.AddRange(CheckLamps("0-0-0", "0-0-0", 0, 0, w.countLamps));
            verdicts.AddRange(CheckRunnerEffect(e.effect, w.effects));
            verdicts.AddRange(CheckTagFeedback(e.tag, w.feedback));
            verdicts.AddRange(CheckBaseLamps(w.maskBefore, e.maskAfter, e.lampEvent, w.baseLamps));
            foreach (var id in Clients)
            {
                string reviews = ReviewsSince(id, w.reviews[id]);
                if (reviews.Length > 0) verdicts.Add($"player {id} engine notes {reviews}");
            }

            double reference = e.calls.Length > 0 ? e.calls[0].deciding : e.tag;
            string line = $"{name}: expect [{want}]{(e.effect != 0 ? $" + {(e.effect == EffectOut ? "OUT" : "SAFE")} effect" : "")}" +
                $"{(e.tag != 0 ? " + tag feedback" : "")}, lamps {MaskName(w.maskBefore)} -> {MaskName(e.maskAfter)}; " +
                string.Join(" | ", Clients.Select(id => $"{id}: [{CallsTimed(id, w.heard[id], reference)}] " +
                    $"tag [{string.Join(" ", tagFeedback[id].Skip(w.feedback[id]).Select(t => (t - reference).ToString("+0.000;-0.000")))}] " +
                    $"lamps {string.Join("/", runnerDisplays.Select(d => MaskName(LampMask(In(d, id)))))} count {Count(id)}")) +
                $"; deciding {string.Join(", ", e.calls.Select(c => $"{CallName(c.call)} {c.deciding:0.000}"))}{(e.tag != 0 ? $" tag {e.tag:0.000}" : "")}" +
                " -> " + (verdicts.Count == 0 ? "ok" : "FAIL " + string.Join("; ", verdicts));
            result.steps.Add(line);
            Record($"{name} verdict", "ok", verdicts.Count == 0 ? "ok" : string.Join("; ", verdicts));
            if (verdicts.Count > 0) failures.Add(line);
            Save();
        }

        // Each client's i-th call against the i-th deciding event: not before it, not late, the
        // clients' i-th calls close together.
        IEnumerable<string> CheckCallsTimed((int call, double deciding)[] expected, Dictionary<int, int> before)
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
                    if (t < expected[i].deciding - EarlySlack)
                        yield return $"player {id} called {CallName(calls[i].value)} {expected[i].deciding - t:0.000} s before its event";
                    if (t > expected[i].deciding + Late(condition))
                        yield return $"player {id} called {CallName(calls[i].value)} {t - expected[i].deciding:0.000} s after its event";
                }
                if (times.Count > 1 && times.Max() - times.Min() > Spread(condition))
                    yield return $"the clients' {CallName(expected[i].call)} calls are {times.Max() - times.Min():0.000} s apart";
            }
        }

        // The expected effect over the runner once on every client; none when none is expected.
        IEnumerable<string> CheckRunnerEffect(int kind, Dictionary<int, int> before)
        {
            foreach (var id in Clients)
            {
                var shown = effectsShown[id].Skip(before[id]).ToArray();
                if (kind == 0)
                {
                    if (shown.Length != 0) yield return $"player {id} showed {shown.Length} effect(s): {string.Join(", ", shown.Select(s => $"kind {s.kind} on {s.player}"))}";
                    continue;
                }
                if (shown.Length != 1) { yield return $"player {id} showed {shown.Length} effect(s)"; continue; }
                var e = shown[0];
                if (e.player != batterId || e.kind != kind) yield return $"player {id}: the effect shown was kind {e.kind} on player {e.player}, not kind {kind} on the runner";
                else if (!(e.distance <= 1.0f)) yield return $"player {id}: the effect was {e.distance:0.00} m from the runner";
            }
        }

        // One tag contact feedback on every client, not before the fielder's contact, not late,
        // close together; none without a tag.
        IEnumerable<string> CheckTagFeedback(double tag, Dictionary<int, int> before)
        {
            var times = new List<double>();
            foreach (var id in Clients)
            {
                var played = tagFeedback[id].Skip(before[id]).ToArray();
                if (tag == 0)
                {
                    if (played.Length > 0) yield return $"player {id} played the tag feedback {played.Length} time(s) without a tag";
                    continue;
                }
                if (played.Length != 1) { yield return $"player {id} played the tag feedback {played.Length} time(s)"; if (played.Length == 0) continue; }
                times.Add(played[0]);
                if (played[0] < tag - EarlySlack) yield return $"player {id} played the tag feedback {tag - played[0]:0.000} s before the contact";
                if (played[0] > tag + Late(condition)) yield return $"player {id} played the tag feedback {played[0] - tag:0.000} s after the contact";
            }
            if (times.Count > 1 && times.Max() - times.Min() > Spread(condition))
                yield return $"the clients' tag feedback is {times.Max() - times.Min():0.000} s apart";
        }

        // Each screen on each client shows only the mask before and the expected one after (never
        // anything else, even for a frame), changing neither before its event nor late.
        IEnumerable<string> CheckBaseLamps(int from, int to, double lampEvent, Dictionary<(int, int), int> before)
        {
            foreach (var kv in baseLamps)
            {
                var changes = kv.Value.Skip(before.TryGetValue(kv.Key, out int n) ? n : 0).ToArray();
                string name = $"player {kv.Key.client} {runnerDisplays[kv.Key.display].transform.parent.name}";
                var stray = changes.Where(c => c.mask != from && c.mask != to).Select(c => MaskName(c.mask)).Distinct().ToArray();
                if (stray.Length > 0) yield return $"{name} lit {string.Join(", ", stray)} in between";
                if (from == to)
                {
                    if (changes.Length > 0) yield return $"{name} changed {changes.Length} time(s): {string.Join(", ", changes.Select(c => $"{MaskName(c.mask)} at {c.serverTime:0.000}"))}";
                    continue;
                }
                var shown = changes.Where(c => c.mask == to).Select(c => c.serverTime).DefaultIfEmpty(0).First();
                if (shown == 0) { yield return $"{name} never showed {MaskName(to)}"; continue; }
                if (shown < lampEvent - EarlySlack) yield return $"{name} showed {MaskName(to)} {lampEvent - shown:0.000} s before its event";
                if (shown > lampEvent + Late(condition)) yield return $"{name} showed {MaskName(to)} {shown - lampEvent:0.000} s after its event";
                if (changes.Count(c => c.mask == to) > 1) yield return $"{name} flickered: {string.Join(", ", changes.Select(c => MaskName(c.mask)))}";
            }
        }

        // ---------------------------------------------------------------- plays

        // A new plate appearance: the ball comes free, every fielder takes its place, the batter
        // steps into the box, P pitches and the batter hits at once.
        IEnumerator Pitched(int number, Vector3 batted)
        {
            yield return FreeBall(number);
            runnerTarget = null;
            ReadyHands();
            yield return EnterBox(batterId);
            var spot = PositionOf(batterId);
            SetFeet(batterId, spot);
            yield return Await($"play {number}: every client shows 0-0-0", () => Clients.All(id => Count(id) == "0-0-0"),
                () => string.Join(" | ", Clients.Select(id => id + ": " + Count(id))), Settle(condition));
            ResetFlight();
            // From the mound at 20 m/s (0.92 s): under S2 the pitch reaches the batter's client up
            // to 0.5 s late and catches up from there, so a short flight is past the plate already.
            HandPitch(number, false, 18.44f, 20f);
            yield return Contact(number, Step.FairGrounder, NormalLead, batted);
        }

        // Whoever holds the ball tosses it to the ground at its feet (the next pitch needs a free ball).
        IEnumerator FreeBall(int number)
        {
            var ball = MainBall(LocalId);
            int holder = (int)Call(ball, "ConfirmedHolderId");
            if (holder == 0) yield break;
            yield return TakeInHand(holder, $"play {number}: the holder takes the ball in the hand to toss it away");
            // A still hand: the release is a drop at the feet (ThrowAim: arm speed below the throw minimum).
            // The hands are 1.5 m apart, across the glove capsule's axis (Mount's X): a ball let go
            // where the glove is falls through its catch volume, and with the default Catch Radius I
            // grant (2026-12-14) the glove caught it back.
            Vector3 dropAt = PositionOf(holder) + Vector3.up * 1.0f;
            pose.Set(Player(holder), HumanBodyBones.LeftHand, dropAt + Vector3.forward * 0.75f, Quaternion.identity);
            pose.Set(Player(holder), HumanBodyBones.RightHand, dropAt - Vector3.forward * 0.75f, Quaternion.identity);
            yield return AwaitSeconds(0.4);
            Release(holder);
            yield return Await($"play {number}: the ball is free on every client", () =>
                Clients.All(id => Equals(Call(MainBall(id), "ConfirmedHolderId"), 0) && !(bool)Call(MainBall(id), "IsHeld")),
                () => string.Join(" | ", Clients.Select(id => $"{id}: {Call(MainBall(id), "ConfirmedHolderId")}")), Settle(condition));
            yield return AwaitSeconds(1.0);
        }

        // The holder moves the ball into its bare hand (VRCPickup Grab), confirmed on every client.
        IEnumerator TakeInHand(int id, string label)
        {
            var ball = MainBall(LocalId);
            if (!(Equals(Call(ball, "ConfirmedHoldMode"), 2) && Equals(Call(ball, "ConfirmedHolderId"), id)))
                PuppetOf(id).Grab(ball.GetComponent<VRC_Pickup>());
            yield return Await(label, () => Clients.All(c => Equals(Call(MainBall(c), "ConfirmedHoldMode"), 2) &&
                Equals(Call(MainBall(c), "ConfirmedHolderId"), id)),
                () => string.Join(" | ", Clients.Select(c => $"{c}: holder {Call(MainBall(c), "ConfirmedHolderId")} mode {Call(MainBall(c), "ConfirmedHoldMode")}, {SyncState(c)}")), Settle(condition));
        }

        // Drop of the held pickup, through BallBehaviour's OnDrop on the thrower's own client.
        void Release(int id)
        {
            var throwBall = MainBall(id);
            int releaseCount = (int)throwBall.GetProgramVariable("releaseCount");
            PuppetOf(id).Drop();
            // NetSim may release the proxy pickup during the hand-possession snapshot: deliver the
            // input through the same OnDrop callback in the thrower's VM.
            if (Equals(throwBall.GetProgramVariable("releaseCount"), releaseCount))
                NetSim.Instance.RunOnClient(PuppetOf(id), throwBall.gameObject, _ => throwBall.RunEvent("_onDrop"));
            Assert.AreEqual(releaseCount + 1, throwBall.GetProgramVariable("releaseCount"), $"player {id}'s release accepted once");
        }

        // A grounder fielded with the glove after it touched the ground: the fielder steps into the
        // ball's path on its own client. Returns the time the fielder's client confirms the hold.
        IEnumerator FieldGrounder(int number, int id, Action<double> fielded)
        {
            var ball = MainBall(id);
            double time = 0;
            bool caughtInFlight = false, sawGround = false;
            yield return Await($"play {number}: player {id} fields the grounder", () =>
            {
                var pos = ball.transform.position;
                bool batted = (bool)Call(ball, "BattedFlight"), grounded = (bool)Call(ball, "FlightGrounded");
                // The flight ends with the catch (its grounded flag with it): remember the ground before.
                if (batted && grounded) sawGround = true;
                if (batted && grounded && Flat(pos - PositionOf(id)).magnitude < 3f)
                {
                    var along = Flat(ball.GetComponent<Rigidbody>().velocity);
                    var stand = new Vector3(pos.x, home.y, pos.z) + (along.sqrMagnitude > 0.01f ? along.normalized * 0.4f : Vector3.zero);
                    MovePlayer(id, stand, home);
                    Hands(id, pos);
                }
                if (time == 0 && HoldsOnOwnClient(id))
                {
                    time = Networking.GetServerTimeInSeconds();
                    caughtInFlight = !sawGround;
                    // Info only: where the master's own copy is at the fielder's catch.
                    var master = MainBall(LocalId);
                    Record($"play {number}: master's ball at player {id}'s catch (info)", "-",
                        $"fielder's copy {pos}, master's {master.transform.position} speed {master.GetComponent<Rigidbody>().velocity.magnitude:0.00}" +
                        $" flying {master.GetProgramVariable("flying")}, {Flat(master.transform.position - pos).magnitude:0.00} m apart");
                }
                return time > 0 && Clients.All(c => Equals(Call(MainBall(c), "ConfirmedHolderId"), id));
            }, () => $"ball {ball.transform.position} grounded {Call(ball, "FlightGrounded")}, fielder {PositionOf(id)}, " +
                $"holders {string.Join("/", Clients.Select(c => Call(MainBall(c), "ConfirmedHolderId")))}", 12);
            Assert.That(!caughtInFlight, $"play {number}: the grounder was caught before it touched the ground");
            Record($"play {number}: player {id} fielded the grounder", "-", time.ToString("0.000"));
            Hands(id, PositionOf(id) + Vector3.up * 1.2f);
            fielded(time);
        }

        // A fly caught at chest height, as a fielder does. The very high fly falls at about 25 m/s,
        // so the catch comes about 0.05 s before the landing the master's own copy simulates; a
        // review there (CatchGroundOrder) is a failure like any other: the automatic umpire must
        // rule a clean catch.
        const float CatchHeight = 1.3f;

        // A fly caught before it lands: the fielder stands under the descending ball on its own client.
        IEnumerator CatchFly(int number, int id, Action<double> caught)
        {
            var ball = MainBall(id);
            double time = 0;
            yield return Await($"play {number}: player {id} catches the fly", () =>
            {
                var pos = ball.transform.position;
                var velocity = ball.GetComponent<Rigidbody>().velocity;
                bool batted = (bool)Call(ball, "BattedFlight");
                Assert.That(!(batted && (bool)Call(ball, "FlightGrounded") && time == 0), $"play {number}: the fly landed before the catch");
                // A falling ball moves farther than the glove in one frame: the glove waits where the
                // flight will be at CatchHeight (ballistic from now) and the fielder stands under it.
                if (batted && velocity.y < 0f && pos.y < home.y + 12f)
                {
                    float g = -Physics.gravity.y, drop = pos.y - (home.y + CatchHeight);
                    float t = drop <= 0f ? 0f : (velocity.y + Mathf.Sqrt(velocity.y * velocity.y + 2f * g * drop)) / g;
                    var meet = pos + Flat(velocity) * t;
                    meet.y = home.y + CatchHeight;
                    MovePlayer(id, new Vector3(meet.x, home.y, meet.z) + Flat(velocity).normalized * 0.3f, home);
                    Hands(id, meet);
                }
                if (time == 0 && HoldsOnOwnClient(id)) time = Networking.GetServerTimeInSeconds();
                return time > 0 && Clients.All(c => Equals(Call(MainBall(c), "ConfirmedHolderId"), id));
            }, () => $"ball {ball.transform.position}, fielder {PositionOf(id)}, holders {string.Join("/", Clients.Select(c => Call(MainBall(c), "ConfirmedHolderId")))}", 20);
            Record($"play {number}: player {id} caught the fly", "-", time.ToString("0.000"));
            Hands(id, PositionOf(id) + Vector3.up * 1.2f);
            caught(time);
        }

        // A throw from the bare hand toward the receiver's glove, caught there; the time the
        // receiver's client confirms the hold.
        IEnumerator ThrowBall(int number, int from, int to, Vector3 target, Action<double> received)
        {
            var start = PositionOf(from);
            MovePlayer(from, start, target);
            yield return TakeInHand(from, $"play {number}: player {from} takes the ball in the throwing hand");
            var throwBall = MainBall(from);
            var direction = Flat(target - start).normalized;
            pose.Set(Player(from), HumanBodyBones.Head, start + Vector3.up * 1.6f, Quaternion.LookRotation(direction));
            // ThrowAim aims by the throwing hand's motion just before the release: the hand rests
            // behind the shoulder, then swings toward the receiver at a throwing arm speed.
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
            Release(from);
            RecordRelease(number, from, direction);
            var receiverBall = MainBall(to);
            // The receiver holds the glove still where the throw passes it (ballistic from the
            // release), as a fielder does: under S2 its copy of the flight arrives late and jumps
            // ahead to catch up, so a glove chasing the ball would miss it.
            var body = throwBall.GetComponent<Rigidbody>();
            Vector3 p0 = body.position, v0 = body.velocity, flatV = Flat(v0);
            float t = flatV.sqrMagnitude > 0.01f ? Mathf.Max(0f, Vector3.Dot(Flat(target - p0), flatV) / flatV.sqrMagnitude) : 0f;
            var meet = p0 + v0 * t + 0.5f * Physics.gravity * t * t;
            Hands(to, meet);
            Record($"play {number}: player {to} waits for the throw", "-", $"glove at {meet}, {t:0.00} s after the release");
            double time = 0;
            yield return Await($"play {number}: player {to} catches the throw", () =>
            {
                if (time == 0 && HoldsOnOwnClient(to)) time = Networking.GetServerTimeInSeconds();
                return time > 0 && Clients.All(c => Equals(Call(MainBall(c), "ConfirmedHolderId"), to));
            }, () => $"receiver {PositionOf(to)}, ball {receiverBall.transform.position}, holder {Call(receiverBall, "ConfirmedHolderId")}" +
                // Info only: every client's view of the ball.
                $" (info: own client holds {HoldsOnOwnClient(to)} at {time:0.000};" + string.Concat(Clients.Select(c => $" client {c} holder {Call(MainBall(c), "ConfirmedHolderId")} flying {MainBall(c).GetProgramVariable("flying")} accepted {MainBall(c).GetProgramVariable("_acceptedKind")}/{MainBall(c).GetProgramVariable("_acceptedSequence")}/{MainBall(c).GetProgramVariable("_acceptedPublisherId")} owner {Networking.GetOwner(MainBall(c).gameObject)?.playerId} pending {MainBall(c).GetProgramVariable("_pending")} at {MainBall(c).transform.position.ToString("F2")};")) + ")", 10);
            Record($"play {number}: player {to} holds the throw", "-",
                $"{time:0.000}, the receiver's client touches bases {Call(BaseTouch(to), "GetTouchMask")} (bit 1 = 1B), the runner's {Call(BaseTouch(LocalId), "GetTouchMask")}");
            Hands(to, PositionOf(to) + Vector3.up * 1.2f);
            received(time);
        }

        // The holder touches the runner with the ball (in the glove or the bare hand) from beside
        // it; the fielder's client detects the contact. The hands come away afterwards.
        IEnumerator Tag(int number, int id, Action<double> tagged)
        {
            var detector = TagDetector(id);
            int contacts = (int)Call(detector, "GetContactCount"), releases = (int)Call(detector, "GetReleaseCount");
            var runner = PositionOf(LocalId);
            var side = Flat(PositionOf(id) - runner);
            MovePlayer(id, runner + (side.sqrMagnitude > 0.01f ? side.normalized : Vector3.right) * 0.6f, runner);
            double time = 0;
            yield return Await($"play {number}: player {id} tags the runner", () =>
            {
                Hands(id, PositionOf(LocalId) + Vector3.up * 0.8f);
                if ((int)Call(detector, "GetContactCount") > contacts) time = Networking.GetServerTimeInSeconds();
                return time > 0;
            }, () => $"armed {Call(detector, "IsArmed")}, contacts {Call(detector, "GetContactCount")}, holder {Call(MainBall(id), "ConfirmedHolderId")} " +
                $"mode {Call(MainBall(id), "ConfirmedHoldMode")}, ball {MainBall(id).transform.position}, runner {PositionOf(LocalId)}", 10);
            Record($"play {number}: player {id} touched the runner", "-", time.ToString("0.000"));
            Hands(id, PositionOf(id) + Vector3.up * 3f);
            yield return Await($"play {number}: player {id}'s tag released", () => (int)Call(detector, "GetReleaseCount") > releases, null, 5);
            Hands(id, PositionOf(id) + Vector3.up * 1.2f);
            tagged(time);
        }

        // What ThrowAim decided on the thrower's client, for a throw that goes astray.
        void RecordRelease(int number, int from, Vector3 direction)
        {
            var throwBall = MainBall(from);
            var aim = throwBall.GetProgramVariable("throwAim") as UdonBehaviour;
            var hand = Player(from).GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position;
            string Field(string f) => aim ? $"{aim.GetProgramVariable(f)}" : "-";
            Record($"play {number}: player {from}'s release", $"toward {direction}",
                $"aim {(aim ? aim.name : "none")} thrown {Field("releaseThrown")} arm {Field("releaseArmSpeed")} target {Field("selectedTarget")} " +
                $"velocity {Field("releaseVelocity")} ball velocity {throwBall.GetComponent<Rigidbody>().velocity} at {throwBall.transform.position}, right hand {hand}; " +
                $"player mode {Field("_playerMode")} pitcher mode {Field("_pitcherMode")} origin {Field("_origin")} miss {Field("releaseMiss")}; targets " +
                (aim ? string.Join(", ", Enumerable.Range(0, ((string[])aim.GetProgramVariable("_targetNames")).Length).Select(i =>
                    $"{i} {((string[])aim.GetProgramVariable("_targetNames"))[i]} valid {((bool[])aim.GetProgramVariable("_markerValid"))[i]} " +
                    $"at {((Vector3[])aim.GetProgramVariable("_targetPositions"))[i]} marker {((Vector3[])aim.GetProgramVariable("_markerPositions"))[i]}")) : "-"));
        }

        // Between ThrowAim's slow (5) and fast (20 m/s) arm: a throw of about 100 km/h.
        const float ThrowArmSpeed = 12f;

        // The fielder's own client holds the ball (its local hold, or the confirmed one): the
        // catch as the fielder's client logs it, a round trip before the master confirms it.
        bool HoldsOnOwnClient(int id) =>
            ((int)Call(MainBall(id), "LocalHoldState") != 0 && Equals(Call(MainBall(id), "LocalHolderId"), id)) || Equals(Call(MainBall(id), "ConfirmedHolderId"), id);

        bool RunnerTouches(int baseIndex) => ((int)Call(BaseTouch(LocalId), "GetTouchMask") & (1 << baseIndex)) != 0;

        // ---------------------------------------------------------------- batted balls

        Vector3 FirstLine => Flat(first - home).normalized;
        Vector3 GrounderTo(Vector3 spot, float speed) => Flat(spot - home).normalized * speed + Vector3.down * 3f;

        // ---------------------------------------------------------------- the case

        IEnumerator PracticeFielding(Net net)
        {
            using (pose = new ScenarioPose())
            {
                yield return SetUpFielding(net);
                double fielded = 0, force = 0, tagged = 0, caught = 0;
                Window w;
                var stopShort = home + FirstLine * (BaseDistance - 3f);
                var midway = home + FirstLine * (BaseDistance * 0.5f);

                // 1. Grounder to 2B, thrown to 1B on the bag while the batter-runner is still short of it.
                yield return Pitched(1, GrounderTo(secondBasemanSpot, 20f));
                w = Open();
                runnerTarget = stopShort; runnerSpeed = 7f;
                yield return FieldGrounder(1, secondBasemanId, t => fielded = t);
                yield return ThrowBall(1, secondBasemanId, firstBasemanId, firstReceive, t => force = t);
                Assert.That(!RunnerTouches(1), "play 1: the runner stays short of first");
                yield return Close("play 1 force out at 1B", w, new Expected
                {
                    calls = new[] { (CallFair, fielded), (CallOut, force) }, effect = EffectOut, maskAfter = 0,
                });

                // 2. Grounder to P, who tags the runner stopped halfway to first with the ball in the glove.
                yield return Pitched(2, GrounderTo(pitcherSpot, 12f));
                w = Open();
                runnerTarget = midway; runnerSpeed = 7f;
                yield return FieldGrounder(2, pitcherId, t => fielded = t);
                yield return Await("play 2: the runner stopped halfway", () => runnerTarget == null, null, 10);
                yield return Tag(2, pitcherId, t => tagged = t);
                yield return Close("play 2 glove tag out", w, new Expected
                {
                    calls = new[] { (CallFair, fielded), (CallOut, tagged) }, effect = EffectOut, tag = tagged, maskAfter = 0,
                });

                // 3. The same, P taking the ball into the bare hand and tagging with that hand.
                yield return Pitched(3, GrounderTo(pitcherSpot, 12f));
                w = Open();
                runnerTarget = midway; runnerSpeed = 7f;
                yield return FieldGrounder(3, pitcherId, t => fielded = t);
                yield return TakeInHand(pitcherId, "play 3: P takes the ball in the bare hand");
                yield return Await("play 3: the runner stopped halfway", () => runnerTarget == null, null, 10);
                yield return Tag(3, pitcherId, t => tagged = t);
                yield return Close("play 3 bare-hand tag out", w, new Expected
                {
                    calls = new[] { (CallFair, fielded), (CallOut, tagged) }, effect = EffectOut, tag = tagged, maskAfter = 0,
                });

                // 4. A very high fly to 2B: the runner reaches first and waits on the bag before the
                // catch. First may not light at any time: the runner is not safe until the fly is decided.
                yield return Pitched(4, Flat(secondBasemanSpot - home).normalized * 4f + Vector3.up * 28f);
                w = Open();
                yield return RunTo("play 4: the runner reaches first", runnerOnFirst, 9f, firstBag);
                yield return Await("play 4: the runner's client touches first", () => RunnerTouches(1), null, 5);
                Assert.That(!Equals(Call(MainBall(secondBasemanId), "ConfirmedHolderId"), secondBasemanId), "play 4: the runner reached first before the catch");
                yield return CatchFly(4, secondBasemanId, t => caught = t);
                Assert.That(RunnerTouches(1), "play 4: the runner was on first at the catch");
                yield return Close("play 4 fly out, runner on first", w, new Expected
                {
                    calls = new[] { (CallOut, caught) }, effect = EffectOut, maskAfter = 0,
                });

                // 5. Grounder to 2B; the runner is on first before the throw arrives: SAFE.
                yield return Pitched(5, GrounderTo(secondBasemanSpot, 20f));
                w = Open();
                runnerTarget = runnerOnFirst; runnerSpeed = 9f;
                yield return FieldGrounder(5, secondBasemanId, t => fielded = t);
                yield return Await("play 5: the runner reaches first", () => runnerTarget == null, null, 10);
                SetFeet(LocalId, firstBag);
                yield return Await("play 5: the runner's client touches first", () => RunnerTouches(1), null, 5);
                yield return AwaitSeconds(1.0);
                yield return ThrowBall(5, secondBasemanId, firstBasemanId, firstReceive, t => force = t);
                yield return Close("play 5 safe at 1B", w, new Expected
                {
                    calls = new[] { (CallFair, fielded), (CallSafe, force) }, effect = EffectSafe, maskAfter = 1, lampEvent = force,
                });

                // 6. The same play: 1B tags the runner on the bag. The contact feedback only.
                w = Open();
                Assert.That(RunnerTouches(1), "play 6: the runner is on first");
                yield return Tag(6, firstBasemanId, t => tagged = t);
                Assert.That(RunnerTouches(1), "play 6: the runner stayed on first");
                yield return Close("play 6 tag on the bag", w, new Expected
                {
                    calls = new (int, double)[0], tag = tagged, maskAfter = 1,
                });

                // 7. The runner leads off toward second; 1B tags it off the bag: OUT.
                w = Open();
                var lead = new Vector3(firstBag.x, first.y, firstBag.z) + Flat(second - first).normalized * 2.5f;
                yield return RunTo("play 7: the runner leads off toward second", lead, 5f, lead);
                yield return Await("play 7: the runner's client is off first", () => !RunnerTouches(1), null, 5);
                yield return Tag(7, firstBasemanId, t => tagged = t);
                yield return Close("play 7 tag out off the bag", w, new Expected
                {
                    calls = new[] { (CallOut, tagged) }, effect = EffectOut, tag = tagged, maskAfter = 0, lampEvent = tagged,
                });
            }
            Finish();
        }
    }
}
