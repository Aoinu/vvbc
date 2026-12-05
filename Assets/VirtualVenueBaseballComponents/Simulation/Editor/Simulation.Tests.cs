using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClientSimNet;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    public partial class SimulationTests
    {
        [Serializable] class Observation
        {
            public double serverTime;
            public string check, expected, actual;
        }
        [Serializable] class Result
        {
            public string scenario, status, error;
            public List<Observation> timeline = new List<Observation>();
            public List<string> diagnostics = new List<string>();
            public NetSimApi.Report network;
            public List<ClientState> clients = new List<ClientState>();
        }
        internal const string ResultDirectory = "Library/VVBC/Simulation";
        Result result;
        NetSimPuppet remote;
        Action restoreGravity;
        Action restorePlayerObjects;
        UdonBehaviour Find(string program) => SimulationScene.Find(SceneManager.GetActiveScene(), program);
        UdonBehaviour Other(UdonBehaviour original)
        {
            var copy = NetSim.Instance.UbIn(original, remote.Player.playerId);
            Assert.That(copy && copy != original, "Missing independent VM for " + original.name);
            return copy;
        }

        static object Call(UdonBehaviour vm, string method, params object[] args)
        {
            string symbol = args.Length == 0 ? method : method + "__" +
                string.Join("_", args.Select(a => a.GetType().FullName.Replace(".", "")));
            if (args.Length > 0 && !vm.TryGetProgramVariable("__" + symbol + "_p_0", out _)) symbol = method;
            for (int i = 0; i < args.Length; i++)
            {
                string slot = "__" + symbol + "_p_" + i;
                Assert.That(vm.TryGetProgramVariable(slot, out _), vm.name + " missing " + slot);
                vm.SetProgramVariable(slot, args[i]);
            }
            vm.SendCustomEvent(symbol);
            vm.TryGetProgramVariable("__" + symbol + "_ret", out object value);
            return value;
        }

        // The ball's local history in one call (BallBehaviour.CopyPossessionHistory): entry 0 the
        // newest, 9 fields per entry.
        class BallHistory { public int count; public int[] fields = new int[16 * 9]; public double[] times = new double[16]; public Vector3[] positions = new Vector3[16]; }

        static BallHistory History(UdonBehaviour ball)
        {
            var h = new BallHistory();
            h.count = (int)Call(ball, "CopyPossessionHistory", h.fields, h.times, h.positions);
            return h;
        }

        static void Pitch(UdonBehaviour ball, params object[] args)
        {
            Assert.AreEqual(true, Call(ball, "LaunchPitchLocal", args), "pitch release");
            Call(ball, "QueuePitch", args);
        }

        // BallBehaviour converts the fixed-time contact sample to server time before publishing.
        static double ContactServerTime() => Networking.GetServerTimeInSeconds() - (Time.time - Time.fixedTime);

        static void Hit(UdonBehaviour ball, Vector3 velocity, int batter, float strength)
        {
            var body = ball.GetComponent<Rigidbody>();
            Assert.AreEqual(true, Call(ball, "ApplyContactResult", (int)ball.GetProgramVariable("flightSequence"),
                Time.fixedTime, body.position, body.velocity, body.angularVelocity, velocity, Vector3.zero, batter, strength),
                "bat contact rejected");
        }

        internal IEnumerator StartWorld(string scenario, IEnumerable<string> startupDiagnostics)
        {
            result = new Result { scenario = scenario, status = "running" };
            result.diagnostics.AddRange(startupDiagnostics);
            Application.logMessageReceived += Log;
            Save();
            yield return Await("ClientSim Net ready", () => NetSimApi.IsReady);
            yield return null;
            NetSimApi.Preset("Perfect");
            InstallGravityAdapter();
            InstallPlayerObjectAdapter();
            remote = NetSimApi.AddPlayer("VVBC Fielder");
            yield return Await("remote world", () => NetSim.Instance.WorldOfPlayer(remote.Player.playerId)?.Root != null);
        }

        void InstallGravityAdapter()
        {
            var getGravity = VRCPlayerApi._GetGravityStrength;
            VRCPlayerApi._GetGravityStrength = p => p == null || !p.isLocal ? 1f : getGravity(p);
            restoreGravity = () => VRCPlayerApi._GetGravityStrength = getGravity;
        }

        void InstallPlayerObjectAdapter()
        {
            var getRoots = Networking._GetPlayerPersistence;
            int localId = Networking.LocalPlayer.playerId;
            Networking._GetPlayerPersistence = player =>
            {
                var roots = getRoots(player);
                var viewer = Networking.LocalPlayer;
                if (viewer == null || viewer.playerId == localId) return roots;
                return roots.Select(root => NetSim.Instance.GoIn(root, viewer.playerId))
                    .Where(root => root).ToArray();
            };
            restorePlayerObjects = () => Networking._GetPlayerPersistence = getRoots;
        }

        void Log(string msg, string trace, LogType type)
        {
            if (type != LogType.Log) result.diagnostics.Add(type + " " + msg + "\n" + trace);
        }

        internal static void BeginScenario(string id)
        {
            Write(new Result { scenario = id, status = "not-run" });
        }

        void Save() => Write(result);

        static void Write(Result result)
        {
            Directory.CreateDirectory(ResultDirectory);
            File.WriteAllText(Path.Combine(ResultDirectory, result.scenario + ".json"), JsonUtility.ToJson(result, true));
        }

        internal string StopWorld(Exception failure)
        {
            if (result != null)
            {
                Application.logMessageReceived -= Log;
                if (NetSimApi.IsReady)
                {
                    result.network = NetSimApi.GetReport(200);
                    foreach (var p in result.network.players)
                    {
                        try { result.clients.Add(Capture(p.id)); }
                        catch (Exception e) { result.diagnostics.Add("state capture " + p.name + ": " + e.Message); }
                    }
                }
                if (failure != null)
                {
                    result.status = "fail";
                    result.error = failure.ToString();
                }
                if (result.status != "pass")
                {
                    result.status = "fail";
                    if (string.IsNullOrEmpty(result.error)) result.error = "Scenario did not reach its final verification.";
                }
                Save();
            }
            if (NetSim.Instance) NetSim.Instance.enabled = false;
            restorePlayerObjects?.Invoke();
            restoreGravity?.Invoke();
            return result?.status ?? "fail";
        }

        IEnumerator Await(string label, Func<bool> condition, Func<string> observed = null, double timeoutSeconds = 20)
        {
            double end = EditorApplication.timeSinceStartup + timeoutSeconds;
            while (!condition())
            {
                if (EditorApplication.timeSinceStartup >= end)
                {
                    result.error = label + " timed out";
                    Record(label, "true", observed?.Invoke() ?? "false");
                    Assert.Fail(result.error);
                }
                yield return null;
            }
            Record(label, "true", observed?.Invoke() ?? "true");
            Save();
        }

        void Record(string label, string expected, string actual) =>
            result.timeline.Add(new Observation { serverTime = NetSimApi.IsReady ? Networking.GetServerTimeInSeconds() : 0,
                check = label, expected = expected, actual = actual });

        [Category("Network")]
        public IEnumerator N1_RemoteUmpireClaimAndOwnership() => NetworkClaim("Perfect");

        [Category("Network")]
        public IEnumerator N2_DelayedRemoteClaim() => NetworkClaim("Normal");

        IEnumerator NetworkClaim(string preset)
        {
            NetSimApi.Preset(preset);
            var local = Find("ProductionMatchOperatorAuthorityBehaviour");
            var peer = Other(local);
            yield return Await("both authority VMs ready", () => Equals(Call(local, "IsReady"), true) && Equals(Call(peer, "IsReady"), true));
            int revision = (int)Call(local, "GetRevision");
            int id = remote.Player.playerId;
            Assert.AreNotEqual(id, Call(local, "GetUmpireId"));
            Assert.AreEqual(true, Call(peer, "SubmitClaim"));
            yield return Await("RequestClaim on owner and confirmed remote revision", () =>
                Equals(Call(local, "GetUmpireId"), id) && Equals(Call(peer, "GetUmpireId"), id) &&
                Equals(Call(local, "GetRevision"), revision + 1) && Equals(Call(peer, "GetRevision"), revision + 1));
            NetSimApi.TakeOwnership(remote.Player.displayName, local.gameObject.name);
            yield return Await("owner transfer and recovery", () => Networking.GetOwner(local.gameObject)?.playerId == id &&
                Equals(Call(peer, "IsReady"), true) && Equals(Call(peer, "GetUmpireId"), id));
            result.status = "pass";
        }

        [Category("Network")]
        public IEnumerator N3_OfficialPlayOrderDuplicateAndLateEvent()
        {
            // The Umpire sends the newer record first, then the older record. ClientSim Net
            // delivers both reliably. This reproduces reversed observation order at the consumer.
            NetSimApi.Preset("Normal");
            var authority = Find("ProductionMatchOperatorAuthorityBehaviour");
            var match = Find("MatchControllerBehaviour");
            var roster = Find("RosterManagerBehaviour");
            var peerMatch = Other(match);
            var peerAuthority = Other(authority);
            yield return Await("official roster and authority ready", () =>
                Equals(Call(peerAuthority, "IsReady"), true) && Equals(Call(peerMatch, "IsMatchReady"), true) &&
                Equals(Call(roster, "IsRosterReady"), true) && Equals(Call(Other(roster), "IsRosterReady"), true));
            int batter = Networking.LocalPlayer.playerId;
            int umpire = remote.Player.playerId;
            Assert.AreEqual(true, Call(peerAuthority, "SubmitClaim"));
            Assert.AreEqual(true, Call(roster, "SubmitRole", 0, 9));
            yield return Await("away batter and umpire synced", () =>
                Equals(Call(roster, "GetPlayerAtOrder", 0, 1), batter) &&
                Equals(Call(Other(roster), "GetPlayerAtOrder", 0, 1), batter) &&
                Equals(Call(peerAuthority, "GetUmpireId"), umpire));
            Call(peerMatch, "SubmitStartMatch");
            yield return Await("official match started on both VMs", () =>
                Equals(Call(match, "GetPhase"), 1) && Equals(Call(peerMatch, "GetPhase"), 1));
            yield return StartOfficialPlay(match, peerMatch);
            int oldPlay = (int)Call(match, "GetPlayId");
            double earlier = Networking.GetServerTimeInSeconds();
            yield return null;
            double later = Networking.GetServerTimeInSeconds();

            void SendRuling(int playId, int sequence, double time, int code) =>
                NetSim.Instance.SendEventAsPuppet(remote, match, VRC.Udon.Common.Interfaces.NetworkEventTarget.Owner,
                    "RequestRuling", new object[] { playId, sequence, time, code, 0, 0 });

            SendRuling(oldPlay, 2, later, 32);
            yield return Await("newer hit consumed while the older event is missing", () =>
                Equals(Call(match, "GetHits", 0), 1) && Equals(Call(match, "GetErrors", 0), 0));
            SendRuling(oldPlay, 1, earlier, 33);
            yield return Await("older error consumed and both deltas synchronized", () =>
                Equals(Call(match, "GetErrors", 0), 1) && Equals(Call(peerMatch, "GetErrors", 0), 1) &&
                Equals(Call(peerMatch, "GetHits", 0), 1));
            int revision = (int)Call(match, "GetPlayRevision");
            SendRuling(oldPlay, 2, later, 32);
            yield return Await("duplicate answered without changing the play revision", () =>
                Equals(Call(peerMatch, "GetLastCommandResult"), 4));
            Assert.AreEqual(revision, Call(match, "GetPlayRevision"));
            Assert.AreEqual(1, Call(match, "GetHits", 0));

            var zone = Find("StrikeZoneBehaviour");
            var bbox = zone.GetComponentsInChildren<BoxCollider>().First(b => b.name == "BatterBoxLeft");
            Networking.LocalPlayer.TeleportTo(bbox.bounds.center - Vector3.up * bbox.bounds.extents.y, zone.transform.rotation);
            yield return Await("official batter entered box", () => Equals(Call(zone, "IsLocalOccupant"), true));
            var plate = (Transform)Call(zone, "PlateTransform");
            float height = ((float)Call(zone, "EffectiveTop") + (float)Call(zone, "EffectiveBottom")) * 0.5f;
            var pitchPosition = plate.position + plate.forward * 4 + Vector3.up * (height + 0.1f);
            Pitch(Find("BallBehaviour"), pitchPosition, -30f * plate.forward, Vector3.zero, Networking.GetServerTimeInSeconds(),
                0, 0f, Vector3.zero, 0f, 0f, 1000000000 + batter, 1);
            yield return Await("official strike and BSO synced", () =>
                Equals(Call(match, "GetStrikes"), 1) && Equals(Call(peerMatch, "GetStrikes"), 1) &&
                Equals(Call(match, "GetOuts"), 0) && Equals(Call(peerMatch, "GetOuts"), 0));

            Call(peerMatch, "SubmitForceTime");
            yield return Await("first official play committed on both VMs", () =>
                Equals(Call(match, "GetLastCommittedPlayId"), oldPlay) &&
                Equals(Call(peerMatch, "GetLastCommittedPlayId"), oldPlay) &&
                Equals(Call(match, "IsLive"), false) && Equals(Call(peerMatch, "IsLive"), false));
            yield return StartOfficialPlay(match, peerMatch);
            Assert.Greater((int)Call(match, "GetPlayId"), oldPlay);
            int late = (int)Call(match, "GetLateEventCount");
            SendRuling(oldPlay, 3, later, 32);
            yield return Await("late event reported and rejected for the new play", () =>
                Equals(Call(match, "GetLateEventCount"), late + 1) &&
                Equals(Call(match, "GetLastLateEventPlayId"), oldPlay) &&
                Equals(Call(peerMatch, "GetLastCommandResult"), -2));
            foreach (var view in new[] { match, peerMatch })
            {
                Assert.AreEqual(1, Call(view, "GetHits", 0));
                Assert.AreEqual(1, Call(view, "GetErrors", 0));
                Assert.AreEqual(1, Call(view, "GetStrikes"));
                Assert.AreEqual(0, Call(view, "GetOuts"));
            }
            result.status = "pass";
        }

        IEnumerator StartOfficialPlay(UdonBehaviour match, UdonBehaviour peer)
        {
            Call(peer, "SubmitStartLive");
            yield return Await("official play and roster lock synchronized", () =>
                Equals(Call(match, "IsLive"), true) && Equals(Call(peer, "IsLive"), true) &&
                Equals(Call(peer, "GetPlayId"), Call(match, "GetPlayId")) &&
                Equals(Call(match, "RosterLockHolds"), true));
        }

        [Category("PitchCount")]
        public IEnumerator B1_Strike() => Counts("S");
        [Category("PitchCount")]
        public IEnumerator B2_Ball() => Counts("B");
        [Category("PitchCount")]
        public IEnumerator B3_PracticeStrikeout() => Counts("SSS");
        [Category("PitchCount")]
        public IEnumerator B4_Walk() => Counts("BBBB");
        [Category("PitchCount")]
        public IEnumerator B5_TwoStrikeFoul() => Counts("SSF");
        [Category("PitchCount")]
        public IEnumerator B6_MixedCount() => Counts("BFSFBBS");
        [Category("PitchCount")]
        public IEnumerator B7_NextPlateAppearance() => Counts("BBBBS");

        IEnumerator Counts(string pitches)
        {
            var ball = Find("BallBehaviour");
            var zone = Find("StrikeZoneBehaviour");
            var state = Find("PracticeGameStateBehaviour");
            var calls = Find("UmpireCallBehaviour");
            var bbox = zone.GetComponentsInChildren<BoxCollider>().First(b => b.name == "BatterBoxLeft");
            Networking.LocalPlayer.TeleportTo(bbox.bounds.center - Vector3.up * bbox.bounds.extents.y, zone.transform.rotation);
            yield return Await("batter entered box", () => Equals(Call(zone, "IsLocalOccupant"), true));
            int balls = 0, strikes = 0, number = 0;
            foreach (char pitch in pitches)
            {
                bool strike = pitch != 'B';
                var plate = (Transform)Call(zone, "PlateTransform");
                float height = ((float)Call(zone, "EffectiveTop") + (float)Call(zone, "EffectiveBottom")) * 0.5f;
                var pos = plate.position + plate.forward * 4 + plate.right * (pitch == 'S' ? 0 : 1.2f) + Vector3.up * (height + 0.1f);
                int previous = (int)Call(calls, "GetPlayedCount");
                int peerPrevious = (int)Call(Other(calls), "GetPlayedCount");
                double releaseTime = Networking.GetServerTimeInSeconds();
                Pitch(ball, pos, -30f * plate.forward, Vector3.zero, releaseTime,
                    0, 0f, Vector3.zero, 0f, 0f, 1000000000 + Networking.LocalPlayer.playerId, ++number);
                if (pitch == 'F')
                {
                    yield return Await("live pitched ball before contact", () =>
                        Equals(Call(ball, "CurrentLineageNumber"), number) && Equals(Call(state, "IsLive"), true));
                    yield return Await("foul contact close to home", () =>
                        Vector3.Dot(ball.GetComponent<Rigidbody>().position - plate.position, plate.forward) < 0.65f &&
                        ContactServerTime() >= releaseTime + 0.025);
                    Hit(ball, plate.right * 0.3f + Vector3.down * 4f, Networking.LocalPlayer.playerId, 1f);
                    strikes = Math.Min(2, strikes + 1);
                }
                else if (strike) strikes++;
                else balls++;
                int call = pitch == 'F' ? 5 : strike ? 3 : 2;
                if (balls == 4 || strikes == 3)
                {
                    call = strike ? 7 : 10;
                    strikes = balls = 0;
                }
                bool Matches(UdonBehaviour s, UdonBehaviour c, int before) =>
                    Equals(Call(s, "GetShownBalls"), balls) && Equals(Call(s, "GetShownStrikes"), strikes) &&
                    Equals(Call(s, "GetShownOuts"), 0) && (int)Call(c, "GetPlayedCount") > before &&
                    Equals(Call(c, "GetLastCall"), call);
                yield return Await($"pitch {number} expected B/S/O {balls}/{strikes}/0 call {call} on both clients",
                    () => Matches(state, calls, previous) && Matches(Other(state), Other(calls), peerPrevious),
                    () => $"local {Call(state,"GetShownBalls")}/{Call(state,"GetShownStrikes")}/{Call(state,"GetShownOuts")} call {Call(calls,"GetLastCall")}, peer {Call(Other(calls),"GetLastCall")}");
            }
            result.status = "pass";
        }
    }
}
