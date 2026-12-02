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
using UnityEngine.TestTools;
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
        const string ResultDirectory = "Library/VVBC/Simulation";
        Result result;
        NetSimPuppet remote;
        Action restoreGravity;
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

        static void Pitch(UdonBehaviour ball, params object[] args)
        {
            Assert.AreEqual(true, Call(ball, "LaunchPitchLocal", args), "pitch release");
            Call(ball, "QueuePitch", args);
        }

        static void Hit(UdonBehaviour ball, Vector3 velocity, int batter, float strength)
        {
            var body = ball.GetComponent<Rigidbody>();
            Assert.AreEqual(true, Call(ball, "ApplyContactResult", (int)ball.GetProgramVariable("flightSequence"),
                Time.fixedTime, body.position, body.velocity, body.angularVelocity, velocity, Vector3.zero, batter, strength),
                "bat contact rejected");
        }

        [UnitySetUp]
        public IEnumerator StartWorld()
        {
            if (!Application.isPlaying)
            {
                if (!File.Exists(SimulationScene.Path)) SimulationScene.Create();
                var previous = EditorSceneManager.playModeStartScene;
                SessionState.SetString("VVBC.Simulation.PreviousScene", AssetDatabase.GetAssetPath(previous) ?? "");
                EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(SimulationScene.Path);
            }
            yield return new EnterPlayMode();
            result = new Result { scenario = TestContext.CurrentContext.Test.MethodName, status = "running" };
            Application.logMessageReceived += Log;
            Save();
            yield return Await("ClientSim Net ready", () => NetSimApi.IsReady);
            yield return null;
            NetSimApi.Preset("Perfect");
            InstallGravityAdapter();
            remote = NetSimApi.AddPlayer("VVBC Fielder");
            yield return Await("remote world", () => NetSim.Instance.WorldOfPlayer(remote.Player.playerId)?.Root != null);
        }

        void InstallGravityAdapter()
        {
            var getGravity = VRCPlayerApi._GetGravityStrength;
            VRCPlayerApi._GetGravityStrength = p => p == null || !p.isLocal ? 1f : getGravity(p);
            restoreGravity = () => VRCPlayerApi._GetGravityStrength = getGravity;
        }

        void Log(string msg, string trace, LogType type)
        {
            if (type != LogType.Log) result.diagnostics.Add(type + " " + msg + "\n" + trace);
        }

        void Save()
        {
            Directory.CreateDirectory(ResultDirectory);
            File.WriteAllText(Path.Combine(ResultDirectory, result.scenario + ".json"), JsonUtility.ToJson(result, true));
        }

        [UnityTearDown]
        public IEnumerator StopWorld()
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
                if (result.status == "running") result.status = "fail";
                Save();
            }
            restoreGravity?.Invoke();
            yield return new ExitPlayMode();
            EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(
                SessionState.GetString("VVBC.Simulation.PreviousScene", ""));
        }

        IEnumerator Await(string label, Func<bool> condition, Func<string> observed = null)
        {
            double end = EditorApplication.timeSinceStartup + 20;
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
        }

        void Record(string label, string expected, string actual) =>
            result.timeline.Add(new Observation { serverTime = NetSimApi.IsReady ? Networking.GetServerTimeInSeconds() : 0,
                check = label, expected = expected, actual = actual });

        [UnityTest, Category("Network")]
        public IEnumerator N1_RemoteUmpireClaimAndOwnership() => NetworkClaim("Perfect");

        [UnityTest, Category("Network")]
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

        [UnityTest, Category("PitchCount")]
        public IEnumerator B1_Strike() => Counts("S");
        [UnityTest, Category("PitchCount")]
        public IEnumerator B2_Ball() => Counts("B");
        [UnityTest, Category("PitchCount")]
        public IEnumerator B3_PracticeStrikeout() => Counts("SSS");
        [UnityTest, Category("PitchCount")]
        public IEnumerator B4_Walk() => Counts("BBBB");
        [UnityTest, Category("PitchCount")]
        public IEnumerator B5_TwoStrikeFoul() => Counts("SSF");
        [UnityTest, Category("PitchCount")]
        public IEnumerator B6_MixedCount() => Counts("BFSFBBS");
        [UnityTest, Category("PitchCount")]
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
                var pos = plate.position + plate.forward * 4 + plate.right * (strike ? 0 : 1.2f) + Vector3.up * (height + 0.1f);
                int previous = (int)Call(calls, "GetPlayedCount");
                int peerPrevious = (int)Call(Other(calls), "GetPlayedCount");
                Pitch(ball, pos, -30f * plate.forward, Vector3.zero, Networking.GetServerTimeInSeconds(),
                    0, 0f, Vector3.zero, 0f, 0f, 1000000000 + Networking.LocalPlayer.playerId, ++number);
                if (pitch == 'F')
                {
                    yield return Await("live pitched ball before contact", () =>
                        Equals(Call(ball, "CurrentLineageNumber"), number) && Equals(Call(state, "IsLive"), true));
                    var contact = plate.position + Vector3.up * height;
                    Hit(ball, plate.right * 18f + Vector3.down * 2f, Networking.LocalPlayer.playerId, 1f);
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
