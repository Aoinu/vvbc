using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ClientSimNet;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // One scenario's Play Mode world: ClientSim Net start-up, SDK adapters, waiting, Udon calls
    // and the per-case result file. Each suite derives from it with its own scene and readouts.
    public abstract class SimulationWorld
    {
        [Serializable] protected class Observation
        {
            public double serverTime;
            public string check, expected, actual;
        }
        [Serializable] protected class Result
        {
            public string scenario, status, error;
            public List<Observation> timeline = new List<Observation>();
            public List<string> diagnostics = new List<string>();
            // One line per step of a scenario that checks many steps (its own verdict included).
            public List<string> steps = new List<string>();
            public NetSimApi.Report network;
            // Udon outbound traffic per sending client against VRChat's limit (suites that measure it).
            public BandwidthMeter.Report bandwidth;
        }

        protected Result result;
        protected NetSimPuppet remote;
        readonly List<string> clients = new List<string>();
        Action restoreGravity;
        Action restorePlayerObjects;

        internal abstract string ResultDirectory { get; }
        // Whether StartWorld adds the remote player, or each case joins it after setting the network.
        protected virtual bool JoinRemoteAtStart => true;
        protected abstract object CaptureClient(int playerId);

        protected UdonBehaviour Other(UdonBehaviour original) => In(original, remote.Player.playerId);

        // The copy of a VM that runs on the given player's client.
        protected static UdonBehaviour In(UdonBehaviour original, int playerId)
        {
            if (playerId == Networking.LocalPlayer.playerId) return original;
            var copy = NetSim.Instance.UbIn(original, playerId);
            Assert.That(copy && copy != original, "Missing independent VM for " + original.name + " on player " + playerId);
            return copy;
        }

        protected static object Call(UdonBehaviour vm, string method, params object[] args)
        {
            string symbol = args.Length == 0 ? method : method + "__" +
                string.Join("_", args.Select(a => a.GetType().FullName.Replace(".", "").Replace("[]", "Array")));
            if (args.Length > 0 && !HasSymbol(vm, "__" + symbol + "_p_0")) symbol = method;
            for (int i = 0; i < args.Length; i++)
            {
                string slot = "__" + symbol + "_p_" + i;
                Assert.That(HasSymbol(vm, slot), vm.name + " missing " + slot);
                vm.SetProgramVariable(slot, args[i]);
            }
            vm.SendCustomEvent(symbol);
            vm.TryGetProgramVariable("__" + symbol + "_ret", out object value);
            return value;
        }

        // TryGetProgramVariable is false for a symbol whose value is null (an array parameter
        // before its first call): ask the program's symbol table.
        static readonly System.Reflection.FieldInfo programField =
            typeof(UdonBehaviour).GetField("_program", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        static bool HasSymbol(UdonBehaviour vm, string symbol) =>
            programField.GetValue(vm) is VRC.Udon.Common.Interfaces.IUdonProgram program ? program.SymbolTable.HasAddressForSymbol(symbol) : vm.TryGetProgramVariable(symbol, out _);

        // The ball's local history in one call (BallBehaviour.CopyPossessionHistory): entry 0 the
        // newest, 9 fields per entry.
        protected class BallHistory { public int count; public int[] fields = new int[16 * 9]; public double[] times = new double[16]; public Vector3[] positions = new Vector3[16]; }

        protected static BallHistory History(UdonBehaviour ball)
        {
            var h = new BallHistory();
            h.count = (int)Call(ball, "CopyPossessionHistory", h.fields, h.times, h.positions);
            return h;
        }

        protected static void Pitch(UdonBehaviour ball, params object[] args)
        {
            Assert.AreEqual(true, Call(ball, "LaunchPitchLocal", args), "pitch release");
            Call(ball, "QueuePitch", args);
        }

        // BallBehaviour converts the fixed-time contact sample to server time before publishing.
        protected static double ContactServerTime() => Networking.GetServerTimeInSeconds() - (Time.time - Time.fixedTime);

        protected static void Hit(UdonBehaviour ball, Vector3 velocity, int batter, float strength, bool bunt = false)
        {
            var body = ball.GetComponent<Rigidbody>();
            Assert.AreEqual(true, Call(ball, "ApplyContactResult", (int)ball.GetProgramVariable("flightSequence"),
                Time.fixedTimeAsDouble, body.position, body.velocity, body.angularVelocity, velocity, Vector3.zero, batter, strength, bunt),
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
            WorldStarted();
            if (JoinRemoteAtStart) yield return Join("VVBC Fielder");
        }

        // Patterns of error logs that do not fail the case for the moment: for a short step whose errors
        // are the simulator's own. Empty again right after it; the diagnostics keep them all.
        internal string[] LogsAllowedNow = new string[0];

        // Runs once ClientSim Net is ready, before any remote player joins.
        protected virtual void WorldStarted() { }

        // Runs when the case stops, before its verdict: a finding that fails the case, or null.
        protected virtual string WorldStopping() => null;

        // One line for the run file, or null.
        internal virtual string Summary => null;

        protected IEnumerator Join(string name)
        {
            remote = NetSimApi.AddPlayer(name);
            yield return RemoteWorld(name, remote);
        }

        // The player's own client. ClientSim Net tells whose client a program runs on by its root object, and the Main Menu
        // becomes a root of its own at Start (menu.md): its copy is told apart before that.
        protected IEnumerator RemoteWorld(string name, NetSimPuppet puppet)
        {
            NetSimWorld World() => NetSim.Instance.WorldOfPlayer(puppet.Player.playerId);
            yield return Await("remote world " + name, () => World()?.Root != null);
            var byRoot = (Dictionary<GameObject, NetSimWorld>)typeof(NetSim).GetField("_worldByRoot", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(NetSim.Instance);
            foreach (var menu in World().Root.GetComponentsInChildren<UdonBehaviour>(true).Where(u => u.programSource && u.programSource.name == "MainMenuBehaviour"))
                byRoot[menu.gameObject] = World();
        }

        void InstallGravityAdapter()
        {
            var getGravity = VRCPlayerApi._GetGravityStrength;
            VRCPlayerApi._GetGravityStrength = p => p == null || !p.isLocal ? 1f : getGravity(p);
            // Wrapped by the locomotion adapter, which answers a remote client about its own player.
            var locomotion = new LocomotionAdapter();
            restoreGravity = () =>
            {
                locomotion.Dispose();
                VRCPlayerApi._GetGravityStrength = getGravity;
            };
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

        internal void BeginScenario(string id)
        {
            result = new Result { scenario = id, status = "not-run" };
            Save();
            result = null;
        }

        protected void Save()
        {
            Directory.CreateDirectory(ResultDirectory);
            string json = JsonUtility.ToJson(result, true);
            if (clients.Count > 0)
            {
                int end = json.LastIndexOf('}');
                json = json.Substring(0, end).TrimEnd() + ",\n    \"clients\": [\n" + string.Join(",\n", clients) + "\n    ]\n}";
            }
            File.WriteAllText(Path.Combine(ResultDirectory, result.scenario + ".json"), json);
        }

        internal string StopWorld(Exception failure)
        {
            if (result != null)
            {
                Application.logMessageReceived -= Log;
                string finding = null;
                try { finding = WorldStopping(); }
                catch (Exception e) { finding = "closing the case: " + e.Message; }
                if (NetSimApi.IsReady)
                {
                    result.network = NetSimApi.GetReport(200);
                    foreach (var p in result.network.players)
                    {
                        try { clients.Add(JsonUtility.ToJson(CaptureClient(p.id), true)); }
                        catch (Exception e) { result.diagnostics.Add("state capture " + p.name + ": " + e.Message); }
                    }
                }
                if (failure != null)
                {
                    result.status = "fail";
                    result.error = failure.ToString();
                }
                if (finding != null)
                {
                    result.status = "fail";
                    result.error = string.IsNullOrEmpty(result.error) ? finding : result.error + "\n" + finding;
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

        // A wait's timeout counts game time (what the clients and the network simulation lived
        // through), not wall time: with eight clients a single editor frame can take 40 s while
        // the clients advance 0.3 s, and a wall-clock settle time ran out before the late
        // joiners had been sent anything. RealTimeCapSeconds still ends a wait in a stalled editor.
        protected const double RealTimeCapSeconds = 300;

        protected struct WaitDeadline { public double game, real; }

        protected static WaitDeadline DeadlineAfter(double seconds) => new WaitDeadline
        {
            game = Time.timeAsDouble + seconds,
            real = EditorApplication.timeSinceStartup + Math.Max(seconds, RealTimeCapSeconds),
        };

        protected static bool Expired(WaitDeadline deadline) =>
            Time.timeAsDouble >= deadline.game || EditorApplication.timeSinceStartup >= deadline.real;

        protected IEnumerator Await(string label, Func<bool> condition, Func<string> observed = null, double timeoutSeconds = 20)
        {
            var deadline = DeadlineAfter(timeoutSeconds);
            while (true)
            {
                Tick();
                if (condition()) break;
                if (Expired(deadline))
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

        // Runs every frame a case waits, before its condition: a suite's continuous observers.
        protected virtual void Tick() { }

        protected void Record(string label, string expected, string actual) =>
            result.timeline.Add(new Observation { serverTime = NetSimApi.IsReady ? Networking.GetServerTimeInSeconds() : 0,
                check = label, expected = expected, actual = actual });
    }
}
