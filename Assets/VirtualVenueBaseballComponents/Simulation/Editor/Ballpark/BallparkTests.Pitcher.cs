using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;

namespace VVBC.Simulation
{
    // F1: practice batting with the main field's machine pitcher, operated from the Main Menu's BP tab
    // (menu.md#practice, home-plate-set.md#main-field, batting-pitcher.md). The operator is the
    // master, who owns everything at first, or the remote player, whose requests take Ownership.
    public partial class BallparkTests
    {
        const int PitchesToWatch = 2;
        const double StoppedWatchSeconds = 12;

        [Category("Pitcher")] public IEnumerator F1_S1_MasterRunsTheMachine() => MachinePractice(Net.Agreement, remoteOperates: false);
        [Category("Pitcher")] public IEnumerator F1_S1_RemoteRunsTheMachine() => MachinePractice(Net.Agreement, remoteOperates: true);
        [Category("Pitcher")] public IEnumerator F1_S2_MasterRunsTheMachine() => MachinePractice(Net.Latency, remoteOperates: false);
        [Category("Pitcher")] public IEnumerator F1_S2_RemoteRunsTheMachine() => MachinePractice(Net.Latency, remoteOperates: true);

        IEnumerator MachinePractice(Net condition, bool remoteOperates)
        {
            yield return Connect(condition);
            double settle = Settle(condition);
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.machineShown && !v.pitcherRunning, settle);
            int op = remoteOperates ? RemoteId : LocalId;
            Record("operator", remoteOperates ? "remote" : "master", "player " + op);

            yield return OpenBattingPitcherPage(op);
            yield return SetToggle(PitcherDisplay, true, op);
            yield return Agree("DISPLAY ON: machine shown, knock off", v => v.machineShown && !v.knockShown && !v.pitcherRunning, settle);

            yield return Click(PitcherStartStop, op);
            yield return Agree("START: running", v => v.pitcherRunning, settle);
            yield return SamePitches(PitchesToWatch, settle + 30);

            yield return Click(PitcherStartStop, op);
            yield return Agree("STOP: stopped", v => !v.pitcherRunning, settle);
            // Stop cancels only a preparation that has not been sent; a sent schedule still plays.
            yield return AwaitSeconds(3);
            int stoppedAt = View(LocalId).pitchId;
            yield return AwaitSeconds(StoppedWatchSeconds);
            yield return Agree("no pitch after STOP", v => !v.pitcherRunning && v.pitchId == stoppedAt, settle);

            yield return SetToggle(PitcherDisplay, false, op);
            yield return Agree("DISPLAY OFF: machine hidden", v => !v.machineShown && !v.pitcherRunning, settle);
            Pass();
        }

        // Every client releases the same pitches: each committed schedule's start time is released
        // on every client, in the same order, for the given number of consecutive pitches.
        IEnumerator SamePitches(int count, double timeoutSeconds)
        {
            var released = PlayerIds.ToDictionary(id => id, id => new List<double>());
            yield return Await($"{count} pitches released on every client", () =>
            {
                foreach (var id in PlayerIds)
                {
                    double start = View(id).releasedStart;
                    var seen = released[id];
                    if (start != 0 && (seen.Count == 0 || !SameTime(seen[seen.Count - 1], start))) seen.Add(start);
                }
                return released.Values.All(s => s.Count >= count);
            }, () => string.Join(" | ", released.Select(kv => kv.Key + ": " + string.Join(", ", kv.Value.Select(s => s.ToString("0.000"))))),
                timeoutSeconds);
            var first = released[LocalId].Take(count).ToArray();
            foreach (var id in PlayerIds)
            {
                var own = released[id].Take(count).ToArray();
                Assert.That(first.Zip(own, SameTime).All(same => same),
                    $"released schedules on player {id}: {string.Join(", ", own)} against {string.Join(", ", first)}");
            }
        }

        // A synced double can differ in its last digits between ClientSim Net worlds (seen: 2.7e-15).
        static bool SameTime(double a, double b) => System.Math.Abs(a - b) < 1e-6;

        IEnumerator AwaitSeconds(double seconds)
        {
            double until = EditorApplication.timeSinceStartup + seconds;
            while (EditorApplication.timeSinceStartup < until)
            {
                Tick();
                yield return null;
            }
        }
    }
}
