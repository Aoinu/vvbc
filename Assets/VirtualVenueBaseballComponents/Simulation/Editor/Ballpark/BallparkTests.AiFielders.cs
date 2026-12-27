using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // F7: the AI fielders in practice mode on the main field (ai-fielders.md), with their default
    // duty (IF EMPTY: Home's C to RF are AI actors, nobody is registered). The master is the
    // director's host and operates the machines from the Main Menu; both players stand off the field.
    //
    // 1. Every client has the host's plan: eight actors at their stations, standing on the ground.
    // 2. The machine pitcher throws with nobody in the box: the AI catcher catches every pitch and
    //    lets the ball go before the machine needs it, so the next pitch leaves as scheduled.
    // 3. The automatic knock hits grounders to short: an AI fielder (never the catcher) fields
    //    each one and lets it go for the next shot.
    // 4. The knock hits a hard grounder through the hole between third and short: the infielders
    //    next to it go for it all the same (every client sees an infielder and an outfielder run
    //    for the ball at once) and an outfielder fields it.
    // 5. The master steps into the box and hits a machine pitch on the ground to short: with the
    //    batter-runner forced to first, the AI fielder that fields it throws to the AI first
    //    baseman on the bag (every client sees the fielder's Throw row, then the ball held at
    //    first), and the practice umpire calls FAIR and the force OUT on every client.
    // Where the scene's bodies carry an animated avatar (its Animator Controller has the Ready,
    // Catch and Throw states), the master's bodies are followed too: the catcher and a fielder
    // play the catch, and the fielder of step 5 plays the throw.
    // Every client shows the same holders in the same order, only the host decides and catches,
    // every client ends with the same plan table, and the practice umpire raises no review.
    public partial class BallparkTests
    {
        const int AiActorBase = 3000000, AiSlots = 20, AiRows = 8, AiHomeCatcher = AiActorBase + 11;
        const int AiPitches = 2, AiShots = 2;

        [Category("AiFielders"), ScenarioSeconds(540)] public IEnumerator F7_S1_AiFielders_CatchPitchesAndFieldKnocks() => AiFielders(Net.Agreement);
        [Category("AiFielders"), ScenarioSeconds(720)] public IEnumerator F7_S2_AiFielders_CatchPitchesAndFieldKnocks() => AiFielders(Net.Latency);

        static UdonBehaviour SceneProgram(string program)
        {
            var found = SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<UdonBehaviour>(true))
                .Where(u => u.programSource && u.programSource.name == program).ToArray();
            Assert.AreEqual(1, found.Length, program + " in the scene");
            return found[0];
        }

        UdonBehaviour aiDirector;
        UdonBehaviour AiDirector(int id) => In(aiDirector, id);
        UdonBehaviour KnockPanel(int id) => At("VVBCMainMenu/Menu/Logic/KnockPanel", "AutomaticKnockPanelBehaviour", id);
        UdonBehaviour UmpireEngine(int id) => At("MatchManager", "UmpireEngineBehaviour", id);

        static bool IsAiActorId(int id) => id >= AiActorBase && id < AiActorBase + AiSlots;

        // The plan table as one client has it.
        string AiPlan(int id)
        {
            var director = AiDirector(id);
            return Call(director, "GetRevision") + ": " + string.Join(",", Enumerable.Range(0, AiRows).Select(r =>
                Call(director, "GetRow", r) + "@" + ((double)Call(director, "GetRowStart", r)).ToString("0.000")));
        }

        // Per client, the ball's confirmed holder whenever it changes (sampled every frame).
        Dictionary<int, List<int>> aiHolders;
        // Per client, the infielders (1B .. SS) seen going for the ball while an outfielder did (step 4).
        Dictionary<int, HashSet<int>> aiAttempts;

        // Per client, the fielders (roles) seen with a Throw row (step 5).
        Dictionary<int, HashSet<int>> aiThrows;

        static int AiRowKind(int packed) => (packed >> 6) & 15;

        // The master's Home bodies' Animators by role, and the "role:State" pairs they were seen in.
        Dictionary<int, Animator> aiAnimators;
        HashSet<string> aiStates;
        // By role: whether the Animator was in Throw at the last sample, and how often it entered it (#38).
        readonly Dictionary<int, bool> aiInThrow = new Dictionary<int, bool>();
        readonly Dictionary<int, int> aiThrowEntries = new Dictionary<int, int>();
        static readonly string[] AiStateNames = { "Ready", "Catch", "Throw" };

        void SampleAiStates()
        {
            if (aiAnimators == null) return;
            foreach (var kv in aiAnimators)
            {
                if (!kv.Value.isActiveAndEnabled) continue;
                var info = kv.Value.GetCurrentAnimatorStateInfo(0);
                bool throwing = info.IsName("Throw");
                aiInThrow.TryGetValue(kv.Key, out bool wasThrowing);
                if (throwing && !wasThrowing)
                {
                    aiThrowEntries.TryGetValue(kv.Key, out int entries);
                    aiThrowEntries[kv.Key] = entries + 1;
                }
                aiInThrow[kv.Key] = throwing;
                foreach (var state in AiStateNames)
                    if (info.IsName(state) && aiStates.Add(kv.Key + ":" + state))
                        Record("the master sees an AI fielder's animation", "-", $"role {kv.Key} {state} at {Networking.GetServerTimeInSeconds():0.000}");
            }
        }

        void SampleAiHolders()
        {
            SampleAiStates();
            foreach (var id in Clients)
            {
                if (aiAttempts != null)
                {
                    // Rows 0..7 are C, 1B, 2B, 3B, SS, LF, CF, RF; kind 3 is Field.
                    var kinds = Enumerable.Range(0, AiRows).Select(r => AiRowKind((int)Call(AiDirector(id), "GetRow", r))).ToArray();
                    if (kinds.Skip(5).Any(k => k == 3))
                        for (int r = 1; r <= 4; r++)
                            if (kinds[r] == 3 && aiAttempts[id].Add(r + 1))
                                Record($"player {id} sees an infielder go for the ball with an outfielder", "-", $"role {r + 1} at {Networking.GetServerTimeInSeconds():0.000}");
                }
                if (aiThrows != null)
                    for (int r = 0; r < AiRows; r++)
                        // Kind 6 is Throw.
                        if (AiRowKind((int)Call(AiDirector(id), "GetRow", r)) == 6 && aiThrows[id].Add(r + 1))
                            Record($"player {id} sees an AI fielder throw", "-", $"role {r + 1} at {Networking.GetServerTimeInSeconds():0.000}");
                int holder = (int)Call(MainBall(id), "ConfirmedHolderId");
                var seen = aiHolders[id];
                if (seen.Count > 0 && seen[seen.Count - 1] == holder) continue;
                seen.Add(holder);
                if (holder != 0) Record($"player {id} sees the ball held", "-", $"{holder} at {Networking.GetServerTimeInSeconds():0.000}");
            }
        }

        // The AI holds every client saw since the last reset, in order.
        string AiHolds(int id) => string.Join(",", aiHolders[id].Where(h => h != 0));
        int AiHoldCount(int id) => aiHolders[id].Count(h => h != 0);

        // Every client saw `count` holds, each by an AI actor the expectation accepts, the ball is
        // free again everywhere, and every client saw the same holders in the same order.
        IEnumerator AiHoldsAgree(string label, int count, Func<int, bool> expected, double timeoutSeconds)
        {
            yield return Await(label, () =>
            {
                SampleAiHolders();
                return Clients.All(id => AiHoldCount(id) >= count && aiHolders[id][aiHolders[id].Count - 1] == 0) && Clients.Select(AiHoldCount).Distinct().Count() == 1;
            }, () => string.Join(" | ", Clients.Select(id => id + ": " + string.Join(",", aiHolders[id]))), timeoutSeconds);
            string first = AiHolds(LocalId);
            foreach (var id in Clients)
            {
                Record($"{label}: player {id}", first, AiHolds(id));
                Assert.AreEqual(first, AiHolds(id), $"{label}: holders seen by player {id}");
                Assert.That(aiHolders[id].Where(h => h != 0).All(expected), $"{label}: an unexpected holder on player {id}: {AiHolds(id)}");
            }
        }

        IEnumerator AiFielders(Net net)
        {
            aiFielders = true;
            condition = net;
            double settle = Settle(net);
            yield return Connect(net);
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning && v.ballHolder == 0, settle);
            ReadField();
            aiDirector = SceneProgram("AiDirectorBehaviour");
            MovePlayer(LocalId, FielderBench, home);
            MovePlayer(RemoteId, FielderBench + Vector3.right * 1.5f, home);
            var reviews = Clients.ToDictionary(id => id, id => (int)Call(UmpireEngine(id), "GetNoteTotal"));

            // 1. The plan.
            Record("director host", "player " + LocalId, Clients.Where(id => (bool)Call(AiDirector(id), "IsHost")).Select(id => "player " + id).DefaultIfEmpty("nobody").Aggregate((a, b) => a + ", " + b));
            Assert.That((bool)Call(AiDirector(LocalId), "IsHost") && !(bool)Call(AiDirector(RemoteId), "IsHost"), "the master is the director's only host");
            yield return Await("every client has the plan of eight fielders", () =>
                Clients.All(id => Enumerable.Range(0, AiRows).All(r => (int)Call(AiDirector(id), "GetRow", r) != 0)) &&
                Clients.Select(AiPlan).Distinct().Count() == 1,
                () => string.Join(" | ", Clients.Select(id => id + ": " + AiPlan(id))), settle);
            yield return AwaitSeconds(2);
            var bodies = ((Component[])aiDirector.GetProgramVariable("bodies")).ToArray();
            var stations = (Transform[])aiDirector.GetProgramVariable("stations");
            for (int role = 1; role <= AiRows; role++)
            {
                var body = bodies[10 + role];
                Assert.That(body && body.gameObject.activeInHierarchy, $"the body of Home's role {role} is shown");
                var feet = body.transform.position;
                // The director's own station: the catcher's is derived from the plate (catcherStationDepth).
                float off = Vector3.Distance(Flat(feet), Flat((Vector3)Call(aiDirector, "GetStation", role)));
                var layers = (LayerMask)((UdonBehaviour)body).GetProgramVariable("groundLayers");
                bool ground = Physics.Raycast(feet + Vector3.up * 3f, Vector3.down, out var hit, 6f, layers, QueryTriggerInteraction.Ignore);
                Record($"AI role {role} at its station, on the ground", "within 0.5 m, 0.05 m", $"{off:0.00} m, {(ground ? Mathf.Abs(hit.point.y - feet.y).ToString("0.000") + " m" : "no ground")}");
                Assert.Less(off, 0.5f, $"AI role {role} stands at its station");
                Assert.That(ground && Mathf.Abs(hit.point.y - feet.y) < 0.05f, $"AI role {role} stands on the ground");
            }

            aiStates = new HashSet<string>();
            aiAnimators = new Dictionary<int, Animator>();
            for (int role = 1; role <= AiRows; role++)
            {
                var animator = bodies[10 + role].GetComponentInChildren<Animator>(true);
                if (animator && animator.runtimeAnimatorController && AiStateNames.All(n => animator.HasState(0, Animator.StringToHash(n)))) aiAnimators[role] = animator;
            }
            Record("AI bodies with an animated avatar", "-", aiAnimators.Count.ToString());

            // 2. The machine pitcher and the AI catcher.
            aiHolders = Clients.ToDictionary(id => id, id => new List<int>());
            yield return OpenBattingPitcherPage(LocalId);
            yield return SetToggle(PitcherDisplay, true, LocalId);
            yield return Agree("DISPLAY ON: machine shown", v => v.machineShown && !v.knockShown && !v.pitcherRunning, settle);
            yield return Click(PitcherStartStop, LocalId);
            yield return Agree("START: running", v => v.pitcherRunning, settle);
            var released = Clients.ToDictionary(id => id, id => new List<double>());
            yield return Await($"{AiPitches + 1} pitches released on every client", () =>
            {
                SampleAiHolders();
                foreach (var id in Clients)
                {
                    double start = View(id).releasedStart;
                    var seen = released[id];
                    if (start != 0 && (seen.Count == 0 || !SameTime(seen[seen.Count - 1], start))) seen.Add(start);
                }
                return released.Values.All(s => s.Count >= AiPitches + 1);
            }, () => string.Join(" | ", released.Select(kv => kv.Key + ": " + string.Join(", ", kv.Value.Select(s => s.ToString("0.000"))))), settle + 60);
            yield return Click(PitcherStartStop, LocalId);
            yield return Agree("STOP: stopped", v => !v.pitcherRunning, settle);
            yield return AiHoldsAgree("the AI catcher caught the pitches", AiPitches, h => h == AiHomeCatcher, settle + 20);
            foreach (var id in Clients)
            {
                var own = released[id].Take(AiPitches + 1).ToArray();
                Record($"player {id} released the schedules", string.Join(", ", released[LocalId].Take(AiPitches + 1).Select(s => s.ToString("0.000"))), string.Join(", ", own.Select(s => s.ToString("0.000"))));
                Assert.That(released[LocalId].Take(AiPitches + 1).Zip(own, SameTime).All(same => same), $"the same pitches on player {id}: the catcher's ball never held one up");
            }
            yield return SetToggle(PitcherDisplay, false, LocalId);
            yield return Agree("DISPLAY OFF", v => !v.machineShown && v.ballHolder == 0, settle);

            // 3. The automatic knock: grounders to short.
            aiHolders = Clients.ToDictionary(id => id, id => new List<int>());
            var equipment = At("VVBCMainMenu/Menu/Logic/PracticeEquipment", "PracticeEquipmentToggleBehaviour", LocalId);
            var knockToggle = (Toggle)equipment.GetProgramVariable("knockToggle");
            Assert.That(knockToggle, "the knock DISPLAY toggle");
            knockToggle.isOn = true;
            Record("toggle knock DISPLAY", "True", "player " + LocalId);
            yield return Agree("knock shown", v => v.knockShown && !v.machineShown && !v.knockRunning, settle);
            Call(KnockPanel(LocalId), "_Position5");
            Call(KnockPanel(LocalId), "_Grounder");
            yield return AwaitSeconds(net == Net.Latency ? 3 : 1);
            Call(KnockPanel(LocalId), "_Start");
            yield return Agree("knock running", v => v.knockRunning, settle);
            yield return AiHoldsAgree("AI fielders fielded the knocks", AiShots, h => IsAiActorId(h) && h != AiHomeCatcher, settle + 120);
            Call(KnockPanel(LocalId), "_Stop");
            yield return Agree("knock stopped", v => !v.knockRunning, settle);

            // 4. A hard grounder through the hole between third and short (the knock's own range
            // request, as its panel's sliders send it: 180 km/h, 7 degrees left of the SS preset).
            yield return Await("the ball is free and the fielders are back", () => { SampleAiHolders(); return Clients.All(id => View(id).ballHolder == 0 &&
                Enumerable.Range(0, AiRows).All(r => AiRowKind((int)Call(AiDirector(id), "GetRow", r)) == 1)); }, () => string.Join(" | ", Clients.Select(id => id + ": " + AiPlan(id))), settle + 30);
            aiHolders = Clients.ToDictionary(id => id, id => new List<int>());
            aiAttempts = Clients.ToDictionary(id => id, id => new HashSet<int>());
            const float hardKmh = 180f;
            float direction = ((float)Call(Knock(LocalId), "Setting", 2) + (float)Call(Knock(LocalId), "Setting", 7)) / 2f - 7f;
            Call(Knock(LocalId), "RequestRange", 0, hardKmh, hardKmh);
            Call(Knock(LocalId), "RequestRange", 2, direction, direction);
            // The preset's middle, not a draw: the bounce decides whether the ball stays within the
            // infielders' reach height and so whether one of them goes for it.
            const float angle = -5f, rpm = 1200f, roll = 180f;
            Call(Knock(LocalId), "RequestRange", 1, angle, angle);
            Call(Knock(LocalId), "RequestRange", 3, rpm, rpm);
            Call(Knock(LocalId), "RequestRange", 4, roll, roll);
            var hard = new[] { hardKmh, angle, direction, rpm, roll };
            yield return Await("every client has the hard grounder's settings", () => Clients.All(id => Enumerable.Range(0, 5).All(i =>
                Mathf.Abs((float)Call(Knock(id), "Setting", i) - hard[i]) < 0.01f && Mathf.Abs((float)Call(Knock(id), "Setting", i + 5) - hard[i]) < 0.01f)),
                () => string.Join(" | ", Clients.Select(id => $"{id}: {Call(Knock(id), "Setting", 0)}-{Call(Knock(id), "Setting", 5)} km/h, {Call(Knock(id), "Setting", 2)}..{Call(Knock(id), "Setting", 7)} deg")), settle);
            Record("hard grounder", "180 km/h through the hole", $"{hardKmh} km/h, direction {direction:0.0}");
            Call(KnockPanel(LocalId), "_Start");
            yield return Agree("knock running", v => v.knockRunning, settle);
            yield return AiHoldsAgree("an outfielder fielded the grounder through the infield", 1, h => h >= AiActorBase + 16 && h <= AiActorBase + 18, settle + 120);
            Call(KnockPanel(LocalId), "_Stop");
            yield return Agree("knock stopped", v => !v.knockRunning, settle);
            foreach (var id in Clients)
            {
                Record($"player {id} saw infielders go for the ball", "at least one of 3B (4), SS (5)", aiAttempts[id].Count == 0 ? "none" : string.Join(",", aiAttempts[id].OrderBy(r => r)));
                Assert.That(aiAttempts[id].Count > 0, $"player {id} saw no infielder go for the ball that went through");
                Assert.That(aiAttempts[id].SetEquals(aiAttempts[LocalId]), $"player {id} saw other infielders go than the host");
            }
            aiAttempts = null;

            // 5. A hit with a batter-runner: fielded, thrown to first, the force out.
            yield return Await("the ball is free and the fielders are back", () => { SampleAiHolders(); return Clients.All(id => View(id).ballHolder == 0 &&
                Enumerable.Range(0, AiRows).All(r => AiRowKind((int)Call(AiDirector(id), "GetRow", r)) == 1)); }, () => string.Join(" | ", Clients.Select(id => id + ": " + AiPlan(id))), settle + 30);
            knockToggle.isOn = false;
            Record("toggle knock DISPLAY", "False", "player " + LocalId);
            yield return Agree("knock hidden", v => !v.knockShown && !v.knockRunning, settle);
            yield return SetToggle(PitcherDisplay, true, LocalId);
            yield return Agree("DISPLAY ON: machine shown", v => v.machineShown && !v.knockShown && !v.pitcherRunning, settle);
            batterId = ownerId = LocalId;
            otherId = RemoteId;
            displays = CountDisplays();
            StartObserving();
            yield return EnterBox(batterId);
            aiHolders = Clients.ToDictionary(id => id, id => new List<int>());
            aiThrows = Clients.ToDictionary(id => id, id => new HashSet<int>());
            aiThrowEntries.Clear();
            var heardBefore = Clients.ToDictionary(id => id, id => heard[id].Count);
            ResetFlight();
            PlateContact contact = null;
            yield return ReleaseMachinePitch(1, () => contact = RegisterContact(1, Step.FairGrounder, NormalLead,
                Flat(stations[5].position - home).normalized * 22f + Vector3.down * 3f));
            yield return ContactResult(contact);
            yield return MachineStopped(1);
            const int aiFirstBaseman = AiActorBase + 12;
            yield return AiHoldsAgree("the fielded hit went to first", 2, IsAiActorId, settle + 60);
            string Calls(int id) => string.Join(" ", heard[id].Skip(heardBefore[id]).Select(c => CallName(c.value)));
            yield return Await("every client heard FAIR and OUT", () => { SampleAiHolders(); return Clients.All(id => Calls(id) == "FAIR OUT"); },
                () => string.Join(" | ", Clients.Select(id => id + ": " + Calls(id))), settle + 10);
            foreach (var id in Clients)
            {
                var held = aiHolders[id].Where(h => h != 0).ToArray();
                Record($"player {id} saw the fielder, then the first baseman hold the ball", $"an infielder or P, then {aiFirstBaseman}", string.Join(",", held));
                Assert.That(held.Length == 2 && held[0] != aiFirstBaseman && held[0] != AiHomeCatcher && held[1] == aiFirstBaseman,
                    $"player {id}: the ball went {string.Join(",", held)}, not from the fielder to the first baseman");
                Record($"player {id} saw the fielder's Throw row", "role " + (held[0] - AiActorBase - 10), aiThrows[id].Count == 0 ? "none" : string.Join(",", aiThrows[id].OrderBy(r => r)));
                Assert.That(aiThrows[id].SetEquals(new[] { held[0] - AiActorBase - 10 }), $"player {id} saw the Throw rows of {string.Join(",", aiThrows[id])}");
                Record($"player {id} heard", "FAIR OUT", Calls(id));
            }
            if (aiAnimators.Count == AiRows)
            {
                int thrower = aiHolders[LocalId].First(h => h != 0) - AiActorBase - 10;
                string[] expected = { "1:Catch", thrower + ":Catch", thrower + ":Throw", "2:Catch", "2:Ready" };
                Record("the fielders' animations on the master", string.Join(", ", expected), string.Join(", ", aiStates.OrderBy(x => x)));
                foreach (var state in expected) Assert.That(aiStates.Contains(state), $"the master never saw the animation {state}: {string.Join(", ", aiStates.OrderBy(x => x))}");
                // One throw, one throwing motion (#38).
                aiThrowEntries.TryGetValue(thrower, out int throwEntries);
                Record("the thrower's Animator entered Throw", "1 time", throwEntries + " time(s)");
                Assert.AreEqual(1, throwEntries, $"the thrower (role {thrower}) started the throwing motion {throwEntries} times for one throw");
            }
            aiThrows = null;
            MovePlayer(LocalId, FielderBench, home);
            yield return SetToggle(PitcherDisplay, false, LocalId);
            yield return Agree("DISPLAY OFF", v => !v.machineShown && v.ballHolder == 0, settle);

            // The end: one plan everywhere, decided and caught by the host alone, and no review.
            yield return Await("every client ends with the same plan", () => { SampleAiHolders(); return Clients.Select(AiPlan).Distinct().Count() == 1; },
                () => string.Join(" | ", Clients.Select(id => id + ": " + AiPlan(id))), settle + 20);
            foreach (var id in Clients)
            {
                int decisions = (int)AiDirector(id).GetProgramVariable("decisions");
                int catches = (int)MainBall(id).GetProgramVariable("aiCatchCount");
                int raised = (int)Call(UmpireEngine(id), "GetNoteTotal") - reviews[id];
                bool host = id == LocalId;
                Record($"player {id} decisions / AI catches / reviews", host ? $">0 / >={AiPitches + AiShots + 3} / 0" : "0 / 0 / 0", $"{decisions} / {catches} / {raised}");
                Assert.That(host ? decisions > 0 && catches >= AiPitches + AiShots + 3 : decisions == 0 && catches == 0, $"only the host decides and catches (player {id}: {decisions} decisions, {catches} catches)");
                Assert.AreEqual(0, raised, $"engine notes on player {id}: {ReviewsSince(id, reviews[id])}");
            }
            Pass();
        }

        // F7: the first step and the reset in practice (ai-fielders.md, 2026-12-22). The knock hits
        // flies beside the left fielder, one after the other. On the master's screen the outfielder
        // who goes for one stands still (no step, no turn, no running animation) until its reaction
        // time is over and runs then; when the knock takes the ball for its next shot everybody is
        // at their station at once, so each shot finds them there. Every client has the same plan.
        [Category("AiFielders"), ScenarioSeconds(420)] public IEnumerator F7_S1_AiFielders_FirstStepAndPracticeReset()
        {
            const int shots = 3;
            aiFielders = true;
            condition = Net.Agreement;
            double settle = Settle(Net.Agreement);
            yield return Connect(Net.Agreement);
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning && v.ballHolder == 0, settle);
            ReadField();
            aiDirector = SceneProgram("AiDirectorBehaviour");
            MovePlayer(LocalId, FielderBench, home);
            MovePlayer(RemoteId, FielderBench + Vector3.right * 1.5f, home);
            var director = AiDirector(LocalId);
            yield return Await("every client has the plan of eight fielders", () =>
                Clients.All(id => Enumerable.Range(0, AiRows).All(r => (int)Call(AiDirector(id), "GetRow", r) != 0)) &&
                Clients.Select(AiPlan).Distinct().Count() == 1, () => string.Join(" | ", Clients.Select(id => id + ": " + AiPlan(id))), settle);
            yield return AwaitSeconds(2);
            var bodies = ((Component[])aiDirector.GetProgramVariable("bodies")).ToArray();
            var feet = Enumerable.Range(1, AiRows).Select(role => bodies[10 + role].transform).ToArray();
            var station = Enumerable.Range(1, AiRows).Select(role => Flat((Vector3)Call(aiDirector, "GetStation", role))).ToArray();
            var animators = Enumerable.Range(1, AiRows).Select(role => ((UdonBehaviour)bodies[10 + role]).GetProgramVariable("animator") as Animator).ToArray();
            var speedNames = Enumerable.Range(1, AiRows).Select(role => ((UdonBehaviour)bodies[10 + role]).GetProgramVariable("speedParameter") as string).ToArray();
            float reaction = (float)aiDirector.GetProgramVariable("outfieldReactionSeconds");

            var equipment = At("VVBCMainMenu/Menu/Logic/PracticeEquipment", "PracticeEquipmentToggleBehaviour", LocalId);
            var knockToggle = (Toggle)equipment.GetProgramVariable("knockToggle");
            knockToggle.isOn = true;
            yield return Agree("knock shown", v => v.knockShown && !v.knockRunning, settle);
            Call(KnockPanel(LocalId), "_Position6");
            Call(KnockPanel(LocalId), "_Fly");
            yield return AwaitSeconds(1);
            float direction = ((float)Call(Knock(LocalId), "Setting", 2) + (float)Call(Knock(LocalId), "Setting", 7)) / 2f + 8f;
            Call(Knock(LocalId), "RequestRange", 2, direction, direction);
            // The shortest reset after a catch: the next shot is prepared while the fielder walks back.
            Call(Knock(LocalId), "RequestSetting", 11, 0.5f);
            yield return Await("every client has the direction", () => Clients.All(id => Mathf.Abs((float)Call(Knock(id), "Setting", 2) - direction) < 0.01f && Mathf.Abs((float)Call(Knock(id), "Setting", 11) - 0.5f) < 0.01f), null, settle);

            // Per shot: the outfielder's row index, its start, and what the master saw before and after it.
            var starts = new List<double>();
            var log = new List<string>();
            var problems = new List<string>();
            var last = feet.Select(f => Flat(f.position)).ToArray();
            int jumps = 0, waiting = 0, running = 0, row = -1;
            Vector3 stood = Vector3.zero;
            Quaternion faced = Quaternion.identity;
            double lastFrame = Networking.GetServerTimeInSeconds();
            void Sample()
            {
                double now = Networking.GetServerTimeInSeconds();
                if (now == lastFrame) return;
                float frame = Mathf.Max(0.001f, (float)(now - lastFrame));
                lastFrame = now;
                for (int r = 0; r < AiRows; r++)
                {
                    var at = Flat(feet[r].position);
                    float step = (at - last[r]).magnitude;
                    if (step > 1f && step > 12f * frame)
                    {
                        jumps++;
                        float off = (at - station[r]).magnitude;
                        log.Add($"role {r + 1} put back {step:0.0} m at {now:0.000}, {off:0.00} m from its station");
                        if (off > 0.1f) problems.Add($"role {r + 1} jumped {step:0.0} m to {off:0.00} m from its station");
                    }
                    last[r] = at;
                }
                for (int r = 5; r < AiRows; r++)
                {
                    if (AiRowKind((int)Call(director, "GetRow", r)) != 3) continue;
                    double start = (double)Call(director, "GetRowStart", r);
                    // The first row of a shot starts in the future; a replan on the run does not.
                    if (start > now + 0.2 && (starts.Count == 0 || start > starts[starts.Count - 1] + 1.0))
                    {
                        starts.Add(start);
                        row = r;
                        stood = last[r];
                        faced = feet[r].rotation;
                        waiting = running = 0;
                        float farthest = Enumerable.Range(0, AiRows).Max(i => (last[i] - station[i]).magnitude);
                        log.Add($"shot {starts.Count}: role {r + 1} waits {start - now:0.000} s from {now:0.000}; everybody within {farthest:0.00} m of their station");
                        if (start - now < reaction - 0.15 || start - now > reaction + 0.02) problems.Add($"shot {starts.Count}: a wait of {start - now:0.000} s");
                        if (farthest > 0.6f) problems.Add($"shot {starts.Count}: a fielder {farthest:0.00} m from its station");
                    }
                }
                if (row < 0) return;
                double since = now - starts[starts.Count - 1];
                float speed = animators[row] && !string.IsNullOrEmpty(speedNames[row]) ? animators[row].GetFloat(speedNames[row]) : -1f;
                if (since < -0.03)
                {
                    waiting++;
                    float moved = (last[row] - stood).magnitude, turned = Quaternion.Angle(faced, feet[row].rotation);
                    // The frame that applies the row may still show the one before.
                    if (moved > 0.02f || turned > 3f || (waiting > 1 && speed > 0.01f)) problems.Add($"shot {starts.Count}, {since:0.000} s: moved {moved:0.00} m, turned {turned:0} deg, Speed {speed:0.0}");
                }
                else if (since > 0.15 && since < 0.4 && AiRowKind((int)Call(director, "GetRow", row)) == 3)
                {
                    running++;
                    if ((last[row] - stood).magnitude < 0.2f || (speed >= 0f && speed < 2.9f)) problems.Add($"shot {starts.Count}, {since:0.000} s: not running ({(last[row] - stood).magnitude:0.00} m, Speed {speed:0.0})");
                    if (running == 1) log.Add($"shot {starts.Count}: stood for {waiting} frames, then ran: {(last[row] - stood).magnitude:0.00} m after {since:0.000} s, Speed {speed:0.0}");
                }
            }
            Call(KnockPanel(LocalId), "_Start");
            double enough = 0;
            yield return Await($"{shots} flies", () =>
            {
                Sample();
                if (starts.Count < shots) return false;
                if (enough == 0) enough = starts[starts.Count - 1] + 0.6;
                return Networking.GetServerTimeInSeconds() > enough;
            }, () => string.Join("; ", log), settle + 150);
            Call(KnockPanel(LocalId), "_Stop");
            foreach (var line in log) Record("first step and reset", "-", line);
            Record("problems", "none", problems.Count == 0 ? "none" : problems.Count + ": " + string.Join("; ", problems.Take(8)));
            Record("fielders put back at once", ">0", jumps.ToString());
            Assert.AreEqual(0, problems.Count, string.Join("; ", problems.Take(8)));
            Assert.That(jumps > 0, "no fielder was put back at once in " + shots + " shots: " + string.Join("; ", log));
            yield return Agree("knock stopped", v => !v.knockRunning, settle);
            yield return Await("every client ends with the same plan", () => Clients.Select(AiPlan).Distinct().Count() == 1,
                () => string.Join(" | ", Clients.Select(id => id + ": " + AiPlan(id))), settle + 20);
            Pass();
        }
    }
}
