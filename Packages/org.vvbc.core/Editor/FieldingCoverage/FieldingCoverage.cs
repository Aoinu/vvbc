using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Udon;
using VVBC.Locomotion;

namespace VVBC.Editor
{
    // Fielding coverage report (docs/development/fielding-balance.md): a grid of batted balls is
    // flown on a copy of the Ballpark's colliders, eight fielders at standard positions try to
    // reach each one, and the outcome (out or hit, and why) is written as CSV, Markdown and a
    // self-contained HTML page in a folder per run (Settings.outputRoot, default
    // Library/VVBC/FieldingCoverage under the project).
    // Results are for review: nothing here passes or fails. The open scenes are not modified;
    // the Ballpark is opened additively when it is not loaded and closed again without saving.
    internal static partial class FieldingCoverage
    {
        // ---- Settings ----------------------------------------------------------------------

        internal sealed class Settings
        {
            public float speedMin = 120f, speedMax = 160f, speedStep = 5f;      // km/h
            public float angleMin = -10f, angleMax = 60f, angleStep = 2f;       // launch angle, degrees
            public float sprayMin = -44f, sprayMax = 44f, sprayStep = 2f;       // + = right field (1B side)
            public float syncDelay = 0.05f, judgement = 0.15f, frame = 1f / 60f; // fielder reaction parts, s
            public float reachRadius = 1f, cylinderTop = 1.5f, reachTop = 2.5f;  // catch range, m above ground
            public float transfer = 0.8f;                                          // glove to throw, s
            public float throwKmh = 120f, releaseHeight = 1.5f, bagHeight = 1f;
            public float runnerReaction = 0.3f, baseDistance = 27.43f;
            public float contactHeight = 0.9f;                                     // launch point above home plate
            public float maxSeconds = 10f;
            // Folder that receives one <yyyyMMdd-HHmmss> folder per run; relative to the project.
            public string outputRoot = "Library/VVBC/FieldingCoverage";
            // Locomotion profiles; read from the scene's Locomotion when there is one.
            public float runnerMax = 8f, runnerAcceleration = 6.24f, runnerInitial = 3f;
            public float fielderMax = 8f, fielderAcceleration = 6.24f, fielderInitial = 3f;
            // Ball, bat and throw values; read from the scene when found.
            public float drag = 0.00622f, magnus = 0.00055f, battedSpinHalfLife = 5f;
            public float bounceRetention = 0.4f, rollingDrag = 0.8f, ballRadius = 0.0366f, ballMass = 0.145f;
            public float maxSpinRpm = 3000f;
            public AnimationCurve spinCurve;
            public float throwSpinRpm = 1500f, throwSpinHalfLife = 1f, throwMaxElevation = 30f;

            public float Reaction => syncDelay + judgement + frame;
        }

        // Standard alignment (no shift): depth from home plate in feet and Statcast angle in
        // degrees (0 = centre field, +45 = first base line). See fielding-balance.md#positions.
        internal struct Spot
        {
            public string name;
            public float depthFeet, angle;
            public bool outfield;
            public Spot(string name, float depthFeet, float angle, bool outfield)
            { this.name = name; this.depthFeet = depthFeet; this.angle = angle; this.outfield = outfield; }
        }

        internal static readonly Spot[] Positions =
        {
            new Spot("P", 55f, 0f, false),
            new Spot("1B", 110f, 33f, false),
            new Spot("2B", 150f, 14f, false),
            new Spot("SS", 148f, -15f, false),
            new Spot("3B", 115f, -31f, false),
            new Spot("LF", 295f, -27f, true),
            new Spot("CF", 320f, 0f, true),
            new Spot("RF", 295f, 27f, true),
        };

        internal const float FeetToMetres = 0.3048f;

        // ---- Results ----------------------------------------------------------------------

        internal const string Caught = "caught", GroundOut = "ground out", ThroughGap = "through gap",
            InfieldHit = "infield hit", OverHead = "over head", HomeRun = "home run";
        internal static readonly string[] Reasons = { Caught, GroundOut, ThroughGap, InfieldHit, OverHead, HomeRun };
        internal static bool IsHitReason(string reason) => reason != Caught && reason != GroundOut;

        internal const string Grounder = "grounder", Liner = "liner", Fly = "fly", Popup = "popup";
        internal static readonly string[] Types = { Grounder, Liner, Fly, Popup };
        // Statcast batted ball types by launch angle.
        internal static string TypeOf(float angle) => angle < 10f ? Grounder : angle < 25f ? Liner : angle < 50f ? Fly : Popup;

        internal sealed class Shot
        {
            public float speed, angle, spray, spinRpm;
            public bool topspin;
            public string type, reason, fielder = "";
            public bool hit;
            public Vector2 fieldPoint;          // where the deciding fielder reached the ball (x right, y centre field)
            public Vector2 firstContact;
            public float firstContactTime = -1f, hangDistance;
            public float tBall = -1f;           // when the deciding fielder reached the ball
            public float tRun = -1f;            // that fielder's running time (after the reaction)
            public float tSlack = float.NaN;    // spare time at that moment (available - needed running)
            public float tTransfer, tThrow = -1f, tOut = -1f, tRunner = -1f;
            public float margin = float.NaN;    // infield plays: runner - out (> 0 = out)
            public float airDeficit = float.NaN; // best fielder's shortfall to catch it in the air (< 0 = catchable)
            public string airBest = "";
        }

        internal sealed class Run
        {
            public Settings settings;
            public List<Shot> shots = new List<Shot>();
            public string scenePath, outputDirectory;
            public DateTime started;
            public double seconds;
            public int colliders, homeRunZones;
            public Vector3 home, centre, right, firstBag;
            public Vector3[] fielders;
            public List<string> notes = new List<string>();
        }

        // ---- Menu and job -----------------------------------------------------------------

        private static Job _job;

        internal static string Status => _job == null ? "idle" : _job.Status;

        [MenuItem("Tools/VVBC/Fielding/Run Coverage Report")]
        internal static void RunMenu() { Start(); }

        // Starts the background job; returns false when one is already running.
        internal static bool Start(Settings settings = null)
        {
            if (_job != null && !_job.Done) { Debug.LogWarning("[VVBC Fielding Coverage] already running: " + _job.Status); return false; }
            _job = new Job(settings ?? new Settings());
            _job.Begin();
            return true;
        }

        internal static void Cancel() { _job?.Finish("cancelled"); }

        private sealed class Job
        {
            private readonly Run _run = new Run();
            private Simulator _sim;
            private Scene _opened;
            private int _index, _total, _nextReport;
            private readonly List<Vector3> _grid = new List<Vector3>();
            public bool Done;
            public string Status = "starting";

            public Job(Settings settings) { _run.settings = settings; }

            public void Begin()
            {
                try
                {
                    _run.started = DateTime.Now;
                    Scene ballpark = FindBallpark(out _opened);
                    _sim = new Simulator(_run, ballpark);
                    if (_opened.IsValid()) { EditorSceneManager.CloseScene(_opened, true); _opened = default; }
                    Settings s = _run.settings;
                    for (float v = s.speedMin; v <= s.speedMax + 0.001f; v += s.speedStep)
                        for (float a = s.angleMin; a <= s.angleMax + 0.001f; a += s.angleStep)
                            for (float d = s.sprayMin; d <= s.sprayMax + 0.001f; d += s.sprayStep)
                                _grid.Add(new Vector3(v, a, d));
                    _total = _grid.Count;
                    Log("started: " + _total + " shots, " + _run.colliders + " colliders, " + _run.homeRunZones
                        + " home run zones, reaction " + s.Reaction.ToString("F4", CultureInfo.InvariantCulture) + " s");
                    EditorApplication.update += Tick;
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    Finish("failed: " + e.Message);
                }
            }

            private void Tick()
            {
                if (Done) return;
                try
                {
                    double end = EditorApplication.timeSinceStartup + 0.25;
                    while (_index < _total && EditorApplication.timeSinceStartup < end)
                    {
                        Vector3 g = _grid[_index++];
                        _run.shots.Add(_sim.Evaluate(g.x, g.y, g.z));
                    }
                    Status = "running " + _index + "/" + _total;
                    if (_index * 20 >= _nextReport * _total)
                    {
                        Log(Status);
                        _nextReport = _index * 20 / Mathf.Max(1, _total) + 1;
                    }
                    if (_index >= _total)
                    {
                        _run.seconds = (DateTime.Now - _run.started).TotalSeconds;
                        _run.outputDirectory = FieldingCoverageReport.Write(_run);
                        Finish("done: " + _run.outputDirectory);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    Finish("failed: " + e.Message);
                }
            }

            public void Finish(string status)
            {
                EditorApplication.update -= Tick;
                _sim?.Dispose();
                _sim = null;
                if (_opened.IsValid()) EditorSceneManager.CloseScene(_opened, true);
                Done = true;
                Status = status;
                Log(status);
            }
        }

        private static void Log(string message) { Debug.Log("[VVBC Fielding Coverage] " + message); }

        // The loaded Ballpark scene, or the Ballpark opened additively (returned in opened).
        private static Scene FindBallpark(out Scene opened)
        {
            opened = default;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && scene.name == "Ballpark") return scene;
            }
            foreach (string guid in AssetDatabase.FindAssets("Ballpark t:Scene"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path) != "Ballpark") continue;
                opened = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                return opened;
            }
            throw new InvalidOperationException("no scene named Ballpark");
        }

        internal static UdonBehaviour FindProgram(Scene scene, string program)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (UdonBehaviour u in root.GetComponentsInChildren<UdonBehaviour>(true))
                    if (u.programSource != null && u.programSource.name == program) return u;
            return null;
        }

        internal static List<UdonBehaviour> FindPrograms(Scene scene, string program)
        {
            var list = new List<UdonBehaviour>();
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (UdonBehaviour u in root.GetComponentsInChildren<UdonBehaviour>(true))
                    if (u.programSource != null && u.programSource.name == program) list.Add(u);
            return list;
        }

        internal static bool TryRead<T>(UdonBehaviour u, string name, ref T value)
        {
            if (u == null || !u.publicVariables.TryGetVariableValue(name, out object raw) || raw == null) return false;
            if (raw is T typed) { value = typed; return true; }
            try { value = (T)Convert.ChangeType(raw, typeof(T), CultureInfo.InvariantCulture); return true; }
            catch { return false; }
        }
    }
}
