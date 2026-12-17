using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using ClientSimNet;
using NUnit.Framework;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // D2: a received throw held back before its receiver's glove (fielding-system.md, "A throw held
    // back before its receiver"). Measurement only: two remote fielders throw to each other at
    // several distances under a fixed 300 ms latency, with the receiver's throwReactionLeadSeconds at
    // its default (0.3) and at 0 (off, the former catch-up), and every throw records, on the
    // receiver's client, where the flight first appeared (the BallNetwork[diag] "apply kind=4" line:
    // age, simulated, heldBack, position) and how far that was from its glove, and the catch: when
    // the receiver's client caught it and the server time its Possession was stamped with, against
    // the thrower's release. Nothing in the runtime is changed.
    public partial class BallparkTests
    {
        static readonly float[] ThrowLeadDistances = { 5f, 8f, 12f, 20f };
        static readonly float[] ThrowLeadSettings = { 0.3f, 0f };
        const int ThrowKind = 4, PossessionKind = 5;

        [Category("Diagnostics"), ScenarioSeconds(1200)] public IEnumerator D2_ThrowReactionLead_L300() => ThrowReactionLead(300f);

        // The receiver's apply lines of Throw snapshots, as logged.
        readonly List<string> tlApplies = new List<string>();
        int tlReceiver;

        void OnThrowLeadLog(string message, string stack, LogType type)
        {
            if (message == null || !message.StartsWith("BallNetwork[diag]") || !message.Contains(" apply kind=" + ThrowKind)) return;
            if (!message.Contains(" local=" + tlReceiver + " ")) return;
            tlApplies.Add(message);
        }

        IEnumerator ThrowReactionLead(float latencyMs)
        {
            using (pose = new ScenarioPose())
            {
                condition = Net.Latency;
                NetSimApi.SetNetwork(latencyMs, 0f, 0);
                Record("network", "L" + latencyMs, $"{latencyMs}±0 ms");
                yield return Join("VVBC Remote");
                if (!aiFielders) yield return AiFieldersOff(condition);
                yield return AddPuppet("VVBC Receiver");
                yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning, Settle(condition));
                ReadField();
                int a = RemoteId, b = extraPuppets[0].Player.playerId;
                Record("roles", "-", $"fielders {a} and {b} throw to each other; the master only watches");
                foreach (var id in Clients) MainBall(id).SetProgramVariable("networkDiagnostics", true);

                // Open outfield grass, away from the bases and the mound.
                var spot = home + CenterField * 45f;
                var across = Flat(first - third).normalized;
                MovePlayer(a, spot, spot + across);
                MovePlayer(b, spot + across * 8f, spot);
                yield return EquipGlove(a);
                yield return EquipGlove(b);
                OwnThrowAims();
                Hands(a, spot + Vector3.up * 1.2f);
                Hands(b, spot + across * 8f + Vector3.up * 1.2f);

                Application.logMessageReceived += OnThrowLeadLog;
                try
                {
                    int number = 0, from = a, to = b;
                    foreach (float lead in ThrowLeadSettings)
                        foreach (float distance in ThrowLeadDistances)
                            for (int leg = 0; leg < 2; leg++)
                            {
                                yield return LeadThrow(++number, from, to, spot, across, distance, lead);
                                int swap = from; from = to; to = swap;
                            }
                }
                finally
                {
                    Application.logMessageReceived -= OnThrowLeadLog;
                }
                Pass();
            }
        }

        // One throw from 'from' at the spot to 'to', who steps onto the throw's path 'distance' metres
        // from the release (flat) and holds the glove there before the snapshot reaches its client.
        IEnumerator LeadThrow(int number, int from, int to, Vector3 spot, Vector3 across, float distance, float lead)
        {
            // The thrower throws from where it caught the last throw, toward the other player: a
            // teleport just before the release reads as the player's own movement to ThrowAim.
            var start = PositionOf(from);
            var toward = Flat(PositionOf(to) - start);
            var direction = toward.sqrMagnitude > 0.25f ? toward.normalized : across;
            yield return TakeInHand(from, $"throw {number}: player {from} takes the ball in the throwing hand");
            MainBall(to).SetProgramVariable("throwReactionLeadSeconds", lead);
            tlReceiver = to;
            tlApplies.Clear();

            var throwBall = MainBall(from);
            pose.Set(Player(from), HumanBodyBones.Head, start + Vector3.up * 1.6f, Quaternion.LookRotation(direction));
            var back = start + Vector3.up * 1.6f - direction * 0.6f;
            Hands(from, back);
            // The thrower's own copy of the held ball follows its hand only when carried (CarryHeldBall).
            double waitUntil = UnityEditor.EditorApplication.timeSinceStartup + 0.3;
            while (UnityEditor.EditorApplication.timeSinceStartup < waitUntil)
            {
                CarryHeldBall();
                Tick();
                yield return null;
            }
            float swingStart = Time.time;
            while (Time.time - swingStart < 0.15f)
            {
                Hands(from, back + direction * (ThrowArmSpeed * (Time.time - swingStart)));
                CarryHeldBall();
                Tick();
                yield return null;
            }
            Release(from);
            RecordRelease(number, from, direction);
            // The release as decided (the body may still be kinematic in the hand until the next
            // fixed step reasserts it, see ReassertRelease).
            Vector3 p0 = (Vector3)throwBall.GetProgramVariable("_releasePosition"),
                v0 = (Vector3)throwBall.GetProgramVariable("_releaseVelocity"), flatV = Flat(v0);
            double release = (int)throwBall.GetProgramVariable("_acceptedKind") == ThrowKind
                ? (double)throwBall.GetProgramVariable("_acceptedServerTime") : Networking.GetServerTimeInSeconds();
            float t = flatV.sqrMagnitude > 0.01f ? distance / flatV.magnitude : 0f;
            var meet = p0 + v0 * t + 0.5f * Physics.gravity * t * t;
            MovePlayer(to, new Vector3(meet.x, start.y, meet.z) + flatV.normalized * 0.4f, p0);
            Hands(to, meet);

            var receiverBall = MainBall(to);
            var glove = In(PlayerProgram(Player(to), "GloveBehaviour"), to);
            double caught = 0;
            yield return Await($"throw {number}: player {to} catches the throw", () =>
            {
                if (caught == 0 && HoldsOnOwnClient(to)) caught = Networking.GetServerTimeInSeconds();
                return caught > 0 && (int)receiverBall.GetProgramVariable("_acceptedKind") == PossessionKind &&
                    Equals(receiverBall.GetProgramVariable("_acceptedHolderId"), to);
            }, () => $"receiver ball {receiverBall.transform.position}, glove {(Vector3)glove.GetProgramVariable("catchCenter")}, applies {tlApplies.Count}", 10);
            double stamp = (double)receiverBall.GetProgramVariable("_acceptedServerTime");

            string apply = tlApplies.Count > 0 ? tlApplies[0] : "";
            string Field(string name) { var m = Regex.Match(apply, " " + name + "=(\\S+)"); return m.Success ? m.Groups[1].Value : "?"; }
            var positionMatch = Regex.Match(apply, "position=\\(([^)]*)\\)");
            string shownAt = "?";
            if (positionMatch.Success)
            {
                var parts = positionMatch.Groups[1].Value.Split(',');
                var shown = new Vector3(float.Parse(parts[0], CultureInfo.InvariantCulture), float.Parse(parts[1], CultureInfo.InvariantCulture), float.Parse(parts[2], CultureInfo.InvariantCulture));
                shownAt = $"{Vector3.Distance(shown, meet):0.00} m";
            }
            Record($"throw {number}: lead {lead:0.0} s, {distance:0} m, {v0.magnitude:0.0} m/s ({distance / Mathf.Max(0.1f, flatV.magnitude):0.00} s flight)",
                "-",
                $"applied age {Field("age")} simulated {Field("simulated")} heldBack {Field("heldBack")}, first shown {shownAt} from the glove; " +
                $"caught {caught - release:0.000} s after the release on the receiver's client, stamped {stamp - release:0.000} s after it " +
                $"(receiver's catch minus stamp {caught - stamp:0.000} s); applies {tlApplies.Count}");
            Hands(to, PositionOf(to) + Vector3.up * 1.2f);
            yield return AwaitSeconds(0.5);
        }
    }
}
