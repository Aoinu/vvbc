using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDKBase;

namespace VVBC.Simulation
{
    // The clubhouse (clubhouse.md): players start there, its double door leads to the field, and a
    // respawn without a team comes back to it.
    public partial class BallparkTests
    {
        const string ClubhouseSpawn = "Clubhouse/SpawnPoint", ClubhouseFieldGate = "Clubhouse/FieldGate", ClubhouseArrival = "Clubhouse/FieldArrival";

        [Category("Startup")] public IEnumerator F0_S1_Clubhouse_StartAndDoorToTheField()
        {
            yield return Connect(Net.Agreement);
            var spawn = Object(ClubhouseSpawn).transform;
            var arrival = Object(ClubhouseArrival).transform;
            var local = Networking.LocalPlayer;
            yield return StandsAt("the master starts in the clubhouse", local, spawn);

            // The room has no light probes of its own. The ballpark's light the avatars in it, and only from this place:
            // after a new bake or a move of the room they can be black.
            LightProbes.GetInterpolatedProbe(spawn.position + Vector3.up, null, out var probe);
            var light = new Color[2];
            probe.Evaluate(new[] { Vector3.up, Vector3.down }, light);
            Assert.That(light[0].grayscale + light[1].grayscale, Is.GreaterThan(0.3f), "avatars in the clubhouse are lit: " + light[0] + " " + light[1]);

            // In front of the door the gate, not the door behind it, is what a player points at.
            var gate = At(ClubhouseFieldGate, "TeleportGateBehaviour");
            var box = gate.GetComponent<BoxCollider>();
            var eyes = gate.transform.position + gate.transform.forward * 1.5f + Vector3.up * 0.4f;
            Assert.That(Physics.Raycast(eyes, -gate.transform.forward, out var hit, 2f, ~0, QueryTriggerInteraction.Collide) && hit.collider == box,
                "the field gate is in reach: " + (hit.collider ? hit.collider.name : "nothing"));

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

        static bool Near(Vector3 position, Vector3 target) => Vector3.Distance(position, target) < 0.3f;

        IEnumerator StandsAt(string label, VRCPlayerApi player, Transform point) => Await(label,
            () => Near(player.GetPosition(), point.position) && Quaternion.Angle(player.GetRotation(), point.rotation) < 5f,
            () => player.GetPosition() + " " + player.GetRotation().eulerAngles, Settle(Net.Agreement));
    }
}
