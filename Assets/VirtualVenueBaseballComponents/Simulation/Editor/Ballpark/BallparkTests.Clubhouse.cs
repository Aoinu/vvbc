using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // The clubhouse (clubhouse.md): players start there, its double door leads to the field, and a
    // respawn without a team comes back to it.
    public partial class BallparkTests
    {
        const string TutorialRoot = "TutorialSpace", TutorialGate = "Clubhouse/TutorialGate", TutorialReturn = "Clubhouse/TutorialReturn", TutorialArrival = TutorialRoot + "/Arrival", LockerRoomGate = TutorialRoot + "/LockerRoomGate", TutorialFieldGate = TutorialRoot + "/FieldGate";
        const string ClubhouseSpawn = "Clubhouse/SpawnPoint", ClubhouseFieldGate = "Clubhouse/FieldGate", ClubhouseArrival = "Clubhouse/FieldArrival", TutorialGuide = "Clubhouse/TutorialGuide";

        [Category("Startup")] public IEnumerator F0_S1_Clubhouse_StartAndDoorToTheField()
        {
            yield return Connect(Net.Agreement);
            var spawn = Object(ClubhouseSpawn).transform;
            var arrival = Object(ClubhouseArrival).transform;
            var local = Networking.LocalPlayer;
            yield return StandsAt("the master starts in the clubhouse", local, spawn);

            AvatarsAreLit("the clubhouse", spawn.position);
            var gate = At(ClubhouseFieldGate, "TeleportGateBehaviour");
            GateInReach(gate);

            // The remote player's own interaction moves only that player.
            var remoteGate = At(ClubhouseFieldGate, "TeleportGateBehaviour", RemoteId);
            RunAs(RemoteId, remoteGate, () => remoteGate.RunEvent("_interact"));
            yield return Await("the remote player is on the field", () => Near(PuppetOf(RemoteId).SimPosition, arrival.position),
                () => PuppetOf(RemoteId).SimPosition.ToString(), Settle(Net.Agreement));
            yield return StandsAt("the master is still in the clubhouse", local, spawn);

            RunAs(LocalId, gate, () => gate.RunEvent("_interact"));
            yield return StandsAt("the master is on the field", local, arrival);

            local.Respawn();
            yield return StandsAt("a respawn without a team", local, spawn);
            Pass();
        }

        // The menu and the pens stand by the way to the field, beside the tutorial's guide.
        [Category("Startup")] public IEnumerator F0_S1_Clubhouse_MenuAndPens()
        {
            yield return Connect(Net.Agreement);
            var room = Object("Clubhouse").transform;
            foreach (var path in new[] { "VVBCMainMenu", "QvPen" })
            {
                var at = room.InverseTransformPoint(Object(path).transform.position);
                Assert.That(Mathf.Abs(at.x) < 1.4f && at.y > 0.5f && at.y < 2f && at.z < -5.2f && at.z > -8.2f, path + " stands by the way to the field: " + at);
            }
            // The menu hangs on nothing: while it did, a player's avatar shook with it far from the origin (issue #159).
            foreach (var id in Clients) Assert.IsNull(MenuOf(id).transform.parent, "player " + id + "'s menu left its root");
            var pens = Object("QvPen").GetComponentsInChildren<UdonBehaviour>(true).Where(u => u.programSource).Select(u => u.programSource.name).ToArray();
            Assert.That(pens.Count(p => p == "QvPen_PenManager"), Is.EqualTo(5), "pens");
            Assert.That(pens.Count(p => p == "QvPen_EraserManager"), Is.EqualTo(1), "erasers");
            Pass();
        }

        static UdonBehaviour MenuOf(int id) => At("VVBCMainMenu/Menu", "MainMenuBehaviour", id);

        // The guide (clubhouse.md): closes the way to the field for each player until their own SKIP or the end of
        // their own Perk lesson, and the choice is kept.
        [Category("Startup")] public IEnumerator F0_S1_Tutorial_GuideBoard()
        {
            yield return Connect(Net.Agreement);
            var spawn = Object(ClubhouseSpawn).transform;
            UdonBehaviour Guide(int id) => At(TutorialGuide, "TutorialGuideBehaviour", id);
            GameObject Shown(int id) => (GameObject)Guide(id).GetProgramVariable("guide");
            int Kept(int id) => PlayerData.TryGetInt(Player(id), "vvbc.tutorial.guide", out int value) ? value : 0;
            yield return Await("the guide is up for both players", () => Clients.All(id => Shown(id).activeInHierarchy), () => string.Join(" ", Clients.Select(id => Shown(id).activeSelf)), 10);
            Assert.That(Clients.All(id => Kept(id) == 0), "nothing is kept yet");

            // Nobody walks past it: a body as wide as a player from the middle of the room to the door.
            bool Closed(int id) => Physics.CapsuleCastAll(spawn.position + Vector3.up * 0.4f, spawn.position + Vector3.up * 1.4f, 0.2f, spawn.forward, 7f, ~0, QueryTriggerInteraction.Ignore)
                .Any(h => h.collider.transform.IsChildOf(Guide(id).transform));
            Assert.That(Closed(LocalId), "the way is closed");

            // The language: the menu's own setting, the same on the board and in the menu, for this player only.
            UdonBehaviour Language(int id) => At("VVBCMainMenu/Menu/Logic/VVBCMenuLanguage", "MenuLanguageBehaviour", id);
            int Marked(int id) => Array.FindIndex((GameObject[])Guide(id).GetProgramVariable("languageMarks"), m => m.activeSelf);
            int Flagged(int id) => Array.FindIndex((UnityEngine.UI.Toggle[])Language(id).GetProgramVariable("choiceToggles"), t => t.isOn);
            string Title(int id) => Shown(id).transform.Find("Screen/Title").GetComponent<TMPro.TextMeshProUGUI>().text;
            int KeptLanguage(int id) => PlayerData.TryGetInt(Player(id), "vvbc.menu.language", out int value) ? value : 0;
            // GameObject.Find is not mapped to the other player's world: their board listens to the master's setting here.
            // Their own setting is what can be told.
            object before = Language(RemoteId).GetProgramVariable("language");
            var titles = new HashSet<string>();
            foreach (var (name, flag) in new[] { ("_Korean", 2), ("_Japanese", 0), ("_English", 1) })
            {
                RunAs(LocalId, Guide(LocalId), () => Guide(LocalId).SendCustomEvent(name));
                yield return Await(name + " on the board and in the menu, and kept", () => Marked(LocalId) == flag && Flagged(LocalId) == flag && KeptLanguage(LocalId) == flag + 1,
                    () => Marked(LocalId) + " " + Flagged(LocalId) + " " + KeptLanguage(LocalId), 5);
                titles.Add(Title(LocalId));
                Assert.That(Shown(LocalId).activeSelf, "a language does not close the board");
            }
            Assert.AreEqual(3, titles.Count, "the board's text changed with each");
            // From the menu's side.
            RunAs(LocalId, Language(LocalId), () => Call(Language(LocalId), "SetChoice", 1));
            yield return Await("a change in the menu shows on the board", () => Marked(LocalId) == 0, () => Marked(LocalId).ToString(), 5);
            Assert.That(Equals(Language(RemoteId).GetProgramVariable("language"), before) && KeptLanguage(RemoteId) == 0, "the other player's setting is untouched");

            RunAs(LocalId, Guide(LocalId), () => Guide(LocalId).SendCustomEvent("_Skip"));
            yield return Await("SKIP takes the master's away and is kept", () => !Shown(LocalId).activeSelf && Kept(LocalId) == 1, () => Shown(LocalId).activeSelf + " " + Kept(LocalId), 5);
            Assert.That(!Closed(LocalId), "the way is open");
            Assert.That(Shown(RemoteId).activeSelf, "the other player still has theirs");

            // The other player goes through the Perk lesson, skipping its steps; the other lessons stay undone.
            var perks = At(TutorialPath + "/Perks/Panel", "TutorialPanelBehaviour", RemoteId);
            yield return Await("their saved steps are read", () => Equals(perks.GetProgramVariable("restored"), true), null, 5);
            int steps = (int)perks.GetProgramVariable("stepCount");
            for (int i = 0; i < steps; i++)
            {
                Assert.That(Shown(RemoteId).activeSelf, "still up at step " + (i + 1));
                RunAs(RemoteId, perks, () => perks.SendCustomEvent("_Skip"));
                yield return null;
            }
            yield return Await("the end of the Perk lesson takes it away and is kept", () => !Shown(RemoteId).activeSelf && Kept(RemoteId) == 1, () => Shown(RemoteId).activeSelf + " " + Kept(RemoteId), 5);
            Pass();
        }

        // The tutorial space (tutorial.md): the clubhouse's single door leads to it and its door leads back.
        [Category("Startup")] public IEnumerator F0_S1_Tutorial_DoorThereAndBack()
        {
            yield return Connect(Net.Agreement);
            var spawn = Object(ClubhouseSpawn).transform;
            var arrival = Object(TutorialArrival).transform;
            var back = Object(TutorialReturn).transform;
            var root = Object(TutorialRoot).transform;
            var local = Networking.LocalPlayer;
            yield return StandsAt("the master starts in the clubhouse", local, spawn);

            // Both rooms are under the stadium, near the origin: far from it avatars and pickups shake (issue #159).
            foreach (var place in new[] { root, spawn })
                Assert.That(new Vector2(place.position.x, place.position.z).magnitude < 120f && place.position.y < -15f && place.position.y > -60f, "near the origin, below the field: " + place.position);
            foreach (var spot in new[] { arrival.localPosition, new Vector3(-6.95f, 0f, 6.5f), new Vector3(-3.4f, 0f, 7.2f), new Vector3(2.05f, 0.3f, 7.8f), new Vector3(6.75f, 0f, 6f), new Vector3(-6.95f, 0f, 27f) })
            {
                var at = root.TransformPoint(spot);
                AvatarsAreLit("the tutorial space at " + spot, at);
                Assert.That(Physics.Raycast(at + Vector3.up, Vector3.down, out var floor, 1.5f, ~0, QueryTriggerInteraction.Ignore) && Mathf.Abs(floor.point.y - at.y) < 0.06f,
                    "ground at " + spot + ": " + (floor.collider ? floor.collider.name + " " + floor.point : "nothing"));
            }

            var gate = At(TutorialGate, "TeleportGateBehaviour");
            var returnGate = At(LockerRoomGate, "TeleportGateBehaviour");
            GateInReach(gate);
            GateInReach(returnGate);

            var remoteGate = At(TutorialGate, "TeleportGateBehaviour", RemoteId);
            RunAs(RemoteId, remoteGate, () => remoteGate.RunEvent("_interact"));
            yield return Await("the remote player is in the tutorial space", () => Near(PuppetOf(RemoteId).SimPosition, arrival.position),
                () => PuppetOf(RemoteId).SimPosition.ToString(), Settle(Net.Agreement));
            yield return StandsAt("the master is still in the clubhouse", local, spawn);

            RunAs(LocalId, gate, () => gate.RunEvent("_interact"));
            yield return StandsAt("the master is in the tutorial space", local, arrival);
            RunAs(LocalId, returnGate, () => returnGate.RunEvent("_interact"));
            yield return StandsAt("the master is back in front of the tutorial door", local, back);

            RunAs(LocalId, gate, () => gate.RunEvent("_interact"));
            yield return StandsAt("the master is in the tutorial space again", local, arrival);

            // The other door, after the last lesson, leads to the field.
            var fieldGate = At(TutorialFieldGate, "TeleportGateBehaviour");
            GateInReach(fieldGate);
            RunAs(LocalId, fieldGate, () => fieldGate.RunEvent("_interact"));
            yield return StandsAt("the master is on the field", local, Object(ClubhouseArrival).transform);
            RunAs(LocalId, gate, () => gate.RunEvent("_interact"));
            yield return StandsAt("the master is in the tutorial space once more", local, arrival);
            local.Respawn();
            yield return StandsAt("a respawn from the tutorial space", local, spawn);
            Pass();
        }

        // The rooms have no light probes of their own. The ballpark's light the avatars in them, and only from these places:
        // after a new bake or a move of a room they can be black.
        static void AvatarsAreLit(string place, Vector3 feet)
        {
            LightProbes.GetInterpolatedProbe(feet + Vector3.up, null, out var probe);
            var light = new Color[2];
            probe.Evaluate(new[] { Vector3.up, Vector3.down }, light);
            Assert.That(light[0].grayscale + light[1].grayscale, Is.GreaterThan(0.3f), "avatars are lit in " + place + ": " + light[0] + " " + light[1]);
        }

        // In front of the door the gate, not the door behind it, is what a player points at.
        static void GateInReach(Component gate)
        {
            var eyes = gate.transform.position + gate.transform.forward * 1.5f + Vector3.up * 0.4f;
            Assert.That(Physics.Raycast(eyes, -gate.transform.forward, out var hit, 2f, ~0, QueryTriggerInteraction.Collide) && hit.collider == gate.GetComponent<BoxCollider>(),
                gate.name + " is in reach: " + (hit.collider ? hit.collider.name : "nothing"));
        }

        static bool Near(Vector3 position, Vector3 target) => Vector3.Distance(position, target) < 0.3f;

        IEnumerator StandsAt(string label, VRCPlayerApi player, Transform point) => Await(label,
            () => Near(player.GetPosition(), point.position) && Quaternion.Angle(player.GetRotation(), point.rotation) < 5f,
            () => player.GetPosition() + " " + player.GetRotation().eulerAngles, Settle(Net.Agreement));
    }
}
