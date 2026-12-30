using System.Collections;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // The clubhouse (clubhouse.md): players start there, its double door leads to the field, and a
    // respawn without a team comes back to it.
    public partial class BallparkTests
    {
        const string TutorialRoot = "TutorialSpace", TutorialGate = "Clubhouse/TutorialGate", TutorialReturn = "Clubhouse/TutorialReturn", TutorialArrival = TutorialRoot + "/Arrival", LockerRoomGate = TutorialRoot + "/LockerRoomGate";
        const string ClubhouseSpawn = "Clubhouse/SpawnPoint", ClubhouseFieldGate = "Clubhouse/FieldGate", ClubhouseArrival = "Clubhouse/FieldArrival", LineupBoards = "Clubhouse/ClubhouseLineupBoards/";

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

        // The screens on the column show the roster as it is, on every client; the menu and the pens stand in the room.
        [Category("Startup")] public IEnumerator F0_S1_Clubhouse_ScreensMenuAndPens()
        {
            yield return Connect(Net.Agreement);
            var room = Object("Clubhouse").transform;
            foreach (var path in new[] { "VVBCMainMenu", "QvPen" })
            {
                var at = room.InverseTransformPoint(Object(path).transform.position);
                Assert.That(Mathf.Abs(at.x) < 1.4f && at.y > 0.5f && at.y < 2f && at.z < -5.2f && at.z > -8.2f, path + " stands by the way to the field: " + at);
            }
            var pens = Object("QvPen").GetComponentsInChildren<UdonBehaviour>(true).Where(u => u.programSource).Select(u => u.programSource.name).ToArray();
            Assert.That(pens.Count(p => p == "QvPen_PenManager"), Is.EqualTo(5), "pens");
            Assert.That(pens.Count(p => p == "QvPen_EraserManager"), Is.EqualTo(1), "erasers");

            yield return LineupScreens("at the start");
            yield return Register(LocalId, TeamHome, RoleP);
            yield return Register(RemoteId, TeamAway, Role1B);
            yield return LineupScreens("with a player in each team");
            Assert.That(LineupScreen(LocalId, "Home Positions", "FieldingBoardBehaviour")[RoleP], Is.EqualTo(Player(LocalId).displayName), "the pitcher's name");
            Assert.That(LineupScreen(LocalId, "Away Positions", "FieldingBoardBehaviour")[Role1B], Is.EqualTo(Player(RemoteId).displayName), "the first baseman's name");
            // The own position's button again: out of the roster.
            RosterPanel(LocalId).SendCustomEvent("_Role" + (TeamHome * 10 + RoleP));
            yield return Await("the pitcher left", () => Clients.All(c => !Equals(Call(Roster(c), "GetPlayerAtRole", TeamHome, RoleP), LocalId)), null, Settle(Net.Agreement));
            yield return LineupScreens("after the pitcher left");
            Pass();
        }

        string[] LineupScreen(int client, string board, string program) =>
            ((TextMeshProUGUI[])At(LineupBoards + board, program, client).GetProgramVariable("playerNames")).Select(t => t.text).ToArray();

        IEnumerator LineupScreens(string when)
        {
            string Name(object id) => (int)id > 0 ? Player((int)id).displayName : "";
            string Wrong()
            {
                foreach (var client in Clients)
                    foreach (var team in new[] { TeamAway, TeamHome })
                    {
                        string side = team == TeamHome ? "Home" : "Away";
                        var order = LineupScreen(client, side + " Order", "BattingOrderBehaviour");
                        var positions = LineupScreen(client, side + " Positions", "FieldingBoardBehaviour");
                        for (int row = 0; row < 9; row++)
                            if (order[row] != Name(Call(Roster(client), "GetPlayerAtOrder", team, row + 1))) return $"client {client} {side} order {row + 1}: '{order[row]}'";
                        for (int role = 0; role < 10; role++)
                            if (positions[role] != Name(Call(Roster(client), "GetPlayerAtRole", team, role))) return $"client {client} {side} role {role}: '{positions[role]}'";
                    }
                return "";
            }
            yield return Await("the screens show the roster " + when, () => Wrong() == "", Wrong, Settle(Net.Agreement));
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

            // Neither other place may be drawn from the room (cameras draw 1000 m) nor heard in it.
            Assert.That(Vector3.Distance(root.position, spawn.position), Is.GreaterThan(1100f), "far from the clubhouse");
            Assert.That(Vector3.Distance(root.position, Object(ClubhouseArrival).transform.position), Is.GreaterThan(1300f), "far from the field");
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
