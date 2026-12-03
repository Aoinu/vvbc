using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VVBC.Simulation
{
    [InitializeOnLoad]
    internal static class SimulationRunner
    {
        const string Key = "VVBC.Simulation.Run";
        static readonly List<string> StartupDiagnostics = new List<string>();
        static readonly Stack<IEnumerator> Steps = new Stack<IEnumerator>();
        static SimulationTests world;
        static Exception failure;
        static double deadline;
        static double resumeAfter;

        [Serializable] class Run
        {
            public string id, previousScene;
            public int index;
            public List<Outcome> scenarios = new List<Outcome>();
        }

        [Serializable] class Outcome
        {
            public string id, status, error;
        }

        static SimulationRunner()
        {
            EditorApplication.playModeStateChanged += OnPlayMode;
            Application.logMessageReceived += ObserveLog;
            if (SessionState.GetBool(Key + ".NextPending", false)) ScheduleNext();
        }

        [MenuItem("VVBC/Simulation/Run All Simulation Tests")] static void All() => Begin(null);
        [MenuItem("VVBC/Simulation/Run Catch Tests")] static void Catch() => Begin("Catch");
        [MenuItem("VVBC/Simulation/Run Pitch and Count Tests")] static void Pitch() => Begin("PitchCount");
        [MenuItem("VVBC/Simulation/Run Fielding and Baserunning Tests")] static void Fielding() => Begin("Fielding");
        [MenuItem("VVBC/Simulation/Run Network Tests")] static void Network() => Begin("Network");

        static Run Current() => JsonUtility.FromJson<Run>(SessionState.GetString(Key, ""));

        static void Begin(string category)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || Current() != null)
                throw new InvalidOperationException("A simulation or Play Mode session is already active.");
            if (!File.Exists(SimulationScene.Path)) SimulationScene.Create();
            var run = new Run
            {
                id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"),
                previousScene = AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene)
            };
            foreach (var method in typeof(SimulationTests).GetMethods().OrderBy(m => m.Name, StringComparer.Ordinal))
            {
                var tag = method.GetCustomAttribute<CategoryAttribute>();
                if (tag != null && (category == null || tag.Name == category))
                    run.scenarios.Add(new Outcome { id = method.Name, status = "not-run" });
            }
            Save(run);
            LaunchNext();
        }

        static void Save(Run run)
        {
            SessionState.SetString(Key, JsonUtility.ToJson(run));
            Directory.CreateDirectory(SimulationTests.ResultDirectory);
            File.WriteAllText(Path.Combine(SimulationTests.ResultDirectory, "run-" + run.id + ".json"),
                JsonUtility.ToJson(run, true));
        }

        static void LaunchNext()
        {
            var run = Current();
            if (run == null) return;
            if (run.index >= run.scenarios.Count)
            {
                EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(run.previousScene);
                SessionState.EraseString(Key);
                Debug.Log("VVBC simulation finished. Report " + run.id);
                return;
            }
            StartupDiagnostics.Clear();
            failure = null;
            EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(SimulationScene.Path);
            SimulationTests.BeginScenario(run.scenarios[run.index].id);
            EditorApplication.isPlaying = true;
        }

        static void OnPlayMode(PlayModeStateChange change)
        {
            var run = Current();
            if (run == null || run.index >= run.scenarios.Count) return;
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                world = new SimulationTests();
                var method = typeof(SimulationTests).GetMethod(run.scenarios[run.index].id);
                Steps.Push((IEnumerator)method.Invoke(world, null));
                Steps.Push(world.StartWorld(method.Name, StartupDiagnostics));
                deadline = EditorApplication.timeSinceStartup + 90;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                if (run.scenarios[run.index].status == "not-run")
                {
                    run.scenarios[run.index].status = "fail";
                    run.scenarios[run.index].error = "Play Mode ended before the simulation finished.";
                    Save(run);
                }
                run.index++;
                Save(run);
                ScheduleNext();
            }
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
            if (!Application.isPlaying || Current() == null) return;
            if (world == null && type != LogType.Log)
                StartupDiagnostics.Add(type + " " + message + "\n" + trace);
            // SDK 3.10.6 can initialise the local PlayerObject during ClientSim startup,
            // then encounter it again in the scene scan. Keep the diagnostic in the report.
            bool sdkScan = world == null && type == LogType.Exception &&
                message == "InvalidOperationException: IsNetworkingSupported cannot be changed after the UdonBehaviour has been initialized." &&
                trace.Contains("VRC.Udon.UdonManager.OnSceneLoaded");
            if (!sdkScan && (type == LogType.Error || type == LogType.Assert || type == LogType.Exception))
                failure ??= new InvalidOperationException(message + "\n" + trace);
        }

        static void Tick()
        {
            try
            {
                if (failure != null) throw failure;
                if (EditorApplication.timeSinceStartup >= deadline)
                    throw new TimeoutException("Scenario exceeded its 90 second timeout.");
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
            var run = Current();
            var scenario = run.scenarios[run.index];
            scenario.status = world.StopWorld(failure);
            scenario.error = failure?.Message;
            world = null;
            Save(run);
            EditorApplication.isPlaying = false;
        }
    }
}
