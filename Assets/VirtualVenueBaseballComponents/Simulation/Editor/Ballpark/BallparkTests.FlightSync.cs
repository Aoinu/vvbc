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

        enum Delivery { BeforePhysics, BeforePhysicsPitchStopped, InUpdate }

        // 90 Hz, a headset's rate: the physics step of the clients that saw issue #125 was 1/144 to 1/72 s.
        const float FlightSyncStep = 1f / 90f;
        const float FlightSyncTolerance = 0.03f;
        // The ball's centre passes this far below the fence's top edge on the batter's client.
        const float FenceMargin = 0.08f;
        const int DeliverySteps = 4;

        class FlightCourse
        {
            public readonly List<Vector3> positions = new List<Vector3>();
            public readonly List<Vector3> velocities = new List<Vector3>();
        }

        IEnumerator FlightSync()
        {
            condition = Net.Agreement;
            yield return Connect(condition);
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning, Settle(condition));
            batterId = RemoteId;
            otherId = LocalId;
            ReadField();
            MovePlayer(otherId, FielderBench, home);
            yield return EnterBox(batterId);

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

        IEnumerator FlightSyncPlay(int number, Delivery delivery, string label, Func<Vector3, Vector3> batted, float backspin,
            float fence, List<string> findings)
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
            FixedStepHook.Add(() =>
            {
                if (contact)
                {
                    steps++;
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
