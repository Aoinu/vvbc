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
    }
}
