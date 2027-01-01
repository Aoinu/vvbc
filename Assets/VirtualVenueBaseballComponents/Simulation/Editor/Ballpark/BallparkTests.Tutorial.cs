using VRC.SDK3.ClientSim;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ClientSimNet;
using NUnit.Framework;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // The tutorial (tutorial.md) must not reach the field: its training assist is gone from a player
    // in the match, whatever way they came, judged by the values in force and never by the flag;
    // and nothing of a player's tutorial shows in another's match.
    public partial class BallparkTests
    {
        const string TutorialPath = TutorialRoot + "/Tutorial";
        static readonly Vector3 FieldingSpot = new Vector3(-6.95f, 0f, 6.5f), BattingSpot = new Vector3(-3.3f, 0f, 7.1f), PitchingSpot = new Vector3(2.05f, 0.3f, 7.7f), PerkSpot = new Vector3(6.75f, 0f, 6f);

        [Category("Tutorial"), ScenarioSeconds(300)] public IEnumerator F6_S1_Tutorial_AssistNeverReachesAMatch() => AssistNeverReachesAMatch(Net.Agreement);
        [Category("Tutorial"), ScenarioSeconds(420)] public IEnumerator F6_S2_Tutorial_AssistNeverReachesAMatch() => AssistNeverReachesAMatch(Net.Latency);
        [Category("Tutorial"), ScenarioSeconds(300)] public IEnumerator F6_S1_Tutorial_PartsAreEachPlayersOwn() => PartsAreEachPlayersOwn();
        [Category("Tutorial"), ScenarioSeconds(180)] public IEnumerator F6_S1_Tutorial_GloveFollowsTheLesson() => GloveFollowsTheLesson();
        [Category("Tutorial"), ScenarioSeconds(180)] public IEnumerator F6_S1_Tutorial_ReleasePlateIsPointedAt() => ReleasePlateIsPointedAt();
        [Category("Tutorial"), ScenarioSeconds(180)] public IEnumerator F6_S1_Tutorial_PartnerThrowsAfterEveryCatch() => PartnerThrowsAfterEveryCatch();

        UdonBehaviour TutorialOf(int id) => At(TutorialPath + "/Room", "TutorialBehaviour", id);
        UdonBehaviour PerksOf(int id) => In(PlayerProgram(Player(id), "PlayerPerkBehaviour"), id);

        // Every ability as it is in force, with what the bat, the glove, the ball and the mound reported.
        string PerkValues(int id)
        {
            var perks = PerksOf(id);
            int abilities = ((float[])perks.GetProgramVariable("_statFinal")).Length;
            return string.Join(";", Enumerable.Range(0, abilities).Select(a => $"{a}:{Call(perks, "GetFactor", a):0.####}/{Call(perks, "GetEffectValue", a):0.####}/{Call(perks, "HasEffect", a)}/{Call(perks, "GetStage", a)}")) +
                $" homing {Call(perks, "GetHomingRate"):0.####}";
        }

        string Selection(int id) => string.Join(",", (int[])Call(PerksOf(id), "GetSelectedPerks")) + " rev " + Call(PerksOf(id), "GetRevision");

        void EnterTutorial(int id, Vector3 spot)
        {
            var room = TutorialOf(id);
            MovePlayer(id, room.transform.TransformPoint(spot), room.transform.TransformPoint(spot + Vector3.forward));
        }

        // A puppet has no collider, so its room is woken as the trigger wakes the master's (which is never
        // woken here). GetPosition follows a puppet's teleport only once its pose has arrived.
        IEnumerator InTheRoom(string label, int id)
        {
            var room = TutorialOf(id);
            if (id != LocalId)
            {
                yield return Await(label + ": in the room on their own client",
                    () => (bool)Call(room, "InRoom", room.transform.InverseTransformPoint(Player(id).GetPosition())), () => Player(id).GetPosition().ToString(), 5);
                RunAs(id, room, () => Call(room, "Wake"));
            }
            yield return Await(label + ": the room runs", () => (bool)Call(room, "IsRunning") && (int)Call(room, "Place") >= 0,
                () => $"running {Call(room, "IsRunning")}, place {Call(room, "Place")}, at {PositionOf(id)}", 5);
        }

        IEnumerator Assisted(string label, int id, string own)
        {
            yield return InTheRoom(label, id);
            yield return Await(label + ": assisted",
                () => PerkValues(id) != own && Mathf.Abs((float)Call(PerksOf(id), "GetHomingRate") - 0.75f) < 0.001f, () => PerkValues(id), Settle(condition));
        }

        IEnumerator Unassisted(string label, int id, string own, double within) => Await(label + ": the player's own values",
            () => PerkValues(id) == own, () => PerkValues(id) + " instead of " + own, within);

        // For some time, not only once.
        IEnumerator StaysUnassisted(string label, Dictionary<int, string> own, double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until)
            {
                NobodyInTheMatchIsAssisted(label, own);
                yield return null;
            }
            Record(label, "own values", "own values for " + seconds + " s");
        }

        void NobodyInTheMatchIsAssisted(string label, Dictionary<int, string> own)
        {
            foreach (var p in own) Assert.AreEqual(p.Value, PerkValues(p.Key), label + ": player " + p.Key);
        }

        IEnumerator AssistNeverReachesAMatch(Net net)
        {
            condition = net;
            using (pose = new ScenarioPose())
            {
                yield return Connect(net);
                foreach (var name in new[] { "VVBC Home P", "VVBC Learner" }) yield return AddPuppet(name);
                int umpire = LocalId, batterId = RemoteId, pitcherId = extraPuppets[0].Player.playerId, learner = extraPuppets[1].Player.playerId;
                yield return Await("every client has its perks", () => Clients.All(id => PlayerProgram(Player(id), "PlayerPerkBehaviour") && Equals(Call(PerksOf(id), "AreBuildsRestored"), true) && (bool)Call(Roster(id), "IsRosterReady")), null, Settle(net));
                ReadField();
                var own = Clients.ToDictionary(id => id, PerkValues);
                var chosen = Clients.ToDictionary(id => id, Selection);

                // 1. Out by the door and by a respawn, from each of the three places; the perk place has none.
                foreach (var spot in new[] { FieldingSpot, BattingSpot, PitchingSpot })
                {
                    EnterTutorial(umpire, spot);
                    yield return Assisted("the master at " + spot, umpire, own[umpire]);
                    if (spot == FieldingSpot) Networking.LocalPlayer.Respawn();
                    else RunAs(umpire, At(LockerRoomGate, "TeleportGateBehaviour"), () => At(LockerRoomGate, "TeleportGateBehaviour").RunEvent("_interact"));
                    yield return Unassisted("1: out of the room", umpire, own[umpire], 1);
                }
                EnterTutorial(umpire, PerkSpot);
                yield return InTheRoom("the place of the perks", umpire);
                yield return StaysUnassisted("the place of the perks", new Dictionary<int, string> { [umpire] = own[umpire] }, 1);
                Networking.LocalPlayer.Respawn();

                // 2. Registered by another client while in the room (the roster's owner writes it).
                EnterTutorial(batterId, BattingSpot);
                yield return Assisted("2: the batter", batterId, own[batterId]);
                yield return Register(batterId, TeamAway, RoleP);
                yield return Unassisted("2: registered, still in the room", batterId, own[batterId], 1);
                yield return StaysUnassisted("2: still in the room", new Dictionary<int, string> { [batterId] = own[batterId] }, 1);

                // 4. In a team already: never on.
                MovePlayer(batterId, home + Vector3.right * 3f, home);
                yield return null;
                EnterTutorial(batterId, FieldingSpot);
                yield return InTheRoom("4: a registered player", batterId);
                yield return StaysUnassisted("4: a registered player comes in", new Dictionary<int, string> { [batterId] = own[batterId] }, 2);

                // 3 and 5. One registers in the room and the match starts, while another goes on learning.
                EnterTutorial(pitcherId, PitchingSpot);
                yield return Assisted("3: the pitcher", pitcherId, own[pitcherId]);
                yield return Register(pitcherId, TeamHome, RoleP);
                MovePlayer(batterId, home + Vector3.right * 1.5f, home);
                MovePlayer(pitcherId, Ground(Object("ManualPitchMound/MoundCenter").transform.position), home);
                EnterTutorial(learner, FieldingSpot);
                yield return Assisted("5: the learner", learner, own[learner]);
                Call(UmpireConsole(umpire), "_OnPageShown");
                yield return Await("the master is the umpire", () => (bool)Call(Match(umpire), "IsLocalUmpire"), null, Settle(net));
                Call(At("VVBCMainMenu/Menu/Logic/FieldModeMenu", "FieldModeMenuBehaviour"), "_SetMatch");
                yield return Await("MATCH on every client", () => Clients.All(id => (bool)Call(Match(id), "IsMatchMode")), null, Settle(net));
                Call(UmpireConsole(umpire), "Press", ActPlay, 0);
                yield return Await("the match starts", () => Clients.All(id => Live(id)), () => $"rejection {Call(UmpireConsole(umpire), "GetLastRejection")}, start rejection {Call(Match(umpire), "GetLastStartRejection")}", Settle(net));
                var playing = new Dictionary<int, string> { [umpire] = own[umpire], [batterId] = own[batterId], [pitcherId] = own[pitcherId] };
                yield return StaysUnassisted("3, 5: the match", playing, 5);
                Assert.AreNotEqual(own[learner], PerkValues(learner), "5: the learner is still assisted during the match");

                // The learner's aim is their partner's alone; the field keeps its own, at its own bases and players.
                UdonBehaviour PartnerOf(int id) => At(TutorialPath + "/Fielding", "TutorialFieldingBehaviour", id).GetProgramVariable("partner") as UdonBehaviour;
                yield return Await("the learner has a partner", () => PartnerOf(learner), null, 5);
                var lessonAim = PartnerOf(learner).GetProgramVariable("aim") as UdonBehaviour;
                Assert.That(lessonAim && lessonAim.GetProgramVariable("partner") as Transform, "the lesson's aim has the partner");
                foreach (var id in Clients)
                {
                    var aim = MainBall(id).GetProgramVariable("throwAim") as UdonBehaviour;
                    Assert.That(aim && aim != lessonAim, $"player {id}'s Ball has the field's ThrowAim");
                    Assert.IsFalse(aim.GetProgramVariable("partner") as Transform, "no partner on the field");
                }

                // 6. Out in the middle of a lesson, back into the match.
                extraPuppets.RemoveAll(p => p.Player.playerId == learner);
                RemoveEmptyHelpers();
                // A real client ends with its whole world. Here the objects change their owner one by one, and the
                // world runs its scheduled events once more after its player's objects are gone.
                // ClientSim's queue of saved PlayerObjects can still hold one of them, too (SendNetworkEvents).
                LogsAllowedNow = new[] { "^BatBehaviour: Bat and Body owners differ", @"__IsOwner__UnityEngineGameObject__SystemBoolean(?s:.*)has been destroyed",
                    "^MissingReferenceException: The object of type 'UdonBehaviour' has been destroyed" };
                NetSimApi.Leave("VVBC Learner");
                yield return StaysUnassisted("6: after the leave", playing, 0.5);
                LogsAllowedNow = new string[0];
                yield return AddPuppet("VVBC Learner");
                learner = extraPuppets.Last().Player.playerId;
                yield return Await("6: back, with perks", () => PlayerProgram(Player(learner), "PlayerPerkBehaviour") && Equals(Call(PerksOf(learner), "AreBuildsRestored"), true), null, Settle(net));
                // The roster is locked during PLAY (match-state.md): a player comes in at TIME.
                yield return Press("6: TIME", ActTime, 0, () => Clients.All(id => !Live(id)));
                yield return Register(learner, TeamHome, RoleC);
                yield return Press("6: PLAY again", ActPlay, 0, () => Clients.All(id => Live(id)));
                var back = new Dictionary<int, string>(playing) { [learner] = own[umpire] };
                yield return StaysUnassisted("6: back in the match", back, 2);
                foreach (var id in playing.Keys) Assert.AreEqual(chosen[id], Selection(id), "the chosen perks of player " + id);
            }
            Pass();
        }

        // ClientSim destroys a copied helper without a behaviour in its Start, which an inactive object never
        // runs; a leaving player's objects change their owner through these helpers and would throw there.
        void RemoveEmptyHelpers()
        {
            var behaviour = typeof(ClientSimUdonHelper).GetField("_udonBehaviour", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var empty = Resources.FindObjectsOfTypeAll<ClientSimUdonHelper>().Where(h => h.gameObject.scene.IsValid() && !(behaviour.GetValue(h) as UdonBehaviour)).ToArray();
            Record("empty ClientSim helpers removed", "-", empty.Length + ": " + string.Join(", ", empty.Select(h => h.name).Distinct().Take(12)));
            foreach (var h in empty) UnityEngine.Object.DestroyImmediate(h);
        }

        // The official match (BallparkTests.Match.cs): one player from each place of the tutorial, the starting pitchers among
        // them, and everyone is checked at every pitch. Not everyone: this one Editor would hold eight sets of its parts.
        Dictionary<int, string> matchPerks;

        IEnumerator SomeComeFromTheTutorial()
        {
            yield return Await("every client has its perks", () => Clients.All(id => PlayerProgram(Player(id), "PlayerPerkBehaviour") && Equals(Call(PerksOf(id), "AreBuildsRestored"), true) && (bool)Call(Roster(id), "IsRosterReady")), null, Settle(condition));
            matchPerks = Clients.ToDictionary(id => id, PerkValues);
            var learners = new[] { (a1, BattingSpot), (a2, PitchingSpot), (h1, FieldingSpot) };
            foreach (var (id, spot) in learners) EnterTutorial(id, spot);
            foreach (var (id, spot) in learners) yield return Assisted("before the match, player " + id, id, matchPerks[id]);
        }

        // After the first catch the partner went on moving its arm while the ball stayed in its glove (issue #161).
        IEnumerator PartnerThrowsAfterEveryCatch()
        {
            const int HoldFree = 0;
            condition = Net.Agreement;
            using (pose = new ScenarioPose())
            {
                yield return Connect(condition);
                EnterTutorial(LocalId, FieldingSpot);
                yield return InTheRoom("the master", LocalId);
                var fielding = At(TutorialPath + "/Fielding", "TutorialFieldingBehaviour");
                var panel = At(TutorialPath + "/Fielding/Panel", "TutorialPanelBehaviour");
                yield return Await("the partner and the saved steps", () => fielding.GetProgramVariable("partner") as UdonBehaviour && Equals(panel.GetProgramVariable("restored"), true), null, 10);
                var partner = (UdonBehaviour)fielding.GetProgramVariable("partner");
                var ball = (UdonBehaviour)partner.GetProgramVariable("ball");
                var stand = TutorialOf(LocalId).transform.TransformPoint(FieldingSpot);
                Hands(LocalId, stand + Vector3.up * 1.1f);
                int Caught() => (int)partner.GetProgramVariable("playerCaught");
                int Missed() => (int)partner.GetProgramVariable("playerMissed");
                int Hold() => (int)Call(ball, "LocalHoldState");
                // One lesson takes three catches; again from the start for three more.
                for (int round = 1; round <= 2; round++)
                {
                    panel.SendCustomEvent("_Step3");
                    for (int n = 1; n <= 3; n++)
                    {
                        int caught = Caught(), missed = Missed();
                        string name = $"round {round}, throw {n}";
                        yield return Await(name + " leaves the partner's glove", () => Hold() == HoldFree && ball.GetComponent<Rigidbody>().velocity.magnitude > 5f,
                            () => $"hold {Hold()}, state {partner.GetProgramVariable("_state")}, held {Call(ball, "IsHeld")}", 8);
                        // The gloved hand waits on the ball's way and follows it.
                        pose.Move(Player(LocalId), HumanBodyBones.LeftHand, () =>
                        {
                            var at = ball.transform.position;
                            return new Pose(Hold() == HoldFree && Vector3.Distance(at, stand) < 3f ? at : stand + Vector3.up * 1.1f, Quaternion.identity);
                        });
                        yield return Await(name + " is caught", () => Caught() == caught + 1, () => $"caught {Caught()}, missed {Missed() - missed}, hold {Hold()}, ball {ball.transform.position}", 6);
                        Hands(LocalId, stand + Vector3.up * 1.1f);
                    }
                    yield return AwaitSeconds(2);
                }
            }
            Pass();
        }

        // Nothing is made for a player who does not come in; two in the same place do not see each other's.
        // The glove comes off for the bat and on for the ball, once per visit: what the player does after stands.
        IEnumerator GloveFollowsTheLesson()
        {
            condition = Net.Agreement;
            yield return Connect(condition);
            var glove = PlayerProgram(Player(LocalId), "GloveBehaviour");
            bool Worn() => (bool)glove.GetProgramVariable("equipped");
            IEnumerator Stays(string label, bool worn)
            {
                double until = Time.timeAsDouble + 1;
                while (Time.timeAsDouble < until)
                {
                    Assert.AreEqual(worn, Worn(), label);
                    yield return null;
                }
            }
            // The master is a desktop player: these two lessons are for VR.
            foreach (var place in new[] { ("/Batting", "TutorialBattingBehaviour"), ("/Pitching", "TutorialPitchingBehaviour") })
                At(TutorialPath + place.Item1, place.Item2).SetProgramVariable("_vr", true);

            Call(glove, "SetEquipped", true);
            EnterTutorial(LocalId, BattingSpot);
            yield return Await("off for batting", () => !Worn(), null, 5);
            Call(glove, "SetEquipped", true);
            yield return Stays("put on by hand in the batting place", true);
            Call(glove, "SetEquipped", false);
            // Inside the place, away from the mound.
            EnterTutorial(LocalId, new Vector3(2.05f, 0f, 5.4f));
            yield return Await("on for pitching, before the mound", Worn, null, 5);
            Call(glove, "SetEquipped", false);
            EnterTutorial(LocalId, PitchingSpot);
            yield return Stays("taken off by hand, on the mound too", false);

            // A ball in the glove keeps it on until the ball is out.
            Call(glove, "SetEquipped", true);
            glove.SetProgramVariable("_ballMode", 1);
            EnterTutorial(LocalId, BattingSpot);
            yield return Stays("a ball in the glove", true);
            glove.SetProgramVariable("_ballMode", 0);
            yield return Await("off once the ball is out", () => !Worn(), null, 5);
            Pass();
        }

        // A player whose PITCHER MODE is "Plate" gets the release plate on the tutorial's mound all the same, and an
        // arrow leads to it: to the mound, then to the plate until it is held, again when it is let go of unset, and
        // no more once it is set. The player's choice and the field's mound stay as they are.
        IEnumerator ReleasePlateIsPointedAt()
        {
            condition = Net.Agreement;
            yield return Connect(condition);
            using (pose = new ScenarioPose())
            {
                var station = At(TutorialPath + "/Pitching", "TutorialPitchingBehaviour");
                var panel = (UdonBehaviour)station.GetProgramVariable("panel");
                var lane = (UdonBehaviour)station.GetProgramVariable("lane");
                var settings = (UdonBehaviour)lane.GetProgramVariable("pitcherSettings");
                var moundMark = (GameObject)station.GetProgramVariable("moundMark");
                var plateMark = (GameObject)station.GetProgramVariable("plateMark");
                string Marks() => $"mound {moundMark.activeInHierarchy}, plate {plateMark.activeInHierarchy}, step {panel.GetProgramVariable("step")}";
                IEnumerator Pointed(string label, bool mound, bool plate) =>
                    Await(label, () => moundMark.activeInHierarchy == mound && plateMark.activeInHierarchy == plate, Marks, 10);

                Call(settings, "SetRubberContact", true);
                // The master is a desktop player: this lesson is for VR.
                station.SetProgramVariable("_vr", true);
                EnterTutorial(LocalId, new Vector3(2.05f, 0f, 5.4f));
                yield return Pointed("the arrow points at the mound", true, false);
                var at = lane.GetProgramVariable("mound") as UdonBehaviour;
                // The lists of the settings are read again after the lane's mound joined them.
                Call(settings, "SetRubberContact", false);
                Call(settings, "SetRubberContact", true);
                Assert.IsFalse((bool)at.GetProgramVariable("rubberContact"), "the tutorial's mound works as Mound");
                Assert.IsTrue((bool)MoundOf(LocalId).GetProgramVariable("rubberContact"), "the field's mound follows the setting");

                // The lane was made only now: its trigger has to be there before the player walks into it.
                yield return AwaitSeconds(0.5);
                EnterTutorial(LocalId, PitchingSpot);
                yield return Await("on the mound", () => (bool)at.GetProgramVariable("inMound"), null, 5);
                at.SetProgramVariable("_vr", true);
                Call(at, "Evaluate");
                yield return Pointed("the arrow points at the release plate", false, true);
                var shown = (Transform)at.GetProgramVariable("releasePlate");
                Assert.IsTrue(shown.gameObject.activeInHierarchy, "the release plate is shown");
                Assert.Less(Vector3.Distance(shown.position, plateMark.transform.position), 0.001f, "the arrow is at the release plate");

                var grip = Program(at.transform.Find("PlateGrip"), "ReleasePlateGripBehaviour");
                Call(grip, "_onPickup");
                yield return Pointed("held", false, false);
                Call(grip, "_onDrop");
                yield return Pointed("let go of without setting it", false, true);
                Call(grip, "_onPickup");
                yield return Pointed("held again", false, false);
                grip.transform.position += new Vector3(0.1f, 0.05f, 0f);
                yield return null;
                Call(grip, "_onPickupUseDown");
                yield return Await("the release plate is set and the next step follows", () => (int)panel.GetProgramVariable("step") == 1, Marks, 8);
                Call(grip, "_onPickupUseUp");
                yield return AwaitSeconds(0.5);
                yield return Pointed("nothing is pointed at in the next step", false, false);
                Assert.IsTrue((bool)settings.GetProgramVariable("rubberContact"), "the player's choice stays");
            }
            Pass();
        }

        IEnumerator PartsAreEachPlayersOwn()
        {
            condition = Net.Agreement;
            yield return Connect(condition);
            yield return Await("the roster is ready", () => Clients.All(id => (bool)Call(Roster(id), "IsRosterReady")), null, Settle(condition));
            foreach (var id in Clients) Assert.IsFalse((bool)Call(TutorialOf(id), "PartsMade"), "nothing is made at the start");
            EnterTutorial(LocalId, FieldingSpot);
            yield return Await("the master's parts", () => (bool)Call(TutorialOf(LocalId), "PartsMade"), null, 5);
            Assert.IsFalse((bool)Call(TutorialOf(RemoteId), "PartsMade"), "the other player's room is empty");
            EnterTutorial(RemoteId, FieldingSpot);
            yield return InTheRoom("the other player", RemoteId);
            yield return Await("the other player's parts", () => (bool)Call(TutorialOf(RemoteId), "PartsMade"), null, 5);
            var partners = new[] { LocalId, RemoteId }.Select(id => At(TutorialPath + "/Fielding", "TutorialFieldingBehaviour", id).GetProgramVariable("partner") as UdonBehaviour).ToArray();
            Assert.That(partners[0] && partners[1] && partners[0] != partners[1], "a partner each");

            // Progress is each player's own.
            var panels = new[] { LocalId, RemoteId }.Select(id => At(TutorialPath + "/Fielding/Panel", "TutorialPanelBehaviour", id)).ToArray();
            yield return Await("the panels are read", () => panels.All(p => Equals(p.GetProgramVariable("restored"), true)), null, 5);
            RunAs(LocalId, panels[0], () => panels[0].SendCustomEvent("_Skip"));
            yield return null;
            Assert.AreEqual(1, panels[0].GetProgramVariable("step"));
            Assert.AreEqual(0, panels[1].GetProgramVariable("step"));
            Pass();
        }
    }
}
