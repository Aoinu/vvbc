using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ClientSimNet;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // D1: how far apart the clients show one batted ground ball (measurements, not checks).
    //
    // The batter's client applies a contact with a chosen velocity and spin (ApplyContactResult, as
    // F1). Each client's ball is read every fixed step from its own history (_times, _positions,
    // _velocities, _angularVelocities), its contacts through Physics.ContactEvent (the ball
    // collider's providesContacts is set on for the case), and its catch-up through the Ball's own
    // BallNetwork[diag] "apply kind=3" line. Nothing in the runtime is changed. Every client shares
    // the editor's Time.fixedTime, so samples of different clients compare at the same time.
    //
    // Per hit and receiver it records: the catch-up (age, simulated, ground stop, the time it gave up),
    // the lag that best lines the receiver's path up with the batter's and what is left after it,
    // the distance at the same time, the first ground contact (time, place, spin, the bounce out),
    // each client's ground contacts (and those on the mound), the end position (at rest or at the
    // cap), how far the receiver's path strays from the batter's, and the in-air gap.
    // Trajectories and contacts go to Library/VVBC/Simulation/Ballpark/grounder-sync/<case>/.
    public partial class BallparkTests
    {
        [Category("Diagnostics"), ScenarioSeconds(1800)] public IEnumerator D1_GrounderSync_N0() => GrounderSync("N0", 0f, 0f, Batter.Master);
        [Category("Diagnostics"), ScenarioSeconds(1800)] public IEnumerator D1_GrounderSync_L100() => GrounderSync("L100", 100f, 0f, Batter.Master);
        [Category("Diagnostics"), ScenarioSeconds(1800)] public IEnumerator D1_GrounderSync_L300() => GrounderSync("L300", 300f, 0f, Batter.Master);
        [Category("Diagnostics"), ScenarioSeconds(1800)] public IEnumerator D1_GrounderSync_J300() => GrounderSync("J300", 300f, 200f, Batter.Master);
        [Category("Diagnostics"), ScenarioSeconds(1800)] public IEnumerator D1_GrounderSync_L300_RemoteBats() => GrounderSync("L300_RemoteBats", 300f, 0f, Batter.Remote);

        // ---------------------------------------------------------------- the batted balls

        enum GrounderAim { Hole, Mound, MoundEdge }
        enum GrounderSpin { None, Top, Back, Tilted }

        struct GrounderVariant
        {
            public string id, label;
            public GrounderAim aim;
            public float speed, vertical;
            public GrounderSpin spin;
            public GrounderVariant(string id, string label, GrounderAim aim, float speed, float vertical, GrounderSpin spin)
            { this.id = id; this.label = label; this.aim = aim; this.speed = speed; this.vertical = vertical; this.spin = spin; }
        }

        // About 2400 rpm.
        const float GrounderSpinRate = 250f;
        const float MoundAimOffset = 0.1f;

        static readonly GrounderVariant[] GrounderVariants =
        {
            new GrounderVariant("C0", "control: liner, about 1 s in the air", GrounderAim.Hole, 30f, 4f, GrounderSpin.None),
            new GrounderVariant("B0", "grounder 20 m/s, no spin", GrounderAim.Hole, 20f, -3f, GrounderSpin.None),
            new GrounderVariant("S1", "grounder 20 m/s, topspin", GrounderAim.Hole, 20f, -3f, GrounderSpin.Top),
            new GrounderVariant("S2", "grounder 20 m/s, backspin", GrounderAim.Hole, 20f, -3f, GrounderSpin.Back),
            new GrounderVariant("S3", "grounder 20 m/s, tilted spin", GrounderAim.Hole, 20f, -3f, GrounderSpin.Tilted),
            new GrounderVariant("V1", "grounder 40 m/s, no spin", GrounderAim.Hole, 40f, -4f, GrounderSpin.None),
            new GrounderVariant("V2", "grounder 40 m/s, topspin", GrounderAim.Hole, 40f, -4f, GrounderSpin.Top),
            new GrounderVariant("H1", "high chopper", GrounderAim.Hole, 12f, -15f, GrounderSpin.None),
            new GrounderVariant("H2", "low skipper", GrounderAim.Hole, 30f, -6f, GrounderSpin.None),
            new GrounderVariant("M1", "into the mound, no spin", GrounderAim.Mound, 15f, -3f, GrounderSpin.None),
            new GrounderVariant("M2", "into the mound, topspin", GrounderAim.Mound, 15f, -3f, GrounderSpin.Top),
            new GrounderVariant("M3", "the mound's edge", GrounderAim.MoundEdge, 15f, -3f, GrounderSpin.None),
        };

        // The contact's lead before the judging plane: a different phase of the fixed step each time.
        static readonly double[] GrounderLeads = { 0.03, 0.035, 0.04 };

        // Topspin rolls forward along d (its contact point moves back); Tilted adds an equal spin
        // about the direction of travel, which kicks the ball sideways at a bounce.
        static Vector3 GrounderSpinFor(GrounderSpin kind, Vector3 direction)
        {
            Vector3 top = Vector3.Cross(Vector3.up, direction).normalized;
            switch (kind)
            {
                case GrounderSpin.Top: return top * GrounderSpinRate;
                case GrounderSpin.Back: return -top * GrounderSpinRate;
                case GrounderSpin.Tilted: return (top + direction.normalized).normalized * GrounderSpinRate;
            }
            return Vector3.zero;
        }

        // ---------------------------------------------------------------- what is recorded

        struct GrounderSample
        {
            public float t;
            public Vector3 p, v, w;
        }

        class GrounderTrack
        {
            public int client;
            public int sequenceAtReset;
            public bool started, ended, rested;
            public int sequence;
            public float last = float.NegativeInfinity;
            public int gaps;
            public float restSince = -1f;
            public string endReason = "";
            public readonly List<GrounderSample> samples = new List<GrounderSample>();
        }

        class GrounderContact
        {
            public int client;
            public float t;
            public bool enter;
            public string collider;
            public int layer;
            public Vector3 point, normal;
            public float impulse;
        }

        class GrounderApply
        {
            public int client;
            public double age;
            public float simulated;
            public bool groundStop;
        }

        // One receiver's comparison with the batter's ball for one hit.
        class GrounderRow
        {
            public int number, receiver;
            public string variant;
            public double lead;
            public bool received;
            public double age = double.NaN;
            public float simulated = float.NaN, lost = float.NaN;
            public bool groundStop;
            public float tau = float.NaN, residualMean = float.NaN, residualMax = float.NaN;
            public float same05 = float.NaN, same1 = float.NaN, same2 = float.NaN, sameMax = float.NaN;
            public float firstGroundDt = float.NaN, firstGroundDistance = float.NaN;
            public float spinRatio = float.NaN, startSpinDrop = float.NaN;
            public float bounceAngle = float.NaN, bounceSpeed = float.NaN, bounceVy = float.NaN;
            public int enterPublisher, enterReceiver, moundPublisher, moundReceiver;
            public int hopsPublisher, hopsReceiver, dropsPublisher, dropsReceiver;
            public float restDistance = float.NaN, restTimeDifference = float.NaN;
            public float airMax = float.NaN, pathMax = float.NaN;
            public int gaps;
        }

        Dictionary<int, GrounderTrack> gTracks = new Dictionary<int, GrounderTrack>();
        readonly List<GrounderContact> gContacts = new List<GrounderContact>();
        readonly List<GrounderApply> gApplies = new List<GrounderApply>();
        readonly List<GrounderRow> gRows = new List<GrounderRow>();
        readonly Dictionary<int, int> gColliderClient = new Dictionary<int, int>();
        readonly Dictionary<int, (string name, int layer)> gColliderInfo = new Dictionary<int, (string, int)>();
        readonly Dictionary<int, UdonBehaviour> gBalls = new Dictionary<int, UdonBehaviour>();
        readonly Dictionary<int, Rigidbody> gBodies = new Dictionary<int, Rigidbody>();
        readonly Dictionary<int, int> gContactEvents = new Dictionary<int, int>();
        bool gRecording;
        int gGroundMask;
        string gCase, gDirectory, gMoundName;
        Vector3 gHoleDirection, gMoundCenter;
        float gMoundRadius;

        const float GrounderRestSpeed = 0.05f, GrounderRestSeconds = 1f;
        // Game time from the contact: a receiver that shows nothing of the hit by then missed it,
        // and the hit is over by the cap however the balls still move. Whether a bounce took
        // friction is settled within the first second; at 6 s the end positions already sort the
        // pairs as at 16 s (137/144 before the step-grid fix), and no grounder rested by 16 s.
        const float GrounderReceiveSeconds = 3f, GrounderCapSeconds = 6f;

        static readonly Regex GrounderApplyLine = new Regex(
            @"BallNetwork\[diag\] local=(\d+) .* apply kind=3 seq=\S+ age=(\S+) simulated=(\S+) groundStop=(\w+)");

        // ---------------------------------------------------------------- the case

        IEnumerator GrounderSync(string label, float latencyMs, float jitterMs, Batter batter)
        {
            gCase = "D1_GrounderSync_" + label;
            gDirectory = Path.Combine(ResultDirectory, "grounder-sync", gCase);
            if (Directory.Exists(gDirectory)) Directory.Delete(gDirectory, true);
            Directory.CreateDirectory(gDirectory);
            condition = latencyMs > 0f ? Net.Latency : Net.Agreement;
            NetSimApi.SetNetwork(latencyMs, jitterMs, 0);
            Record("network", label, $"{latencyMs}±{jitterMs} ms");
            yield return Join("VVBC Remote");
            if (!aiFielders) yield return AiFieldersOff(condition);
            yield return AddPuppet("VVBC Receiver");
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning, Settle(condition));
            batterId = batter == Batter.Master ? LocalId : RemoteId;
            otherId = batter == Batter.Master ? RemoteId : LocalId;
            int receiverB = extraPuppets[0].Player.playerId;
            Record("roles", "-", $"batter (publisher) {batterId}, hand pitcher and receiver {otherId}, receiver {receiverB}; nobody wears a glove");
            ReadField();
            FindGrounderTargets();

            // Everyone but the batter waits in foul ground beside the third-base line.
            MovePlayer(otherId, FielderBench, home);
            MovePlayer(receiverB, FielderBench + Flat(third - home).normalized * 3f, home);
            yield return EnterBox(batterId);

            StartGrounderObserving();
            try
            {
                int number = 0;
                foreach (var variant in GrounderVariants)
                {
                    if (variant.aim != GrounderAim.Hole && gMoundName == null) continue;
                    foreach (double lead in GrounderLeads)
                        yield return GrounderPlay(++number, variant, lead);
                }
            }
            finally
            {
                StopGrounderObserving();
            }
            RecordGrounderSummary();
            Pass();
        }

        void FindGrounderTargets()
        {
            gHoleDirection = Vector3.Slerp(CenterField, Flat(third - home).normalized, 22f / 45f).normalized;
            var expected = home + CenterField * 18.44f;
            var scene = SceneManager.GetActiveScene();
            var mound = UnityEngine.Object.FindObjectsOfType<Collider>()
                .Where(c => c.gameObject.scene == scene && c.sharedMaterial && c.sharedMaterial.name.StartsWith("PitcherMound"))
                .OrderBy(c => Flat(c.bounds.center - expected).magnitude).FirstOrDefault();
            if (mound && Flat(mound.bounds.center - expected).magnitude < 5f)
            {
                gMoundName = mound.name;
                gMoundCenter = mound.bounds.center;
                gMoundRadius = Mathf.Min(mound.bounds.extents.x, mound.bounds.extents.z);
            }
            Record("grounder targets", "-", $"hole direction {gHoleDirection.ToString("F3")} (22° from center toward third); " +
                (gMoundName != null ? $"mound '{gMoundName}' at {gMoundCenter.ToString("F2")}, radius {gMoundRadius:0.00} m" : "no mound collider found: the M cases are skipped"));
            Record("physics", "-", $"fixed dt {Time.fixedDeltaTime:0.0000} s, bounce threshold {Physics.bounceThreshold}, contact offset {Physics.defaultContactOffset}");
        }

        void StartGrounderObserving()
        {
            gColliderClient.Clear();
            gBalls.Clear();
            gBodies.Clear();
            gContactEvents.Clear();
            foreach (var id in PlayerIds)
            {
                var ball = MainBall(id);
                gBalls[id] = ball;
                gBodies[id] = ball.GetComponent<Rigidbody>();
                gContactEvents[id] = 0;
                ball.SetProgramVariable("networkDiagnostics", true);
                var collider = (Collider)ball.GetProgramVariable("ballCollider");
                collider.providesContacts = true;
                gColliderClient[collider.GetInstanceID()] = id;
            }
            gGroundMask = ((LayerMask)gBalls[LocalId].GetProgramVariable("groundLayers")).value;
            Record("ground layers", "-", string.Join(", ", Enumerable.Range(0, 32).Where(l => (gGroundMask & (1 << l)) != 0).Select(LayerMask.LayerToName)));
            Physics.ContactEvent += OnGrounderContacts;
            Application.logMessageReceived += OnGrounderLog;
        }

        void StopGrounderObserving()
        {
            gRecording = false;
            Physics.ContactEvent -= OnGrounderContacts;
            Application.logMessageReceived -= OnGrounderLog;
            Record("contact events per client", "every client > 0", string.Join(", ", gContactEvents.Select(kv => $"{kv.Key}: {kv.Value}")));
        }

        // One pitch, one contact, then every client's ball until it rests.
        IEnumerator GrounderPlay(int number, GrounderVariant variant, double lead)
        {
            gTracks = PlayerIds.ToDictionary(id => id, id => new GrounderTrack
            {
                client = id,
                sequenceAtReset = (int)gBalls[id].GetProgramVariable("flightSequence"),
            });
            gContacts.Clear();
            gApplies.Clear();

            HandPitch(number, false, 18.44f, 20f);
            bool reached = false;
            yield return GrounderWatch(() => ReachedContactPoint(lead), 15, r => reached = r);
            string title = $"hit {number} {variant.id} lead {lead * 1000:0} ms";
            if (!reached)
            {
                Record(title, "contact", "skipped: the batter's pitch never reached the contact point");
                yield break;
            }
            var ball = MainBall(batterId);
            var crossing = MainCrossing(batterId);
            var forward = (Vector3)crossing.GetProgramVariable("_forward");
            float speed = Mathf.Max(1f, -Vector3.Dot(ball.GetComponent<Rigidbody>().velocity, forward));
            int sequence = (int)ball.GetProgramVariable("flightSequence");
            var (historyTime, position, velocity, spinIn) = HistoryAt(ball, crossing, (float)(speed * lead));
            float time = (float)historyTime;
            // The mound is aimed 0.1 m to the side of its centre: the contact and the mound both lie
            // on x = 0, and a sphere cast along exactly x = 0 misses the 45°-rotated Field Collider
            // box about one time in nine, which drops the receivers' catch-up through the field.
            Vector3 target = variant.aim == GrounderAim.Hole ? position + gHoleDirection * 10f
                : variant.aim == GrounderAim.Mound ? gMoundCenter + Vector3.Cross(Vector3.up, Flat(gMoundCenter - position)).normalized * MoundAimOffset
                : gMoundCenter + Vector3.Cross(Vector3.up, Flat(gMoundCenter - position)).normalized * gMoundRadius * 0.85f;
            Vector3 direction = Flat(target - position).normalized;
            Vector3 batted = direction * variant.speed + Vector3.up * variant.vertical;
            Vector3 spin = GrounderSpinFor(variant.spin, direction);
            gRecording = true;
            bool accepted = (bool)Call(ball, "ApplyContactResult", sequence, historyTime, position, velocity, spinIn,
                batted, spin, batterId, 0.8f, false);
            if (!accepted)
            {
                gRecording = false;
                Record(title, "contact", "skipped: the batter's contact was rejected");
                yield break;
            }
            Record(title, variant.label, $"contact at {position.ToString("F2")} fixed time {time:0.000}, batted {batted.ToString("F2")}, spin {spin.ToString("F1")}");
            yield return GrounderWatch(() => GrounderSettled(time), 45, null);
            gRecording = false;
            AnalyseGrounder(number, variant, lead, time);
            Save();
            yield return AwaitSeconds(0.5);
        }

        IEnumerator GrounderWatch(Func<bool> done, double timeoutSeconds, Action<bool> finished)
        {
            double end = EditorApplication.timeSinceStartup + timeoutSeconds;
            while (true)
            {
                SampleGrounder();
                Tick();
                if (done())
                {
                    finished?.Invoke(true);
                    yield break;
                }
                if (EditorApplication.timeSinceStartup >= end)
                {
                    finished?.Invoke(false);
                    yield break;
                }
                yield return null;
            }
        }

        bool GrounderSettled(float contactTime)
        {
            float since = Time.fixedTime - contactTime;
            if (since >= GrounderCapSeconds) return true;
            return gTracks.Values.All(t => t.ended || t.rested || (!t.started && since >= GrounderReceiveSeconds));
        }

        // ---------------------------------------------------------------- observers

        void SampleGrounder()
        {
            if (!gRecording) return;
            foreach (var track in gTracks.Values) SampleGrounderClient(track);
        }

        void SampleGrounderClient(GrounderTrack track)
        {
            if (track.ended) return;
            var ball = gBalls[track.client];
            int sequence = (int)ball.GetProgramVariable("flightSequence");
            bool batted = (bool)Call(ball, "BattedFlight");
            if (!track.started)
            {
                // The previous hit may still be shown at rest: only a batted flight of this hit counts.
                if (!batted || sequence == track.sequenceAtReset) return;
                track.started = true;
                track.sequence = sequence;
            }
            else if (sequence != track.sequence || !batted)
            {
                track.ended = true;
                track.endReason = sequence != track.sequence ? "another flight" : "no longer a batted flight";
                return;
            }
            var times = (double[])ball.GetProgramVariable("_times");
            var positions = (Vector3[])ball.GetProgramVariable("_positions");
            var velocities = (Vector3[])ball.GetProgramVariable("_velocities");
            var spins = (Vector3[])ball.GetProgramVariable("_angularVelocities");
            int next = (int)ball.GetProgramVariable("_nextSample"), count = (int)ball.GetProgramVariable("_sampleCount");
            int capacity = times.Length;
            bool first = true;
            for (int k = 0; k < count; k++)
            {
                int i = (next - count + k + capacity * 2) % capacity;
                if (times[i] <= track.last + 0.00001f) continue;
                if (first && track.samples.Count > 0 && times[i] > track.last + Time.fixedDeltaTime * 1.5f) track.gaps++;
                first = false;
                track.samples.Add(new GrounderSample { t = (float)times[i], p = positions[i], v = velocities[i], w = spins[i] });
                track.last = (float)times[i];
            }
            var body = gBodies[track.client];
            if (body && body.velocity.magnitude < GrounderRestSpeed)
            {
                if (track.restSince < 0f) track.restSince = Time.time;
                else if (Time.time - track.restSince >= GrounderRestSeconds) track.rested = true;
            }
            else track.restSince = -1f;
        }

        void OnGrounderContacts(PhysicsScene scene, NativeArray<ContactPairHeader>.ReadOnly headers)
        {
            try
            {
                float now = Time.fixedTime;
                for (int h = 0; h < headers.Length; h++)
                {
                    var header = headers[h];
                    for (int i = 0; i < header.PairCount; i++)
                    {
                        var pair = header.GetContactPair(i);
                        int a = pair.ColliderInstanceID, b = pair.OtherColliderInstanceID, other;
                        if (gColliderClient.TryGetValue(a, out int client)) other = b;
                        else if (gColliderClient.TryGetValue(b, out client)) other = a;
                        else continue;
                        gContactEvents[client]++;
                        if (!gRecording || pair.IsCollisionStay) continue;
                        var info = GrounderColliderInfo(other);
                        var contact = new GrounderContact
                        {
                            client = client, t = now, enter = pair.IsCollisionEnter, collider = info.name, layer = info.layer,
                            impulse = pair.ImpulseSum.magnitude,
                        };
                        if (pair.ContactCount > 0)
                        {
                            var point = pair.GetContactPoint(0);
                            contact.point = point.Position;
                            contact.normal = point.Normal;
                        }
                        gContacts.Add(contact);
                    }
                }
            }
            catch (Exception e)
            {
                result.diagnostics.Add("grounder contact observer: " + e.Message);
            }
        }

        (string name, int layer) GrounderColliderInfo(int id)
        {
            if (gColliderInfo.TryGetValue(id, out var info)) return info;
            var collider = EditorUtility.InstanceIDToObject(id) as Collider;
            info = collider ? (collider.name, collider.gameObject.layer) : ("#" + id, -1);
            gColliderInfo[id] = info;
            return info;
        }

        void OnGrounderLog(string message, string trace, LogType type)
        {
            if (!gRecording || message == null || !message.StartsWith("BallNetwork[diag]")) return;
            var match = GrounderApplyLine.Match(message);
            if (!match.Success) return;
            var apply = new GrounderApply { client = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) };
            double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out apply.age);
            float.TryParse(match.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out apply.simulated);
            apply.groundStop = match.Groups[4].Value == "True";
            gApplies.Add(apply);
        }

        // ---------------------------------------------------------------- analysis

        void AnalyseGrounder(int number, GrounderVariant variant, double lead, float contactTime)
        {
            string title = $"hit {number} {variant.id} lead {lead * 1000:0} ms";
            WriteGrounderFiles(number, variant);
            var publisher = gTracks[batterId];
            if (!publisher.started || publisher.samples.Count < 2)
            {
                Record(title + ": batter", "a batted flight", "the batter's own ball never showed the hit");
                return;
            }
            var pubGround = GroundEnters(publisher);
            float pubRest = RestTime(publisher.samples);
            Record(title + $": batter {batterId}", "-",
                $"ground contacts {Describe(pubGround, contactTime)}; hops {Hops(publisher.samples)}, spin drops {SpinDrops(publisher.samples)}; " +
                $"rest at {publisher.samples.Last().p.ToString("F2")} after {pubRest - contactTime:0.00} s ({(publisher.rested ? "rested" : publisher.ended ? publisher.endReason : "still moving")}), gaps {publisher.gaps}");

            foreach (var track in gTracks.Values.Where(t => t.client != batterId).OrderBy(t => t.client))
            {
                var row = new GrounderRow { number = number, receiver = track.client, variant = variant.id, lead = lead, received = track.started && track.samples.Count >= 2 };
                gRows.Add(row);
                if (!row.received)
                {
                    Record(title + $": receiver {track.client}", "the hit", "never shown on this client");
                    continue;
                }
                var apply = gApplies.LastOrDefault(a => a.client == track.client);
                if (apply != null)
                {
                    row.age = apply.age;
                    row.simulated = apply.simulated;
                    row.groundStop = apply.groundStop;
                    row.lost = apply.groundStop ? (float)(apply.age - apply.simulated) : 0f;
                }
                var pub = publisher.samples;
                var rec = track.samples;
                row.gaps = publisher.gaps + track.gaps;

                // The lag that best lines the receiver's moving ball up with the batter's.
                FitGrounderLag(pub, rec, out row.tau, out row.residualMean, out row.residualMax);

                row.same05 = SameTime(pub, rec, contactTime + 0.5f);
                row.same1 = SameTime(pub, rec, contactTime + 1f);
                row.same2 = SameTime(pub, rec, contactTime + 2f);
                row.sameMax = 0f;
                foreach (var s in rec)
                    if (Interpolate(pub, s.t, out var p)) row.sameMax = Mathf.Max(row.sameMax, (s.p - p.p).magnitude);

                var recGround = GroundEnters(track);
                row.enterPublisher = pubGround.Count;
                row.enterReceiver = recGround.Count;
                row.moundPublisher = pubGround.Count(c => c.collider == gMoundName);
                row.moundReceiver = recGround.Count(c => c.collider == gMoundName);
                row.hopsPublisher = Hops(pub);
                row.hopsReceiver = Hops(rec);
                row.dropsPublisher = SpinDrops(pub);
                row.dropsReceiver = SpinDrops(rec);
                // A receiver's start already cut its spin (its catch-up stopped at the ground).
                if (rec[0].w.magnitude > 1f) row.startSpinDrop = rec[1].w.magnitude / rec[0].w.magnitude;

                float pubFirst = pubGround.Count > 0 ? pubGround[0].t : float.NaN;
                float recFirst = recGround.Count > 0 ? recGround[0].t : float.NaN;
                if (pubGround.Count > 0 && recGround.Count > 0)
                {
                    row.firstGroundDt = recFirst - pubFirst;
                    row.firstGroundDistance = Flat(recGround[0].point - pubGround[0].point).magnitude;
                    // The spin each brings into its first ground step, and the bounce out of it.
                    if (SampleAt(pub, pubFirst, out var pubIn) && SampleAt(rec, recFirst, out var recIn) && pubIn.w.magnitude > 1f)
                        row.spinRatio = recIn.w.magnitude / pubIn.w.magnitude;
                    if (SampleAt(pub, pubFirst + Time.fixedDeltaTime, out var pubOut) && SampleAt(rec, recFirst + Time.fixedDeltaTime, out var recOut))
                    {
                        row.bounceAngle = Vector3.Angle(Flat(pubOut.v), Flat(recOut.v));
                        row.bounceSpeed = recOut.v.magnitude - pubOut.v.magnitude;
                        row.bounceVy = recOut.v.y - pubOut.v.y;
                    }
                }

                // In the air on both (before either's first ground contact): the catch-up and the
                // free flight should agree at the same time.
                float airEnd = Mathf.Min(float.IsNaN(pubFirst) ? float.MaxValue : pubFirst, float.IsNaN(recFirst) ? float.MaxValue : recFirst);
                float air = 0f;
                int airSamples = 0;
                foreach (var s in rec)
                {
                    if (s.t >= airEnd) break;
                    if (!Interpolate(pub, s.t, out var p)) continue;
                    air = Mathf.Max(air, (s.p - p.p).magnitude);
                    airSamples++;
                }
                if (airSamples > 0) row.airMax = air;

                row.restDistance = Flat(rec.Last().p - pub.Last().p).magnitude;
                row.pathMax = PathDeviation(pub, rec);
                row.restTimeDifference = RestTime(rec) - pubRest;

                Record(title + $": receiver {track.client}", "-",
                    $"catch-up age {row.age:0.000} simulated {row.simulated:0.000} groundStop {row.groundStop} lost {row.lost:0.000} s | " +
                    $"lag {row.tau:0.000} s, left after it mean {row.residualMean:0.00} max {row.residualMax:0.00} m | " +
                    $"same time +0.5/+1/+2 s {row.same05:0.00}/{row.same1:0.00}/{row.same2:0.00} max {row.sameMax:0.00} m | " +
                    $"first ground {row.firstGroundDt:0.000} s later, {row.firstGroundDistance:0.00} m apart, spin in {row.spinRatio:0.00}x, start spin {row.startSpinDrop:0.00}x, " +
                    $"bounce out {row.bounceAngle:0.0}° speed {row.bounceSpeed:+0.00;-0.00} vy {row.bounceVy:+0.00;-0.00} m/s | " +
                    $"ground contacts {Describe(recGround, contactTime)} (batter {row.enterPublisher}, mound {row.moundPublisher}/{row.moundReceiver}), hops {row.hopsPublisher}/{row.hopsReceiver}, spin drops {row.dropsPublisher}/{row.dropsReceiver} | " +
                    $"end {row.restDistance:0.00} m apart, {row.restTimeDifference:+0.00;-0.00} s | path apart max {row.pathMax:0.00} m | air max {row.airMax:0.000} m | gaps {row.gaps}" +
                    (track.rested ? "" : $" ({(track.ended ? track.endReason : "still moving at the cap")})"));
            }
        }

        // Ground contacts (enter) during the client's batted flight, in time order.
        List<GrounderContact> GroundEnters(GrounderTrack track)
        {
            float start = track.samples.Count > 0 ? track.samples[0].t - 0.0001f : float.MaxValue;
            return gContacts.Where(c => c.client == track.client && c.enter && c.layer >= 0 && (gGroundMask & (1 << c.layer)) != 0 && c.t >= start)
                .OrderBy(c => c.t).ToList();
        }

        string Describe(List<GrounderContact> contacts, float contactTime) =>
            contacts.Count + " [" + string.Join(" ", contacts.Take(12).Select(c => $"{c.t - contactTime:0.00}@{c.collider}")) + (contacts.Count > 12 ? " ..." : "") + "]";

        // The vertical velocity turning from falling to rising between two steps.
        static int Hops(List<GrounderSample> samples)
        {
            int hops = 0;
            for (int i = 1; i < samples.Count; i++)
                if (samples[i - 1].v.y < -0.5f && samples[i].v.y > 0.2f) hops++;
            return hops;
        }

        // The spin falling below 0.6 of the previous step (the ground bounce keeps 0.4).
        static int SpinDrops(List<GrounderSample> samples)
        {
            int drops = 0;
            for (int i = 1; i < samples.Count; i++)
                if (samples[i - 1].w.magnitude > 3f && samples[i].w.magnitude < samples[i - 1].w.magnitude * 0.6f) drops++;
            return drops;
        }

        // The first time after which the ball stays slower than the rest speed.
        static float RestTime(List<GrounderSample> samples)
        {
            for (int i = samples.Count - 1; i >= 0; i--)
                if (samples[i].v.magnitude >= GrounderRestSpeed)
                    return i + 1 < samples.Count ? samples[i + 1].t : samples[i].t;
            return samples.Count > 0 ? samples[0].t : float.NaN;
        }

        static bool SampleAt(List<GrounderSample> samples, float t, out GrounderSample sample)
        {
            float half = Time.fixedDeltaTime * 0.5f;
            foreach (var s in samples)
                if (Mathf.Abs(s.t - t) < half) { sample = s; return true; }
            sample = default;
            return false;
        }

        static bool Interpolate(List<GrounderSample> samples, float t, out GrounderSample sample)
        {
            sample = default;
            if (samples.Count == 0 || t < samples[0].t || t > samples[samples.Count - 1].t) return false;
            int lo = 0, hi = samples.Count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (samples[mid].t <= t) lo = mid; else hi = mid;
            }
            var a = samples[lo];
            var b = samples[hi];
            float u = b.t > a.t ? (t - a.t) / (b.t - a.t) : 0f;
            sample = new GrounderSample { t = t, p = Vector3.Lerp(a.p, b.p, u), v = Vector3.Lerp(a.v, b.v, u), w = Vector3.Lerp(a.w, b.w, u) };
            return true;
        }

        // The farthest any receiver sample lies from the batter's path (its polyline): free of the
        // time lag, so a late but faithful copy reads near zero and a different bounce does not.
        static float PathDeviation(List<GrounderSample> pub, List<GrounderSample> rec)
        {
            if (pub.Count < 2 || rec.Count == 0) return float.NaN;
            float worst = 0f;
            foreach (var s in rec)
            {
                float best = float.MaxValue;
                for (int i = 1; i < pub.Count; i++)
                {
                    Vector3 a = pub[i - 1].p, ab = pub[i].p - a;
                    float u = ab.sqrMagnitude > 1e-12f ? Mathf.Clamp01(Vector3.Dot(s.p - a, ab) / ab.sqrMagnitude) : 0f;
                    best = Mathf.Min(best, (s.p - (a + ab * u)).sqrMagnitude);
                }
                worst = Mathf.Max(worst, best);
            }
            return Mathf.Sqrt(worst);
        }

        static float SameTime(List<GrounderSample> pub, List<GrounderSample> rec, float t) =>
            Interpolate(pub, t, out var p) && Interpolate(rec, t, out var r) ? (p.p - r.p).magnitude : float.NaN;

        // Over the receiver's first 2 s of motion: the lag tau (receiver at t where the batter's
        // ball was at t - tau) with the smallest mean distance, and that distance.
        static void FitGrounderLag(List<GrounderSample> pub, List<GrounderSample> rec, out float tau, out float mean, out float max)
        {
            tau = mean = max = float.NaN;
            float best = float.MaxValue;
            float window = rec[0].t + 2f;
            for (float candidate = -0.1f; candidate <= 0.8f; candidate += 0.002f)
            {
                double sum = 0;
                float worst = 0f;
                int n = 0;
                foreach (var s in rec)
                {
                    if (s.t > window) break;
                    if (s.v.magnitude < 0.5f) continue;
                    if (!Interpolate(pub, s.t - candidate, out var p)) continue;
                    float d = (s.p - p.p).magnitude;
                    sum += d;
                    worst = Mathf.Max(worst, d);
                    n++;
                }
                if (n < 15) continue;
                float m = (float)(sum / n);
                if (m < best)
                {
                    best = m;
                    tau = candidate;
                    mean = m;
                    max = worst;
                }
            }
        }

        // ---------------------------------------------------------------- files and the summary

        static string N(float value) => float.IsNaN(value) ? "" : value.ToString("0.#####", CultureInfo.InvariantCulture);
        static string N(double value) => double.IsNaN(value) ? "" : value.ToString("0.#####", CultureInfo.InvariantCulture);
        static string V3(Vector3 v) => $"{N(v.x)},{N(v.y)},{N(v.z)}";

        void WriteGrounderFiles(int number, GrounderVariant variant)
        {
            string stem = Path.Combine(gDirectory, $"hit-{number:00}-{variant.id}");
            var samples = new StringBuilder("client,role,t,px,py,pz,vx,vy,vz,wx,wy,wz\n");
            foreach (var track in gTracks.Values)
                foreach (var s in track.samples)
                    samples.Append($"{track.client},{(track.client == batterId ? "batter" : "receiver")},{N(s.t)},{V3(s.p)},{V3(s.v)},{V3(s.w)}\n");
            File.WriteAllText(stem + "-samples.csv", samples.ToString());
            var contacts = new StringBuilder("client,t,event,collider,layer,px,py,pz,nx,ny,nz,impulse\n");
            foreach (var c in gContacts)
                contacts.Append($"{c.client},{N(c.t)},{(c.enter ? "enter" : "exit")},\"{c.collider}\",{c.layer},{V3(c.point)},{V3(c.normal)},{N(c.impulse)}\n");
            File.WriteAllText(stem + "-contacts.csv", contacts.ToString());
        }

        void RecordGrounderSummary()
        {
            var csv = new StringBuilder("hit,variant,lead,receiver,received,age,simulated,groundStop,lost,tau,residualMean,residualMax," +
                "same05,same1,same2,sameMax,firstGroundDt,firstGroundDistance,spinRatio,startSpinDrop,bounceAngle,bounceSpeed,bounceVy," +
                "enterPublisher,enterReceiver,moundPublisher,moundReceiver,hopsPublisher,hopsReceiver,dropsPublisher,dropsReceiver," +
                "restDistance,restTimeDifference,airMax,pathMax,gaps\n");
            foreach (var r in gRows)
                csv.Append($"{r.number},{r.variant},{N(r.lead)},{r.receiver},{r.received},{N(r.age)},{N(r.simulated)},{r.groundStop},{N(r.lost)}," +
                    $"{N(r.tau)},{N(r.residualMean)},{N(r.residualMax)},{N(r.same05)},{N(r.same1)},{N(r.same2)},{N(r.sameMax)}," +
                    $"{N(r.firstGroundDt)},{N(r.firstGroundDistance)},{N(r.spinRatio)},{N(r.startSpinDrop)},{N(r.bounceAngle)},{N(r.bounceSpeed)},{N(r.bounceVy)}," +
                    $"{r.enterPublisher},{r.enterReceiver},{r.moundPublisher},{r.moundReceiver},{r.hopsPublisher},{r.hopsReceiver},{r.dropsPublisher},{r.dropsReceiver}," +
                    $"{N(r.restDistance)},{N(r.restTimeDifference)},{N(r.airMax)},{N(r.pathMax)},{r.gaps}\n");
            File.WriteAllText(Path.Combine(gDirectory, "summary.csv"), csv.ToString());

            float Mean(IEnumerable<float> values) { var v = values.Where(x => !float.IsNaN(x)).ToArray(); return v.Length > 0 ? v.Average() : float.NaN; }
            float Max(IEnumerable<float> values) { var v = values.Where(x => !float.IsNaN(x)).ToArray(); return v.Length > 0 ? v.Max() : float.NaN; }
            foreach (var group in gRows.GroupBy(r => r.variant))
            {
                var rows = group.Where(r => r.received).ToArray();
                Record($"summary {group.Key}", "-",
                    $"{rows.Length}/{group.Count()} shown | end apart mean {Mean(rows.Select(r => r.restDistance)):0.00} max {Max(rows.Select(r => r.restDistance)):0.00} m | " +
                    $"path apart max mean {Mean(rows.Select(r => r.pathMax)):0.00} max {Max(rows.Select(r => r.pathMax)):0.00} m | " +
                    $"left after the lag mean {Mean(rows.Select(r => r.residualMean)):0.00} max {Max(rows.Select(r => r.residualMax)):0.00} m | " +
                    $"lag - lost mean {Mean(rows.Select(r => r.tau - r.lost)):0.000} s | lost mean {Mean(rows.Select(r => r.lost)):0.000} s | " +
                    $"same time max mean {Mean(rows.Select(r => r.sameMax)):0.00} m | first ground apart mean {Mean(rows.Select(r => r.firstGroundDistance)):0.00} m | " +
                    $"spin in mean {Mean(rows.Select(r => r.spinRatio)):0.00}x, start spin mean {Mean(rows.Select(r => r.startSpinDrop)):0.00}x | " +
                    $"bounce out angle mean {Mean(rows.Select(r => r.bounceAngle)):0.0}° | ground contacts differ {rows.Count(r => r.enterPublisher != r.enterReceiver)}/{rows.Length}, " +
                    $"mound contacts {rows.Sum(r => r.moundPublisher)}/{rows.Sum(r => r.moundReceiver)} | air max {Max(rows.Select(r => r.airMax)):0.000} m");
            }
            Record("files", "-", gDirectory);
        }
    }
}
