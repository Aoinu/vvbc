using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ClientSimNet;
using NUnit.Framework;
using UnityEngine;
using VRC.SDK3.ClientSim;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // Dugout voice (dugout-voice.md): a player in a dugout is heard only in the same dugout. Every
    // client must hold the same record of who is where, after gates, team respawn, walking and a late
    // join. A puppet's body exists only in the master's world, so its teleports raise triggers there
    // and none on the other clients: those are the case where VRChat skips the trigger events and only
    // the message tells them.
    public partial class BallparkTests
    {
        const string VoiceRoot = "DugoutVoice";
        const string FirstBaseAccess = "DugoutBullpenAccess/FirstBase";
        const float VoiceFar = 300f;

        [Category("DugoutVoice")] public IEnumerator F6_S1_DugoutVoice_HeardInTheSameDugoutOnly() => DugoutVoice(Net.Agreement);
        [Category("DugoutVoice")] public IEnumerator F6_S2_DugoutVoice_HeardInTheSameDugoutOnly() => DugoutVoice(Net.Latency);

        UdonBehaviour Voice(int id) => At(VoiceRoot, "DugoutVoiceBehaviour", id);

        // The zone one client has recorded for a player (0 = none).
        int VoiceZone(int client, int player)
        {
            var voice = Voice(client);
            var ids = (int[])voice.GetProgramVariable("_ids");
            var zones = (int[])voice.GetProgramVariable("_zoneOf");
            int count = (int)voice.GetProgramVariable("_count");
            for (int i = 0; i < count; i++) if (ids[i] == player) return zones[i];
            return 0;
        }

        string VoiceLines() => string.Join(" | ", PlayerIds.Select(c => $"P{c} (own {Voice(c).GetProgramVariable("_localZone")}): " +
            string.Join(" ", PlayerIds.Select(p => $"P{p}={VoiceZone(c, p)}"))));

        IEnumerator ExpectVoiceZones(string label, Net net, Dictionary<int, int> expected)
        {
            int Want(int id) => expected.TryGetValue(id, out int zone) ? zone : 0;
            yield return Await(label, () => PlayerIds.All(c => (int)Voice(c).GetProgramVariable("_localZone") == Want(c) &&
                PlayerIds.All(p => VoiceZone(c, p) == Want(p))), VoiceLines, Settle(net));
            // ClientSim keeps one set of distances per player, written by every other client, so it
            // is checked only where all the listeners agree.
            foreach (int speaker in PlayerIds)
            {
                var heard = PlayerIds.Where(c => c != speaker).Select(c => Want(speaker) == 0 || Want(speaker) == Want(c)).Distinct().ToArray();
                if (heard.Length != 1) continue;
                float far = VRCPlayerApi.GetPlayerById(speaker).GetClientSimPlayer().audioData.voiceDistanceFar;
                Record($"{label}: P{speaker}'s voice distance", (heard[0] ? VoiceFar : 0f).ToString(), far.ToString());
                Assert.AreEqual(heard[0] ? VoiceFar : 0f, far, $"{label}: how far P{speaker} is heard");
            }
        }

        // ClientSim Net answers a puppet's own position with the body the others see, up to a few tenths
        // of a second behind. In VRChat a player's own client knows their position at once, and the
        // teleport check relies on that.
        void PuppetsKnowTheirOwnPosition()
        {
            var inner = VRCPlayerApi._GetPosition;
            VRCPlayerApi._GetPosition = player =>
            {
                if (player != null && Networking.LocalPlayer == player && player.gameObject)
                {
                    var puppet = player.gameObject.GetComponent<NetSimPuppet>();
                    if (puppet) return puppet.SimPosition;
                }
                return inner(player);
            };
        }

        // The look after a join would hide a teleport message that did not work.
        IEnumerator JoinLooksDone(string label) => Await(label + ": the looks after the joins",
            () => PlayerIds.All(c => (int)Voice(c).GetProgramVariable("_joinedCount") == 0),
            () => string.Join(" ", PlayerIds.Select(c => $"P{c}={Voice(c).GetProgramVariable("_joinedCount")}")), 15f);

        // A teleport as the teleporting code does it on the player's own client.
        void VoiceTeleport(int id, Vector3 position)
        {
            var voice = Voice(id);
            if (id == LocalId) Networking.LocalPlayer.TeleportTo(position, Quaternion.identity);
            else PuppetOf(id).Teleport(position, Quaternion.identity);
            RunAs(id, voice, () => voice.SendCustomEvent("_LocalTeleported"));
        }

        IEnumerator DugoutVoice(Net net)
        {
            yield return Connect(net);
            yield return AddPuppet("VVBC Third");
            int walker = extraPuppets[0].Player.playerId;
            var outside = new Vector3(3f, 0f, -20f);
            var home = Object("Roster/HomeRoster/HomePoints/HomeDugoutSpawn").transform.position;
            var away = Object("Roster/AwayRoster/AwayPoints/AwayDugoutSpawn").transform.position;
            PuppetsKnowTheirOwnPosition();
            yield return JoinLooksDone("start");
            yield return ExpectVoiceZones("everyone outside", net, new Dictionary<int, int>());

            // The bullpen door, by its own interaction on the remote client.
            var door = At(FirstBaseAccess + "/BullpenDoorGate", "TeleportGateBehaviour", RemoteId);
            RunAs(RemoteId, door, () => door.RunEvent("_interact"));
            yield return ExpectVoiceZones("the remote player through the bullpen door", net, new Dictionary<int, int> { { RemoteId, 1 } });

            // The master, with a real collider.
            VoiceTeleport(LocalId, home);
            yield return ExpectVoiceZones("the master joins them", net, new Dictionary<int, int> { { RemoteId, 1 }, { LocalId, 1 } });

            VoiceTeleport(RemoteId, away);
            yield return ExpectVoiceZones("the remote player to the other dugout", net, new Dictionary<int, int> { { RemoteId, 2 }, { LocalId, 1 } });

            // A walk in, as each client's own trigger event.
            PuppetOf(walker).Teleport(away, Quaternion.identity);
            foreach (int client in PlayerIds)
            {
                var zone = At(VoiceRoot + "/ThirdBase", "DugoutVoiceZoneBehaviour", client);
                RunAs(client, zone, () => zone.RunEvent("_onPlayerTriggerEnter", ("player", VRCPlayerApi.GetPlayerById(walker))));
            }
            yield return ExpectVoiceZones("the third player walks in", net, new Dictionary<int, int> { { RemoteId, 2 }, { LocalId, 1 }, { walker, 2 } });

            // A player who joins now has missed every message and trigger.
            yield return AddPuppet("VVBC Late");
            yield return ExpectVoiceZones("a late joiner", net, new Dictionary<int, int> { { RemoteId, 2 }, { LocalId, 1 }, { walker, 2 } });
            yield return JoinLooksDone("after the late join");

            foreach (int client in PlayerIds)
            {
                var zone = At(VoiceRoot + "/ThirdBase", "DugoutVoiceZoneBehaviour", client);
                RunAs(client, zone, () => zone.RunEvent("_onPlayerTriggerExit", ("player", VRCPlayerApi.GetPlayerById(walker))));
            }
            PuppetOf(walker).Teleport(outside, Quaternion.identity);
            VoiceTeleport(RemoteId, outside + Vector3.right);
            VoiceTeleport(LocalId, outside + Vector3.left);
            yield return ExpectVoiceZones("everyone out again", net, new Dictionary<int, int>());
            Pass();
        }

        // The doors at the ends of the corridor behind each dugout (locomotion.md): out into the bullpen and the
        // camera well and back, each by its own interaction on the remote client. Walking into one does nothing.
        [Category("DugoutVoice")] public IEnumerator F6_S5_DugoutDoors_LeadOutAndBack() => DugoutDoors(Net.Agreement);

        IEnumerator DugoutDoors(Net net)
        {
            yield return Connect(net);
            PuppetsKnowTheirOwnPosition();
            yield return JoinLooksDone("start");
            VoiceTeleport(RemoteId, new Vector3(3f, 0f, -20f));
            yield return ExpectVoiceZones("everyone outside", net, new Dictionary<int, int>());
            int side = 0;
            foreach (string root in new[] { "DugoutBullpenAccess/FirstBase/", "DugoutBullpenAccess/ThirdBase/" })
            {
                side++;
                foreach (var (door, arrival, zone) in new[]
                {
                    ("BullpenDoorGate", "DugoutArrival", side), ("CorridorBullpenDoorGate", "BullpenDoorArrival", 0),
                    ("CameraWellDoorGate", "CorridorCameraWellArrival", side), ("CorridorCameraWellDoorGate", "CameraWellArrival", 0),
                })
                {
                    var gate = At(root + door, "TeleportGateBehaviour", RemoteId);
                    var target = Object(root + arrival).transform;
                    RunAs(RemoteId, gate, () => gate.RunEvent("_onPlayerTriggerEnter", ("player", VRCPlayerApi.GetPlayerById(RemoteId))));
                    Assert.Greater(Vector3.Distance(PuppetOf(RemoteId).SimPosition, target.position), 1f, $"{root}{door}: walking into it");
                    RunAs(RemoteId, gate, () => gate.RunEvent("_interact"));
                    float off = Vector3.Distance(PuppetOf(RemoteId).SimPosition, target.position);
                    Record($"{root}{door}: distance to {arrival}", "0", off.ToString("0.###"));
                    Assert.Less(off, .05f, $"{root}{door}: interacting with it");
                    yield return ExpectVoiceZones($"the remote player through {root}{door}", net,
                        zone == 0 ? new Dictionary<int, int>() : new Dictionary<int, int> { { RemoteId, zone } });
                }
            }
            Pass();
        }

        // The streaming room (broadcast-camera.md) has an entry behind each dugout and one exit, which leads back to
        // the dugout the player came from, on each client by itself, to a place where a body does not touch a wall.
        [Category("DugoutVoice")] public IEnumerator F6_S6_BroadcastRoom_LeadsBackToItsSide() => BroadcastRoomGates(Net.Agreement);

        IEnumerator BroadcastRoomGates(Net net)
        {
            const string gates = "VVBCBroadcast/Gates/";
            yield return Connect(net);
            PuppetsKnowTheirOwnPosition();
            yield return JoinLooksDone("start");
            foreach (string arrival in new[] { "PassageArrival", "PassageArrivalThird" })
            {
                var feet = Object(gates + arrival).transform.position;
                bool free = !Physics.CheckCapsule(feet + Vector3.up * .55f, feet + Vector3.up * 1.3f, .5f, ~0, QueryTriggerInteraction.Ignore);
                Assert.IsTrue(free, $"{arrival}: half a metre free around the body");
            }
            var room = Object(gates + "RoomArrival").transform.position;
            var exit = At("VVBCBroadcast/Room/Exit", "TeleportGateBehaviour", RemoteId);
            // First, third and first again: the last entry decides, not the first one.
            foreach (var (entry, arrival, zone) in new[] { ("Entry", "PassageArrival", 1), ("EntryThird", "PassageArrivalThird", 2), ("Entry", "PassageArrival", 1) })
            {
                var gate = At(gates + entry, "TeleportGateBehaviour", RemoteId);
                RunAs(RemoteId, gate, () => gate.RunEvent("_interact"));
                Assert.Less(Vector3.Distance(PuppetOf(RemoteId).SimPosition, room), .05f, $"{entry}: into the room");
                yield return ExpectVoiceZones($"the remote player in the room through {entry}", net, new Dictionary<int, int>());
                RunAs(RemoteId, exit, () => exit.RunEvent("_interact"));
                float off = Vector3.Distance(PuppetOf(RemoteId).SimPosition, Object(gates + arrival).transform.position);
                Record($"{entry}, then Exit: distance to {arrival}", "0", off.ToString("0.###"));
                Assert.Less(off, .05f, $"{entry}, then Exit");
                yield return ExpectVoiceZones($"the remote player back through {entry}'s side", net, new Dictionary<int, int> { { RemoteId, zone } });
            }
            Pass();
        }

        // The dugouts' wall panels (dugout-roster-panel.md): each client sees the one of the dugout the
        // player is in, the passage behind it included, and it works as the menu page does.
        const string WallPanels = "DugoutRosterPanels";

        [Category("DugoutVoice")] public IEnumerator F6_S3_DugoutPanel_FollowsItsPlayer() => DugoutPanel(Net.Agreement);
        [Category("DugoutVoice")] public IEnumerator F6_S4_DugoutPanel_FollowsItsPlayer() => DugoutPanel(Net.Latency);

        UdonBehaviour WallPanel(string team, int id) => At(WallPanels + "/" + team, "RosterPanelBehaviour", id);

        bool WallShown(string team, int id)
        {
            var panel = WallPanel(team, id);
            bool pressed = ((Collider)panel.GetProgramVariable("panelCollider")).enabled;
            // ClientSim Net switches off the canvases of the clients not on screen.
            if (id == LocalId) Assert.AreEqual(pressed, ((Canvas)panel.GetProgramVariable("panelCanvas")).enabled, $"P{id}'s {team} panel: drawn and pressed together");
            return pressed;
        }

        string WallLines() => string.Join(" | ", PlayerIds.Select(c => $"P{c}: Away={WallShown("Away", c)} Home={WallShown("Home", c)}"));

        // Which panel each player sees (null: none).
        IEnumerator ExpectWalls(string label, Net net, Dictionary<int, string> expected) => Await(label + ": the wall panels",
            () => PlayerIds.All(c => new[] { "Away", "Home" }.All(team =>
                WallShown(team, c) == (expected.TryGetValue(c, out string shown) && shown == team))), WallLines, Settle(net));

        string WallName(string team, int id, int role) => WallText(team, id, "roleNameTexts", role);

        // The labels are TextMeshPro, which this assembly does not reference.
        string WallText(string team, int id, string labels, int index)
        {
            var label = ((System.Array)WallPanel(team, id).GetProgramVariable(labels)).GetValue(index);
            return (string)label.GetType().GetProperty("text").GetValue(label);
        }

        IEnumerator DugoutPanel(Net net)
        {
            const int home = 1, pitcher = 0, catcher = 1;
            yield return Connect(net);
            var outside = new Vector3(3f, 0f, -20f);
            var homeDugout = Object("Roster/HomeRoster/HomePoints/HomeDugoutSpawn").transform.position;
            var awayDugout = Object("Roster/AwayRoster/AwayPoints/AwayDugoutSpawn").transform.position;
            PuppetsKnowTheirOwnPosition();
            yield return JoinLooksDone("start");
            yield return Await("rosters ready", () => PlayerIds.All(c => Equals(Call(Roster(c), "IsRosterReady"), true)), null, Settle(net));
            VoiceTeleport(LocalId, outside);
            VoiceTeleport(RemoteId, outside + Vector3.right);
            yield return ExpectWalls("everyone outside", net, new Dictionary<int, string>());

            VoiceTeleport(LocalId, homeDugout);
            VoiceTeleport(RemoteId, awayDugout);
            yield return ExpectWalls("one player in each dugout", net, new Dictionary<int, string> { { LocalId, "Home" }, { RemoteId, "Away" } });

            foreach (int client in PlayerIds)
                foreach (string team in new[] { "Away", "Home" })
                    StringAssert.StartsWith(team.ToUpperInvariant(), WallText(team, client, "teamHeaderTexts", 0), $"P{client}'s {team} panel's heading");

            // The passage behind the rear wall: through the streaming room's exit, by its own interaction.
            var exit = At("VVBCBroadcast/Room/Exit", "TeleportGateBehaviour", RemoteId);
            RunAs(RemoteId, exit, () => exit.RunEvent("_interact"));
            yield return ExpectVoiceZones("the remote player in the 1B passage", net, new Dictionary<int, int> { { LocalId, 1 }, { RemoteId, 1 } });
            yield return ExpectWalls("the 1B passage is in its dugout", net, new Dictionary<int, string> { { LocalId, "Home" }, { RemoteId, "Home" } });

            // A press on the wall is the menu page's request, of the panel's own team.
            var wall = WallPanel("Home", RemoteId);
            RunAs(RemoteId, wall, () => wall.SendCustomEvent("_Role" + pitcher));
            yield return Await("the remote player registered on the wall", () => PlayerIds.All(c => Equals(Call(Roster(c), "GetPlayerAtRole", home, pitcher), RemoteId)),
                () => string.Join(" | ", PlayerIds.Select(c => $"P{c}: {Call(Roster(c), "GetPlayerAtRole", home, pitcher)}")), Settle(net));
            string name = VRCPlayerApi.GetPlayerById(RemoteId).displayName;
            yield return Await("both players' walls show them", () => PlayerIds.All(c => WallName("Home", c, pitcher) != "Entry"),
                () => string.Join(" | ", PlayerIds.Select(c => $"P{c}: {WallName("Home", c, pitcher)} ({name})")), Settle(net));

            // The menu page's request shows on the wall of the same client.
            yield return Register(LocalId, home, catcher);
            yield return Await("the walls show the menu's request", () => PlayerIds.All(c => WallName("Home", c, catcher) != "Entry"),
                () => string.Join(" | ", PlayerIds.Select(c => $"P{c}: {WallName("Home", c, catcher)}")), Settle(net));

            // The umpire's panel can press another player's button; nobody else's can.
            yield return Await("the master is the umpire", () => (bool)Call(Match(LocalId), "IsLocalUmpire"), null, Settle(net));
            bool Pressable(int id, int role) => ((UnityEngine.UI.Button[])WallPanel("Home", id).GetProgramVariable("roleButtons"))[role].interactable;
            yield return Await("who may press whose button", () => Pressable(LocalId, pitcher) && !Pressable(RemoteId, catcher),
                () => $"umpire on the pitcher {Pressable(LocalId, pitcher)}, player on the catcher {Pressable(RemoteId, catcher)}", Settle(net));

            // TP from the wall leaves the dugout and hides it; the way into the streaming room does too.
            RunAs(RemoteId, wall, () => wall.SendCustomEvent("_Tp" + pitcher));
            yield return ExpectWalls("TP to the mound", net, new Dictionary<int, string> { { LocalId, "Home" } });
            VoiceTeleport(RemoteId, homeDugout);
            yield return ExpectWalls("back in the dugout", net, new Dictionary<int, string> { { LocalId, "Home" }, { RemoteId, "Home" } });
            var entry = At("VVBCBroadcast/Gates/Entry", "TeleportGateBehaviour", RemoteId);
            RunAs(RemoteId, entry, () => entry.RunEvent("_interact"));
            yield return ExpectVoiceZones("the remote player in the streaming room", net, new Dictionary<int, int> { { LocalId, 1 } });
            yield return ExpectWalls("the streaming room is outside", net, new Dictionary<int, string> { { LocalId, "Home" } });
            Pass();
        }
    }
}
