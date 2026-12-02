using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace VVBC.Simulation
{
    [InitializeOnLoad]
    internal sealed class SimulationRunner : ICallbacks
    {
        const string Prefix = "VVBC.Simulation.SimulationTests.";
        static readonly TestRunnerApi Api = ScriptableObject.CreateInstance<TestRunnerApi>();
        static SimulationRunner() => Api.RegisterCallbacks(new SimulationRunner());

        [MenuItem("VVBC/Simulation/Run All Simulation Tests")] static void All() => Run(null);
        [MenuItem("VVBC/Simulation/Run Catch Tests")] static void Catch() => Run("Catch");
        [MenuItem("VVBC/Simulation/Run Pitch and Count Tests")] static void Pitch() => Run("PitchCount");
        [MenuItem("VVBC/Simulation/Run Fielding and Baserunning Tests")] static void Fielding() => Run("Fielding");
        [MenuItem("VVBC/Simulation/Run Network Tests")] static void Network() => Run("Network");

        static void Run(string category)
        {
            var filter = new Filter { testMode = TestMode.EditMode, assemblyNames = new[] { "VVBC.Simulation.Tests" },
                categoryNames = category == null ? null : new[] { category } };
            Api.Execute(new ExecutionSettings(filter));
        }

        [Serializable] class Summary
        {
            public List<Outcome> scenarios = new List<Outcome>();
        }
        [Serializable] class Outcome
        {
            public string id, status, message, stackTrace;
            public double duration;
        }

        public void RunStarted(ITestAdaptor tests) { }
        public void TestStarted(ITestAdaptor test) { }
        public void TestFinished(ITestResultAdaptor result) { }

        public void RunFinished(ITestResultAdaptor result)
        {
            var run = new Summary();
            void Collect(ITestResultAdaptor r)
            {
                if (r.HasChildren) foreach (var child in r.Children) Collect(child);
                else if (r.FullName.StartsWith(Prefix, StringComparison.Ordinal))
                    run.scenarios.Add(new Outcome { id = r.Name, status = r.ResultState, duration = r.Duration,
                        message = r.Message, stackTrace = r.StackTrace });
            }
            Collect(result);
            if (run.scenarios.Count == 0) return;
            Directory.CreateDirectory("Library/VVBC/Simulation");
            string path = "Library/VVBC/Simulation/run-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".json";
            File.WriteAllText(path, JsonUtility.ToJson(run, true));
        }
    }
}
