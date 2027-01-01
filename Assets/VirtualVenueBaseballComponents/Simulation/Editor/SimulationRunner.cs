using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VVBC.Simulation
{
    // A case's own timeout, counted once its world has started (default 150 s): a case that
    // plays a long scenario declares how long it may take.
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class ScenarioSecondsAttribute : Attribute
    {
        internal double Seconds { get; }
        internal ScenarioSecondsAttribute(double seconds) => Seconds = seconds;
    }

    // A static method of the suite, (Scene) -> void, run on each scene the case loads in Play Mode
    // after Awake and before Start: a case that changes what the scene starts with.
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class BeforeStartAttribute : Attribute
    {
        internal string Method { get; }
        internal BeforeStartAttribute(string method) => Method = method;
    }

    // A case Run All leaves out: a combination the routine cases already cover pairwise. It runs
    // with its category's own menu and with Run All (Milestone).
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class MilestoneOnlyAttribute : Attribute { }

    [InitializeOnLoad]
    internal static class SimulationRunner
    {
        const string Key = "VVBC.Simulation.Run";
        // What ClientSim keeps for each player between two Plays, and where it waits during a run.
        const string SavedData = "ClientSimStorage", SavedDataAside = "Library/VVBC/Simulation/ClientSimStorage";
        const double StartupSeconds = 120, ScenarioSeconds = 150;
        static readonly List<string> StartupDiagnostics = new List<string>();
        static readonly Stack<IEnumerator> Steps = new Stack<IEnumerator>();
        static SimulationWorld world;
        static Exception failure;
        static double deadline;
        static double resumeAfter;

        // A suite is one test class played in one scene.
        class Suite
        {
            public string name, scene;
            public Type type;
            // Whether the suite plays a working scene that must come back unchanged.
            public bool guardScene;
            public Action prepare;
            // Start-up logs from assets outside the repository, with the reason they are harmless.
            public (string pattern, string reason)[] knownLogs = new (string, string)[0];
        }

        static readonly Suite[] Suites =
        {
            new Suite { name = "Ballpark", scene = BallparkTests.ScenePath, type = typeof(BallparkTests), guardScene = true,
                knownLogs = BallparkTests.KnownLogs },
            new Suite { name = "Legacy", scene = SimulationScene.Path, type = typeof(SimulationTests),
                prepare = () => { if (!File.Exists(SimulationScene.Path)) SimulationScene.Create(); } },
        };

        [Serializable] class Run
        {
            public string id, suite, previousScene, sceneHash;
            public int index;
            public List<Outcome> scenarios = new List<Outcome>();
        }

        [Serializable] class Outcome
        {
            public string id, status, error;
            // The case's bandwidth verdict (BandwidthMeter), when the suite measures it.
            public string bandwidth;
            public List<string> warnings = new List<string>();
        }

        static SimulationRunner()
        {
            EditorApplication.playModeStateChanged += OnPlayMode;
            Application.logMessageReceived += ObserveLog;
            SceneManager.sceneLoaded += BeforeStart;
            if (SessionState.GetBool(Key + ".NextPending", false)) ScheduleNext();
        }

        [MenuItem("VVBC/Simulation/Run All Simulation Tests")] static void All() => Begin("Ballpark", null);
        [MenuItem("VVBC/Simulation/Run All Simulation Tests (Milestone)")] static void AllMilestone() => Begin("Ballpark", null, milestone: true);
        [MenuItem("VVBC/Simulation/Run Startup Tests")] static void Startup() => Begin("Ballpark", "Startup");
        [MenuItem("VVBC/Simulation/Run Umpire Tests")] static void Umpire() => Begin("Ballpark", "Umpire");
        [MenuItem("VVBC/Simulation/Run Pitcher Tests")] static void Pitcher() => Begin("Ballpark", "Pitcher");
        [MenuItem("VVBC/Simulation/Run Late Contact Tests")] static void LateContact() => Begin("Ballpark", "LateContact");
        [MenuItem("VVBC/Simulation/Run Flight Sync Tests")] static void FlightSync() => Begin("Ballpark", "FlightSync");
        [MenuItem("VVBC/Simulation/Run Fielding Tests")] static void BallparkFielding() => Begin("Ballpark", "Fielding");
        [MenuItem("VVBC/Simulation/Run Catcher Tests")] static void BallparkCatcher() => Begin("Ballpark", "Catcher");
        [MenuItem("VVBC/Simulation/Run Match Tests")] static void Match() => Begin("Ballpark", "Match");
        [MenuItem("VVBC/Simulation/Run AI Fielder Tests")] static void AiFielders() => Begin("Ballpark", "AiFielders");
        [MenuItem("VVBC/Simulation/Run AI Match Tests")] static void AiMatch() => Begin("Ballpark", "AiMatch");
        [MenuItem("VVBC/Simulation/Run Broadcast Tests")] static void Broadcast() => Begin("Ballpark", "Broadcast");
        [MenuItem("VVBC/Simulation/Run Display Tests")] static void Displays() => Begin("Ballpark", "Displays");
        [MenuItem("VVBC/Simulation/Run Team Color Tests")] static void TeamColors() => Begin("Ballpark", "TeamColors");
        [MenuItem("VVBC/Simulation/Run Dugout Voice Tests")] static void DugoutVoice() => Begin("Ballpark", "DugoutVoice");
        [MenuItem("VVBC/Simulation/Run Tutorial Tests")] static void Tutorial() => Begin("Ballpark", "Tutorial");
        [MenuItem("VVBC/Simulation/Run Stadium Tests")] static void Stadium() => Begin("Ballpark", "Stadium");
        [MenuItem("VVBC/Simulation/Run Match End Tests")] static void MatchEnd() => Begin("Ballpark", "MatchEnd");
        [MenuItem("VVBC/Simulation/Run Play Record Tests")] static void PlayRecord() => Begin("Ballpark", "PlayRecord");
        [MenuItem("VVBC/Simulation/Run Diagnostics")] static void Diagnostics() => Begin("Ballpark", "Diagnostics");
        [MenuItem("VVBC/Simulation/Grounder Sync/Run N0 and L300")] static void GrounderSyncFirst() => Begin("Ballpark", "Case:D1_GrounderSync_N0,D1_GrounderSync_L300");
        [MenuItem("VVBC/Simulation/Grounder Sync/Run L100, J300 and L300 Remote Bats")] static void GrounderSyncRest() =>
            Begin("Ballpark", "Case:D1_GrounderSync_L100,D1_GrounderSync_J300,D1_GrounderSync_L300_RemoteBats");
        [MenuItem("VVBC/Simulation/Grounder Sync/Run All")] static void GrounderSyncAll() =>
            Begin("Ballpark", "Case:D1_GrounderSync_N0,D1_GrounderSync_L100,D1_GrounderSync_L300,D1_GrounderSync_J300,D1_GrounderSync_L300_RemoteBats");

        [MenuItem("VVBC/Simulation/Legacy (Simulation Scene)/Run All")] static void LegacyAll() => Begin("Legacy", null);
        [MenuItem("VVBC/Simulation/Legacy (Simulation Scene)/Run Catch Tests")] static void Catch() => Begin("Legacy", "Catch");
        [MenuItem("VVBC/Simulation/Legacy (Simulation Scene)/Run Pitch and Count Tests")] static void Pitch() => Begin("Legacy", "PitchCount");
        [MenuItem("VVBC/Simulation/Legacy (Simulation Scene)/Run Fielding and Baserunning Tests")] static void Fielding() => Begin("Legacy", "Fielding");
        [MenuItem("VVBC/Simulation/Legacy (Simulation Scene)/Run Network Tests")] static void Network() => Begin("Legacy", "Network");

        static Run Current() => JsonUtility.FromJson<Run>(SessionState.GetString(Key, ""));
        static Suite SuiteOf(Run run) => Suites.Single(s => s.name == run.suite);
        static SimulationWorld NewWorld(Suite suite) => (SimulationWorld)Activator.CreateInstance(suite.type);

        // Runs the cases of a suite whose Category matches, or every case when category is null;
        // cases can be named as "Case:<method>[,<method>...]". Without a category, MilestoneOnly
        // cases run only when milestone is set; a category or a named case always runs them.
        internal static void Begin(string suiteName, string category, bool milestone = false)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || Current() != null)
                throw new InvalidOperationException("A simulation or Play Mode session is already active.");
            var suite = Suites.Single(s => s.name == suiteName);
            suite.prepare?.Invoke();
            if (suite.guardScene)
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    var open = SceneManager.GetSceneAt(i);
                    if (open.path == suite.scene && open.isDirty && !MatchesDisk(open))
                        throw new InvalidOperationException(suite.scene + " has unsaved changes. Save or revert it before the simulation.");
                }
            }
            var run = new Run
            {
                id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"),
                suite = suite.name,
                previousScene = AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene),
                sceneHash = suite.guardScene ? Hash(suite.scene) : null
            };
            string[] only = category != null && category.StartsWith("Case:") ? category.Substring(5).Split(',') : null;
            foreach (var method in suite.type.GetMethods().OrderBy(m => m.Name, StringComparer.Ordinal))
            {
                var tag = method.GetCustomAttribute<CategoryAttribute>();
                if (tag == null) continue;
                // Run All leaves out the measurements, which check nothing.
                bool all = category == null && tag.Name != "Diagnostics" &&
                    (milestone || method.GetCustomAttribute<MilestoneOnlyAttribute>() == null);
                if (only != null ? only.Contains(method.Name) : all || tag.Name == category)
                    run.scenarios.Add(new Outcome { id = method.Name, status = "not-run" });
            }
            if (run.scenarios.Count == 0) throw new ArgumentException("No simulation case matches " + category);
            Save(run);
            LaunchNext();
        }

        // Unity can flag a scene dirty without a change; compare a saved copy with the file instead.
        static bool MatchesDisk(Scene scene)
        {
            const string copy = "Assets/__vvbc_simulation_scene_check.unity";
            try
            {
                return EditorSceneManager.SaveScene(scene, copy, true) && Hash(copy) == Hash(scene.path);
            }
            finally
            {
                AssetDatabase.DeleteAsset(copy);
            }
        }

        static string Hash(string path)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "");
        }

        static void Save(Run run)
        {
            SessionState.SetString(Key, JsonUtility.ToJson(run));
            string directory = NewWorld(SuiteOf(run)).ResultDirectory;
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "run-" + run.id + ".json"), JsonUtility.ToJson(run, true));
        }

        // Every case starts as a first visit: neither a Play by hand nor the case before it leaves
        // settings or progress. The first case of a run puts the data aside, the end of the run puts it
        // back; after a run that was cut off, the next one does.
        static void EmptySavedData()
        {
            if (Directory.Exists(SavedDataAside))
            {
                if (Directory.Exists(SavedData)) Directory.Delete(SavedData, true);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(SavedDataAside));
            if (Directory.Exists(SavedData)) Directory.Move(SavedData, SavedDataAside);
            else Directory.CreateDirectory(SavedDataAside);
        }

        static void RestoreSavedData()
        {
            if (!Directory.Exists(SavedDataAside)) return;
            if (Directory.Exists(SavedData)) Directory.Delete(SavedData, true);
            Directory.Move(SavedDataAside, SavedData);
        }

        static void LaunchNext()
        {
            var run = Current();
            if (run == null) return;
            var suite = SuiteOf(run);
            if (run.index >= run.scenarios.Count)
            {
                EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(run.previousScene);
                SessionState.EraseString(Key);
                RestoreSavedData();
                Debug.Log("VVBC simulation finished. Report " + suite.name + "/run-" + run.id);
                return;
            }
            StartupDiagnostics.Clear();
            failure = null;
            EmptySavedData();
            EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(suite.scene);
            NewWorld(suite).BeginScenario(run.scenarios[run.index].id);
            EditorApplication.isPlaying = true;
        }

        static void OnPlayMode(PlayModeStateChange change)
        {
            var run = Current();
            if (run == null || run.index >= run.scenarios.Count) return;
            var suite = SuiteOf(run);
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                world = NewWorld(suite);
                var method = suite.type.GetMethod(run.scenarios[run.index].id);
                Steps.Push((IEnumerator)method.Invoke(world, null));
                double seconds = method.GetCustomAttribute<ScenarioSecondsAttribute>()?.Seconds ?? ScenarioSeconds;
                Steps.Push(Started(world.StartWorld(method.Name, StartupDiagnostics), seconds));
                deadline = EditorApplication.timeSinceStartup + StartupSeconds;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                var scenario = run.scenarios[run.index];
                if (scenario.status == "not-run")
                {
                    scenario.status = "fail";
                    scenario.error = "Play Mode ended before the simulation finished.";
                }
                if (suite.guardScene && Hash(suite.scene) != run.sceneHash)
                {
                    scenario.warnings.Add(suite.scene + " changed on disk during this case; check it before staging.");
                    run.sceneHash = Hash(suite.scene);
                }
                run.index++;
                Save(run);
                ScheduleNext();
            }
        }

        static void BeforeStart(Scene scene, LoadSceneMode mode)
        {
            if (!Application.isPlaying) return;
            var run = Current();
            if (run == null || run.index >= run.scenarios.Count) return;
            var suite = SuiteOf(run);
            var hook = suite.type.GetMethod(run.scenarios[run.index].id)?.GetCustomAttribute<BeforeStartAttribute>();
            if (hook == null) return;
            suite.type.GetMethod(hook.Method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Invoke(null, new object[] { scene });
        }

        // The case's own timeout starts once the world is up, so a slow scene load does not eat it.
        static IEnumerator Started(IEnumerator startWorld, double seconds)
        {
            yield return startWorld;
            deadline = EditorApplication.timeSinceStartup + seconds;
        }

        static void ScheduleNext()
        {
            SessionState.SetBool(Key + ".NextPending", true);
            resumeAfter = EditorApplication.timeSinceStartup + 1;
            EditorApplication.update -= ResumeWhenIdle;
            EditorApplication.update += ResumeWhenIdle;
        }

        static void ResumeWhenIdle()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                EditorApplication.timeSinceStartup < resumeAfter) return;
            EditorApplication.update -= ResumeWhenIdle;
            SessionState.EraseBool(Key + ".NextPending");
            LaunchNext();
        }

        static void ObserveLog(string message, string trace, LogType type)
        {
            if (!Application.isPlaying) return;
            var run = Current();
            if (run == null) return;
            if (world == null && type != LogType.Log)
                StartupDiagnostics.Add(type + " " + message + "\n" + trace);
            // SDK 3.10.6 can initialise the local PlayerObject during ClientSim startup,
            // then encounter it again in the scene scan. Keep the diagnostic in the report.
            bool sdkScan = world == null && type == LogType.Exception &&
                message == "InvalidOperationException: IsNetworkingSupported cannot be changed after the UdonBehaviour has been initialized." &&
                trace.Contains("VRC.Udon.UdonManager.OnSceneLoaded");
            bool known = SuiteOf(run).knownLogs.Any(k => System.Text.RegularExpressions.Regex.IsMatch(message, k.pattern)) ||
                (world != null && world.LogsAllowedNow.Any(p => System.Text.RegularExpressions.Regex.IsMatch(message, p)));
            if (!sdkScan && !known && (type == LogType.Error || type == LogType.Assert || type == LogType.Exception))
                failure ??= new InvalidOperationException(message + "\n" + trace);
        }

        static void Tick()
        {
            try
            {
                if (failure != null) throw failure;
                if (EditorApplication.timeSinceStartup >= deadline)
                    throw new TimeoutException("Scenario exceeded its timeout.");
                while (Steps.Count > 0)
                {
                    var step = Steps.Peek();
                    if (!step.MoveNext())
                    {
                        (Steps.Pop() as IDisposable)?.Dispose();
                        continue;
                    }
                    if (step.Current is IEnumerator child)
                    {
                        Steps.Push(child);
                        continue;
                    }
                    return;
                }
            }
            catch (Exception error)
            {
                failure = error;
            }
            while (Steps.Count > 0) (Steps.Pop() as IDisposable)?.Dispose();
            EditorApplication.update -= Tick;
            FixedStepHook.Clear();
            var run = Current();
            var scenario = run.scenarios[run.index];
            scenario.status = world.StopWorld(failure);
            scenario.error = failure?.Message;
            scenario.bandwidth = world.Summary;
            world = null;
            Save(run);
            EditorApplication.isPlaying = false;
        }
    }
}
