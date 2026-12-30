using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;

namespace VVBC.Simulation
{
    // F1: practice batting with the main field's machine pitcher, operated from the Main Menu's Batting page
    // (menu.md#practice, home-plate-set.md#main-field, batting-pitcher.md). These checks are part of
    // the umpire cases (F1_S*_PlateAppearance_*), which cover both operators under S1 and S2.
    public partial class BallparkTests
    {
        const int PitchesToWatch = 2;
        const double StoppedWatchSeconds = 12;

        // The machine's START and STOP by one player, with its page open and the machine shown:
        // every client releases the same pitches while it runs, and none after STOP. The umpire
        // cases run it before the batter steps in (the operator is the machine's Owner there).
        IEnumerator MachineStartStop(int op, Net condition)
        {
            double settle = Settle(condition);
            Record("operator", "machine Owner", "player " + op);
            yield return Click(BattingMainField, op);
            yield return Click(BattingStartHere, op);
            yield return Agree("START: running", v => v.pitcherRunning, settle);
            yield return SamePitches(PitchesToWatch, settle + 30);

            yield return Click(BattingStop, op);
            yield return Agree("STOP: stopped and put away", v => !v.pitcherRunning && !v.machineShown, settle);
            // Stop cancels only a preparation that has not been sent; a sent schedule still plays.
            yield return AwaitSeconds(3);
            int stoppedAt = View(LocalId).pitchId;
            yield return AwaitSeconds(StoppedWatchSeconds);
            yield return Agree("no pitch after STOP", v => !v.pitcherRunning && v.pitchId == stoppedAt, settle);
            yield return ShowMachine(true, op);
            yield return Agree("machine on again", v => v.machineShown && !v.pitcherRunning, settle);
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
