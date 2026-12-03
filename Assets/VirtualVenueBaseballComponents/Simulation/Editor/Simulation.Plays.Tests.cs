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

        IEnumerator Ruling(UdonBehaviour state, int code, int runner = 0, int baseIndex = 0, int? matchOuts = null)
        {
            var umpire = Find("UmpireEngineBehaviour");
            yield return Await($"both play logs contain ruling {code} runner {runner} base {baseIndex}", () =>
                HasRuling(state, code, runner, baseIndex) && HasRuling(Other(state), code, runner, baseIndex),
                () => $"owner {HasRuling(state, code, runner, baseIndex)}, peer {HasRuling(Other(state), code, runner, baseIndex)}, " +
                    $"reviews {Call(umpire, "GetReviewCount")}, first review {Call(umpire, "GetReviewField", 0, 0)}; " +
                    $"history {umpire.GetProgramVariable("_histCount")}, contacts {Call(umpire, "GetEventLogCount")}, " +
                    $"open {Call(umpire, "HasOpenAdjudication")}, exit {umpire.GetProgramVariable("_exitKind")}, " +
                    $"engine play {DescribeEnginePlay(umpire)}", 8);
            string outs = matchOuts.HasValue ? "GetOuts" : "GetShownOuts";
            Assert.AreEqual(matchOuts ?? 0, Call(state, outs), "outs on owner");
            Assert.AreEqual(matchOuts ?? 0, Call(Other(state), outs), "outs on peer");
        }

        static string DescribeEnginePlay(UdonBehaviour umpire)
        {
            // PlayRules runtime fields followed by the locked defensive slots and runner tuples.
            if (!(umpire.GetProgramVariable("_p") is int[] state) || state.Length < 110) return "unavailable";
            return $"batted {state[28]}, physical {state[37]}/{state[38]}/{state[39]}, " +
                $"roles {string.Join("/", state.Skip(50).Take(10))}, runners {string.Join("/", state.Skip(78).Take(32))}";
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
            NetSimPuppet nextBatter = relay ? NetSimApi.AddPlayer("Next batter") : null;
            if (relay)
            {
                state = Find("MatchControllerBehaviour");
                if (extraRunner) extraRunner.Teleport(first, Quaternion.identity);
                yield return SetUpOfficialFielding(state, baseman, nextBatter, extraRunner, secondForce ? 3 : 2);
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
                    pose.Set(baseman.Player, HumanBodyBones.LeftFoot, forceContact + Vector3.right, Quaternion.identity);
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
                    yield return Ruling(state, 10, matchOuts: relay ? (int?)0 : null);
                    if (play == Play.TagOut || play == Play.TagOnBase)
                    {
                        Vector3 runnerPos = play == Play.TagOnBase ? first : Vector3.Lerp(home, first, 0.5f);
                        player.TeleportTo(runnerPos, Quaternion.identity);
                        if (play == Play.TagOnBase) yield return Await("runner reached first", () => Equals(Call(state, "GetShownRunner", 1), player.playerId));
                        var detector = Other(Find("TagContactDetectorBehaviour"));
                        int before = (int)Call(detector, "GetContactCount");
                        int releases = (int)Call(detector, "GetReleaseCount");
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
                            Hands(pose, remote.Player, runnerPos + Vector3.up * 3);
                            yield return Await("fielder glove stopped touching the runner", () =>
                                (int)Call(detector, "GetReleaseCount") == releases + 1);
                        }
                    }
                    if (relay)
                    {
                        if (play == Play.FirstSafe) player.TeleportTo(first, Quaternion.identity);
                        if (extraRunner) extraRunner.GoTo(second);
                        Assert.AreEqual(nextBatter.Player.playerId, Call(state, "GetBatterId"), "next PA on owner");
                        Assert.AreEqual(nextBatter.Player.playerId, Call(Other(state), "GetBatterId"), "next PA on peer");
                        int batterRunner = (int)Call(state, "GetRunnerIdOnBase", 0);
                        int runner = extraRunner ? (int)Call(state, "GetRunnerIdOnBase", 1) : batterRunner;
                        Assert.Greater(batterRunner, 0, "official batter-runner at home");
                        Assert.Greater(runner, 0, "official forced runner at starting base");
                        yield return ThrowTo(ball, remote, baseman, target, pose);
                        pose.Set(baseman.Player, HumanBodyBones.LeftFoot, forceContact, Quaternion.identity);
                        bool safe = play == Play.FirstSafe;
                        yield return Ruling(state, safe ? 14 : 13, runner, secondForce ? 2 : 1, safe ? 0 : 1);
                        if (play == Play.DoublePlay)
                        {
                            remote.Teleport(first, Quaternion.identity);
                            yield return ThrowTo(ball, baseman, remote, first, pose);
                            pose.Set(remote.Player, HumanBodyBones.LeftFoot, firstContact, Quaternion.identity);
                            yield return Ruling(state, 13, batterRunner, 1, 2);
                        }
                    }
                }
            }
            result.status = "pass";
        }

        IEnumerator SetUpOfficialFielding(UdonBehaviour match, NetSimPuppet baseman, NetSimPuppet nextBatter, NetSimPuppet runner, int baseRole)
        {
            var roster = Find("RosterManagerBehaviour");
            var peerMatch = Other(match);
            var authority = Other(Find("ProductionMatchOperatorAuthorityBehaviour"));
            var shortstop = Other(roster);
            var receiving = OnField(baseman, roster);
            int batterId = Networking.LocalPlayer.playerId;
            yield return Await("official fielding clients ready", () =>
                receiving && Equals(Call(receiving, "IsRosterReady"), true) &&
                Equals(Call(shortstop, "IsRosterReady"), true) && Equals(Call(roster, "IsRosterReady"), true) &&
                Equals(Call(authority, "IsReady"), true) && Equals(Call(peerMatch, "IsMatchReady"), true));
            Assert.AreEqual(true, Call(authority, "SubmitClaim"));
            Assert.AreEqual(true, Call(roster, "SubmitRole", 0, 9));
            Assert.AreEqual(true, Call(shortstop, "SubmitRole", 1, 5));
            Assert.AreEqual(true, Call(receiving, "SubmitRole", 1, baseRole));
            yield return Await("batter, fielders and umpire synced", () =>
                Equals(Call(roster, "GetPlayerAtOrder", 0, 1), batterId) &&
                Equals(Call(shortstop, "GetPlayerAtOrder", 0, 1), batterId) &&
                Equals(Call(roster, "GetPlayerAtRole", 1, 5), remote.Player.playerId) &&
                Equals(Call(shortstop, "GetPlayerAtRole", 1, baseRole), baseman.Player.playerId) &&
                Equals(Call(authority, "GetUmpireId"), remote.Player.playerId));
            var nextRoster = OnField(nextBatter, roster);
            yield return Await("next batter roster ready", () =>
                nextRoster && Equals(Call(nextRoster, "IsRosterReady"), true) &&
                Equals(Call(nextRoster, "GetPlayerAtOrder", 0, 1), batterId));
            Assert.AreEqual(true, Call(nextRoster, "SubmitRole", 0, 7));
            yield return Await("next batter registered in second spot", () =>
                Equals(Call(roster, "GetPlayerAtOrder", 0, 2), nextBatter.Player.playerId) &&
                Equals(Call(shortstop, "GetPlayerAtOrder", 0, 2), nextBatter.Player.playerId));
            if (runner)
            {
                var runnerRoster = OnField(runner, roster);
                yield return Await("runner roster ready", () =>
                    runnerRoster && Equals(Call(runnerRoster, "IsRosterReady"), true) &&
                    Equals(Call(runnerRoster, "GetPlayerAtOrder", 0, 1), batterId));
                Assert.AreEqual(true, Call(runnerRoster, "SubmitRole", 0, 8));
                yield return Await("first base runner registered", () =>
                    Equals(Call(roster, "GetPlayerAtOrder", 0, 3), runner.Player.playerId) &&
                    Equals(Call(shortstop, "GetPlayerAtOrder", 0, 3), runner.Player.playerId));
            }
            Call(peerMatch, "SubmitStartMatch");
            yield return Await("official fielding match started", () =>
                Equals(Call(match, "GetPhase"), 1) && Equals(Call(peerMatch, "GetPhase"), 1));
            if (runner)
            {
                Call(peerMatch, "SubmitEdit", 6, 1, runner.Player.playerId, 0, (int)Call(peerMatch, "GetMatchRevision"));
                yield return Await("initial runner on first synchronized", () =>
                    Equals(Call(match, "GetRunnerOnBase", 1), runner.Player.playerId) &&
                    Equals(Call(peerMatch, "GetRunnerOnBase", 1), runner.Player.playerId));
            }
            yield return StartOfficialPlay(match, peerMatch);
        }

        IEnumerator ThrowTo(UdonBehaviour ball, NetSimPuppet from, NetSimPuppet to, Vector3 target, ScenarioPose pose)
        {
            var start = from.SimPosition;
            from.Teleport(start, Quaternion.LookRotation(target - start));
            NetSimApi.Grab(from.Player.displayName, ball.gameObject.name);
            yield return Await("ball moved into throwing hand", () => Equals(Call(ball, "ConfirmedHoldMode"), 2) &&
                Equals(Call(ball, "ConfirmedHolderId"), from.Player.playerId));
            var throwBall = OnField(from, ball);
            var release = throwBall.GetComponent<Rigidbody>().position;
            var direction = target - release;
            direction.y = 0f;
            pose.Set(from.Player, HumanBodyBones.Head, start + Vector3.up * 1.6f, Quaternion.LookRotation(direction));
            int handSnapshot = (int)Call(throwBall, "ConfirmedHoldSequence");
            int releaseCount = (int)throwBall.GetProgramVariable("releaseCount");
            NetSimApi.Drop(from.Player.displayName);
            // NetSim may release the proxy pickup during the hand-possession snapshot.
            // Deliver the input through the same BallBehaviour OnDrop callback in its VM.
            if (Equals(throwBall.GetProgramVariable("releaseCount"), releaseCount))
                NetSim.Instance.RunOnClient(from, ball.gameObject, _ => throwBall.RunEvent("_onDrop"));
            Assert.AreEqual(releaseCount + 1, throwBall.GetProgramVariable("releaseCount"), "throw release accepted once");
            var receiverBall = OnField(to, ball);
            yield return Await("receiver saw throw snapshot", () =>
            {
                int history = (int)Call(receiverBall, "GetPossessionHistoryCount");
                for (int i = 0; i < history; i++)
                    if (Equals(Call(receiverBall, "GetPossessionHistoryField", i, 5), 4) &&
                        Equals(Call(receiverBall, "GetPossessionHistoryField", i, 1), from.Player.playerId) &&
                        (int)Call(receiverBall, "GetPossessionHistoryField", i, 0) > handSnapshot) return true;
                return false;
            },
                () => $"release count {throwBall.GetProgramVariable("releaseCount")}, receiver snapshot {Call(receiverBall, "GetPossessionHistoryField", 0, 5)}", 6);
            yield return Await("receiver caught throw at base", () =>
            {
                var pos = receiverBall.transform.position;
                if (Vector3.Distance(pos, target + Vector3.up) < 2.1f) Hands(pose, to.Player, pos);
                return Equals(Call(ball, "ConfirmedHolderId"), to.Player.playerId) &&
                    Equals(Call(receiverBall, "ConfirmedHolderId"), to.Player.playerId);
            }, () => $"receiver {to.SimPosition}, ball {receiverBall.transform.position}, holder {Call(receiverBall, "ConfirmedHolderId")}", 8);
        }
    }
}
