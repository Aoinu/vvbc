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
    // Every client shows the same holders in the same order, only the host decides and catches,
    // every client ends with the same plan table, and the practice umpire raises no review.
    public partial class BallparkTests
    {
        const int AiActorBase = 3000000, AiSlots = 20, AiRows = 8, AiHomeCatcher = AiActorBase + 11;
        const int AiPitches = 2, AiShots = 2;

        [Category("AiFielders"), ScenarioSeconds(420)] public IEnumerator F7_S1_AiFielders_CatchPitchesAndFieldKnocks() => AiFielders(Net.Agreement);
        [Category("AiFielders"), ScenarioSeconds(600)] public IEnumerator F7_S2_AiFielders_CatchPitchesAndFieldKnocks() => AiFielders(Net.Latency);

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

        void SampleAiHolders()
        {
            foreach (var id in Clients)
            {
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
            var reviews = Clients.ToDictionary(id => id, id => (int)Call(UmpireEngine(id), "GetReviewTotal"));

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
                float off = Vector3.Distance(Flat(feet), Flat(stations[role].position));
                var layers = (LayerMask)((UdonBehaviour)body).GetProgramVariable("groundLayers");
                bool ground = Physics.Raycast(feet + Vector3.up * 3f, Vector3.down, out var hit, 6f, layers, QueryTriggerInteraction.Ignore);
                Record($"AI role {role} at its station, on the ground", "within 0.5 m, 0.05 m", $"{off:0.00} m, {(ground ? Mathf.Abs(hit.point.y - feet.y).ToString("0.000") + " m" : "no ground")}");
                Assert.Less(off, 0.5f, $"AI role {role} stands at its station");
                Assert.That(ground && Mathf.Abs(hit.point.y - feet.y) < 0.05f, $"AI role {role} stands on the ground");
            }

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

            // The end: one plan everywhere, decided and caught by the host alone, and no review.
            yield return Await("every client ends with the same plan", () => { SampleAiHolders(); return Clients.Select(AiPlan).Distinct().Count() == 1; },
                () => string.Join(" | ", Clients.Select(id => id + ": " + AiPlan(id))), settle + 20);
            foreach (var id in Clients)
            {
                int decisions = (int)AiDirector(id).GetProgramVariable("decisions");
                int catches = (int)MainBall(id).GetProgramVariable("aiCatchCount");
                int raised = (int)Call(UmpireEngine(id), "GetReviewTotal") - reviews[id];
                bool host = id == LocalId;
                Record($"player {id} decisions / AI catches / reviews", host ? $">0 / >={AiPitches + AiShots} / 0" : "0 / 0 / 0", $"{decisions} / {catches} / {raised}");
                Assert.That(host ? decisions > 0 && catches >= AiPitches + AiShots : decisions == 0 && catches == 0, $"only the host decides and catches (player {id}: {decisions} decisions, {catches} catches)");
                Assert.AreEqual(0, raised, $"engine reviews on player {id}: {ReviewsSince(id, reviews[id])}");
            }
            Pass();
        }
    }
}
