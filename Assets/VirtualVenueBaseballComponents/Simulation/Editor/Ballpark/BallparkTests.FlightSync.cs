using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ClientSimNet;
using NUnit.Framework;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // F2, issue #125: a batted ball flies the same course on the batter's client and on the others.
    //
    // On a device VRChat hands a client the Hit after the Ball's FixedUpdate and before the physics
    // of that step (seen in every logged reception), while ClientSim Net delivers in Update. Each
    // play therefore holds the network back at the contact and delivers the Hit at a chosen point of
    // a later fixed step. The remote player bats and the master receives: the master's world is
    // stepped by Unity's own physics, after the hook, while ClientSim Net steps the remote worlds
    // in its FixedUpdate.
    public partial class BallparkTests
    {
        [Category("FlightSync"), ScenarioSeconds(600)] public IEnumerator F2_S1_FlyBall_SameCourseOnEveryClient() => FlightSync();
        [Category("FlightSync"), ScenarioSeconds(300)] public IEnumerator F2_S2_FlyBall_SameCourseAtEveryRate() => FlightRates();
        [Category("FlightSync"), ScenarioSeconds(600)] public IEnumerator F2_S3_FenceTop_TheBatterDecides() => BatterDecides();
        [Category("FlightSync"), ScenarioSeconds(300)] public IEnumerator F2_S4_HitDown_BouncesOnEveryClient() => HitDown();

        enum Delivery { BeforePhysics, BeforePhysicsPitchStopped, InUpdate }

        // 90 Hz, a headset's rate: the physics step of the clients that saw issue #125 was 1/144 to 1/72 s.
        const float FlightSyncStep = 1f / 90f;
        const float FlightSyncTolerance = 0.03f;
        // The ball's centre passes this far below the fence's top edge on the batter's client.
        const float FenceMargin = 0.08f;
        const int DeliverySteps = 4;

        // F2_S3: the change of the receiver's speed upwards that puts its ball on the other side of the fence's top.
        const float FlightNudge = 0.6f;
        const int JudgeOutOfPlayAward = 21; // PlayRules

        class FlightCourse
        {
            public readonly List<Vector3> positions = new List<Vector3>();
            public readonly List<Vector3> velocities = new List<Vector3>();
        }

        IEnumerator FlightSync()
        {
            yield return FlightSyncStart();
            float step = Time.fixedDeltaTime;
            Time.fixedDeltaTime = FlightSyncStep;
            var findings = new List<string>();
            try
            {
                var (distance, top) = FenceAhead(CenterField);
                Record("centre fence", "-", $"{distance:0.00} m from home, top at {top:0.00} m; fixed step {step:0.0000} -> {Time.fixedDeltaTime:0.0000} s");
                int number = 0;
                foreach (Delivery delivery in Enum.GetValues(typeof(Delivery)))
                {
                    yield return FlightSyncPlay(++number, delivery, "fly", (from) => Launch(CenterField, 40f, 30f), 200f, distance, findings);
                    yield return FlightSyncPlay(++number, delivery, "fence top", (from) => FenceShot(from, distance, top), 0f, distance, findings);
                }
            }
            finally
            {
                Time.fixedDeltaTime = step;
                NetSimApi.SetNetwork(0);
            }
            Assert.That(findings.Count == 0, "the receiver's ball leaves the batter's course:\n" + string.Join("\n", findings));
            Pass();
        }

        IEnumerator FlightSyncStart()
        {
            condition = Net.Agreement;
            yield return Connect(condition);
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning, Settle(condition));
            batterId = RemoteId;
            otherId = LocalId;
            ReadField();
            MovePlayer(otherId, FielderBench, home);
            yield return EnterBox(batterId);
        }

        // The same launch with the fixed steps of 72, 90 and 144 Hz displays, on one client.
        IEnumerator FlightRates()
        {
            yield return FlightSyncStart();
            float step = Time.fixedDeltaTime;
            var heights = new List<float>();
            var (distance, top) = FenceAhead(CenterField);
            float limit = distance - 1f;
            try
            {
                foreach (float rate in new[] { 72f, 90f, 144f })
                {
                    Time.fixedDeltaTime = 1f / rate;
                    yield return AwaitSeconds(0.2f);
                    var ball = MainBall(otherId);
                    var body = ball.GetComponent<Rigidbody>();
                    var course = new FlightCourse();
                    Vector3 from = home + Vector3.up + CenterField;
                    bool launched = false, done = false;
                    FixedStepHook.Add(() =>
                    {
                        if (!launched)
                        {
                            Call(ball, "ApplyRemoteHit", from, Launch(CenterField, 50f, 32f), -Vector3.Cross(Vector3.up, CenterField).normalized * 150f);
                            launched = true;
                            return false;
                        }
                        course.positions.Add(body.position);
                        course.velocities.Add(body.velocity);
                        return done = FromHome(body.position) > limit || course.positions.Count > 1500;
                    });
                    yield return Await($"{rate} Hz: flown", () => done, null, 30);
                    float height = HeightAt(course, limit);
                    heights.Add(height);
                    Record($"height {limit:0.0} m out at {rate} Hz", "the same at every rate", $"{height:0.000} m, {course.positions.Count} steps");
                }
            }
            finally { Time.fixedDeltaTime = step; }
            float spread = heights.Max() - heights.Min();
            result.steps.Add("heights " + string.Join(" / ", heights.Select(h => h.ToString("0.000"))) + $" m, spread {spread:0.000} m");
            Save();
            Assert.That(spread <= FlightSyncTolerance, "the course depends on the fixed step: " + string.Join(" / ", heights));
            Pass();
        }

        // The receiver (the MatchManager Owner) is made to see the ball on the other side of the
        // fence's top than the batter: its ball and the ruling follow the batter's.
        IEnumerator BatterDecides()
        {
            yield return FlightSyncStart();
            float step = Time.fixedDeltaTime;
            Time.fixedDeltaTime = FlightSyncStep;
            var findings = new List<string>();
            try
            {
                var (distance, top) = FenceAhead(CenterField);
                yield return FlightSyncPlay(1, Delivery.BeforePhysics, "off the fence", from => FenceShot(from, distance, top - 0.5f), 0f, distance, findings, FlightNudge * 1.3f);
                // The step on top of the fence, 0.25 m deep: two contacts at once.
                yield return FlightSyncPlay(2, Delivery.BeforePhysics, "off the fence's top step", from => FenceShot(from, distance, top), 0f, distance, findings, FlightNudge);
                yield return FlightSyncPlay(3, Delivery.BeforePhysics, "over the fence", from => FenceShot(from, distance, top + 0.6f), 0f, distance, findings, -FlightNudge);
            }
            finally
            {
                Time.fixedDeltaTime = step;
                NetSimApi.SetNetwork(0);
            }
            Assert.That(findings.Count == 0, "the batter does not decide:\n" + string.Join("\n", findings));
            Pass();
        }

        // Issue #160: a ball that reaches the ground before its contact is known, off a pitch that had
        // touched the ground already.
        IEnumerator HitDown()
        {
            yield return FlightSyncStart();
            float step = Time.fixedDeltaTime;
            Time.fixedDeltaTime = FlightSyncStep;
            var findings = new List<string>();
            try
            {
                yield return FlightSyncPlay(1, Delivery.BeforePhysics, "down", from => Launch(CenterField, 45f, -60f), 0f, 0f, findings, down: true);
                yield return FlightSyncPlay(2, Delivery.BeforePhysics, "steeply down", from => Launch(CenterField, 40f, -80f), 0f, 0f, findings, down: true);
            }
            finally
            {
                Time.fixedDeltaTime = step;
                NetSimApi.SetNetwork(0);
            }
            Assert.That(findings.Count == 0, "the ball hit down does not bounce as it should:\n" + string.Join("\n", findings));
            Pass();
        }

        // nudge: added to the receiver's speed upwards shortly after its flight started (F2_S3), 0 = the plain comparison.
        IEnumerator FlightSyncPlay(int number, Delivery delivery, string label, Func<Vector3, Vector3> batted, float backspin,
            float fence, List<string> findings, float nudge = 0f, bool down = false)
        {
            string title = $"hit {number} {label}, {delivery}";
            UdonBehaviour batterBall = MainBall(batterId), receiverBall = MainBall(otherId);
            Rigidbody batterBody = batterBall.GetComponent<Rigidbody>(), receiverBody = receiverBall.GetComponent<Rigidbody>();
            var crossing = MainCrossing(batterId);
            HandPitch(number, false, 18.44f, 40f);
            yield return Await(title + ": the pitch flies on the batter's client", () => (bool)crossing.GetProgramVariable("tracking"));

            const float lead = 0.035f;
            bool contact = false, accepted = false, delivered = false, received = false;
            int steps = 0;
            Vector3 at = Vector3.zero;
            FlightCourse publisher = new FlightCourse(), receiver = new FlightCourse();
            var rulings = new List<int>();
            var engine = Engine(otherId);
            int ruled = nudge != 0f ? (int)Call(engine, "GetRulingCount") : 0;
            FixedStepHook.Add(() =>
            {
                if (contact)
                {
                    steps++;
                    if (nudge != 0f && received && receiver.positions.Count == 3) receiverBody.velocity += Vector3.up * nudge;
                    if (nudge != 0f && (int)Call(engine, "GetRulingCount") != ruled)
                    {
                        ruled = (int)Call(engine, "GetRulingCount");
                        rulings.Add((int)Call(engine, "GetLastRulingCode"));
                    }
                    publisher.positions.Add(batterBody.position);
                    publisher.velocities.Add(batterBody.velocity);
                    if (received)
                    {
                        receiver.positions.Add(receiverBody.position);
                        receiver.velocities.Add(receiverBody.velocity);
                    }
                    return steps >= 6f / FlightSyncStep;
                }
                if (!ReachedContactPoint(lead)) return false;
                var forward = (Vector3)crossing.GetProgramVariable("_forward");
                float speed = Mathf.Max(1f, -Vector3.Dot(batterBody.velocity, forward));
                int sequence = (int)batterBall.GetProgramVariable("flightSequence");
                var (time, position, velocity, spin) = HistoryAt(batterBall, crossing, speed * lead);
                at = position;
                // Held back until the chosen point; what is sent after it waits for these messages (Reliable order).
                NetSimApi.SetNetwork(2000);
                if (down) batterBall.SetProgramVariable("_flightGrounded", true);
                accepted = (bool)Call(batterBall, "ApplyContactResult", sequence, time, position, velocity, spin, batted(position),
                    -Vector3.Cross(Vector3.up, CenterField).normalized * backspin, batterId, 0.8f, false);
                contact = true;
                return false;
            });
            void Deliver()
            {
                NetSim.Instance.Transport.Tick(double.MaxValue);
                NetSimApi.SetNetwork(0);
                delivered = true;
                received = (bool)Call(receiverBall, "BattedFlight");
            }
            if (delivery != Delivery.InUpdate)
                FixedStepHook.AddBeforePhysics(() =>
                {
                    if (!contact || steps < DeliverySteps) return false;
                    // A pitch that ended in a glove before the Hit arrived left no force behind.
                    if (delivery == Delivery.BeforePhysicsPitchStopped) receiverBody.isKinematic = true;
                    Deliver();
                    return true;
                });
            yield return Await(title + ": contact", () => contact);
            Assert.That(accepted, title + ": the contact was rejected");
            if (delivery == Delivery.InUpdate)
            {
                yield return Await(title + ": steps before the delivery", () => steps >= DeliverySteps);
                Deliver();
            }
            yield return Await(title + ": delivered", () => delivered);
            Assert.That(received, title + ": the receiver did not start the batted flight at the delivery");
            yield return Await(title + ": flown", () => steps >= 6f / FlightSyncStep, null, 30);

            if (down)
            {
                BouncedAlike(title, batterBall, receiverBall, publisher, receiver, at, findings);
                yield return AwaitSeconds(1);
                yield break;
            }
            if (nudge != 0f)
            {
                BatterDecided(title, publisher, receiver, fence, nudge, rulings, findings);
                yield return AwaitSeconds(1);
                yield break;
            }
            float worst = CourseGap(publisher, receiver, at, fence - 1f, out Vector3 where);
            bool overPublisher = Cleared(publisher, fence), overReceiver = Cleared(receiver, fence);
            string measured = $"course apart by up to {worst:0.000} m at {where.ToString("F2")}, " +
                (label == "fence top" ? $"height at the fence {HeightAt(publisher, fence):0.000} / {HeightAt(receiver, fence):0.000} m, " : "") +
                $"cleared {overPublisher} / {overReceiver} (batter / receiver), " +
                $"receiver's first velocities {string.Join(" ", receiver.velocities.Take(2).Select(v => v.ToString("F3")))}";
            result.steps.Add(title + ": " + measured);
            Record(title, $"within {FlightSyncTolerance} m, the same side of the fence", measured);
            Save();
            if (!(worst <= FlightSyncTolerance) || overPublisher != overReceiver) findings.Add(title + ": " + measured);
            if (label == "fence top") Assert.That(!overPublisher, title + ": aimed at the fence, the batter's ball cleared it");
            yield return AwaitSeconds(1);
        }

        void BouncedAlike(string title, UdonBehaviour batterBall, UdonBehaviour receiverBall, FlightCourse publisher, FlightCourse receiver,
            Vector3 at, List<string> findings)
        {
            (bool made, int kind, Vector3 position) Contact(UdonBehaviour ball) => (
                (int)ball.GetProgramVariable("_ownContactFlight") == (int)ball.GetProgramVariable("flightSequence"),
                (int)ball.GetProgramVariable("_ownContactKind"), (Vector3)ball.GetProgramVariable("_ownContactPosition"));
            var batter = Contact(batterBall);
            var other = Contact(receiverBall);
            float lowest = Mathf.Min(publisher.positions.Min(p => p.y), receiver.positions.Min(p => p.y)) - home.y;
            float apart = (batter.position - other.position).magnitude;
            string measured = $"hit at {at.ToString("F2")}, first contacts {batter.kind} at {batter.position.ToString("F2")} / {other.kind} at " +
                $"{other.position.ToString("F2")} (batter / receiver), {apart:0.00} m apart, lowest {lowest:0.000} m";
            result.steps.Add(title + ": " + measured);
            Record(title, "never under the ground, the same first bounce near home", measured);
            Save();
            const int ground = 1; // BallBehaviour.FactGround
            if (!batter.made || !other.made || batter.kind != ground || other.kind != ground || lowest < -0.05f || apart > 0.7f ||
                Flat(batter.position - at).magnitude > 2f) findings.Add(title + ": " + measured);
        }

        void BatterDecided(string title, FlightCourse publisher, FlightCourse receiver, float fence, float nudge, List<int> rulings, List<string> findings)
        {
            bool over = Cleared(publisher, fence);
            // At the end; behind the fence the seats scatter them.
            float apart = Flat(publisher.positions.Last() - receiver.positions.Last()).magnitude;
            // What the batter's own engine saw: a ball that touches the fence's top step has entered
            // the home run zone already.
            bool left = (int)Call(Engine(batterId), "GetExitKind") != 0;
            bool homeRun = rulings.Contains(JudgeOutOfPlayAward);
            string measured = $"batter's ball {(over ? "over" : "off")} the fence, receiver's at {HeightAt(receiver, fence):0.000} m there " +
                $"(batter's {HeightAt(publisher, fence):0.000} m), {apart:0.00} m apart at the end, left the field {left}, rulings [{string.Join(",", rulings)}]";
            int turn = publisher.positions.FindIndex(p => FromHome(p) > fence - 0.4f);
            int offset = publisher.positions.Count - receiver.positions.Count;
            measured += "; after the fence " + string.Join(" ", new[] { -2, 0, 1, 2, 3, 5, 8, 10, 12, 15, 20, 30, 50, 80, 100, 120, 150 }.Where(k => turn + k < publisher.positions.Count)
                .Select(k => $"[{k}] {publisher.positions[turn + k].ToString("F2")} {receiver.positions[turn + k - offset].ToString("F2")}"));
            result.steps.Add(title + ": " + measured);
            Record(title, "the receiver's ball and the ruling follow the batter's", measured);
            Save();
            Assert.That(over == nudge < 0f, title + ": the batter's ball did not do what the case needs: " + measured);
            bool follows = over ? receiver.positions.Max(FromHome) > fence + 0.5f : apart < 1f;
            if (!follows || homeRun != left || over && !left) findings.Add(title + ": " + measured);
        }

        float FromHome(Vector3 p) => Vector3.Dot(Flat(p - home), CenterField);

        // The largest distance of a receiver's sample from the batter's course, up to the first
        // contact with the ground or the fence.
        float CourseGap(FlightCourse publisher, FlightCourse receiver, Vector3 from, float limit, out Vector3 where)
        {
            float worst = receiver.positions.Count < 10 ? float.PositiveInfinity : 0f;
            where = Vector3.zero;
            foreach (var p in receiver.positions)
            {
                if (FromHome(p) > limit || p.y < home.y + 0.5f) break;
                float best = float.PositiveInfinity;
                for (int i = 1; i < publisher.positions.Count; i++)
                {
                    Vector3 a = publisher.positions[i - 1], ab = publisher.positions[i] - a;
                    float u = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                    best = Mathf.Min(best, (a + ab * u - p).magnitude);
                }
                if (best <= worst) continue;
                worst = best;
                where = p;
            }
            return worst;
        }

        bool Cleared(FlightCourse course, float fence) => course.positions.Any(p => FromHome(p) > fence + 0.5f);

        // The height above home where the course reaches the fence, or NaN when it falls short.
        float HeightAt(FlightCourse course, float fence)
        {
            float reach = fence - 0.05f;
            for (int i = 1; i < course.positions.Count; i++)
            {
                float a = FromHome(course.positions[i - 1]), b = FromHome(course.positions[i]);
                if (a < reach && b >= reach) return Mathf.Lerp(course.positions[i - 1].y, course.positions[i].y, (reach - a) / (b - a)) - home.y;
                // The step that met the fence: carried on from the sample before it.
                if (a > reach - 1f && b < a) return course.positions[i - 1].y + course.velocities[i - 1].y * (reach - a) / FromHome(home + course.velocities[i - 1]) - home.y;
            }
            return float.NaN;
        }

        // The outfield fence straight ahead: its distance from home and the height of its top above home.
        (float distance, float top) FenceAhead(Vector3 direction)
        {
            float Hit(float height) => Physics.Raycast(home + direction * 80f + Vector3.up * height, direction, out var hit, 100f, ~0, QueryTriggerInteraction.Ignore)
                ? 80f + hit.distance : float.PositiveInfinity;
            float distance = Hit(1f), top = 1f;
            Assert.That(distance < 160f, "no fence ahead in centre field");
            while (top < 15f && Hit(top) < distance + 0.3f) top += 0.01f;
            return (distance, top);
        }

        // Straight at the fence, on the Ball's own flight (gravity, its drag, fixed steps), FenceMargin below its top.
        Vector3 FenceShot(Vector3 from, float distance, float top)
        {
            float drag = (float)MainBall(batterId).GetProgramVariable("dragCoefficient");
            float reach = distance - 0.037f, target = home.y + top - FenceMargin;
            float Height(float degrees)
            {
                Vector3 p = from, v = Launch(CenterField, PoleShotSpeed, degrees);
                for (int i = 0; i < 2000; i++)
                {
                    v += (Physics.gravity - drag * v.magnitude * v) * FlightSyncStep;
                    var next = p + v * FlightSyncStep;
                    if (FromHome(next) >= reach) return Mathf.Lerp(p.y, next.y, (reach - FromHome(p)) / (FromHome(next) - FromHome(p)));
                    p = next;
                }
                return float.NegativeInfinity;
            }
            float low = 5f, high = 40f;
            for (int i = 0; i < 30; i++)
            {
                float mid = (low + high) * 0.5f;
                if (Height(mid) < target) low = mid; else high = mid;
            }
            return Launch(CenterField, PoleShotSpeed, (low + high) * 0.5f);
        }
    }
}
