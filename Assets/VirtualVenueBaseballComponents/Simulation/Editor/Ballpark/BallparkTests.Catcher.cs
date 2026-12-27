using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClientSimNet;
using NUnit.Framework;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // F5: the catcher's catch against the batter's contact (reported on device: a contact the
    // batter saw is overwritten by the catcher's catch that follows it, or the catch reaches the
    // batter before the pitch even entered the contact zone there, so the batter never gets to
    // hit it). Each race is made on purpose rather than left to a uniform network condition:
    //
    // - the batter's client runs its server clock BatterClockLag behind the others (its own
    //   Udon reads Networking.GetServerTimeInSeconds that much earlier), as a client whose
    //   estimate of the shared time lags does;
    // - every message from the batter to the catcher takes BatterToCatcherSeconds, so the
    //   catcher always catches the pitch on its own client before it learns of the hit;
    // - the catcher's messages to the batter take CatchAfterContactSeconds (the catch arrives
    //   just after the batter's contact) or nothing (it arrives before the pitch reached the
    //   contact zone in the batter's lagging view).
    //
    // Roles: the batter (master or remote) in the main BatterBoxLeft; the catcher, always a
    // puppet with a glove from the locker, behind the plate; the third player throws the hand
    // pitch (F1's pitch API with its lineage) or owns the batting pitcher. The catcher's glove
    // waits on the pitch's line CatcherReceiveDepth behind the plate on its own client, held still;
    // a pitch is never caught inside the contact zone, so the catch comes past the zone; with
    // Transfer it takes the ball in the bare hand and throws to second base at once
    // (CatcherStepSeconds apart).
    //
    // Expected: a contact always wins over the catcher (no client but the catcher's own ever
    // shows the catcher's catch, hold or throw after it showed the hit, and every client ends on
    // the batted flight: the transfer and the throw are void as well); the batter's client
    // applies no catch before the pitch passed its contact zone there, so the contact chance is
    // never lost; the catcher's client never catches the pitch inside the contact zone; a missed
    // pitch is caught after it passed the zone and called a strike. The
    // calls, the count, the lamps and the reviews are checked as in F1.
    public partial class BallparkTests
    {
        protected enum PitchSource { Hand, Machine }
        protected enum Race { CatchAfterContact, CatchBeforeZone, HitDroppedThenRecall }
        protected enum CatcherPlay { Catch, TransferThrow }

        // One Play Mode session for every combination (no reload between them): the hand pitch
        // and the machine with the master batting, then the same with the remote batting (the
        // batter changes once, the master leaving the box before the remote steps in).
        [Category("Catcher"), ScenarioSeconds(4200)] public IEnumerator F5_Catcher_Races() => CatcherRaces();

        // Issue #14 (device test 2026-12-11): the catcher's client never shows the batted ball.
        // The catcher hears that the batter owns the ball before its own catch, takes the ball back
        // by that catch, and the hit's data, arriving later, is dropped at the new owner; the
        // pitcher's recall then reaches the batter before the catcher's catch does, so the batter
        // never sends the hit again. Made on purpose with the links below (see RecallStep).
        // One pitch per Play Mode session: the clients do not agree after it (the finding), so
        // nothing can follow in the same session. Throw: the catcher goes on to its transfer and
        // throw after the recall (the device case). Hold: it only holds the ball.
        [Category("Catcher"), ScenarioSeconds(300)] public IEnumerator F5_Catcher_HitDroppedThenRecall_MasterBats_Throw() => HitDroppedThenRecall(Batter.Master, CatcherPlay.TransferThrow);
        [Category("Catcher"), ScenarioSeconds(300)] public IEnumerator F5_Catcher_HitDroppedThenRecall_MasterBats_Hold() => HitDroppedThenRecall(Batter.Master, CatcherPlay.Catch);
        [Category("Catcher"), ScenarioSeconds(300)] public IEnumerator F5_Catcher_HitDroppedThenRecall_RemoteBats_Throw() => HitDroppedThenRecall(Batter.Remote, CatcherPlay.TransferThrow);
        [Category("Catcher"), ScenarioSeconds(300)] public IEnumerator F5_Catcher_HitDroppedThenRecall_RemoteBats_Hold() => HitDroppedThenRecall(Batter.Remote, CatcherPlay.Catch);

        // Issue #19 (device test 2026-12-12): the catcher and the batter take the ball within a
        // moment of each other and only the batter's client goes on seeing the batter as the owner,
        // so nothing the batter serializes arrives anywhere. ClientSim Net keeps one owner for every
        // client and cannot hold that split (the fork lives in another repository), so the case
        // makes its consequence instead: every snapshot of the main ball the batter sends during the
        // step is dropped. The hit then reaches the others only by the batter's Hit event, and the
        // step's ordinary checks apply (CheckCatcherRace: the hit on every client within
        // HitEverywhereSeconds). One pitch per Play Mode session.
        [Category("Catcher"), ScenarioSeconds(300)] public IEnumerator F5_Catcher_HitSnapshotLost_MasterBats() => HitSnapshotLost(Batter.Master);
        [Category("Catcher"), ScenarioSeconds(300)] public IEnumerator F5_Catcher_HitSnapshotLost_RemoteBats() => HitSnapshotLost(Batter.Remote);

        static readonly (PitchSource source, Batter batter)[] CatcherSegments =
        {
            (PitchSource.Hand, Batter.Master), (PitchSource.Machine, Batter.Master),
            (PitchSource.Hand, Batter.Remote), (PitchSource.Machine, Batter.Remote),
        };

        // A foul and a miss build the count to two strikes, a hit and a bunt end it (fair: 0-0),
        // so no foul comes at two strikes (F1's open finding) and no strikeout hides a ruling.
        static readonly Step[] CatcherSequence = { Step.FoulGrounderOut, Step.Strike, Step.FairGrounder, Step.BuntFair };

        const double BatterClockLag = 0.15;
        const double BatterToCatcherSeconds = 0.5;
        const double CatchAfterContactSeconds = 0.3;
        const float CatcherStepSeconds = 0.1f;
        // HitDroppedThenRecall: the hit's data reaches the catcher HitDataSeconds late, the catcher's
        // data reaches the batter CatcherDataSeconds late, ownership transfers are never held back;
        // the pitcher recalls the ball RecallAfterHitSeconds after the contact. The catcher holds
        // the ball RecallCatcherStepSeconds before each further move, so the recall reaches it
        // while it holds (the device case: its transfer and throw followed the recall).
        const double HitDataSeconds = 0.5;
        const double CatcherDataSeconds = 1.5;
        const double RecallAfterHitSeconds = 1.0;
        const float RecallCatcherStepSeconds = 1.5f;
        const double AudioAgeSlack = 0.1;
        // Issue #19: a pitch that became a hit on the batter's screen is a hit on every client
        // within this (BallBehaviour.HitAcceptSeconds).
        const double HitEverywhereSeconds = 2.0;

        // ---------------------------------------------------------------- the scenario's state

        int catcherId, thirdId;
        PitchSource pitchSource;
        Race race;
        CatcherPlay catcherPlay;
        Vector3 catcherSpot, catcherHands;
        // The catcher's own sequence on its client: armed (waiting for the pitch), caught, in the
        // bare hand, swinging, thrown.
        enum CatcherPhase { Idle, Armed, Caught, InHand, Swinging, Done }
        CatcherPhase catcherPhase;
        float catcherStep = CatcherStepSeconds;
        bool recallLinks;   // HitDroppedThenRecall: the links are delayed only from the pitch to the step's end
        bool hitSnapshotLost;   // HitSnapshotLost: the batter's snapshots of the main ball are dropped during the step
        int hitSnapshotsDropped;
        float catcherPhaseTime;
        Vector3 swingBack, swingDirection;
        // Per client in the current step: when it first showed the hit, and when it first showed
        // the catcher's catch, hold or throw; on the batter's client, when its pitch passed the
        // contact zone.
        Dictionary<int, double> hitShown, catcherShown;
        // Per client: when it first accepted this step's pitch. Before that its ball still carries
        // the previous step's state (the catcher's toss or throw), so no catcher's play counts.
        Dictionary<int, double> pitchShown;
        bool catcherFollowing;
        Vector3 catcherReceive;
        // Where the catcher's glove waits for the pitch: metres behind the plate's rear tip, past the
        // contact zone's far face (0.70 m), so the pitch is caught where the rules allow it.
        const float CatcherReceiveDepth = 0.9f;
        // The catcher's client showed this step's pitch in the air in front of the plate. Until
        // then its ball can still lie where the previous step's toss left it, behind the plate.
        bool catcherSawPitch;
        // Per client: the lineage its ball showed when the step began; only a newer pitch (and
        // the hit, catch or throw that carries its lineage) belongs to the step.
        Dictionary<int, (int, int)> lineageAtStart;
        bool ShowsStepPitch(int id) { var l = Lineage(MainBall(id)); return l.Item2 > 0 && l != lineageAtStart[id]; }
        double zonePassedOnBatter;
        string lastBatterPitchSample;   // info only: the batter's last pitch-flight sample
        // The batter's pitch in flight at the last frame: where, how fast and when.
        bool batterPitchSampled;
        Vector3 batterPitchPosition, batterPitchVelocity;
        float batterPitchSampleTime;
        bool stepObserved;

        UdonBehaviour CatcherBall => MainBall(catcherId);

        // ---------------------------------------------------------------- link delays and the lagging clock

        // Every message on the batter-catcher links gets its delay as it is queued (Logged "sent"
        // runs right after NetSimTransport.Send queued it, before any delivery).
        double catcherToBatterSeconds;

        void DelayLinks(NetMessage m, string status)
        {
            if (status != "sent") return;
            // HitSnapshotLost: what the batter serializes for the main ball never arrives (its
            // events, the Hit event among them, and every other object are untouched).
            if (hitSnapshotLost && stepObserved && m.kind == "Sync" && m.from == batterId && m.obj && m.obj.name == "Ball" &&
                m.desc != null && m.desc.Contains("SharedRig/Ball "))
            {
                m.deliver = null;
                hitSnapshotsDropped++;
                return;
            }
            double delay;
            if (race == Race.HitDroppedThenRecall)
                // Ownership is told at once (ClientSim Net keeps one owner for every client, set when
                // the transfer reaches the master: holding it back would leave a stale owner); only
                // the data and the events on the two links are late.
                delay = !recallLinks || m.kind == "Owner" ? 0 : m.from == batterId && m.to == catcherId ? HitDataSeconds
                    : m.from == catcherId && m.to == batterId ? CatcherDataSeconds : 0;
            else
                delay = m.from == batterId && m.to == catcherId ? BatterToCatcherSeconds
                    : m.from == catcherId && m.to == batterId ? catcherToBatterSeconds : 0;
            if (delay > 0) m.deliverAt = Math.Max(m.deliverAt, m.sentAt + delay);
        }

        // Networking.GetServerTimeInSeconds as each client reads it: the batter's Udon (whatever
        // of its world is executing) BatterClockLag behind; the test's own reads are not shifted.
        sealed class LaggingClock : IDisposable
        {
            readonly Func<double> seconds = Networking._GetServerTimeInSeconds;
            readonly Func<int> milliseconds = Networking._GetServerTimeInMilliseconds;

            public LaggingClock(Func<bool> batterExecuting, double lag)
            {
                // ClientSim leaves the hooks unset (the SDK's own clock answers): read that clock
                // with the hook removed for the call.
                var s = seconds ?? (() => { var hook = Networking._GetServerTimeInSeconds; Networking._GetServerTimeInSeconds = null;
                    try { return Networking.GetServerTimeInSeconds(); } finally { Networking._GetServerTimeInSeconds = hook; } });
                var ms = milliseconds ?? (() => { var hook = Networking._GetServerTimeInMilliseconds; Networking._GetServerTimeInMilliseconds = null;
                    try { return Networking.GetServerTimeInMilliseconds(); } finally { Networking._GetServerTimeInMilliseconds = hook; } });
                Networking._GetServerTimeInSeconds = () => batterExecuting() ? s() - lag : s();
                Networking._GetServerTimeInMilliseconds = () => batterExecuting() ? ms() - (int)Math.Round(lag * 1000) : ms();
            }

            public void Dispose()
            {
                Networking._GetServerTimeInSeconds = seconds;
                Networking._GetServerTimeInMilliseconds = milliseconds;
            }
        }

        // The client whose Udon is executing now (ClientSim Net's per-client worlds; the master's
        // own scene is the local client), 0 outside Udon.
        int ExecutingClient()
        {
            var ub = UdonManager.Instance ? UdonManager.Instance.currentlyExecuting : null;
            if (!ub) return 0;
            var world = NetSim.Instance.WorldOf(ub.gameObject);
            return world?.Player?.playerId ?? LocalId;
        }

        // ---------------------------------------------------------------- setting up

        IEnumerator SetUpCatcher()
        {
            condition = Net.Agreement;
            linkAllowance = BatterToCatcherSeconds;
            yield return Connect(Net.Agreement);
            yield return AddPuppet("VVBC Catcher");
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning, Settle(condition));
            ReadField();
            displays = CountDisplays();
            Assert.AreEqual(2, displays.Length, "the screens' CountDisplays");
            tagFeedback = null;
            runnerDisplays = BaseRunnerDisplays();
            baseLamps = new Dictionary<(int, int), List<(int, double)>>();
            var plate = (Transform)Call(MainZone(LocalId), "PlateTransform");
            var zone = MainZone(LocalId);
            float height = ((float)Call(zone, "EffectiveTop") + (float)Call(zone, "EffectiveBottom")) * 0.5f;
            catcherSpot = plate.position - Flat(plate.forward).normalized * 1.3f;
            catcherHands = plate.position - Flat(plate.forward).normalized * 0.9f + Vector3.up * height;
            OwnThrowAims();
            foreach (var id in Clients) MainBall(id).SetProgramVariable("networkDiagnostics", true);   // info only: BallNetwork[diag] lines in the Editor log
            Record("races", "-", $"batter's clock {BatterClockLag * 1000:0} ms behind; batter -> catcher {BatterToCatcherSeconds * 1000:0} ms; " +
                $"catcher -> batter {CatchAfterContactSeconds * 1000:0} ms (catch after contact) or 0 (catch before the zone)");
        }

        // One combination's roles: the master batting, the remote catches and the added player
        // pitches (or owns the machine); the remote batting, the added player catches and the
        // master pitches. Only the catcher wears a glove.
        IEnumerator SetUpSegment(PitchSource source, Batter batter)
        {
            pitchSource = source;
            int extra = extraPuppets[0].Player.playerId;
            int previousBatter = batterId;
            if (batter == Batter.Master) { batterId = LocalId; catcherId = RemoteId; thirdId = extra; }
            else { batterId = RemoteId; catcherId = extra; thirdId = LocalId; }
            // F1's pitch and machine helpers: the hand pitcher is otherId, the machine's owner ownerId.
            otherId = ownerId = thirdId;
            contactZone = null;
            Record("segment", "-", $"{source}: batter {batterId}, catcher {catcherId}, {(source == PitchSource.Hand ? "hand pitcher" : "machine owner")} {thirdId}");
            // The new batter's hands and head are its own again (a catcher's glove pose would put its bat behind the plate).
            pose.Clear(Player(batterId));
            foreach (var id in Clients) yield return SetGlove(id, id == catcherId);
            if (previousBatter != 0 && previousBatter != batterId)
            {
                // Teleporting out raises no trigger exit: the box's own exit event releases the zone.
                MovePlayer(previousBatter, FielderBench, home);
                yield return null;
                MainBox(previousBatter).RunEvent("_onPlayerTriggerExit", ("player", Player(previousBatter)));
                yield return Await($"player {previousBatter} left the main box", () =>
                    Clients.All(c => Equals(MainZone(c).GetProgramVariable("occupantPlayerId"), -1)),
                    () => string.Join(" | ", Clients.Select(c => $"{c}: {MainZone(c).GetProgramVariable("occupantPlayerId")}")), Settle(condition));
            }
            MovePlayer(thirdId, source == PitchSource.Hand ? home + CenterField * 18.44f : FielderBench, home);
            MovePlayer(catcherId, catcherSpot, catcherSpot + Flat(home - catcherSpot));
            if (previousBatter != batterId) yield return EnterBox(batterId);
            if (source == PitchSource.Machine)
            {
                yield return OpenBattingPitcherPage(ownerId);
                if (!View(ownerId).machineShown) yield return SetToggle(PitcherDisplay, true, ownerId);
                yield return Agree("DISPLAY ON: machine shown", v => v.machineShown && !v.pitcherRunning, Settle(condition));
            }
            StartObserving();
        }

        // The glove from the locker on or off (GloveLocker's ToggleEquip on the player's own client).
        IEnumerator SetGlove(int id, bool on)
        {
            UdonBehaviour glove = null;
            yield return Await($"player {id} glove VM started", () =>
            {
                var roots = Networking.GetPlayerObjects(Player(id));
                if (roots == null || !roots.Any(g => g)) return false;
                glove = In(PlayerProgram(Player(id), "GloveBehaviour"), id);
                return glove && glove.TryGetProgramVariable("equipped", out _);
            });
            if (Equals(glove.GetProgramVariable("equipped"), on)) yield break;
            Call(At("VVBCMainMenu/Menu/Logic/GloveLocker", "GloveLockerBehaviour", id), "ToggleEquip");
            yield return Await($"player {id} {(on ? "equipped" : "took off")} the glove", () =>
                Equals(glove.GetProgramVariable("equipped"), on) && (!on || Equals(glove.GetProgramVariable("catchReady"), true)));
        }

        // ---------------------------------------------------------------- observers (every frame)

        void TickCatcher()
        {
            if (catcherPhase == CatcherPhase.Idle) return;
            CarryHeldBall();
            var ball = CatcherBall;
            var position = ball.transform.position;
            switch (catcherPhase)
            {
                case CatcherPhase.Armed:
                    if ((int)Call(ball, "LocalHoldState") != 0)
                    {
                        catcherPhase = CatcherPhase.Caught;
                        catcherPhaseTime = Time.time;
                        // Where the catch was made: the Possession it queued (pending, or published at once as owner).
                        var at = (Vector3)ball.GetProgramVariable((bool)ball.GetProgramVariable("_pending") ? "_networkPendingPosition" : "_acceptedPosition");
                        Record("catcher catches on its client", "-", $"{Networking.GetServerTimeInSeconds():0.000} at {at}");
                        if (InContactZone(at)) stepFindings.Add($"the catcher's client caught the pitch inside the contact zone at {at}");
                        break;
                    }
                    // Once the pitch is past the plate the glove is set on its line, CatcherReceiveDepth
                    // behind the plate, and held still there, as a catcher's is (never chasing the ball).
                    var plate = (Transform)Call(MainZone(catcherId), "PlateTransform");
                    bool pitchFlight = (bool)Call(ball, "PitchFlightUnsettled") && !(bool)Call(ball, "BattedFlight");
                    float along = Vector3.Dot(position - plate.position, plate.forward);
                    if (pitchFlight && along > 0.5f) catcherSawPitch = true;
                    if (catcherSawPitch && pitchFlight && along < -0.2f && Flat(position - catcherSpot).magnitude < 2.5f)
                    {
                        if (!catcherFollowing)
                        {
                            catcherReceive = position - plate.forward * (along + CatcherReceiveDepth);
                            Record("catcher's glove meets the pitch", "-", $"{Networking.GetServerTimeInSeconds():0.000} at {position}, held at {catcherReceive}");
                        }
                        catcherFollowing = true;
                        Hands(catcherId, catcherReceive);
                    }
                    break;
                case CatcherPhase.Caught:
                    if (catcherPlay == CatcherPlay.Catch) { catcherPhase = CatcherPhase.Done; break; }
                    if (Time.time - catcherPhaseTime < catcherStep) break;
                    if (CatcherGaveUp("takes it in the hand")) break;
                    PuppetOf(catcherId).Grab(MainBall(LocalId).GetComponent<VRC_Pickup>());
                    swingDirection = Flat(second - catcherSpot).normalized;
                    swingBack = catcherSpot + Vector3.up * 1.6f - swingDirection * 0.6f;
                    pose.Set(Player(catcherId), HumanBodyBones.Head, catcherSpot + Vector3.up * 1.6f, Quaternion.LookRotation(swingDirection));
                    Hands(catcherId, swingBack);
                    catcherPhase = CatcherPhase.InHand;
                    catcherPhaseTime = Time.time;
                    Record("catcher takes the ball in the hand", "-", Networking.GetServerTimeInSeconds().ToString("0.000"));
                    break;
                case CatcherPhase.InHand:
                    if (Time.time - catcherPhaseTime < catcherStep) break;
                    if (CatcherGaveUp("throws")) break;
                    catcherPhase = CatcherPhase.Swinging;
                    catcherPhaseTime = Time.time;
                    break;
                case CatcherPhase.Swinging:
                    float t = Time.time - catcherPhaseTime;
                    Hands(catcherId, swingBack + swingDirection * (ThrowArmSpeed * t));
                    if (t < CatcherStepSeconds) break;
                    try
                    {
                        Release(catcherId);
                        RecordRelease(0, catcherId, swingDirection);
                        Record("catcher throws to second", "-", Networking.GetServerTimeInSeconds().ToString("0.000"));
                    }
                    catch (Exception e) { stepFindings.Add("the catcher's throw was not released: " + e.Message); }
                    Hands(catcherId, catcherHands);
                    catcherPhase = CatcherPhase.Done;
                    break;
            }
        }

        // HitDroppedThenRecall: a catcher whose own client no longer shows the ball in its glove or
        // hand (the hit or the recall took it away there) does not go on to the transfer or the throw.
        bool CatcherGaveUp(string before)
        {
            // Held there by the catcher itself: a ball the catcher's client shows in the pitcher's
            // glove (the recall) is held too, but not by the catcher.
            bool own = (int)Call(CatcherBall, "LocalHoldState") != 0 && (int)Call(CatcherBall, "LocalHolderId") == catcherId;
            if (race != Race.HitDroppedThenRecall || own) return false;
            Record($"catcher's client lost the ball before it {before}", "-", $"{Networking.GetServerTimeInSeconds():0.000}, its ball {FinalState(catcherId)}");
            Hands(catcherId, catcherHands);
            catcherPhase = CatcherPhase.Done;
            return true;
        }

        static int AcceptedKind(UdonBehaviour ball) => (int)ball.GetProgramVariable("_acceptedKind");
        static int AcceptedPublisher(UdonBehaviour ball) => (int)ball.GetProgramVariable("_acceptedPublisherId");
        const int KindPitch = 2, KindHit = 3, KindThrow = 4, KindPossession = 5, KindHandPitch = 6;   // BallBehaviour.PitchState, HitState, ThrowState, PossessionState, HandPitchState

        // The client shows the catcher's play: its catch or hold (confirmed, or its own local one
        // on the catcher's client) or its throw.
        bool ShowsCatcher(int id)
        {
            var ball = MainBall(id);
            if (Equals(Call(ball, "ConfirmedHolderId"), catcherId)) return true;
            if (id == catcherId && (int)Call(ball, "LocalHoldState") != 0) return true;
            int kind = AcceptedKind(ball);
            return (kind == KindThrow || kind == KindPossession) && AcceptedPublisher(ball) == catcherId;
        }

        void ObserveStep()
        {
            if (!stepObserved) return;
            double now = Networking.GetServerTimeInSeconds();
            foreach (var id in Clients)
            {
                var ball = MainBall(id);
                if (!ShowsStepPitch(id)) continue;
                if (!pitchShown.ContainsKey(id) && (AcceptedKind(ball) == KindPitch || AcceptedKind(ball) == KindHandPitch)) pitchShown[id] = now;
                if (!pitchShown.ContainsKey(id)) continue;
                if (!hitShown.ContainsKey(id) && (bool)Call(ball, "BattedFlight")) hitShown[id] = now;
                if (!catcherShown.ContainsKey(id) && ShowsCatcher(id))
                {
                    catcherShown[id] = now;
                    Record($"player {id} shows the catcher's play", "-", $"{now:0.000}{(hitShown.ContainsKey(id) ? $", {now - hitShown[id]:0.000} s after the hit" : "")}");
                }
            }
            // The batter's own pitch, still in its pitch flight (a ball already in the catcher's glove never passed).
            if (zonePassedOnBatter == 0 && ShowsStepPitch(batterId))
            {
                var ball = MainBall(batterId);
                var body = ball.GetComponent<Rigidbody>();
                bool inFlight = (bool)Call(ball, "PitchFlightUnsettled") && !(bool)Call(ball, "BattedFlight");
                if (inFlight)
                    lastBatterPitchSample = $"{now:0.000} at {ball.transform.position.ToString("F2")} frame dt {Time.deltaTime:0.000}";   // info only
                // The pitch passed the zone in this frame's physics steps when it is past it now, or,
                // once stopped (caught) since the last frame, when its last flight carried on at its
                // velocity would be past it by now: a frame spans several fixed steps of the pitch.
                if (inFlight && PastContactZone(ball.transform.position)) zonePassedOnBatter = now;
                else if (!inFlight && batterPitchSampled && !(bool)Call(ball, "BattedFlight") &&
                    PastContactZone(batterPitchPosition + batterPitchVelocity * (Time.time - batterPitchSampleTime)))
                    zonePassedOnBatter = now;
                batterPitchSampled = inFlight;
                if (inFlight) { batterPitchPosition = ball.transform.position; batterPitchVelocity = body ? body.velocity : Vector3.zero; batterPitchSampleTime = Time.time; }
            }
        }

        // The main plate's contact zone on the batter's client (BatContactBehaviour.contactZone, zoneHalfSize): the
        // pitch has passed it once its centre is beyond the zone's far side along the pitch.
        Transform contactZone;
        Vector3 contactZoneHalf;

        void ReadContactZone()
        {
            if (contactZone) return;
            var bat = At(MainRig + "/HomePlate/ContactZone", "BatContactBehaviour", batterId);
            contactZone = (Transform)bat.GetProgramVariable("contactZone");
            contactZoneHalf = (Vector3)bat.GetProgramVariable("zoneHalfSize");
            Record("contact zone", "-", $"{contactZone.position}, half {contactZoneHalf}");
        }

        // BallBehaviour.PitchInContactZone's box test (the zone sits at the same world place on every client).
        bool InContactZone(Vector3 position)
        {
            ReadContactZone();
            Vector3 local = contactZone.InverseTransformPoint(position);
            return Mathf.Abs(local.x) <= contactZoneHalf.x && Mathf.Abs(local.y) <= contactZoneHalf.y && Mathf.Abs(local.z) <= contactZoneHalf.z;
        }

        bool PastContactZone(Vector3 position)
        {
            ReadContactZone();
            var plate = (Transform)Call(MainZone(batterId), "PlateTransform");
            Vector3 back = -plate.forward;   // the pitch's direction
            float extent = Mathf.Abs(Vector3.Dot(contactZone.right, back)) * contactZoneHalf.x * contactZone.lossyScale.x
                + Mathf.Abs(Vector3.Dot(contactZone.up, back)) * contactZoneHalf.y * contactZone.lossyScale.y
                + Mathf.Abs(Vector3.Dot(contactZone.forward, back)) * contactZoneHalf.z * contactZone.lossyScale.z;
            return Vector3.Dot(position - contactZone.position, back) > extent;
        }

        // ---------------------------------------------------------------- one step

        IEnumerator CatcherStep(int number, Step step)
        {
            // A ball the previous step left in a hand or a glove is dropped first.
            if (!Equals(Call(MainBall(LocalId), "ConfirmedHolderId"), 0)) yield return FreeBall(number);
            MovePlayer(catcherId, catcherSpot, catcherSpot + (home - catcherSpot));
            Hands(catcherId, catcherHands);
            catcherToBatterSeconds = race == Race.CatchAfterContact ? CatchAfterContactSeconds : 0;

            yield return Await($"pitch {number}: every client shows the same count", () =>
                Clients.Select(Count).Distinct().Count() == 1, () => string.Join(" | ", Clients.Select(id => id + ": " + Count(id))), Settle(condition));
            var practice = Practice(LocalId);
            int balls = (int)Call(practice, "GetShownBalls"), strikes = (int)Call(practice, "GetShownStrikes");
            var expected = Expect(step, balls, strikes);
            var heardBefore = Clients.ToDictionary(id => id, id => heard[id].Count);
            var lampsBefore = lamps.ToDictionary(kv => kv.Key, kv => kv.Value.Count);
            var effectsBefore = Clients.ToDictionary(id => id, id => effectsShown[id].Count);
            var reviewsBefore = Clients.ToDictionary(id => id, id => (int)Call(Engine(id), "GetNoteTotal"));
            var soundsBefore = Clients.ToDictionary(id => id, id => contactSounds[id].Count);
            var presentationsBefore = Clients.ToDictionary(id => id, id => presentations[id].Count);
            var baseLampsBefore = baseLamps.ToDictionary(kv => kv.Key, kv => kv.Value.Count);
            stepFindings.Clear();
            contactServerTime = 0;
            hitShown = new Dictionary<int, double>();
            catcherShown = new Dictionary<int, double>();
            pitchShown = new Dictionary<int, double>();
            catcherFollowing = false;
            catcherSawPitch = false;
            zonePassedOnBatter = 0;
            lastBatterPitchSample = null;
            batterPitchSampled = false;
            lineageAtStart = Clients.ToDictionary(id => id, id => Lineage(MainBall(id)));
            stepObserved = true;
            catcherPhase = CatcherPhase.Armed;
            ResetFlight();

            // The contact chance: the batter's ball in this step's pitch flight at the contact point (a
            // ball left behind the plate by the previous step is not the pitch).
            bool contact = step != Step.Strike;
            var batterBall = MainBall(batterId);
            PlateContact batted = null;
            void Register()
            {
                if (contact) batted = RegisterContact(number, step, NormalLead, when: () => ShowsStepPitch(batterId) &&
                    (bool)Call(batterBall, "PitchFlightUnsettled") && !(bool)Call(batterBall, "BattedFlight"));
            }
            if (pitchSource == PitchSource.Hand)
            {
                HandPitch(number, false, 18.44f, 30f);
                Register();
            }
            else yield return ReleaseMachinePitch(number, Register);

            double earliest = 0, deciding = 0;
            if (!contact)
            {
                yield return SoftAwait(() => crossingTime > 0, 10);
                if (crossingTime == 0) stepFindings.Add("the pitch never crossed the plate on the master");
                earliest = deciding = crossingTime;
            }
            else
            {
                yield return SoftAwait(() => batted.applied || (ShowsStepPitch(batterId) && !Equals(Call(batterBall, "ConfirmedHolderId"), 0)), 10);
                batted.cancelled = !batted.applied;
                if (batted.cancelled)
                    stepFindings.Add($"the batter's pitch never reached the contact point on its client (holder {Call(MainBall(batterId), "ConfirmedHolderId")}): the contact chance was lost");
                else
                {
                    yield return ContactResult(batted, soft: true);
                    yield return SoftEvents(step, number);
                    (earliest, deciding) = Deciding(step);
                }
                // No deciding event (the catcher's play won on the master): the contact is the reference.
                if (deciding == 0) earliest = deciding = contactServerTime > 0 ? contactServerTime : Networking.GetServerTimeInSeconds();
            }
            Record($"pitch {number} deciding event", "earliest/deciding", $"{earliest:0.000}/{deciding:0.000}");
            Record($"pitch {number} master flights (info)", "-", flightLog);

            string want = $"{expected.balls}-{expected.strikes}-0";
            string Calls(int id) => string.Join(" ", heard[id].Skip(heardBefore[id]).Select(c => CallName(c.value)));
            string expectedCalls = string.Join(" ", expected.calls.Select(CallName));
            yield return SoftAwait(() => Clients.All(id => Calls(id) == expectedCalls && Count(id) == want && Screens(id) == want) && catcherPhase == CatcherPhase.Done,
                deciding - Networking.GetServerTimeInSeconds() + Late(condition) + FollowingCallSeconds * (expected.calls.Length - 1) + 5);
            // The slow link: the hit reaches the catcher BatterToCatcherSeconds late; then anything more shows.
            yield return AwaitSeconds(BatterToCatcherSeconds + 1.5);
            if (pitchSource != PitchSource.Hand) yield return MachineStopped(number);
            if (catcherPhase != CatcherPhase.Done)
                stepFindings.Add($"the catcher's own sequence stopped at {catcherPhase} (the scenario's catch behind the plate did not happen)");
            stepObserved = false;
            catcherPhase = CatcherPhase.Idle;

            Record($"pitch {number} master flights at the end (info)", "-", flightLog);
            var verdicts = new List<string>();
            foreach (var id in Clients)
            {
                if (Calls(id) != expectedCalls) verdicts.Add($"player {id} called [{Calls(id)}]");
                if (Count(id) != want) verdicts.Add($"player {id} count {Count(id)}");
                if (Screens(id) != want) verdicts.Add($"player {id} screens {Screens(id)}");
            }
            verdicts.AddRange(CheckCallTiming(earliest, deciding, heardBefore));
            verdicts.AddRange(CheckLamps(want, $"{balls}-{strikes}-0", earliest, deciding, lampsBefore));
            verdicts.AddRange(CheckEffect(expected.out_, effectsBefore));
            // The ball drops a remote contact sound older than maximumHitAudioAge (the hit is stamped
            // on the batter's lagging clock): the slow link makes no sound the expected outcome there.
            var soundVerdicts = CheckContactSound(soundsBefore, out string soundLine).ToList();
            float audioAge = (float)MainBall(LocalId).GetProgramVariable("maximumHitAudioAge");
            foreach (var id in Clients)
                if (contactServerTime > 0 && (!hitShown.TryGetValue(id, out double arrived) || arrived - contactServerTime + BatterClockLag > audioAge - AudioAgeSlack))
                    soundVerdicts.Remove($"player {id} played no contact sound");
            verdicts.AddRange(soundVerdicts);
            verdicts.AddRange(CheckPresentation(false, earliest, deciding, presentationsBefore, out _));
            verdicts.AddRange(CheckBaseLamps(0, 0, deciding, baseLampsBefore));
            verdicts.AddRange(CheckCatcherRace(contact));
            verdicts.AddRange(stepFindings);
            foreach (var id in Clients)
            {
                string reviews = ReviewsSince(id, reviewsBefore[id]);
                if (reviews.Length > 0) verdicts.Add($"player {id} engine notes {reviews}");
            }

            string Timed(Dictionary<int, double> shown, int id) => shown.TryGetValue(id, out var t) ? (t - deciding).ToString("+0.000;-0.000") : "-";
            string line = $"pitch {number} {pitchSource} batter {batterId} {step} {race} {catcherPlay}: from {balls}-{strikes} expect [{expectedCalls}] {want}{(expected.out_ ? " + OUT effect" : "")}; " +
                string.Join(" | ", Clients.Select(id => $"{id}{Role(id)}: [{CallsTimed(id, heardBefore[id], deciding)}] count {Count(id)} pitch {Timed(pitchShown, id)} hit {Timed(hitShown, id)} catcher {Timed(catcherShown, id)} " +
                    $"final {FinalState(id)}")) +
                $"; batter's zone passed {(zonePassedOnBatter > 0 ? (zonePassedOnBatter - deciding).ToString("+0.000;-0.000") : "-")}" +
                soundLine + $"; deciding {deciding:0.000} -> " + (verdicts.Count == 0 ? "ok" : "FAIL " + string.Join("; ", verdicts));
            result.steps.Add(line);
            Record($"pitch {number} verdict", "ok", verdicts.Count == 0 ? "ok" : string.Join("; ", verdicts));
            if (verdicts.Count > 0) failures.Add(line);
            Save();
        }

        string Role(int id) => id == batterId ? "(batter)" : id == catcherId ? "(catcher)" : "";

        string FinalState(int id)
        {
            var ball = MainBall(id);
            int holder = (int)Call(ball, "ConfirmedHolderId");
            return $"kind {AcceptedKind(ball)}/{AcceptedPublisher(ball)} holder {holder}";
        }

        // A contact wins everywhere: only the catcher's own client may show its play, and only
        // before the hit reached it; every client ends on the hit, nobody holding the ball. The
        // batter's client applies no catch before its pitch passed the contact zone. A miss ends
        // with the catcher's play on every client (its hold, or its throw).
        IEnumerable<string> CheckCatcherRace(bool contact)
        {
            if (hitSnapshotLost && contact && hitSnapshotsDropped == 0)
                yield return "no snapshot of the batter's ball was dropped: the case did not run as designed";
            if (catcherShown.TryGetValue(batterId, out double caught) && (zonePassedOnBatter == 0 || caught < zonePassedOnBatter - EarlySlack))
                yield return $"the batter's client applied the catcher's play {(zonePassedOnBatter == 0 ? "and its pitch never passed the contact zone" : $"{zonePassedOnBatter - caught:0.000} s before its pitch passed the contact zone")} (info: shown {caught:0.000}, last pitch sample {lastBatterPitchSample}, fixed dt {Time.fixedDeltaTime:0.000})";
            foreach (var id in Clients)
            {
                var ball = MainBall(id);
                if (contact)
                {
                    if (id != catcherId && hitShown.TryGetValue(id, out double hit) && catcherShown.TryGetValue(id, out double catcher) && catcher >= hit)
                        yield return $"player {id} replaced the hit with the catcher's play {catcher - hit:0.000} s after it";
                    if (id == catcherId && hitShown.TryGetValue(id, out double seen) && catcherShown.TryGetValue(id, out double own) && own > seen)
                        yield return $"the catcher's client showed its own play {own - seen:0.000} s after the hit had reached it";
                    // Issue #19: the hit on the batter's screen is the hit everywhere, in time.
                    if (id != batterId && hitShown.TryGetValue(batterId, out double struck))
                    {
                        if (!hitShown.TryGetValue(id, out double reached))
                            yield return $"player {id} never showed the batted ball the batter's client showed";
                        else if (reached - struck > HitEverywhereSeconds)
                            yield return $"player {id} showed the batted ball {reached - struck:0.000} s after the batter's client (limit {HitEverywhereSeconds:0.0} s)";
                    }
                    if (AcceptedKind(ball) != KindHit || !Equals(Call(ball, "ConfirmedHolderId"), 0))
                        yield return $"player {id} ended on {FinalState(id)}, not the batted flight";
                }
                else if (catcherPlay == CatcherPlay.Catch ? !Equals(Call(ball, "ConfirmedHolderId"), catcherId)
                    : AcceptedKind(ball) != KindThrow || AcceptedPublisher(ball) != catcherId)
                    yield return $"player {id} ended on {FinalState(id)}, not the catcher's {(catcherPlay == CatcherPlay.Catch ? "hold" : "throw")}";
            }
        }

        // F1's deciding events without ending the case: a batted ball the catcher's play stopped
        // on the master never passes a base or stops in foul ground, which is the step's finding.
        IEnumerator SoftEvents(Step step, int number)
        {
            string Observed() => $"foul {foulTime:0.000}, ground {groundTime:0.000}, stop {stopTime:0.000}, settle {settleTime:0.000}, past 1B {passFirstTime:0.000}, " +
                $"past a base {pastBaseTime:0.000}, at {trackedBall.transform.position}";
            Func<bool> done;
            switch (step)
            {
                case Step.FoulGrounderOut: done = () => foulTime > 0 && (passFirstTime > 0 || stopTime > 0); break;
                case Step.FairGrounder: done = () => pastBaseTime > 0; break;
                case Step.BuntFair: done = () => settleTime > 0; break;
                default: throw new ArgumentException(step.ToString());
            }
            // The master showing the catcher's play instead of the batted ball ends the wait: that is the finding.
            yield return SoftAwait(() => done() || ShowsCatcher(LocalId), 20);
            if (!done()) stepFindings.Add($"pitch {number}: the master's batted ball never reached its deciding event ({Observed()}{(ShowsCatcher(LocalId) ? ", the master shows the catcher's play" : "")})");
            else if (step == Step.FairGrounder && foulTime > 0) stepFindings.Add($"pitch {number}: the grounder went foul ({Observed()})");
            else if (step == Step.BuntFair && (foulTime > 0 || !Fair(trackedBall.transform.position))) stepFindings.Add($"pitch {number}: the bunt stopped foul ({Observed()})");
        }

        // ---------------------------------------------------------------- the cases

        IEnumerator CatcherRaces()
        {
            yield return SetUpCatcher();
            NetSim.Instance.Transport.Logged += DelayLinks;
            try
            {
                using (pose = new ScenarioPose())
                using (new LaggingClock(() => ExecutingClient() == batterId, BatterClockLag))
                {
                    int number = 0;
                    foreach (var segment in CatcherSegments)
                    {
                        yield return SetUpSegment(segment.source, segment.batter);
                        foreach (Race r in new[] { Race.CatchAfterContact, Race.CatchBeforeZone })
                            foreach (CatcherPlay p in Enum.GetValues(typeof(CatcherPlay)))
                            {
                                race = r;
                                catcherPlay = p;
                                foreach (var step in CatcherSequence) yield return CatcherStep(++number, step);
                            }
                    }
                }
            }
            finally
            {
                NetSim.Instance.Transport.Logged -= DelayLinks;
                catcherPhase = CatcherPhase.Idle;
                stepObserved = false;
            }
            Finish();
        }

        // ---------------------------------------------------------------- issue #14: the hit dropped at the catcher, then the pitcher's recall

        // One pitch: the batter hits a fair grounder; the catcher, who already heard that the batter
        // owns the ball, catches the pitch on its own client and holds it; the pitcher (the third
        // player) recalls the ball to its glove RecallAfterHitSeconds after the contact.
        // Expected: the catcher's client showed the batted ball at some time, and every client
        // ends on the pitcher's recall (the same accepted state, the pitcher holding the ball).
        // Issue #15 (cause 2): every client shows the pitcher holding the ball, at the same place,
        // within RecallConvergeSeconds of the recall, and after the recall no client refuses a state
        // as the "catch of a pitch the batter hit first" (a stale lineage republished by the catcher;
        // before the recall that refusal is the contact winning over the catcher's catch).
        const double RecallConvergeSeconds = 3.0;
        const float RecallPlaceTolerance = 0.5f;
        const string StaleCatchLog = "ignore: catch of a pitch the batter hit first";
        IEnumerator RecallStep(int number)
        {
            if (!Equals(Call(MainBall(LocalId), "ConfirmedHolderId"), 0)) yield return FreeBall(number);
            MovePlayer(catcherId, catcherSpot, catcherSpot + (home - catcherSpot));
            Hands(catcherId, catcherHands);
            var heardBefore = Clients.ToDictionary(id => id, id => heard[id].Count);
            var reviewsBefore = Clients.ToDictionary(id => id, id => (int)Call(Engine(id), "GetNoteTotal"));
            stepFindings.Clear();
            contactServerTime = 0;
            hitShown = new Dictionary<int, double>();
            catcherShown = new Dictionary<int, double>();
            pitchShown = new Dictionary<int, double>();
            catcherFollowing = false;
            catcherSawPitch = false;
            zonePassedOnBatter = 0;
            lastBatterPitchSample = null;
            batterPitchSampled = false;
            lineageAtStart = Clients.ToDictionary(id => id, id => Lineage(MainBall(id)));
            stepObserved = true;
            catcherStep = RecallCatcherStepSeconds;
            catcherPhase = CatcherPhase.Armed;
            ResetFlight();
            recallLinks = true;

            HandPitch(number, false, 18.44f, 30f);
            var batterBall = MainBall(batterId);
            bool Reached() => ShowsStepPitch(batterId) && (bool)Call(batterBall, "PitchFlightUnsettled") && !(bool)Call(batterBall, "BattedFlight")
                && ReachedContactPoint(NormalLead);
            yield return SoftAwait(() => Reached() || (ShowsStepPitch(batterId) && !Equals(Call(batterBall, "ConfirmedHolderId"), 0)), 10);
            double recallTime = 0, converged = 0;
            var staleCatches = new List<string>();
            void OnLog(string message, string stack, LogType type)
            {
                if (recallTime > 0 && message.StartsWith("BallNetwork[diag]") && message.Contains(StaleCatchLog)) staleCatches.Add(message);
            }
            bool Converged() => Clients.All(id => Equals(Call(MainBall(id), "ConfirmedHolderId"), thirdId)) &&
                Clients.All(id => (MainBall(id).transform.position - MainBall(thirdId).transform.position).magnitude <= RecallPlaceTolerance);
            Application.logMessageReceived += OnLog;
            try {
            if (!Reached())
                stepFindings.Add($"the batter's pitch never reached the contact point on its client (holder {Call(batterBall, "ConfirmedHolderId")})");
            else
            {
                yield return Contact(number, Step.FairGrounder, NormalLead, soft: true);
                yield return SoftAwait(() => Networking.GetServerTimeInSeconds() >= contactServerTime + RecallAfterHitSeconds, 5);
                Record($"pitch {number} before the recall", "-", string.Join(" | ", Clients.Select(id => $"{id}{Role(id)}: {FinalState(id)}")) +
                    $"; owner {Networking.GetOwner(MainBall(LocalId).gameObject)?.playerId}");
                recallTime = Networking.GetServerTimeInSeconds();
                bool recalled = (bool)Call(MainBall(thirdId), "RecallToLocalGlove", recallTime);
                Record($"pitch {number}: the pitcher (player {thirdId}) recalls the ball", "accepted", $"{recalled} at {recallTime:0.000}, {recallTime - contactServerTime:0.000} s after the contact");
                if (!recalled) stepFindings.Add("the pitcher's recall was refused on its client");
            }
            // The catcher's own sequence ends (its hold, or its transfer and throw), then its late data arrives.
            bool Watch(Func<bool> done)
            {
                if (recallTime > 0 && converged == 0 && Converged()) converged = Networking.GetServerTimeInSeconds();
                return done();
            }
            yield return SoftAwait(() => Watch(() => catcherPhase == CatcherPhase.Done && (converged > 0 || Networking.GetServerTimeInSeconds() >= recallTime + RecallConvergeSeconds + 0.5)),
                RecallCatcherStepSeconds * 3 + 4);
            double settleUntil = Networking.GetServerTimeInSeconds() + CatcherDataSeconds + HitDataSeconds + 2.0;
            yield return SoftAwait(() => Watch(() => Networking.GetServerTimeInSeconds() >= settleUntil), CatcherDataSeconds + HitDataSeconds + 3.0);
            if (catcherPhase != CatcherPhase.Done)
                stepFindings.Add($"the catcher's own sequence stopped at {catcherPhase} (the scenario's catch behind the plate did not happen)");
            recallLinks = false;
            yield return AwaitSeconds(2.0);
            } finally { Application.logMessageReceived -= OnLog; }
            stepObserved = false;
            catcherPhase = CatcherPhase.Idle;
            catcherStep = CatcherStepSeconds;

            var verdicts = new List<string>();
            if (!catcherShown.ContainsKey(catcherId)) verdicts.Add("scenario: the catcher's client never caught the pitch");
            else if (contactServerTime > 0 && catcherShown[catcherId] < contactServerTime) verdicts.Add("scenario: the catcher caught the pitch before the contact");
            if (contactServerTime > 0 && !hitShown.ContainsKey(catcherId)) verdicts.Add("the catcher's client never showed the batted ball");
            foreach (var id in Clients)
                if (id != catcherId && contactServerTime > 0 && !hitShown.ContainsKey(id)) verdicts.Add($"player {id} never showed the batted ball");
            if (Clients.Select(FinalState).Distinct().Count() != 1) verdicts.Add("the clients ended on different states");
            foreach (var id in Clients)
                if (!Equals(Call(MainBall(id), "ConfirmedHolderId"), thirdId)) verdicts.Add($"player {id} ended on {FinalState(id)}, not the pitcher's recall (holder {thirdId})");
            // #15: the same holder and place within RecallConvergeSeconds, and it stays so; no stale catch refused.
            string places = string.Join(" | ", Clients.Select(id => $"{id}: {MainBall(id).transform.position.ToString("F2")}"));
            if (recallTime > 0 && (converged == 0 || converged - recallTime > RecallConvergeSeconds))
                verdicts.Add($"#15: the clients {(converged == 0 ? "never showed" : $"took {converged - recallTime:0.000} s to show")} the pitcher holding the ball at one place (limit {RecallConvergeSeconds:0.0} s)");
            if (recallTime > 0 && !Converged()) verdicts.Add($"#15: the clients ended on different holders or places ({places})");
            if (staleCatches.Count > 0) verdicts.Add($"#15: {staleCatches.Count} state(s) refused after the recall as \"{StaleCatchLog}\" (first: {staleCatches[0]})");
            verdicts.AddRange(stepFindings);
            foreach (var id in Clients)
            {
                string reviews = ReviewsSince(id, reviewsBefore[id]);
                if (reviews.Length > 0) verdicts.Add($"player {id} engine notes {reviews}");
            }

            string Timed(Dictionary<int, double> shown, int id) => shown.TryGetValue(id, out var t) ? (t - contactServerTime).ToString("+0.000;-0.000") : "-";
            string line = $"pitch {number} batter {batterId} pitcher {thirdId} {race} {catcherPlay}: contact {contactServerTime:0.000}, recall {(recallTime > 0 ? (recallTime - contactServerTime).ToString("+0.000") : "-")}; " +
                string.Join(" | ", Clients.Select(id => $"{id}{Role(id)}: [{CallsTimed(id, heardBefore[id], contactServerTime)}] pitch {Timed(pitchShown, id)} hit {Timed(hitShown, id)} catcher {Timed(catcherShown, id)} " +
                    $"final {FinalState(id)} local hold {Call(MainBall(id), "LocalHoldState")}")) +
                $"; owner {Networking.GetOwner(MainBall(LocalId).gameObject)?.playerId}; converged {(converged > 0 ? (converged - recallTime).ToString("+0.000") : "-")} after the recall; places {places} -> " + (verdicts.Count == 0 ? "ok" : "FAIL " + string.Join("; ", verdicts));
            result.steps.Add(line);
            Record($"pitch {number} verdict", "ok", verdicts.Count == 0 ? "ok" : string.Join("; ", verdicts));
            if (verdicts.Count > 0) failures.Add(line);
            Save();
        }

        // ---------------------------------------------------------------- issue #19: the batter's snapshots never arrive

        // One pitch: the catcher catches behind the plate CatchAfterContact-style while the batter
        // hits a fair grounder; no snapshot of the batter's ball arrives anywhere.
        IEnumerator HitSnapshotLost(Batter batter)
        {
            yield return SetUpCatcher();
            Record("links (HitSnapshotLost)", "-", "as CatchAfterContact; every snapshot of the main ball sent by the batter during the step is dropped");
            hitSnapshotLost = true;
            hitSnapshotsDropped = 0;
            NetSim.Instance.Transport.Logged += DelayLinks;
            try
            {
                using (pose = new ScenarioPose())
                using (new LaggingClock(() => ExecutingClient() == batterId, BatterClockLag))
                {
                    yield return SetUpSegment(PitchSource.Hand, batter);
                    race = Race.CatchAfterContact;
                    catcherPlay = CatcherPlay.Catch;
                    yield return CatcherStep(1, Step.FairGrounder);
                    Record("snapshots of the batter's ball dropped", "> 0", hitSnapshotsDropped.ToString());
                }
            }
            finally
            {
                NetSim.Instance.Transport.Logged -= DelayLinks;
                hitSnapshotLost = false;
                catcherPhase = CatcherPhase.Idle;
                stepObserved = false;
            }
            Finish();
        }

        IEnumerator HitDroppedThenRecall(Batter batter, CatcherPlay play)
        {
            yield return SetUpCatcher();
            Record("links (HitDroppedThenRecall)", "-", $"no clock lag; ownership at once; batter -> catcher data {HitDataSeconds * 1000:0} ms; catcher -> batter data {CatcherDataSeconds * 1000:0} ms; " +
                $"recall {RecallAfterHitSeconds:0.0} s after the contact; the catcher waits {RecallCatcherStepSeconds:0.0} s before each move");
            race = Race.HitDroppedThenRecall;
            recallLinks = false;
            NetSim.Instance.Transport.Logged += DelayLinks;
            try
            {
                using (pose = new ScenarioPose())
                {
                    yield return SetUpSegment(PitchSource.Hand, batter);
                    catcherPlay = play;
                    yield return RecallStep(1);
                }
            }
            finally
            {
                NetSim.Instance.Transport.Logged -= DelayLinks;
                recallLinks = false;
                catcherStep = CatcherStepSeconds;
                catcherPhase = CatcherPhase.Idle;
                stepObserved = false;
            }
            Finish();
        }
    }
}
