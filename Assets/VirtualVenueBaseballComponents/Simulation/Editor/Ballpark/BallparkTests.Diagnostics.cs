using System.Collections;
using System.Linq;
using ClientSimNet;
using NUnit.Framework;
using UnityEditor;

namespace VVBC.Simulation
{
    // Measurements, not checks: they record what the world does and always pass once measured.
    // Run All leaves the Diagnostics category out.
    public partial class BallparkTests
    {
        const int MeasureSeconds = 40;

        // Outbound bytes per second of each client while nobody does anything, once a second after the
        // join, and what was sent in the debugger's last 30 s by sender, kind and object.
        [Category("Diagnostics")]
        public IEnumerator D0_IdleNetworkLoad()
        {
            yield return Connect(Net.Agreement);
            yield return Agree("initial state agrees", v => v.matchKnown && v.rosterReady, Settle(Net.Agreement));
            var debugger = NetSim.Instance.Debugger;
            Assert.That(debugger, "ClientSim Net debugger");
            Breakdown(debugger, "sent from start to the join settling");
            for (int second = 1; second <= MeasureSeconds; second++)
            {
                double until = EditorApplication.timeSinceStartup + 1;
                while (EditorApplication.timeSinceStartup < until) yield return null;
                double now = NetSim.Now;
                string players = string.Join(", ", PlayerIds.Select(id =>
                    id + ": " + (debugger.PlayerOut.TryGetValue(id, out var rate) ? rate.BytesPerSec(now) : 0)));
                string kinds = string.Join(", ", debugger.Kinds.Select(k => k.Key + " " + k.Value.BytesPerSec(now)));
                Record("outbound B/s at +" + second + " s", "<= " + NetSim.BandwidthLimit, players + " | " + kinds);
            }
            Breakdown(debugger, "sent in the idle window");
            Pass();
        }

        // What the debugger holds (its last 30 s) by sender, kind and object, largest first.
        void Breakdown(NetSimDebugger debugger, string label)
        {
            var sent = debugger.Samples.SelectMany(s => s.Msgs).Where(m => m.status == "sent").ToArray();
            Record(label + ": total", "", $"{sent.Sum(m => m.bytes)} B, {sent.Length} messages");
            foreach (var group in sent.GroupBy(m => m.fromName + " | " + m.kind + " | " + m.desc)
                         .OrderByDescending(g => g.Sum(m => m.bytes)).Take(30))
                Record(label + ": " + group.Key, "", $"{group.Sum(m => m.bytes)} B, {group.Count()} messages");
        }
    }
}
