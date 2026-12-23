using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace VVBC.Simulation
{
    // Issue #60: a recall while another player, or an AI actor, holds the ball. The client that held
    // it must not take the ball again before the recalled possession arrives: catching it again in
    // the glove it was dropped in, or the AI's throw, requested the ball moments after it was handed
    // over and split the views of the owner on devices (ball-owner-split.md). ClientSim Net loses no
    // ownership request, so what is checked is that no such request is made: after a client handled
    // the recall it publishes nothing and never shows its own hold, and every client ends with the
    // recalling player's possession and stays there.
    public partial class BallparkTests
    {
        const double RecallWatchSeconds = 2.0;
        const int RecallRounds = 3;

        [Category("Fielding"), ScenarioSeconds(240)] public IEnumerator F5_S1_Recall_WhileGloveHeld() => RecallWhileGloveHeld(Net.Agreement);
        [Category("Fielding"), ScenarioSeconds(300)] public IEnumerator F5_S2_Recall_WhileGloveHeld() => RecallWhileGloveHeld(Net.Latency);
        [Category("AiFielders"), ScenarioSeconds(300)] public IEnumerator F7_S1_Recall_WhileAiHeld() => RecallWhileAiHeld(Net.Agreement);
        [Category("AiFielders"), ScenarioSeconds(360)] public IEnumerator F7_S2_Recall_WhileAiHeld() => RecallWhileAiHeld(Net.Latency);

        // The two players recall the ball from each other's glove in turn.
        IEnumerator RecallWhileGloveHeld(Net net)
        {
            using (pose = new ScenarioPose())
            {
                condition = net;
                yield return Connect(net);
                yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning, Settle(net));
                ReadField();
                var spot = home + CenterField * 45f;
                var across = Flat(first - third).normalized * 8f;
                MovePlayer(LocalId, spot, spot + across);
                MovePlayer(RemoteId, spot + across, spot);
                yield return EquipGlove(LocalId);
                yield return EquipGlove(RemoteId);
                Hands(LocalId, spot + Vector3.up * 1.2f);
                Hands(RemoteId, spot + across + Vector3.up * 1.2f);
                yield return AwaitSeconds(0.5);

                yield return RecallAndWatch("first recall", LocalId, 0);
                int holder = LocalId;
                for (int round = 1; round <= RecallRounds * 2; round++)
                {
                    int by = holder == LocalId ? RemoteId : LocalId;
                    yield return RecallAndWatch($"recall {round}: player {by} from player {holder}'s glove", by, holder);
                    holder = by;
                }
                Pass();
            }
        }

        // The remote player recalls the ball from an AI fielder of the master (the director's host).
        IEnumerator RecallWhileAiHeld(Net net)
        {
            using (pose = new ScenarioPose())
            {
                aiFielders = true;
                condition = net;
                double settle = Settle(net);
                yield return Connect(net);
                yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning && v.ballHolder == 0, settle);
                ReadField();
                aiDirector = SceneProgram("AiDirectorBehaviour");
                Assert.That((bool)Call(AiDirector(LocalId), "IsHost"), "the master is the director's host");
                MovePlayer(LocalId, FielderBench, home);
                MovePlayer(RemoteId, FielderBench + Vector3.right * 1.5f, home);
                yield return EquipGlove(RemoteId);
                Hands(RemoteId, PositionOf(RemoteId) + Vector3.up * 1.2f);
                yield return Await("every client has the plan of eight fielders", () =>
                    Clients.All(id => Enumerable.Range(0, AiRows).All(r => (int)Call(AiDirector(id), "GetRow", r) != 0)), null, settle);

                var equipment = At("VVBCMainMenu/Menu/Logic/PracticeEquipment", "PracticeEquipmentToggleBehaviour", LocalId);
                ((Toggle)equipment.GetProgramVariable("knockToggle")).isOn = true;
                yield return Agree("knock shown", v => v.knockShown && !v.machineShown && !v.knockRunning, settle);
                Call(KnockPanel(LocalId), "_Position5");
                Call(KnockPanel(LocalId), "_Grounder");
                yield return AwaitSeconds(net == Net.Latency ? 3 : 1);
                Call(KnockPanel(LocalId), "_Start");
                yield return Await("an AI fielder holds the ball on every client", () =>
                    Clients.All(id => IsAiActorId((int)Call(MainBall(id), "ConfirmedHolderId"))),
                    () => string.Join(" | ", Clients.Select(id => $"{id}: {Call(MainBall(id), "ConfirmedHolderId")}")), settle + 60);
                int actor = (int)Call(MainBall(LocalId), "ConfirmedHolderId");
                Call(KnockPanel(LocalId), "_Stop");
                yield return RecallAndWatch($"player {RemoteId} recalls from AI actor {actor}", RemoteId, LocalId);
                Pass();
            }
        }

        // 'by' recalls the ball. holder: the player whose client held it or decides for its AI
        // holder (0: nobody). From the frame that client's recall wait is seen it publishes nothing.
        IEnumerator RecallAndWatch(string label, int by, int holder)
        {
            double time = Networking.GetServerTimeInSeconds();
            Assert.That((bool)Call(MainBall(by), "RecallToLocalGlove", time), $"{label}: accepted");
            Record(label, "accepted", $"at {time:0.000}");
            var problems = new List<string>();
            bool followed = false;
            double converged = 0;
            bool Shows(int id) => Equals(Call(MainBall(id), "ConfirmedHolderId"), by);
            void Look()
            {
                if (converged == 0 && Clients.All(Shows)) converged = Networking.GetServerTimeInSeconds();
                if (holder == 0) return;
                var ball = MainBall(holder);
                if (!followed && ((bool)ball.GetProgramVariable("_recallWait") || Shows(holder))) followed = true;
                if (!followed || problems.Count > 0) return;
                if ((bool)ball.GetProgramVariable("_pending")) problems.Add("an unpublished action of its own");
                if (Equals(ball.GetProgramVariable("_acceptedPublisherId"), holder) && !(bool)ball.GetProgramVariable("_recallWait"))
                    problems.Add($"a state published by itself (kind {ball.GetProgramVariable("_acceptedKind")})");
                if (Equals(Call(ball, "LocalHolderId"), holder)) problems.Add("its own hold");
            }
            yield return Await($"{label}: every client shows the recalled possession", () => { Look(); return converged > 0; },
                () => string.Join(" | ", Clients.Select(id => $"{id}: {Call(MainBall(id), "ConfirmedHolderId")}")), Settle(condition));
            double until = Networking.GetServerTimeInSeconds() + RecallWatchSeconds;
            bool lost = false;
            yield return SoftAwait(() => { Look(); if (!Clients.All(Shows)) lost = true; return lost || Networking.GetServerTimeInSeconds() >= until; }, RecallWatchSeconds + 3);
            Record($"{label}: converged", $"player {by} holds the ball everywhere", $"{converged - time:0.000} s after the recall" + (lost ? ", then lost it" : ""));
            if (holder != 0) Record($"{label}: player {holder}'s client after the recall reached it", "takes nothing", problems.Count == 0 ? "takes nothing" : problems[0]);
            Assert.That(!lost, $"{label}: the clients did not stay on the recalled possession");
            Assert.That(problems.Count == 0, $"{label}: player {holder}'s client went on with {string.Join(", ", problems)}");
        }
    }
}
