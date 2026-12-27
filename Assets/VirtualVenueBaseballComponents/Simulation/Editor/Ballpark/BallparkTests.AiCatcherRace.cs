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
    // F7: the AI catcher against a remote batter's hit (device log 2026-12-14, practice mode):
    // the master, the AI director's host, catches the pitch with its AI catcher before the
    // remote batter's Hit reaches it; the ball yields to the hit, and moments later the AI
    // catcher catches it again where the pitch would have crossed its catch plane, and the
    // practice umpire calls a foul tip instead of FAIR.
    //
    // The race is made on purpose: once the master shows the pitch, every message from the
    // remote batter to the master takes HitDelays[i] (no other delay), so the master's AI catcher
    // always catches the pitch before the hit arrives there (delaying the batter's messages from
    // the start would delay its pitch as much when the batter owns the machine and publishes the
    // pitch). On the device the master owned the machine (MasterMachine); BatterMachine has the
    // batter publish the pitch. The batter hits each pitch on the ground to short.
    //
    // The frame order is made too: the batter's Hit event is not run by ClientSim Net (inside
    // its own Update) but by the case at the end of an editor frame, after the AI actors'
    // Update put the held ball in the catcher's glove that frame. On the device every re-catch
    // started there: about 30 ms after the hit was applied near the plate, the catch was 1.3 to
    // 1.6 m behind it, by the glove, a little along the batted direction (the AI actor writes
    // the held ball's transform every Update, and a transform written in a frame is applied to
    // the Rigidbody at the next physics step, over the hit's body.position).
    //
    // Expected for every pitch: once the master showed the batted flight, its AI catcher never
    // holds the ball again; every client's first call is FAIR and none is FOUL or STRIKE; no
    // client raises an engine note. The master catching the pitch before the hit is recorded as
    // the precondition: without it the case did not make the race.
    public partial class BallparkTests
    {
        // The device's hits reached the master 64-87 ms after the contact. 60 ms is not here: at
        // the editor's 0.02 s fixed step the hit then reached the master before its AI catch,
        // so no race was made (2026-12-15).
        static readonly double[] HitDelays = { 0.1, 0.15, 0.3 };

        // MasterMachine is the device's case: the master owns the machine and publishes the pitch.
        [Category("AiFielders"), ScenarioSeconds(600)] public IEnumerator F7_S1_AiCatcher_RemoteHitAfterCatch_MasterMachine() => AiCatcherRemoteHit(Owner.Other);
        [Category("AiFielders"), ScenarioSeconds(600)] public IEnumerator F7_S1_AiCatcher_RemoteHitAfterCatch_BatterMachine() => AiCatcherRemoteHit(Owner.Batter);

        // The delay of the remote batter's messages to the master while a pitch is observed.
        double aiRaceDelay;
        // Fixed at setup: Networking.LocalPlayer is the executing client's player while a remote
        // client's Udon sends (the batter's Hit event), so LocalId cannot be read in the hook.
        int aiRaceMaster, aiRaceBatter;
        // The batter's Hit event, held from the transport and run by the case itself at the end of
        // an editor frame (after every Udon Update of that frame), HitDelays[i] after it was sent.
        // ClientSim Net runs a delivered event inside its own Update, before the AI actors' Update;
        // on the device the event was handled after the actor had already put the held ball in
        // its glove that frame (an assumption the device log supports: the re-catches start from
        // the glove, see the class comment).
        System.Action aiRaceHeldHit;
        double aiRaceHeldHitAt;
        // The messages the delay held back during the pitch, for the record.
        readonly List<string> aiRaceDelayed = new List<string>();

        void DelayRemoteToMaster(NetMessage m, string status)
        {
            if (status != "sent" || aiRaceDelay <= 0) return;
            if (m.from != aiRaceBatter || m.to != aiRaceMaster) return;
            m.deliverAt = System.Math.Max(m.deliverAt, m.sentAt + aiRaceDelay);
            if (m.kind == "Event" && m.desc != null && m.desc.Contains("SharedRig/Ball.HitEvent") && m.deliver != null && aiRaceHeldHit == null)
            {
                aiRaceHeldHit = m.deliver;
                aiRaceHeldHitAt = Networking.GetServerTimeInSeconds() + aiRaceDelay;
                m.deliver = null;
            }
            if (m.kind == "Pose") return;
            if (aiRaceDelayed.Count >= 16) aiRaceDelayed.RemoveAt(0);
            aiRaceDelayed.Add($"{m.from}->{m.to} {m.kind} {m.sentAt:0.000}->{m.deliverAt:0.000} {(m.desc ?? "").Substring(0, System.Math.Min(80, (m.desc ?? "").Length))} @{Networking.GetServerTimeInSeconds():0.000}");
        }

        IEnumerator AiCatcherRemoteHit(Owner owner)
        {
            aiFielders = true;
            condition = Net.Agreement;
            double settle = Settle(condition);
            yield return Connect(condition);
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning && v.ballHolder == 0, settle);
            ReadField();
            aiDirector = SceneProgram("AiDirectorBehaviour");
            Assert.That((bool)Call(AiDirector(LocalId), "IsHost") && !(bool)Call(AiDirector(RemoteId), "IsHost"), "the master is the director's only host");
            yield return Await("every client has the plan of eight fielders", () =>
                Clients.All(id => Enumerable.Range(0, AiRows).All(r => (int)Call(AiDirector(id), "GetRow", r) != 0)) &&
                Clients.Select(AiPlan).Distinct().Count() == 1,
                () => string.Join(" | ", Clients.Select(id => id + ": " + AiPlan(id))), settle);
            var stations = (Transform[])aiDirector.GetProgramVariable("stations");
            var reviews = Clients.ToDictionary(id => id, id => (int)Call(UmpireEngine(id), "GetNoteTotal"));

            batterId = aiRaceBatter = RemoteId;
            otherId = aiRaceMaster = LocalId;
            ownerId = owner == Owner.Batter ? batterId : otherId;
            Record("roles", "-", $"batter {batterId}, machine owner {ownerId}, AI director host {LocalId}");
            MovePlayer(LocalId, FielderBench, home);
            displays = CountDisplays();
            yield return OpenBattingPitcherPage(ownerId);
            yield return SetToggle(PitcherDisplay, true, ownerId);
            yield return Agree("DISPLAY ON: machine shown", v => v.machineShown && !v.knockShown && !v.pitcherRunning, settle);
            StartObserving();

            var findings = new List<string>();
            NetSim.Instance.Transport.Logged += DelayRemoteToMaster;
            try
            {
                for (int i = 0; i < HitDelays.Length; i++)
                {
                    int number = i + 1;
                    yield return Await("the ball is free and the fielders are back", () => Clients.All(id => View(id).ballHolder == 0 &&
                        Enumerable.Range(0, AiRows).All(r => AiRowKind((int)Call(AiDirector(id), "GetRow", r)) == 1)),
                        () => string.Join(" | ", Clients.Select(id => id + ": holder " + View(id).ballHolder + ", " + AiPlan(id))), settle + 30);
                    yield return EnterBox(batterId);
                    var heardBefore = Clients.ToDictionary(id => id, id => heard[id].Count);

                    // The master's ball on every fixed step: holder changes and the batted flight.
                    var masterBall = MainBall(LocalId);
                    var events = new List<string>();
                    // The hold the master itself shows. ConfirmedHolderId alone is 0 from the moment the
                    // ball's ownership goes to the batter, while the AI catcher still holds the ball (issue #94).
                    int MasterHolder() => (int)Call(masterBall, (int)Call(masterBall, "LocalHoldState") != 0 ? "LocalHolderId" : "ConfirmedHolderId");
                    string OwnHold() => $"own hold {Call(masterBall, "LocalHoldState")} by {Call(masterBall, "LocalHolderId")}, confirmed {Call(masterBall, "ConfirmedHolderId")}";
                    int lastHolder = MasterHolder(), lastOwner = Networking.GetOwner(masterBall.gameObject).playerId;
                    bool hitShown = false, caughtBeforeHit = false, recaught = false;
                    double hitAt = 0;
                    bool observing = true;
                    int startFlight = (int)masterBall.GetProgramVariable("flightSequence");
                    double delay = HitDelays[i];
                    aiRaceDelayed.Clear();
                    aiRaceHeldHit = null;
                    var verdicts0 = new List<string>();
                    void Observe()
                    {
                        double now = Networking.GetServerTimeInSeconds();
                        int holder = MasterHolder(), masterOwner = Networking.GetOwner(masterBall.gameObject).playerId;
                        if (masterOwner != lastOwner)
                        {
                            events.Add($"owner {lastOwner}->{masterOwner} {now:0.000} ({OwnHold()})");
                            lastOwner = masterOwner;
                        }
                        // The pitch reached the master: from now on the batter's messages are late.
                        if (aiRaceDelay == 0 && (int)masterBall.GetProgramVariable("flightSequence") != startFlight && AcceptedKind(masterBall) == KindPitch)
                        {
                            aiRaceDelay = delay;
                            events.Add($"pitch {now:0.000} at {masterBall.transform.position.ToString("F2")}");
                        }
                        bool hit = AcceptedKind(masterBall) == KindHit;
                        if (hit && !hitShown)
                        {
                            hitShown = true;
                            hitAt = now;
                            events.Add($"hit {now:0.000} seq {masterBall.GetProgramVariable("_acceptedSequence")}/{masterBall.GetProgramVariable("_acceptedPublisherId")} at {masterBall.transform.position.ToString("F2")} (transport {NetSim.Instance.Transport.Queued} queued)");
                        }
                        if (holder != lastHolder)
                        {
                            events.Add($"holder {holder} {now:0.000} kind {AcceptedKind(masterBall)} at {masterBall.transform.position.ToString("F2")}");
                            lastHolder = holder;
                            if (holder == AiHomeCatcher)
                            {
                                if (!hitShown) caughtBeforeHit = true;
                                else recaught = true;
                            }
                        }
                    }
                    FixedStepHook.Add(() =>
                    {
                        if (!observing) return true;
                        Observe();
                        return false;
                    });

                    ResetFlight();
                    PlateContact contact = null;
                    yield return ReleaseMachinePitch(number, () => contact = RegisterContact(number, Step.FairGrounder, NormalLead,
                        Flat(stations[5].position - home).normalized * 22f + Vector3.down * 3f));
                    yield return ContactResult(contact);
                    string Calls(int id) => string.Join(" ", heard[id].Skip(heardBefore[id]).Select(c => CallName(c.value)));
                    // The held Hit event runs at the end of an editor frame: once the master's AI
                    // catcher holds the ball (it was in the glove for at least one Update), or
                    // when its delay ran out.
                    yield return SoftAwait(() =>
                    {
                        if (aiRaceHeldHit != null && Networking.GetServerTimeInSeconds() >= aiRaceHeldHitAt)
                        {
                            var deliver = aiRaceHeldHit;
                            aiRaceHeldHit = null;
                            // The fixed-step observer runs before each step's FixedUpdate, where the AI
                            // catch happens: a catch on the frame's last step, with the Hit run at the
                            // end of that frame, is applied and undone between two observations.
                            Observe();
                            events.Add($"hit event run {Networking.GetServerTimeInSeconds():0.000} ({OwnHold()}, ball at {masterBall.transform.position.ToString("F2")})");
                            deliver();
                        }
                        return Clients.All(id => heard[id].Count > heardBefore[id]) && hitShown;
                    }, settle);
                    // Room for the re-catch and the rulings that follow it.
                    yield return AwaitSeconds(3);
                    aiRaceDelay = 0;
                    observing = false;
                    yield return MachineStopped(number);
                    if (aiRaceHeldHit != null) verdicts0.Add("the batter's Hit event was never run");
                    aiRaceHeldHit = null;

                    string line = $"pitch {number} hit delay {HitDelays[i] * 1000:0} ms: master {string.Join("; ", events)}; " +
                        string.Join(" | ", Clients.Select(id => $"{id} heard [{Calls(id)}]"));
                    Record($"pitch {number} master's ball (info)", "-", string.Join("; ", events));
                    Record($"pitch {number} delayed messages (info)", "-", string.Join(" | ", aiRaceDelayed));
                    var verdicts = new List<string>(verdicts0);
                    if (!caughtBeforeHit) verdicts.Add("the master's AI catcher did not catch the pitch before the hit arrived: the race was not made");
                    if (!hitShown) verdicts.Add("the master never showed the batted flight");
                    if (recaught) verdicts.Add("the master's AI catcher caught the ball again after the master showed the hit");
                    foreach (var id in Clients)
                    {
                        var calls = heard[id].Skip(heardBefore[id]).Select(c => c.value).ToArray();
                        Record($"pitch {number}: player {id} heard", "FAIR first, no FOUL or STRIKE", Calls(id));
                        if (calls.Length == 0 || calls[0] != CallFair) verdicts.Add($"player {id}'s first call was [{Calls(id)}], not FAIR");
                        if (calls.Any(c => c == CallFoul || c == CallStrike || c == CallStrikeThree)) verdicts.Add($"player {id} heard [{Calls(id)}]");
                    }
                    Record($"pitch {number} verdict", "ok", verdicts.Count == 0 ? "ok" : string.Join("; ", verdicts));
                    result.steps.Add(line + " -> " + (verdicts.Count == 0 ? "ok" : "FAIL " + string.Join("; ", verdicts)));
                    if (verdicts.Count > 0) findings.Add($"pitch {number} ({HitDelays[i] * 1000:0} ms): " + string.Join("; ", verdicts));
                    Save();
                }
            }
            finally
            {
                aiRaceDelay = 0;
                NetSim.Instance.Transport.Logged -= DelayRemoteToMaster;
            }

            foreach (var id in Clients)
            {
                int raised = (int)Call(UmpireEngine(id), "GetNoteTotal") - reviews[id];
                Record($"player {id} engine notes", "0", raised.ToString());
                if (raised != 0) findings.Add($"engine notes on player {id}: {ReviewsSince(id, reviews[id])}");
            }
            Assert.That(findings, Is.Empty, $"{findings.Count} finding(s):\n" + string.Join("\n", findings));
            Pass();
        }
    }
}
