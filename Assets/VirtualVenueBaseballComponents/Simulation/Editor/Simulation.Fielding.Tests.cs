using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    public partial class SimulationTests
    {
        [UnityTest, Category("Catch")]
        public IEnumerator A1_PitchCaught() => CatchPitch(true);
        [UnityTest, Category("Catch")]
        public IEnumerator A4_MissedPitch() => CatchPitch(false);

        IEnumerator CatchPitch(bool shouldCatch)
        {
            var ball = Find("BallBehaviour");
            var peer = Other(ball);
            var player = Networking.LocalPlayer;
            var glove = Networking.GetPlayerObjects(player).Where(g => g)
                .SelectMany(g => g.GetComponentsInChildren<UdonBehaviour>(true))
                .Single(u => u.programSource && u.programSource.name == "GloveBehaviour");
            var target = new Vector3(4, 1.3f, 5);
            using (var pose = new ScenarioPose())
            {
                player.TeleportTo(target - Vector3.up * 1.3f + Vector3.right * 0.5f, Quaternion.identity);
                pose.Set(player, HumanBodyBones.LeftHand, target, Quaternion.identity);
                pose.Set(player, HumanBodyBones.RightHand, target, Quaternion.identity);
                Call(glove, "SetEquipped", true);
                yield return Await("local catching glove enabled", () => Equals(glove.GetProgramVariable("catchReady"), true));
                var center = (Vector3)glove.GetProgramVariable("catchCenter");
                var start = center + Vector3.forward * 1.5f + Vector3.up * 0.11f + (shouldCatch ? Vector3.zero : Vector3.right * 2);
                Pitch(ball, start, Vector3.back * 10, Vector3.zero, Networking.GetServerTimeInSeconds(),
                    0, 0f, Vector3.zero, 0f, 0f, 1000000000 + player.playerId, 1);
                if (shouldCatch)
                {
                    yield return Await("catch confirmed by both ball VMs", () =>
                        Equals(Call(ball, "ConfirmedHolderId"), player.playerId) && Equals(Call(peer, "ConfirmedHolderId"), player.playerId) &&
                        Equals(Call(ball, "ConfirmedHoldMode"), 1) && Equals(Call(peer, "ConfirmedHoldMode"), 1));
                }
                else
                {
                    yield return Await("both pitches passed glove", () =>
                        Equals(Call(ball, "CurrentLineageNumber"), 1) && Equals(Call(peer, "CurrentLineageNumber"), 1) &&
                        ball.transform.position.z < center.z - 0.5f && peer.transform.position.z < center.z - 0.5f);
                    foreach (var vm in new[] { ball, peer })
                    {
                        Assert.AreEqual(false, Call(vm, "HasConfirmedHold"));
                        int entries = (int)Call(vm, "GetPossessionHistoryCount");
                        Assert.Greater(entries, 0);
                        for (int i = 0; i < entries; i++) Assert.AreEqual(0, Call(vm, "GetPossessionHistoryField", i, 2));
                    }
                }
            }
            result.status = "pass";
        }

        [UnityTest, Category("Fielding")]
        public IEnumerator C7_BaseContactRegions()
        {
            var detector = Find("BaseTouchDetectorBehaviour");
            var box = ((UdonBehaviour[])detector.GetProgramVariable("zones"))[1];
            var center = (Vector3)Call(box, "GetBoxCenter");
            var player = Networking.LocalPlayer;
            Vector3 outside = center + Vector3.right * 1.5f;
            var bones = new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot };
            using (var pose = new ScenarioPose())
            {
                foreach (var bone in bones) pose.Set(player, bone, outside, Quaternion.identity);
                player.TeleportTo(outside, Quaternion.identity);
                yield return Await("first base clear", () => Equals(Call(detector, "GetParts", 1), 0));
                for (int i = 0; i < bones.Length; i++)
                {
                    int enters = (int)Call(detector, "GetEnterCount", 1);
                    int exits = (int)Call(detector, "GetExitCount", 1);
                    pose.Set(player, bones[i], center, Quaternion.identity);
                    yield return Await(bones[i] + " enter", () => Equals(Call(detector, "GetParts", 1), 2 << i) &&
                        Equals(Call(detector, "GetEnterCount", 1), enters + 1));
                    pose.Set(player, bones[i], outside, Quaternion.identity);
                    yield return Await(bones[i] + " exit", () => Equals(Call(detector, "GetParts", 1), 0) &&
                        Equals(Call(detector, "GetExitCount", 1), exits + 1));
                }
                player.TeleportTo(center, Quaternion.identity);
                yield return Await("capsule enter", () => Equals(Call(detector, "GetParts", 1), 1));
                player.TeleportTo(outside, Quaternion.identity);
                yield return Await("capsule exit", () => Equals(Call(detector, "GetParts", 1), 0));
            }
            result.status = "pass";
        }
    }
}
