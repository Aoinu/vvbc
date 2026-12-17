using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // D3: what the batter's client runs in the frames around the plate crossing (2026-12-17: on the
    // device, frames right after the crossing came about twice as far apart, and a swing judged from
    // fewer frames can be lost). Measurement only. The master bats in the main BatterBoxLeft (no
    // bat) and owns the machine; the remote throws hand pitches that bounce just before the plate's
    // middle, which also shows whether the bounced pitch's plate crossing is found.
    //
    // Every frame the master's Behaviours' runtime profiling records (VVBC_PROFILING: _vvbcStats[10],
    // the seconds of their timed calls, reset by each 10 s flush) are read and the growth since the
    // previous frame is charged to that frame by component. Event calls are all timed; sampled
    // per-frame events (Update and the like) only one call in 16, so they are under-counted here. Nothing in the runtime
    // is changed. Editor time, one Editor for both clients: compare components and frames, not the
    // absolute milliseconds with a device.
    public partial class BallparkTests
    {
        const int PfcMachinePitches = 6;
        static readonly float[] PfcBounceBeforeMiddle = { 0.05f, 0.15f, 0.25f, 0.4f, 0.6f };

        [Category("Diagnostics"), ScenarioSeconds(900)] public IEnumerator D3_PlateCrossingFrameCost() => PlateCrossingFrameCost();

        // The master's profiled Behaviours (the active scene: the remote's client is a copy in a scene of its own).
        List<(UdonBehaviour vm, string name, double last)> pfcVms;
        readonly List<(int frame, double t, float dt, Dictionary<string, double> ms)> pfcFrames = new List<(int, double, float, Dictionary<string, double>)>();
        int pfcLastFrame = -1;
        bool pfcOn;

        void PfcCollect()
        {
            pfcVms = new List<(UdonBehaviour, string, double)>();
            var scene = SceneManager.GetActiveScene();
            foreach (var vm in UnityEngine.Object.FindObjectsOfType<UdonBehaviour>(true))
            {
                if (vm.gameObject.scene != scene || !HasVvbcStats(vm)) continue;
                if (!(vm.GetProgramVariable("_vvbcStats") is double[] stats) || !(vm.GetProgramVariable("_vvbcNames") is string[] names)) continue;
                pfcVms.Add((vm, names[0], stats[10]));
            }
        }

        // Only VVBC_PROFILING Behaviours carry the record; asking another program for it logs an error.
        static bool HasVvbcStats(UdonBehaviour vm)
        {
            try { return vm.GetProgramVariableType("_vvbcStats") == typeof(double[]); }
            catch (System.NullReferenceException) { return false; }
        }

        void PfcSample()
        {
            if (!pfcOn || !EditorApplication.isPlaying || Time.frameCount == pfcLastFrame) return;
            pfcLastFrame = Time.frameCount;
            var ms = new Dictionary<string, double>();
            for (int i = 0; i < pfcVms.Count; i++)
            {
                var (vm, name, last) = pfcVms[i];
                if (!vm || !(vm.GetProgramVariable("_vvbcStats") is double[] stats)) continue;
                double now = stats[10];
                double grown = now >= last ? now - last : now; // a flush reset it in between
                pfcVms[i] = (vm, name, now);
                if (grown <= 0) continue;
                ms.TryGetValue(name, out double sum);
                ms[name] = sum + grown * 1000.0;
            }
            pfcFrames.Add((Time.frameCount, Time.timeAsDouble, Time.unscaledDeltaTime, ms));
            // The batter's crossing: a result appearing and the plate being reached, by frame.
            bool result = (bool)pfcCrossing.GetProgramVariable("hasResult"), reached = (bool)pfcCrossing.GetProgramVariable("plateReached");
            if (result && !pfcHadResult) pfcResults.Add((pfcFrames.Count - 1, pfcBall.transform.position));
            if (reached && !pfcHadPlate) pfcPlates.Add(pfcFrames.Count - 1);
            pfcHadResult = result;
            pfcHadPlate = reached;
        }

        UdonBehaviour pfcCrossing, pfcBall;
        bool pfcHadResult, pfcHadPlate;
        readonly List<(int frame, Vector3 ball)> pfcResults = new List<(int, Vector3)>();
        readonly List<int> pfcPlates = new List<int>();

        // Frames of one pitch: waits for the batter's next crossing result (it must not be there
        // already when this starts), then follows 'after' seconds past it.
        IEnumerator PfcFollow(string label, double after, int resultsBefore)
        {
            var reporter = At(MainRig + "/HomePlate/UmpirePitchReporter", "UmpirePitchReporterBehaviour", batterId);
            int platesBefore = pfcPlates.Count;
            double wallLimit = EditorApplication.timeSinceStartup + 30;
            while (pfcResults.Count == resultsBefore && EditorApplication.timeSinceStartup < wallLimit) yield return null;
            if (pfcResults.Count == resultsBefore) { Record($"{label}: frames", "a result", "none within 30 s"); yield break; }
            var (result, ballAt) = pfcResults[resultsBefore];
            double until = Time.timeAsDouble + after;
            while (Time.timeAsDouble < until) yield return null;
            int plate = pfcPlates.Count > platesBefore ? pfcPlates[platesBefore] : -1;
            bool bounced = (bool)pfcCrossing.GetProgramVariable("bounced");
            var plateTransform = (Transform)Call(MainZone(batterId), "PlateTransform");
            float middle = (float)MainZone(batterId).GetProgramVariable("plateDepth") * 0.5f;
            string facts = bounced
                ? $"bounced; ball {Vector3.Dot(ballAt - plateTransform.position, plateTransform.forward) - middle:0.00} m from the middle in the result frame, plateReached {plate >= 0} (frame {(plate >= 0 ? plate - result : 0):+0;-0;0}), " +
                  $"reporter ground {Rel(reporter, "_ground")} plate {Rel(reporter, "_plate")}"
                : $"crossing, reporter plate {Rel(reporter, "_plate")}";
            Record($"{label}: facts", bounced ? "plateReached True" : "-", facts);
            int first = Mathf.Max(0, result - 120);
            PfcReport(label, first, result);
            pfcPitches.Add((label, first, result, plate));
        }

        static string Rel(UdonBehaviour reporter, string field)
        {
            double t = (double)reporter.GetProgramVariable(field), release = (double)reporter.GetProgramVariable("_release");
            return t < 0 ? "-1" : (t - release).ToString("0.000", CultureInfo.InvariantCulture);
        }

        readonly List<(string label, int first, int result, int plate)> pfcPitches = new List<(string, int, int, int)>();

        // The result frame and the three after it against the frames before the release.
        void PfcReport(string label, int first, int result)
        {
            var spike = new Dictionary<string, double>();
            for (int i = result; i <= Mathf.Min(result + 3, pfcFrames.Count - 1); i++)
                foreach (var kv in pfcFrames[i].ms) { spike.TryGetValue(kv.Key, out double s); spike[kv.Key] = s + kv.Value; }
            string frames = string.Join(" ", Enumerable.Range(result - 2, 7).Where(i => i >= first && i < pfcFrames.Count)
                .Select(i => $"{i - result:+0;-0;0}:{pfcFrames[i].dt * 1000:0.0}/{pfcFrames[i].ms.Values.Sum():0.0}"));
            Record($"{label}: frame dt/udon ms around the result", "-", frames);
            Record($"{label}: udon ms in the result frame and the 3 after", "-",
                string.Join(", ", spike.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key} {kv.Value:0.00}")));
        }

        IEnumerator PlateCrossingFrameCost()
        {
            yield return SetUpRoles(Net.Agreement, Batter.Master, Owner.Batter);
            PfcCollect();
            Record("profiled behaviours on the batter's client", "> 0", pfcVms.Count.ToString());
            Assert.That(pfcVms.Count > 0, "VVBC_PROFILING records");
            pfcFrames.Clear();
            pfcPitches.Clear();
            pfcResults.Clear();
            pfcPlates.Clear();
            pfcCrossing = At(MainRig + "/HomePlate/PitchCrossing", "PitchCrossingBehaviour", batterId);
            pfcBall = MainBall(batterId);
            pfcHadResult = (bool)pfcCrossing.GetProgramVariable("hasResult");
            pfcHadPlate = (bool)pfcCrossing.GetProgramVariable("plateReached");
            pfcOn = true;
            EditorApplication.update += PfcSample;
            try
            {
                using (pose = new ScenarioPose())
                {
                    for (int n = 1; n <= PfcMachinePitches; n++)
                    {
                        int before = pfcResults.Count;
                        yield return MachinePitch(n);
                        yield return PfcFollow($"machine {n}", 1.0, before);
                        yield return AwaitSeconds(1.5);
                    }
                    int k = 0;
                    foreach (float before in PfcBounceBeforeMiddle)
                    {
                        k++;
                        int results = pfcResults.Count;
                        BouncePitch(k, before);
                        yield return PfcFollow($"bounce {k} (aimed {before:0.00} m before the middle)", 1.5, results);
                        yield return AwaitSeconds(2);
                    }
                }
            }
            finally
            {
                EditorApplication.update -= PfcSample;
                pfcOn = false;
            }
            PfcWrite();
            Pass();
        }

        // A hand pitch by the other player from the mound that meets the ground 'before' metres in
        // front of the plate's middle (aimed without drag: the record says where it really bounced).
        void BouncePitch(int number, float before)
        {
            var zone = MainZone(batterId);
            var plate = (Transform)Call(zone, "PlateTransform");
            float middle = (float)zone.GetProgramVariable("plateDepth") * 0.5f;
            const float distance = 18.44f, speed = 30f, radius = 0.037f;
            var release = plate.position + plate.forward * distance + Vector3.up * 1.8f;
            var target = plate.position + plate.forward * (middle + before) + Vector3.up * radius;
            var flat = Vector3.ProjectOnPlane(target - release, Vector3.up);
            float flight = flat.magnitude / speed;
            float rise = (target.y - release.y - 0.5f * Physics.gravity.y * flight * flight) / flight;
            var velocity = flat.normalized * speed + Vector3.up * rise;
            double releaseTime = Networking.GetServerTimeInSeconds();
            Pitch(MainBall(otherId), release, velocity, Vector3.zero, releaseTime,
                0, 0f, Vector3.zero, 0f, 0f, otherId, ++handNumber);
            Record($"bounce {number}: hand pitch by player {otherId}", $"{before:0.00} m before the middle", releaseTime.ToString("0.000", CultureInfo.InvariantCulture));
        }

        void PfcWrite()
        {
            string directory = Path.Combine(ResultDirectory, "plate-frame-cost");
            Directory.CreateDirectory(directory);
            var names = pfcFrames.SelectMany(f => f.ms.Keys).Distinct().OrderBy(n => n).ToArray();
            var csv = new StringBuilder("pitch,offset,frame,time,dt_ms,udon_ms," + string.Join(",", names) + "\n");
            foreach (var (label, first, result, plate) in pfcPitches)
                for (int i = Mathf.Max(first, result - 30); i < Mathf.Min(pfcFrames.Count, result + 60); i++)
                {
                    var f = pfcFrames[i];
                    csv.Append(label.Replace(',', ';')).Append(',').Append(i - result).Append(i == plate ? "p" : "").Append(',')
                        .Append(f.frame).Append(',').Append(f.t.ToString("0.0000", CultureInfo.InvariantCulture)).Append(',')
                        .Append((f.dt * 1000).ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                        .Append(f.ms.Values.Sum().ToString("0.000", CultureInfo.InvariantCulture));
                    foreach (var n in names)
                        csv.Append(',').Append(f.ms.TryGetValue(n, out double v) ? v.ToString("0.000", CultureInfo.InvariantCulture) : "");
                    csv.Append('\n');
                }
            File.WriteAllText(Path.Combine(directory, "frames.csv"), csv.ToString());
            Record("frames csv", "-", Path.Combine(directory, "frames.csv"));
        }
    }
}
