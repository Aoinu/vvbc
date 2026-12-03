using System.Collections;
using System.Linq;
using ClientSimNet;
using NUnit.Framework;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    public partial class SimulationTests
    {
        enum Play { GroundCatch, FlyOut, FirstOut, FirstSafe, SecondOut, TagOut, TagOnBase, DoublePlay }

        [Category("Catch")] public IEnumerator A2_GroundCatch() => FieldPlay(Play.GroundCatch);
        [Category("Catch")] public IEnumerator A3_FlyOut() => FieldPlay(Play.FlyOut);
        [Category("Fielding")] public IEnumerator C1_FirstForce() => FieldPlay(Play.FirstOut);
        [Category("Fielding")] public IEnumerator C2_FirstSafe() => FieldPlay(Play.FirstSafe);
        [Category("Fielding")] public IEnumerator C3_SecondForce() => FieldPlay(Play.SecondOut);
        [Category("Fielding")] public IEnumerator C4_TagOut() => FieldPlay(Play.TagOut);
        [Category("Fielding")] public IEnumerator C5_TagOnBase() => FieldPlay(Play.TagOnBase);
        [Category("Fielding")] public IEnumerator C6_DoublePlay() => FieldPlay(Play.DoublePlay);

        static UdonBehaviour PlayerProgram(VRCPlayerApi player, string program) =>
            Networking.GetPlayerObjects(player).Where(g => g).SelectMany(g => g.GetComponentsInChildren<UdonBehaviour>(true))
                .Single(u => u.programSource && u.programSource.name == program);

        static void Hands(ScenarioPose pose, VRCPlayerApi player, Vector3 position)
        {
            pose.Set(player, HumanBodyBones.LeftHand, position, Quaternion.identity);
            pose.Set(player, HumanBodyBones.RightHand, position, Quaternion.identity);
        }

        UdonBehaviour OnField(NetSimPuppet fielder, UdonBehaviour program) =>
            NetSim.Instance.UbIn(program, fielder.Player.playerId);

        IEnumerator Equip(NetSimPuppet fielder)
        {
            UdonBehaviour glove = null;
            yield return Await(fielder.Player.displayName + " glove VM started", () =>
            {
                var roots = Networking.GetPlayerObjects(fielder.Player);
                if (roots == null || !roots.Any(g => g)) return false;
                glove = OnField(fielder, PlayerProgram(fielder.Player, "GloveBehaviour"));
                return glove && glove.TryGetProgramVariable("equipped", out _);
            });
            Call(glove, "SetEquipped", true);
            yield return Await(fielder.Player.displayName + " glove ready", () => Equals(glove.GetProgramVariable("catchReady"), true));
        }

        static bool HasRuling(UdonBehaviour state, int code, int runner, int baseIndex)
        {
            int count = (int)Call(state, "GetHistoryEntryCount", 0);
            for (int i = 0; i < count; i++)
            {
                if (!Equals(Call(state, "GetHistoryEntry", 0, i, 0), code)) continue;
                if (runner > 0 && !Equals(Call(state, "GetHistoryEntry", 0, i, 3), runner)) continue;
                if (baseIndex > 0 && !Equals(Call(state, "GetHistoryEntry", 0, i, 4), baseIndex)) continue;
                return true;
            }
            return false;
        }

        IEnumerator Ruling(UdonBehaviour state, int code, int runner = 0, int baseIndex = 0)
        {
            yield return Await($"both play logs contain ruling {code} runner {runner} base {baseIndex}", () =>
                HasRuling(state, code, runner, baseIndex) && HasRuling(Other(state), code, runner, baseIndex));
            Assert.AreEqual(0, Call(state, "GetShownOuts"), "practice O on owner");
            Assert.AreEqual(0, Call(Other(state), "GetShownOuts"), "practice O on peer");
        }

        IEnumerator FieldPlay(Play play)
        {
            var player = Networking.LocalPlayer;
            var ball = Find("BallBehaviour");
            var state = Find("PracticeGameStateBehaviour");
            var zone = Find("StrikeZoneBehaviour");
            var box = zone.GetComponentsInChildren<BoxCollider>().First(b => b.name == "BatterBoxLeft");
            var geometry = Find("FairFoulFieldGeometryBehaviour");
            var first = ((Transform)geometry.GetProgramVariable("firstBase")).position;
            var third = ((Transform)geometry.GetProgramVariable("thirdBase")).position;
            var home = ((Transform)geometry.GetProgramVariable("homePlate")).position;
            var second = first + third - home;
            var zones = (UdonBehaviour[])Find("BaseTouchDetectorBehaviour").GetProgramVariable("zones");
            var firstContact = (Vector3)Call(zones[1], "GetBoxCenter");
            var forceContact = (Vector3)Call(zones[(play == Play.SecondOut || play == Play.DoublePlay) ? 2 : 1], "GetBoxCenter");
            bool secondForce = play == Play.SecondOut || play == Play.DoublePlay;
            bool relay = secondForce || play == Play.FirstOut || play == Play.FirstSafe;
            NetSimPuppet extraRunner = secondForce ? NetSimApi.AddPlayer("First base runner") : null;
            NetSimPuppet baseman = relay ? NetSimApi.AddPlayer("Receiving fielder") : null;
            if (extraRunner)
            {
                extraRunner.Teleport(first, Quaternion.identity);
                yield return Await("practice ready", () => Equals(Call(state, "IsActive"), true));
                Assert.AreEqual(1, Call(state, "ApplyEdit", 6, 1, extraRunner.Player.playerId), "set initial runner");
            }
            player.TeleportTo(box.bounds.center - Vector3.up * box.bounds.extents.y, Quaternion.identity);
            yield return Await("batter occupies box", () => Equals(Call(zone, "IsLocalOccupant"), true));
            Vector3 target = secondForce ? second : first;
            bool fly = play == Play.FlyOut;
            Vector3 direction = (second - home).normalized;
            Vector3 location = home + direction * (fly ? 10 : 9);
            using (var pose = new ScenarioPose())
            {
                remote.Teleport(location + Vector3.right, Quaternion.LookRotation(target - location));
                Hands(pose, remote.Player, location + Vector3.up * 1.4f);
                remote.GoTo(location);
                yield return Equip(remote);
                if (baseman)
                {
                    baseman.Teleport(target, Quaternion.LookRotation(first - location));
                    pose.Set(baseman.Player, HumanBodyBones.LeftFoot, forceContact, Quaternion.identity);
                    Hands(pose, baseman.Player, target + Vector3.up);
                    yield return Equip(baseman);
                }
                var release = home + Vector3.forward * 5 + Vector3.up;
                double releaseTime = Networking.GetServerTimeInSeconds();
                Pitch(ball, release, Vector3.back * 12,
                    Vector3.zero, releaseTime, 0, 0f, Vector3.zero, 0f, 0f, 1000000000 + player.playerId, 1);
                yield return Await("live pitch with batter", () => Equals(Call(state, "GetBatterId"), player.playerId) &&
                    Equals(Call(ball, "CurrentLineageNumber"), 1) &&
                    ContactServerTime() >= releaseTime + 0.025 &&
                    Vector3.Distance(ball.GetComponent<Rigidbody>().position, release) > 0.5f,
                    () => $"release {releaseTime:F3}, next contact {ContactServerTime():F3}");
                Hit(ball, direction * 8 + Vector3.up * (fly ? 5 : -3), player.playerId, 0.8f);
                var fielderBall = Other(ball);
                yield return Await("remote batted flight", () => Equals(Call(fielderBall, "BattedFlight"), true));
                yield return Await("fielder intercepts " + (fly ? "fly" : "grounder"), () =>
                {
                    var pos = fielderBall.transform.position;
                    if ((fly || Equals(Call(ball, "FlightGrounded"), true)) && Vector3.Distance(pos, home) > 1.5f)
                    {
                        var offset = pos - remote.SimPosition;
                        offset.y = 0f;
                        if (offset.sqrMagnitude < 2.25f && pos.y < remote.SimPosition.y + 2.5f)
                            Hands(pose, remote.Player, pos);
                    }
                    return Equals(Call(ball, "ConfirmedHolderId"), remote.Player.playerId) &&
                        Equals(Call(fielderBall, "ConfirmedHolderId"), remote.Player.playerId);
                }, () => $"grounded local/remote {Call(ball, "FlightGrounded")}/{Call(fielderBall, "FlightGrounded")}, ball {fielderBall.transform.position}, " +
                    $"fielder {remote.SimPosition}, broad phase {fielderBall.GetProgramVariable("catchBroadPhaseTests")}, " +
                    $"local/remote holder {Call(ball, "ConfirmedHolderId")}/{Call(fielderBall, "ConfirmedHolderId")}", 6);
                if (fly) yield return Ruling(state, 11);
                else
                {
                    yield return Ruling(state, 10);
                    if (play == Play.TagOut || play == Play.TagOnBase)
                    {
                        Vector3 runnerPos = play == Play.TagOnBase ? first : Vector3.Lerp(home, first, 0.5f);
                        player.TeleportTo(runnerPos, Quaternion.identity);
                        if (play == Play.TagOnBase) yield return Await("runner reached first", () => Equals(Call(state, "GetShownRunner", 1), player.playerId));
                        var detector = Other(Find("TagContactDetectorBehaviour"));
                        int before = (int)Call(detector, "GetContactCount");
                        remote.GoTo(runnerPos);
                        yield return Await("fielder approaches runner", () => Vector3.Distance(remote.SimPosition, runnerPos) < 1);
                        Hands(pose, remote.Player, runnerPos + Vector3.up * 0.8f);
                        yield return Await("fielder detected tag", () => (int)Call(detector, "GetContactCount") > before);
                        if (play == Play.TagOut) yield return Ruling(state, 15, player.playerId);
                        else
                        {
                            double until = Networking.GetServerTimeInSeconds() + 3;
                            yield return Await("settled tag", () => Networking.GetServerTimeInSeconds() > until);
                            foreach (var view in new[] { state, Other(state) })
                            {
                                Assert.IsFalse(HasRuling(view, 15, player.playerId, 0));
                                Assert.AreEqual(player.playerId, Call(view, "GetShownRunner", 1));
                            }
                        }
                    }
                    if (relay)
                    {
                        if (play == Play.FirstSafe) player.TeleportTo(first, Quaternion.identity);
                        if (extraRunner) extraRunner.GoTo(second);
                        yield return ThrowTo(ball, remote, baseman, target, pose);
                        int runner = extraRunner ? extraRunner.Player.playerId : player.playerId;
                        yield return Ruling(state, play == Play.FirstSafe ? 14 : 13, runner, secondForce ? 2 : 1);
                        if (play == Play.DoublePlay)
                        {
                            remote.Teleport(first, Quaternion.identity);
                            pose.Set(remote.Player, HumanBodyBones.LeftFoot, firstContact, Quaternion.identity);
                            yield return ThrowTo(ball, baseman, remote, first, pose);
                            yield return Ruling(state, 13, player.playerId, 1);
                        }
                    }
                }
            }
            result.status = "pass";
        }

        IEnumerator ThrowTo(UdonBehaviour ball, NetSimPuppet from, NetSimPuppet to, Vector3 target, ScenarioPose pose)
        {
            var start = from.SimPosition;
            from.Teleport(start, Quaternion.LookRotation(target - start));
            NetSimApi.Grab(from.Player.displayName, ball.gameObject.name);
            yield return Await("ball moved into throwing hand", () => Equals(Call(ball, "ConfirmedHoldMode"), 2) &&
                Equals(Call(ball, "ConfirmedHolderId"), from.Player.playerId));
            var throwBall = OnField(from, ball);
            var release = throwBall.transform.position;
            var direction = target - release;
            direction.y = 0f;
            pose.Set(from.Player, HumanBodyBones.Head, start + Vector3.up * 1.6f, Quaternion.LookRotation(direction));
            NetSimApi.Drop(from.Player.displayName);
            var receiverBall = OnField(to, ball);
            yield return Await("receiver saw throw snapshot", () =>
                Equals(Call(receiverBall, "GetPossessionHistoryField", 0, 5), 4));
            yield return Await("receiver caught throw at base", () =>
            {
                var pos = receiverBall.transform.position;
                if (Vector3.Distance(pos, target + Vector3.up) < 2.1f) Hands(pose, to.Player, pos);
                return Equals(Call(ball, "ConfirmedHolderId"), to.Player.playerId) &&
                    Equals(Call(receiverBall, "ConfirmedHolderId"), to.Player.playerId);
            });
        }
    }
}
