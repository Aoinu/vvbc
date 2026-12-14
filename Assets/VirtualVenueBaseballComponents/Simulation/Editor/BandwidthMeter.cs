using System;
using System.Collections.Generic;
using System.Linq;
using ClientSimNet;
using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // Udon outbound traffic per sending client, counted the way VRChat sends it
    // (docs/development/clientsim-simulation.md#通信量全-ballpark-ケース共通):
    // ClientSim Net logs one message per Behaviour and per recipient, VRChat sends every synced
    // Behaviour of a GameObject together and once whoever receives it. Sizes are ClientSim Net's
    // estimate times Factor. Per sender, the peak over a sliding one-second window is compared with Limit
    // (bursts) and the peak over a sliding ten-second window with LongLimit (chronic traffic). What each
    // client receives from all the others is recorded over the same two windows and not judged (issue #39).
    public sealed class BandwidthMeter : IDisposable
    {
        internal const double Factor = 1.1;
        internal const int Limit = 11 * 1024;
        // Average B/s over any ten seconds for the busiest sender: twice the issue #39 host target
        // since 2026-12-13 (a device session with up to 10 players stayed unclogged above it): the
        // provisional value recalibrated once; as a rule the limits are not loosened.
        internal const int LongLimit = 2048;
        const double Window = 1.0, LongWindow = 10.0;

        [Serializable] public class Report
        {
            public int limitBytesPerSecond = Limit, limit10BytesPerSecond = LongLimit;
            public double factor = Factor, seconds;
            // exceeded = either window of a sender is over its limit.
            public bool exceeded, exceeded1, exceeded10;
            public string verdict;
            public List<SenderReport> senders = new List<SenderReport>();
            // Recorded only: what each client receives from all the others.
            public List<ReceiverReport> receivers = new List<ReceiverReport>();
            public int allClientsPeakBytesPerSecond;
            public List<StepReport> steps = new List<StepReport>();
            public List<ObjectSize> objects = new List<ObjectSize>();
        }

        [Serializable] public class SenderReport
        {
            public int playerId;
            public string name;
            public int peakBytesPerSecond, sends, totalBytes;
            public double peakStart, averageBytesPerSecond;
            public List<WindowEntry> peakWindow = new List<WindowEntry>();
            // The ten-second window: its bytes / 10, rounded up.
            public int peak10BytesPerSecond;
            public double peak10Start;
            public List<WindowEntry> peak10Window = new List<WindowEntry>();
            // What this client sent to players joining (late-join), left out of the verdict.
            public int joinSends, joinBytes;
        }

        // What one client receives from all the others, by the time of the send. Not judged.
        [Serializable] public class ReceiverReport
        {
            public int playerId;
            public string name;
            public int peakBytesPerSecond, receives, totalBytes;
            public double peakStart, averageBytesPerSecond;
            // Entries name the sender before the target.
            public List<WindowEntry> peakWindow = new List<WindowEntry>();
            public int peak10BytesPerSecond;
            public double peak10Start;
            public List<WindowEntry> peak10Window = new List<WindowEntry>();
            // What this client received as a joining player (late-join), left out of the windows.
            public int joinReceives, joinBytes;
        }

        [Serializable] public class WindowEntry
        {
            public string kind, target;
            public int sends, bytes;
            public List<string> requestedBy = new List<string>();
        }

        [Serializable] public class StepReport
        {
            // The step line the traffic led to (traffic after the last line: "after the last step").
            public string step;
            public List<string> bytesBySender = new List<string>();
        }

        [Serializable] public class ObjectSize
        {
            public string path;
            public int bytes;
            public List<BehaviourSize> behaviours = new List<BehaviourSize>();
        }

        [Serializable] public class BehaviourSize
        {
            public string program;
            public int bytes;
            public List<string> variables = new List<string>();
        }

        // One send as VRChat makes it: a GameObject's synced state, or one network event.
        class Send
        {
            public int from, step, bytes;
            public bool join;
            public double time;
            public string kind, target;
            public readonly HashSet<string> requestedBy = new HashSet<string>();
            // Messages logged per recipient for this send; another message to the same recipient
            // in the same frame is a second send.
            public readonly Dictionary<int, int> perRecipient = new Dictionary<int, int>();
        }

        readonly NetSim net;
        readonly Func<int> stepIndex;
        readonly double started;
        readonly List<Send> sends = new List<Send>();
        readonly Dictionary<(int from, int frame, string key), List<Send>> groups = new Dictionary<(int, int, string), List<Send>>();
        readonly List<ObjectSize> startSizes;

        internal BandwidthMeter(NetSim net, Func<int> stepIndex)
        {
            this.net = net;
            this.stepIndex = stepIndex;
            started = NetSim.Now;
            startSizes = SizesOf(net.Synced);
            net.Transport.Logged += OnLogged;
        }

        public void Dispose() => net.Transport.Logged -= OnLogged;

        void OnLogged(NetMessage m, string status)
        {
            if (status != "sent" || (m.kind != "Sync" && m.kind != "Event")) return;
            bool sync = m.kind == "Sync";
            if (sync && m.obj && IsPlayerObjectTemplate(m.obj)) return;
            bool join = sync && m.desc.StartsWith("(late-join)");
            // Every Behaviour serialized in one ClientSim Net send pass shares the frame.
            string key = sync ? (join ? "join " : "sync ") + (m.obj ? m.obj.GetInstanceID().ToString() : m.desc) : "event " + m.desc;
            var group = groups.TryGetValue((m.from, Time.frameCount, key), out var g) ? g : groups[(m.from, Time.frameCount, key)] = new List<Send>();
            Send send;
            if (sync)
            {
                // VRChat serializes the whole GameObject once per send.
                if (group.Count == 0) group.Add(NewSync(m));
                send = group[0];
                send.join = join;
            }
            else
            {
                send = group.FirstOrDefault(s => !s.perRecipient.ContainsKey(m.to));
                if (send == null) group.Add(send = NewSend(m, "Event", EventTarget(m.desc), Scaled(m.bytes)));
            }
            send.perRecipient[m.to] = send.perRecipient.TryGetValue(m.to, out int n) ? n + 1 : 1;
            if (sync) send.requestedBy.Add(Requester(m, send));
            else send.requestedBy.Add(m.desc);
        }

        Send NewSync(NetMessage m)
        {
            var copy = m.obj ? net.GoIn(m.obj, m.from) ?? m.obj : null;
            int bytes = copy ? Scaled(SyncedBehaviours(copy).Sum(NetSim.EstimateBytes)) : 0;
            if (bytes == 0) bytes = Scaled(m.bytes);
            return NewSend(m, "Sync", m.obj ? PathOf(m.obj) : m.desc, bytes);
        }

        Send NewSend(NetMessage m, string kind, string target, int bytes)
        {
            var send = new Send { from = m.from, time = m.sentAt, step = stepIndex(), kind = kind, target = target, bytes = bytes };
            sends.Add(send);
            return send;
        }

        // The Behaviour whose synced variables are exactly the keys of the message.
        string Requester(NetMessage m, Send send)
        {
            if (m.desc.StartsWith("(late-join)")) return "(late-join)";
            int start = m.desc.IndexOf(" {", StringComparison.Ordinal);
            var copy = m.obj ? net.GoIn(m.obj, m.from) ?? m.obj : null;
            if (start < 0 || !copy || !NetSim.TryParse(m.desc.Substring(start + 1), out DataDictionary data, out _)) return "?";
            var keys = new HashSet<string>();
            var list = data.GetKeys();
            for (int i = 0; i < list.Count; i++) keys.Add(list[i].String);
            var match = SyncedBehaviours(copy).FirstOrDefault(ub =>
                ub.SyncMetadataTable.GetAllSyncMetadata().Select(meta => meta.Name).ToHashSet().SetEquals(keys));
            return match ? ProgramOf(match) : "?";
        }

        static string EventTarget(string desc)
        {
            // "<target> <path>.<event>(<args>)"
            int space = desc.IndexOf(' ');
            int paren = desc.IndexOf('(');
            return space >= 0 && paren > space ? desc.Substring(space + 1, paren - space - 1) : desc;
        }

        static int Scaled(int bytes) => (int)Math.Ceiling(bytes * Factor);

        static IEnumerable<UdonBehaviour> SyncedBehaviours(GameObject go) =>
            go.GetComponents<UdonBehaviour>().Where(ub => ub.SyncMethod != Networking.SyncType.None && ub.SyncMetadataTable != null);

        // The scene's PlayerObject template itself: VRChat never syncs it, only the per-player
        // copies, which ClientSim names "<template> [<playerId>]".
        static bool IsPlayerObjectTemplate(GameObject go)
        {
            var root = go.transform.root;
            return root.GetComponent<VRC.SDK3.Components.VRCPlayerObject>() &&
                !System.Text.RegularExpressions.Regex.IsMatch(root.name, @" \[\d+\]$");
        }

        static string ProgramOf(UdonBehaviour ub) => ub.programSource ? ub.programSource.name : ub.name;

        static string PathOf(GameObject go)
        {
            string path = go.name;
            for (var t = go.transform.parent; t; t = t.parent) path = t.name + "/" + path;
            return path;
        }

        static List<ObjectSize> SizesOf(IEnumerable<UdonBehaviour> synced) =>
            synced.Where(ub => ub && ub.SyncMethod != Networking.SyncType.None && ub.SyncMetadataTable != null &&
                    !IsPlayerObjectTemplate(ub.gameObject))
                .Select(ub => ub.gameObject).Distinct()
                .Select(go =>
                {
                    var behaviours = SyncedBehaviours(go).Select(ub => new BehaviourSize
                    {
                        program = ProgramOf(ub),
                        bytes = Scaled(NetSim.EstimateBytes(ub)),
                        variables = ub.SyncMetadataTable.GetAllSyncMetadata()
                            .Select(meta => (meta.Name, bytes: NetSim.SizeOf(ub.GetProgramVariable(meta.Name))))
                            .OrderByDescending(v => v.bytes).Select(v => v.Name + " " + v.bytes).ToList(),
                    }).ToList();
                    return new ObjectSize
                    {
                        path = PathOf(go),
                        bytes = Scaled(SyncedBehaviours(go).Sum(NetSim.EstimateBytes)),
                        behaviours = behaviours,
                    };
                })
                .OrderByDescending(o => o.bytes).ToList();

        // Peak of the bytes sent in [t, t + window) over every window starting at a send.
        static (int bytes, int first, int end) Peak(IReadOnlyList<Send> ordered, double window)
        {
            (int bytes, int first, int end) best = (0, 0, 0);
            int sum = 0, end = 0;
            for (int i = 0; i < ordered.Count; i++)
            {
                while (end < ordered.Count && ordered[end].time < ordered[i].time + window) sum += ordered[end++].bytes;
                if (sum > best.bytes) best = (sum, i, end);
                sum -= ordered[i].bytes;
            }
            return best;
        }

        // The sends of a peak window by target (for a receiver: by sender and target), largest first.
        List<WindowEntry> Entries(IReadOnlyList<Send> ordered, (int bytes, int first, int end) peak, bool bySender) =>
            ordered.Skip(peak.first).Take(peak.end - peak.first)
                .GroupBy(s => (s.kind, target: bySender ? net.PlainName(s.from) + " " + s.target : s.target))
                .Select(w => new WindowEntry
                {
                    kind = w.Key.kind,
                    target = w.Key.target,
                    sends = w.Count(),
                    bytes = w.Sum(s => s.bytes),
                    requestedBy = w.SelectMany(s => s.requestedBy).GroupBy(r => r)
                        .OrderByDescending(r => r.Count()).Select(r => r.Key + " x" + r.Count()).ToList(),
                }).OrderByDescending(w => w.bytes).ToList();

        static double StartOf(IReadOnlyList<Send> ordered, (int bytes, int first, int end) peak, double started) =>
            ordered.Count > 0 ? ordered[peak.first].time - started : 0;

        // Average B/s of a ten-second window, rounded up.
        static int PerSecond10(int bytes) => (bytes + 9) / 10;

        static string Top(List<WindowEntry> window) =>
            string.Join(", ", window.Take(3).Select(w => $"{w.target} {w.sends}x {w.bytes} B"));

        internal Report Close(IReadOnlyList<string> stepLines)
        {
            Dispose();
            double seconds = Math.Max(NetSim.Now - started, Window);
            var report = new Report { seconds = seconds, objects = startSizes };
            // Sends to joining players are one-off per join and are reported apart from the verdict.
            var judged = sends.Where(s => !s.join).ToList();
            foreach (var bySender in sends.GroupBy(s => s.from).OrderBy(s => s.Key))
            {
                var ordered = bySender.Where(s => !s.join).OrderBy(s => s.time).ToList();
                var joins = bySender.Where(s => s.join).ToList();
                var peak = Peak(ordered, Window);
                var peak10 = Peak(ordered, LongWindow);
                report.senders.Add(new SenderReport
                {
                    playerId = bySender.Key,
                    name = net.PlainName(bySender.Key),
                    peakBytesPerSecond = peak.bytes,
                    peakStart = StartOf(ordered, peak, started),
                    sends = ordered.Count,
                    totalBytes = ordered.Sum(s => s.bytes),
                    averageBytesPerSecond = ordered.Sum(s => s.bytes) / seconds,
                    peakWindow = Entries(ordered, peak, false),
                    peak10BytesPerSecond = PerSecond10(peak10.bytes),
                    peak10Start = StartOf(ordered, peak10, started),
                    peak10Window = Entries(ordered, peak10, false),
                    joinSends = joins.Count,
                    joinBytes = joins.Sum(s => s.bytes),
                });
            }
            // A send reaches every client ClientSim Net logged it for; the sender's own copy is not received.
            foreach (int to in sends.SelectMany(s => s.perRecipient.Keys).Distinct().OrderBy(id => id))
            {
                var received = sends.Where(s => s.from != to && s.perRecipient.ContainsKey(to)).ToList();
                var ordered = received.Where(s => !s.join).OrderBy(s => s.time).ToList();
                var joins = received.Where(s => s.join).ToList();
                var peak = Peak(ordered, Window);
                var peak10 = Peak(ordered, LongWindow);
                report.receivers.Add(new ReceiverReport
                {
                    playerId = to,
                    name = net.PlainName(to),
                    peakBytesPerSecond = peak.bytes,
                    peakStart = StartOf(ordered, peak, started),
                    receives = ordered.Count,
                    totalBytes = ordered.Sum(s => s.bytes),
                    averageBytesPerSecond = ordered.Sum(s => s.bytes) / seconds,
                    peakWindow = Entries(ordered, peak, true),
                    peak10BytesPerSecond = PerSecond10(peak10.bytes),
                    peak10Start = StartOf(ordered, peak10, started),
                    peak10Window = Entries(ordered, peak10, true),
                    joinReceives = joins.Count,
                    joinBytes = joins.Sum(s => s.bytes),
                });
            }
            report.allClientsPeakBytesPerSecond = Peak(judged.OrderBy(s => s.time).ToList(), Window).bytes;
            foreach (var step in judged.GroupBy(s => s.step).OrderBy(s => s.Key))
                report.steps.Add(new StepReport
                {
                    step = step.Key < stepLines.Count ? stepLines[step.Key] : "after the last step",
                    bytesBySender = step.GroupBy(s => s.from).OrderBy(s => s.Key)
                        .Select(s => net.PlainName(s.Key) + " " + s.Sum(x => x.bytes) + " B").ToList(),
                });
            var active = report.senders.Where(s => s.sends > 0).ToList();
            var worst = active.OrderByDescending(s => s.peakBytesPerSecond).FirstOrDefault();
            var worst10 = active.OrderByDescending(s => s.peak10BytesPerSecond).FirstOrDefault();
            report.exceeded1 = worst != null && worst.peakBytesPerSecond > Limit;
            report.exceeded10 = worst10 != null && worst10.peak10BytesPerSecond > LongLimit;
            report.exceeded = report.exceeded1 || report.exceeded10;
            if (worst == null)
            {
                report.verdict = $"bandwidth: no Udon sends (limits {Limit} B/s over 1 s, {LongLimit} B/s over 10 s)";
                return report;
            }
            var loaded = report.receivers.Where(r => r.receives > 0).ToList();
            var busiest = loaded.OrderByDescending(r => r.peakBytesPerSecond).FirstOrDefault();
            var busiest10 = loaded.OrderByDescending(r => r.peak10BytesPerSecond).FirstOrDefault();
            report.verdict =
                $"bandwidth {(report.exceeded ? "FAIL" : "pass")} (sizes x{Factor}): " +
                $"1 s {(report.exceeded1 ? "FAIL" : "pass")} peak {worst.peakBytesPerSecond} B/s by {worst.name} " +
                $"at +{worst.peakStart:0.0} s (limit {Limit} B/s; {Top(worst.peakWindow)}); " +
                $"10 s {(report.exceeded10 ? "FAIL" : "pass")} peak {worst10.peak10BytesPerSecond} B/s by {worst10.name} " +
                $"at +{worst10.peak10Start:0.0} s (limit {LongLimit} B/s; {Top(worst10.peak10Window)})" +
                (busiest == null ? "" :
                    $"; received, not judged: 1 s peak {busiest.peakBytesPerSecond} B/s by {busiest.name} " +
                    $"at +{busiest.peakStart:0.0} s ({Top(busiest.peakWindow)}), " +
                    $"10 s peak {busiest10.peak10BytesPerSecond} B/s by {busiest10.name} at +{busiest10.peak10Start:0.0} s");
            return report;
        }
    }
}
