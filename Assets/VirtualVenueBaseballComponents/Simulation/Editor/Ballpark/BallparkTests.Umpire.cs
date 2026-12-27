using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // F1: the practice umpire on the main field (practice-umpire.md), played as one continuous
    // plate-appearance scenario: practice resets the count after an out, a walk or a fair ball, so
    // every ruling can follow the previous one in the same world.
    //
    // Roles: the batter (master or remote) stands in the main BatterBoxLeft with no bat (no swing);
    // the batting pitcher's Owner (the batter or the other player) runs it from the Main Menu's BP
    // tab, one pitch per START (STOP after the release). The machine throws strikes only, so a ball
    // is a hand pitch by the other player (the Ball's pitch API with that player's lineage). The
    // batter's contacts are fed to the Ball on the batter's client, from the ball's own motion
    // history (BatContact's inputs). The other player fields the fly with a glove from the locker.
    //
    // Every pitch is checked on every client: the calls in order (UmpireCall), the practice count,
    // both screens' CountDisplay lamps (their colours, followed every frame), the OUT effect on the
    // player put out, and the timing of calls and lamps against the event that decides the
    // ruling: never before it, the clients close together, none too late. A failed check is
    // recorded and the scenario goes on, the next step expecting from the count every client
    // shows; the case fails at the end if any step failed. Clients that disagree on the count
    // end it there.
    public partial class BallparkTests
    {
        const int CallBall = 2, CallStrike = 3, CallStrikeThree = 4, CallFoul = 5, CallFair = 6, CallOut = 7, CallWalk = 10;
        const int EffectOut = 1;
        const float BaseDistance = 27.43f;

        protected enum Step
        {
            Strike, Ball,
            FoulGrounderOut, FoulStopsBeforeFirst, FoulFlyOutfield, FoulLinerPastFirst, BuntFoulStops,
            FairGrounder, FlyCaught,
            HomeRunCenter, HomeRunLeftPole, HomeRunRightPole,
            BuntFair,
        }

        protected enum Batter { Master, Remote }
        protected enum Owner { Batter, Other }

        // ---------------------------------------------------------------- cases

        // Every ruling of one plate appearance after another. The bunt foul with two strikes is the
        // user's spec, which the umpire does not implement yet: expected to fail at that step.
        static readonly Step[] PlateAppearance =
        {
            Step.Strike, Step.Ball, Step.Strike,                                        // 0-1, 1-1, 1-2
            Step.FoulGrounderOut, Step.FoulStopsBeforeFirst, Step.FoulFlyOutfield,      // fouls at two strikes: 1-2
            Step.Strike,                                                                // strikeout: 0-0
            Step.Ball, Step.Ball, Step.Ball, Step.Ball,                                 // walk: 0-0
            Step.Ball, Step.Strike, Step.FairGrounder,                                  // fair: 0-0
            Step.Strike, Step.Strike, Step.BuntFoulStops,                               // bunt foul at two strikes: strikeout
            Step.FairGrounder,                                                          // 0-0 whatever the bunt did
            Step.Strike, Step.FlyCaught,                                                // fly caught: OUT, 0-0
            Step.Strike, Step.HomeRunCenter,                                            // over the centre fence: 0-0
            Step.Ball, Step.HomeRunLeftPole,                                            // off the left-field (3B) pole: 0-0
            Step.Strike, Step.HomeRunRightPole,                                         // off the right-field (1B) pole: 0-0
        };

        // Run All plays four of the eight combinations: every pair of the three factors (network,
        // batter, machine Owner) appears in one of them. The other four are MilestoneOnly. Each case
        // first checks the machine's START and STOP with nobody in the box (MachineStartStop).
        [Category("Umpire"), ScenarioSeconds(840)] public IEnumerator F1_S1_PlateAppearance_MasterBats_OwnMachine() => Umpire(Net.Agreement, Batter.Master, Owner.Batter);
        [Category("Umpire"), ScenarioSeconds(840), MilestoneOnly] public IEnumerator F1_S1_PlateAppearance_MasterBats_OtherMachine() => Umpire(Net.Agreement, Batter.Master, Owner.Other);
        [Category("Umpire"), ScenarioSeconds(840), MilestoneOnly] public IEnumerator F1_S1_PlateAppearance_RemoteBats_OwnMachine() => Umpire(Net.Agreement, Batter.Remote, Owner.Batter);
        [Category("Umpire"), ScenarioSeconds(840)] public IEnumerator F1_S1_PlateAppearance_RemoteBats_OtherMachine() => Umpire(Net.Agreement, Batter.Remote, Owner.Other);
        [Category("Umpire"), ScenarioSeconds(1090), MilestoneOnly] public IEnumerator F1_S2_PlateAppearance_MasterBats_OwnMachine() => Umpire(Net.Latency, Batter.Master, Owner.Batter);
        [Category("Umpire"), ScenarioSeconds(1090)] public IEnumerator F1_S2_PlateAppearance_MasterBats_OtherMachine() => Umpire(Net.Latency, Batter.Master, Owner.Other);
        [Category("Umpire"), ScenarioSeconds(1090)] public IEnumerator F1_S2_PlateAppearance_RemoteBats_OwnMachine() => Umpire(Net.Latency, Batter.Remote, Owner.Batter);
        [Category("Umpire"), ScenarioSeconds(1090), MilestoneOnly] public IEnumerator F1_S2_PlateAppearance_RemoteBats_OtherMachine() => Umpire(Net.Latency, Batter.Remote, Owner.Other);

        // A contact around the judging plane whose hit reaches the umpire late (reported on device:
        // STRIKE or BALL called first, then the batted ball flies). A pitch that was hit is never
        // called a strike or a ball: only FAIR or FOUL. lead: seconds before (+) or after (-) the
        // ball's centre crosses the judging plane on the batter's client.
        static readonly (Step step, bool outside, double lead)[] LateContacts =
        {
            (Step.FairGrounder, false, 0.05), (Step.FairGrounder, false, 0.0), (Step.FairGrounder, false, -0.03),
            (Step.FairGrounder, false, -0.06), (Step.FairGrounder, true, 0.0), (Step.FoulLinerPastFirst, false, 0.0),
        };

        [Category("LateContact"), ScenarioSeconds(360)] public IEnumerator F1_S1_LateContact_MasterBats() => LateContact(Net.Agreement, Batter.Master);
        [Category("LateContact"), ScenarioSeconds(360)] public IEnumerator F1_S1_LateContact_RemoteBats() => LateContact(Net.Agreement, Batter.Remote);
        [Category("LateContact"), ScenarioSeconds(480)] public IEnumerator F1_S2_LateContact_MasterBats() => LateContact(Net.Latency, Batter.Master);
        [Category("LateContact"), ScenarioSeconds(480)] public IEnumerator F1_S2_LateContact_RemoteBats() => LateContact(Net.Latency, Batter.Remote);

        // Ahead of the plane (metres per second of lead) where a plate-appearance contact is taken.
        const double NormalLead = 0.03;

        // ---------------------------------------------------------------- timing bounds

        // A call or a lamp change may not come before its deciding event (one editor frame of
        // slack), the clients' first calls of a step may differ by at most Spread, and nothing may
        // come later than Late after the deciding event. The engine waits decisionDelaySeconds
        // (0.5) and the remote client gets the ruling one sync later (S2: 100-500 ms).
        const double EarlySlack = 0.05;
        // linkAllowance: a delay a case puts on purpose on one link (F5) reaches the calls and lamps too.
        double linkAllowance;
        double Spread(Net condition) => (condition == Net.Latency ? 1.5 : 1.0) + linkAllowance;
        double Late(Net condition) => (condition == Net.Latency ? 3.0 : 2.0) + linkAllowance;
        // A step's next call (OUT after STRIKE THREE) follows within the call spacing.
        const double FollowingCallSeconds = 4.0;

        // ---------------------------------------------------------------- the scenario's state

        Net condition;
        int batterId, otherId, ownerId;
        int handNumber;
        bool gloveOn;
        readonly List<string> failures = new List<string>();
        UdonBehaviour[] displays;
        ScenarioPose pose;

        IEnumerable<int> Clients => PlayerIds;

        UdonBehaviour UmpireCall(int id) => At("MatchManager/UmpireCall", "UmpireCallBehaviour", id);
        UdonBehaviour CallEffect(int id) => At("MatchManager/UmpireCallEffect", "UmpireCallEffectBehaviour", id);
        UdonBehaviour Practice(int id) => At("MatchManager/PracticeState", "PracticeGameStateBehaviour", id);
        UdonBehaviour Engine(int id) => At("MatchManager", "UmpireEngineBehaviour", id);
        UdonBehaviour Presentation(int id) => At("MatchManager/Presentation", "MatchPresentationBehaviour", id);

        // UmpireEngineBehaviour.Note* codes (default rulings and dropped rulings), for the step lines.
        static readonly string[] ReviewNames = { "", "NoPitchResult", "ContactUnconfirmed", "NoCrossing", "PitchNotAccepted",
            "ThirdStrikeUnknown", "CatchGroundOrder", "FairFoulUnknown", "OutOfPlay", "HoldUnverifiable", "ForceContested",
            "TagContested", "MissedBase", "Passing", "AfterCaughtFly", "Overrun", "RunnerConflict", "PendingTimeout",
            "ManualPitchRuling", "RulingRefused", "PitchOverlap", "HitMismatch", "GroundUnknown", "TouchUnknown", "SwingUnknown", "RetouchContested" };

        // The notes the engine wrote on a client since 'total' (its running note total): every default
        // ruling and every dropped ruling. Any of them fails the scenario.
        string ReviewsSince(int id, int total)
        {
            var engine = Engine(id);
            int raised = (int)Call(engine, "GetNoteTotal") - total;
            int shown = Math.Min(raised, (int)Call(engine, "GetNoteCount"));
            return string.Join(" ", Enumerable.Range(0, shown).Reverse().Select(i =>
            {
                int code = (int)Call(engine, "GetNoteField", i, 0);
                return $"{(code > 0 && code < ReviewNames.Length ? ReviewNames[code] : code.ToString())}({Call(engine, "GetNoteField", i, 1)},{Call(engine, "GetNoteField", i, 2)})";
            }));
        }
        // Diagnostics (information only) for a NoPitchResult note: where the batter's pitch result went.
        string PitchEventDiag(int id, int total)
        {
            var engine = Engine(id);
            int raised = (int)Call(engine, "GetNoteTotal") - total;
            int shown = Math.Min(raised, (int)Call(engine, "GetNoteCount"));
            var parts = new List<string>();
            foreach (int i in Enumerable.Range(0, shown))
            {
                if ((int)Call(engine, "GetNoteField", i, 0) != 1) continue;
                int pitcher = (int)Call(engine, "GetNoteField", i, 1), number = (int)Call(engine, "GetNoteField", i, 2);
                var reporter = At(MainRig + "/HomePlate/UmpirePitchReporter", "UmpirePitchReporterBehaviour", batterId);
                parts.Add($"diag {pitcher},{number}: reporter reports {reporter.GetProgramVariable("_reports")} unrecorded {reporter.GetProgramVariable("_unrecorded")} last {reporter.GetProgramVariable("_reportedPitcher")},{reporter.GetProgramVariable("_reportedNumber")}");
                var collector = In(PlayerProgram(Player(batterId), "PlayerEventCollectorBehaviour"), batterId);
                var ev = (int[])collector.GetProgramVariable("_events");
                var times = (double[])collector.GetProgramVariable("_eventTimes");
                var status = (int[])collector.GetProgramVariable("_status");
                var reason = (int[])collector.GetProgramVariable("_invalidReason");
                int stride = ev.Length / times.Length;
                parts.Add($"{flightFirstSeen}; {crossingSnap}; {crossingSnapLate}; now {CrossingState()}");
                parts.Add($"collector refusedNoPlay {collector.GetProgramVariable("_refusedNoPlay")} evicted {collector.GetProgramVariable("_evictedUnassigned")}");
                for (int k = 0; k < times.Length; k++)
                    if (ev[k * stride + 3] == pitcher && ev[k * stride + stride - 1] == number)
                        parts.Add($"slot {k}: play {ev[k * stride]} seq {ev[k * stride + 1]} status {status[k]} invalid {reason[k]} time {times[k]:0.000}");
                foreach (int c in Clients)
                {
                    var practice = Practice(c);
                    var play = (int[])practice.GetProgramVariable("_play");
                    var playTimes = (double[])practice.GetProgramVariable("_playTimes");
                    var previous = (int[])practice.GetProgramVariable("_previous");
                    var previousTimes = (double[])practice.GetProgramVariable("_previousTimes");
                    parts.Add($"client {c} play {play[0]} start {playTimes[0]:0.000} previous {previous[0]} at {previousTimes[0]:0.000}");
                }
                var receiver = At("MatchManager/EventReceiver", "MatchEventReceiverBehaviour", LocalId);
                var log = (int[])receiver.GetProgramVariable("_log");
                var logTimes = (double[])receiver.GetProgramVariable("_logTimes");
                int ls = log.Length / logTimes.Length;
                for (int k = 0; k < logTimes.Length; k++)
                    if (log[k * ls + 4] == pitcher)
                        parts.Add($"receiver log {k}: [{string.Join(",", log.Skip(k * ls).Take(ls))}] at {logTimes[k]:0.000}");
                parts.Add($"receiver results [{string.Join(",", (int[])receiver.GetProgramVariable("_resultCounts"))}] last {receiver.GetProgramVariable("_lastResult")}");
            }
            return string.Join("; ", parts);
        }

        UdonBehaviour MainZone(int id) => At(MainRig + "/HomePlate", "StrikeZoneBehaviour", id);
        UdonBehaviour MainCrossing(int id) => At(MainRig + "/HomePlate/PitchCrossing", "PitchCrossingBehaviour", id);
        UdonBehaviour MainBox(int id) => At(MainRig + "/HomePlate/BatterBoxLeft", "BatterBoxBehaviour", id);

        static UdonBehaviour[] CountDisplays() => SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(r => r.GetComponentsInChildren<UdonBehaviour>(true))
            .Where(u => u.programSource && u.programSource.name == "CountDisplayBehaviour").ToArray();

        static VRCPlayerApi Player(int id) => VRCPlayerApi.GetPlayerById(id);

        // ---------------------------------------------------------------- observers (every frame)

        protected struct Heard
        {
            public int value;
            public double serverTime;
        }

        // Per client: the calls heard (UmpireCall's played count) and, per screen, the count its
        // lamps show whenever it changes.
        Dictionary<int, List<Heard>> heard;
        Dictionary<int, int> playedSeen;
        Dictionary<(int client, int display), List<(string count, double serverTime)>> lamps;
        int missedCalls;
        // Per client: each effect shown, read in the frame it appears (a slot lives only about 2 s):
        // the player and kind of its slot and how far the slot is from that player.
        Dictionary<int, List<(int player, int kind, float distance)>> effectsShown;
        Dictionary<int, int> effectsSeen;
        // Per client: the batter's Bat contact sound (its FeedbackImpactAudio contact source in
        // that client's copy) each time it starts: when, and which clip. Only the remote-hit path
        // plays it in these scenarios: the test applies contacts directly, not through BatContact,
        // so the batter's own local contact sound is not exercised.
        Dictionary<int, UdonBehaviour> contactEffects;
        Dictionary<int, List<(double serverTime, string clip)>> contactSounds;
        Dictionary<int, (bool playing, float time, Vector3 position)> contactAudioSeen;
        // Per client: each match presentation played (MatchPresentation's played count rising):
        // when, which effect, and the clip its audio source then plays.
        Dictionary<int, List<(double serverTime, int effect, string clip)>> presentations;
        Dictionary<int, int> presentedSeen;
        // The current step's contact on the batter's client, for the sound check.
        double contactServerTime;
        Vector3 contactPosition;
        float contactSpeedKmh;
        bool contactBunt;

        void StartObserving()
        {
            heard = Clients.ToDictionary(id => id, id => new List<Heard>());
            playedSeen = Clients.ToDictionary(id => id, id => (int)Call(UmpireCall(id), "GetPlayedCount"));
            lamps = new Dictionary<(int, int), List<(string, double)>>();
            missedCalls = 0;
            effectsShown = Clients.ToDictionary(id => id, id => new List<(int, int, float)>());
            effectsSeen = Clients.ToDictionary(id => id, id => (int)Call(CallEffect(id), "GetShownCount"));
            contactEffects = Clients.ToDictionary(id => id, id => BatContactEffects(id));
            contactSounds = Clients.ToDictionary(id => id, id => new List<(double, string)>());
            contactAudioSeen = Clients.ToDictionary(id => id, id => AudioState(ContactAudio(id)));
            presentations = Clients.ToDictionary(id => id, id => new List<(double, int, string)>());
            presentedSeen = Clients.ToDictionary(id => id, id => (int)Call(Presentation(id), "GetPlayedCount"));
            StartCrowdObserving();
            StartMovieObserving();
        }

        // The batter's Bat's contact effects (the UdonBehaviour its 'vvbcBatContactEffects' names,
        // as BallBehaviour.PlayBatContactAudio finds it) in a client's copy.
        UdonBehaviour BatContactEffects(int id)
        {
            var bat = Networking.GetPlayerObjects(Player(batterId)).Where(g => g)
                .SelectMany(g => g.GetComponentsInChildren<UdonBehaviour>(true))
                .Single(u => u.GetProgramVariableType("vvbcBatContactEffects") != null);
            return (UdonBehaviour)In(bat, id).GetProgramVariable("vvbcBatContactEffects");
        }

        AudioSource ContactAudio(int id) => contactEffects[id] ? (AudioSource)contactEffects[id].GetProgramVariable("contactAudio") : null;

        static (bool, float, Vector3) AudioState(AudioSource audio) =>
            audio ? (audio.isPlaying, audio.time, audio.transform.position) : (false, 0f, Vector3.zero);

        // Where each player was over the last half second. Another client sees a running player
        // where it was a sync delay ago, and its effect follows that copy: an effect is over its
        // player when it is near any of these positions.
        readonly Dictionary<int, List<(double time, Vector3 position)>> recentPositions = new Dictionary<int, List<(double, Vector3)>>();

        void RememberPosition(int id, double now)
        {
            if (!recentPositions.TryGetValue(id, out var list)) recentPositions[id] = list = new List<(double, Vector3)>();
            list.Add((now, PositionOf(id)));
            list.RemoveAll(e => now - e.time > 0.5);
        }

        float RecentDistance(int id, Vector3 at, double now)
        {
            float best = Flat(at - PositionOf(id)).magnitude;
            if (recentPositions.TryGetValue(id, out var list))
                foreach (var e in list) best = Mathf.Min(best, Flat(at - e.position).magnitude);
            return best;
        }

        protected override void Tick()
        {
            if (heard != null)
            {
                double now = Networking.GetServerTimeInSeconds();
                foreach (var id in Clients) RememberPosition(id, now);
                foreach (var id in Clients)
                {
                    var calls = UmpireCall(id);
                    int played = (int)Call(calls, "GetPlayedCount");
                    if (played != playedSeen[id])
                    {
                        // Two calls in one editor frame would hide the first: calls are spaced, so count it.
                        if (played > playedSeen[id] + 1) missedCalls += played - playedSeen[id] - 1;
                        playedSeen[id] = played;
                        var call = new Heard { value = (int)Call(calls, "GetLastCall"), serverTime = now };
                        heard[id].Add(call);
                        Record($"player {id} hears {CallName(call.value)}", "-", now.ToString("0.000"));
                    }
                    for (int d = 0; d < displays.Length; d++)
                    {
                        string shown = LampCount(In(displays[d], id));
                        if (!lamps.TryGetValue((id, d), out var list)) lamps[(id, d)] = list = new List<(string, double)>();
                        if (list.Count == 0 || list[list.Count - 1].count != shown) list.Add((shown, now));
                    }
                    var effect = CallEffect(id);
                    int effects = (int)Call(effect, "GetShownCount");
                    if (effects != effectsSeen[id])
                    {
                        effectsSeen[id] = effects;
                        var slots = (Transform[])effect.GetProgramVariable("slots");
                        // The newest slot: the one holding a player with the latest end time.
                        var ends = (float[])effect.GetProgramVariable("_slotEnd");
                        int newest = Enumerable.Range(0, slots.Length).Where(i => (int)Call(effect, "GetSlotPlayer", i) != 0)
                            .OrderByDescending(i => ends[i]).DefaultIfEmpty(-1).First();
                        if (newest < 0) effectsShown[id].Add((0, 0, float.NaN));
                        else
                        {
                            int player = (int)Call(effect, "GetSlotPlayer", newest);
                            effectsShown[id].Add((player, (int)Call(effect, "GetSlotKind", newest),
                                RecentDistance(player, slots[newest].position, now)));
                        }
                        Record($"player {id} shows an effect", "-", string.Join(", ", effectsShown[id].Last()));
                    }
                    // A Play: the source starts or restarts (its time goes back).
                    var audio = ContactAudio(id);
                    var state = AudioState(audio);
                    var seen = contactAudioSeen[id];
                    if (audio && state.Item1 && (!seen.playing || state.Item2 + 0.01f < seen.time))
                    {
                        string clip = audio.clip ? audio.clip.name : "(none)";
                        contactSounds[id].Add((now, clip));
                        Record($"player {id} plays the batter's contact sound", "-", $"{clip} at {now:0.000}");
                    }
                    contactAudioSeen[id] = state;
                    var presentation = Presentation(id);
                    int presented = (int)Call(presentation, "GetPlayedCount");
                    if (presented != presentedSeen[id])
                    {
                        for (int i = presentedSeen[id]; i < presented; i++)
                        {
                            // The sound is the crowd's reaction, queued for the next frame (CrowdBehaviour).
                            var crowd = presentation.GetProgramVariable("crowd") as UdonBehaviour;
                            int reaction = crowd ? (int)Call(crowd, "GetPendingReaction") : 0;
                            if (reaction == 0 && crowd) reaction = (int)Call(crowd, "GetCurrentReaction");
                            string clip = reaction == CrowdReactionHomeRun ? HomeRunReaction : reaction == 0 ? "(silent)" : "reaction " + reaction;
                            presentations[id].Add((now, (int)Call(presentation, "GetLastEffect"), clip));
                            Record($"player {id} plays a match presentation", "-", $"effect {presentations[id].Last().effect}, {clip} at {now:0.000}");
                        }
                        presentedSeen[id] = presented;
                    }
                    TickCrowd(id, now);
                    TickMovies(id, now);
                }
            }
            if (trackingFlight && trackedBall) TrackFlight();
            if (runnerDisplays != null) TickFielding();
            if (baseLamps != null) TickBaseLamps();
            TickCatcher();
            TickMatch();
            ObserveStep();
        }

        // B-S-O as a display's lamps show it: the lamps lit in their 'on' colour.
        static string LampCount(UdonBehaviour display)
        {
            int Lit(string lampsName, string onName)
            {
                var images = (Image[])display.GetProgramVariable(lampsName);
                var on = (Color)display.GetProgramVariable(onName);
                return images.Count(i => i && i.color == on);
            }
            return $"{Lit("ballLamps", "ballOn")}-{Lit("strikeLamps", "strikeOn")}-{Lit("outLamps", "outOn")}";
        }

        static string CallName(int call)
        {
            switch (call)
            {
                case CallBall: return "BALL";
                case CallStrike: return "STRIKE";
                case CallStrikeThree: return "STRIKE THREE";
                case CallFoul: return "FOUL";
                case CallFair: return "FAIR";
                case CallOut: return "OUT";
                case CallWalk: return "BALL FOUR";
                case CallSafe: return "SAFE";
                case CallPlay: return "PLAY";
                case CallPlayBall: return "PLAY BALL";
                case CallTime: return "TIME";
            }
            return "call " + call;
        }

        // ---------------------------------------------------------------- field geometry

        Vector3 home, first, third;
        // The foul poles (left field: the third-base side) and the height a pole counts at
        // (above the fence, below its top: UmpireEngine's pole exit).
        Vector3 leftPole, rightPole;
        float poleRadius, poleBottom, poleTop;

        float firstDistance, thirdDistance;

        void ReadField()
        {
            var geometry = At("Bases/FieldGeometry", "FairFoulFieldGeometryBehaviour");
            home = ((Transform)geometry.GetProgramVariable("homePlate")).position;
            first = ((Transform)geometry.GetProgramVariable("firstBase")).position;
            third = ((Transform)geometry.GetProgramVariable("thirdBase")).position;
            // Passing a base as the engine rules it (FairFoulRules.PastBase): the base points of the field geometry.
            firstDistance = Flat(first - home).magnitude;
            thirdDistance = Flat(third - home).magnitude;
            var poles = ((Transform[])geometry.GetProgramVariable("foulPoles")).Where(t => t).Select(t => t.position).ToArray();
            leftPole = poles.OrderByDescending(pole => AlongThirdLine(pole) - AlongFirstLine(pole)).FirstOrDefault();
            rightPole = poles.OrderByDescending(pole => AlongFirstLine(pole) - AlongThirdLine(pole)).FirstOrDefault();
            poleRadius = (float)geometry.GetProgramVariable("foulPoleRadius");
            poleBottom = (float)geometry.GetProgramVariable("foulPoleFenceHeight");
            poleTop = (float)geometry.GetProgramVariable("foulPoleHeight");
            Record("foul poles", "left (3B) / right (1B)", $"{leftPole} / {rightPole}, radius {poleRadius}, counted {poleBottom}-{poleTop} m");
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        bool Fair(Vector3 position)
        {
            Vector3 p = Flat(position - home), d1 = Flat(first - home), d3 = Flat(third - home);
            float side = Mathf.Sign(Vector3.Cross(d1, d3).y);
            return Vector3.Cross(d1, p).y * side >= 0f && Vector3.Cross(p, d3).y * side >= 0f;
        }

        float AlongFirstLine(Vector3 position) => Vector3.Dot(Flat(position - home), Flat(first - home).normalized);
        float AlongThirdLine(Vector3 position) => Vector3.Dot(Flat(position - home), Flat(third - home).normalized);

        // A line from home turned the given degrees into foul territory.
        Vector3 OutsideLine(Vector3 basePosition, Vector3 otherBase, float degrees)
        {
            Vector3 line = Flat(basePosition - home).normalized, other = Flat(otherBase - home).normalized;
            Vector3 outward = Vector3.Cross(Vector3.up, line);
            if (Vector3.Dot(outward, other) > 0f) outward = -outward;
            float a = degrees * Mathf.Deg2Rad;
            return (Mathf.Cos(a) * line + Mathf.Sin(a) * outward).normalized;
        }

        Vector3 OutsideFirstLine(float degrees) => OutsideLine(first, third, degrees);
        Vector3 CenterField => (Flat(first - home).normalized + Flat(third - home).normalized).normalized;
        Vector3 FielderSpot => home + CenterField * 10f;
        // Out of every batted ball's way: foul ground beside the third-base line, near home.
        Vector3 FielderBench => home + OutsideLine(third, first, 30f) * 12f;

        // ---------------------------------------------------------------- flight events

        // Ball events of the current step, on the master's ball (the umpire engine's client).
        double crossingTime, foulTime, groundTime, stopTime, passFirstTime, pastBaseTime, catchTime;
        bool trackingFlight;
        double slowSince;
        UdonBehaviour trackedBall;
        // The lineage the master's ball showed when the step began: only a newer pitch's flight counts.
        (int pitcher, int number) lineageBefore;

        (int, int) Lineage(UdonBehaviour ball) => ((int)Call(ball, "CurrentLineagePitcher"), (int)Call(ball, "CurrentLineageNumber"));

        // Info only: the batter client's crossing and reporter around the master's crossing (NoPitchResult diagnostics).
        string flightFirstSeen, crossingSnap, crossingSnapLate;
        // Info only: each flight (re)start and the first ground contact of the master's ball during the step.
        double settleTime, settleSince; float umpireSettleSpeed, umpireSettleSeconds;
        string flightLog = ""; object lastFlightSeq; bool loggedGrounded; string lastHoldKey; double lastBattedSample;
        string CrossingState()
        {
            string V(UdonBehaviour u, string f) => u && u.TryGetProgramVariable(f, out var v) ? $"{v}" : "?";
            var crossingB = MainCrossing(batterId); var ballB = MainBall(batterId);
            var reporterB = At(MainRig + "/HomePlate/UmpirePitchReporter", "UmpirePitchReporterBehaviour", batterId);
            var zoneT = (Transform)Call(MainZone(batterId), "PlateTransform");
            float along = Vector3.Dot(ballB.GetComponent<Rigidbody>().position - zoneT.position, zoneT.forward);
            return $"[{Networking.GetServerTimeInSeconds():0.000} batter ball {Lineage(ballB)} along {along:0.00} crossing tracking {V(crossingB, "tracking")} hasResult {V(crossingB, "hasResult")} notified {V(crossingB, "_resultNotified")} resultTime {V(crossingB, "resultTime")} contactEnded {V(crossingB, "contactEnded")} bounced {V(crossingB, "bounced")} plateWatch {V(crossingB, "_plateWatch")} listener {V(crossingB, "resultListener")}; reporter waiting {V(reporterB, "_waiting")} {V(reporterB, "_waitPitcher")},{V(reporterB, "_waitNumber")} rec {V(reporterB, "_recPending")} {V(reporterB, "_recPitcher")},{V(reporterB, "_recNumber")} reported {V(reporterB, "_reportedPitcher")},{V(reporterB, "_reportedNumber")} plate {V(reporterB, "_waitPlate")} deadline {V(reporterB, "_plateDeadline")} time {Time.time:0.000};" + string.Concat(Clients.Select(c => $" client {c} practice play {Call(Practice(c), "GetPlayId")} live {Call(Practice(c), "IsLive")} batter {Call(Practice(c), "GetBatterId")}/{V(Practice(c), "_batter")} occupant {V(MainZone(c), "occupantPlayerId")};")) + "]";
        }

        // Info only: who holds the master's pickup (VRC_Pickup.currentPlayer, ClientSim's helper) and the ball's pickup resolution.
        static string PickupProbe(UdonBehaviour ball)
        {
            var pickup = ball.GetComponent<VRC_Pickup>();
            var helper = ball.GetComponents<Component>().FirstOrDefault(c => c && c.GetType().Name == "ClientSimPickupHelper");
            var held = pickup ? pickup.currentPlayer : null;
            object isHeld = helper ? helper.GetType().GetMethod("IsHeld")?.Invoke(helper, null) : "-";
            return $"{(Utilities.IsValid(held) ? held.playerId : 0)}/{isHeld}/{(ball.TryGetProgramVariable("_pickupResolving", out var r) ? r : "?")}";
        }

        void TrackFlight()
        {
            double now = Networking.GetServerTimeInSeconds();
            var body = trackedBall.GetComponent<Rigidbody>();
            Vector3 position = body.position;
            var lineage = Lineage(trackedBall);
            if (lineage.Item2 <= 0 || lineage == lineageBefore) return;
            if (flightFirstSeen == null) flightFirstSeen = "first seen " + CrossingState();
            {
                object seq = trackedBall.GetProgramVariable("flightSequence");
                bool grounded = (bool)Call(trackedBall, "FlightGrounded");
                string holdKey = $"{trackedBall.GetProgramVariable("_acceptedKind")}/{trackedBall.GetProgramVariable("_acceptedPublisherId")}/{Call(trackedBall, "ConfirmedHolderId")}/{Call(trackedBall, "LocalHoldState")}/{body.isKinematic} pickup {PickupProbe(trackedBall)}";
                if (!Equals(seq, lastFlightSeq) || (grounded && !loggedGrounded) || holdKey != lastHoldKey)
                {
                    flightLog += $" [{now:0.000} seq {seq} origin {trackedBall.GetProgramVariable("_flightOrigin")} flying {trackedBall.GetProgramVariable("flying")} accepted {trackedBall.GetProgramVariable("_acceptedKind")}/{trackedBall.GetProgramVariable("_acceptedSequence")} at {position.ToString("F2")} v {body.velocity.ToString("F2")} grounded {grounded} kind/pub/holder/hold/kin {holdKey}]";
                    lastFlightSeq = seq; loggedGrounded = grounded; lastHoldKey = holdKey;
                }
            }
            if (crossingTime > 0 && crossingSnapLate == null && now - crossingTime > 0.3) crossingSnapLate = "late " + CrossingState();
            if (crossingTime == 0)
            {
                var plate = (Transform)Call(MainZone(LocalId), "PlateTransform");
                if (Vector3.Dot(position - plate.position, plate.forward) <= 0f) { crossingTime = now; crossingSnap = "at crossing " + CrossingState(); }
            }
            if (!(bool)Call(trackedBall, "BattedFlight")) return;
            // A late contact starts on or behind home's apex, outside the fair angle: only a ball a
            // metre farther from home than its contact point counts as foul.
            if (foulTime == 0 && !Fair(position) && Flat(position - home).magnitude > Flat(contactPosition - home).magnitude + 1f) foulTime = now;
            if (groundTime == 0 && (bool)Call(trackedBall, "FlightGrounded")) groundTime = now;
            if (passFirstTime == 0 && AlongFirstLine(position) >= firstDistance) passFirstTime = now;
            // Past first or third base along its line, as FairFoulRules.PastBase decides.
            if (pastBaseTime == 0 && (AlongFirstLine(position) >= firstDistance || AlongThirdLine(position) >= thirdDistance)) pastBaseTime = now;
            // Info only: a sample of the batted ball every half second.
            if (now - lastBattedSample >= 0.5 && flightLog.Length < 6000) { lastBattedSample = now; flightLog += $" ({now:0.00} {position.ToString("F2")} v {body.velocity.magnitude:0.00})"; }
            // At rest as the umpire decides a grounded ball's fair / foul: slower than its settleSpeed
            // for its settleSeconds (UmpireEngineBehaviour); the time is the start of that slow spell.
            if (settleTime == 0 && (bool)Call(trackedBall, "FlightGrounded"))
            {
                if (body.velocity.magnitude < umpireSettleSpeed) { if (settleSince == 0) settleSince = now; else if (now - settleSince >= umpireSettleSeconds) settleTime = settleSince; }
                else settleSince = 0;
            }
            if (stopTime == 0)
            {
                if (body.velocity.magnitude < 0.1f) { if (slowSince == 0) slowSince = now; else if (now - slowSince > 0.3) stopTime = slowSince; }
                else slowSince = 0;
            }
        }

        void ResetFlight()
        {
            crossingTime = foulTime = groundTime = stopTime = passFirstTime = pastBaseTime = catchTime = slowSince = 0;
            settleTime = settleSince = 0;
            umpireSettleSpeed = (float)Engine(LocalId).GetProgramVariable("settleSpeed");
            umpireSettleSeconds = (float)Engine(LocalId).GetProgramVariable("settleSeconds");
            trackedBall = MainBall(LocalId);
            flightFirstSeen = crossingSnap = crossingSnapLate = null;
            flightLog = ""; lastFlightSeq = null; loggedGrounded = false; lastHoldKey = null; lastBattedSample = 0;
            lineageBefore = Lineage(trackedBall);
            trackingFlight = true;
        }

        // ---------------------------------------------------------------- setting up the roles

        // machineChecks: before the batter steps in, the machine's Owner runs it through START and
        // STOP (MachineStartStop); with nobody in the box those pitches are no plate appearance.
        IEnumerator SetUpRoles(Net net, Batter batter, Owner owner, bool machineChecks = false)
        {
            condition = net;
            yield return Connect(net);
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning, Settle(net));
            batterId = batter == Batter.Master ? LocalId : RemoteId;
            otherId = batter == Batter.Master ? RemoteId : LocalId;
            ownerId = owner == Owner.Batter ? batterId : otherId;
            Record("roles", "-", $"batter {batterId}, machine owner {ownerId}, hand pitcher and fielder {otherId}");
            ReadField();
            displays = CountDisplays();
            Record("count displays", "2", displays.Length + ": " + string.Join(", ", displays.Select(d => d.transform.parent.name + "/" + d.name)));
            Assert.AreEqual(2, displays.Length, "the screens' CountDisplays");
            // The base-runner lamps, followed every frame (a home run never lights a base).
            tagFeedback = null;
            runnerDisplays = BaseRunnerDisplays();
            Record("base-runner displays", "2", runnerDisplays.Length + ": " + string.Join(", ", runnerDisplays.Select(d => d.transform.parent.name + "/" + d.name)));
            Assert.AreEqual(2, runnerDisplays.Length, "the screens' BaseRunnerDisplays");
            baseLamps = new Dictionary<(int, int), List<(int, double)>>();

            // The fielder waits off the field until the fly; then the batter steps in.
            MovePlayer(otherId, FielderBench, home);
            if (!machineChecks) yield return EnterBox(batterId);

            yield return OpenBattingPitcherPage(ownerId);
            yield return SetToggle(PitcherDisplay, true, ownerId);
            yield return Agree("DISPLAY ON: machine shown, knock off", v => v.machineShown && !v.knockShown && !v.pitcherRunning, Settle(net));
            if (machineChecks)
            {
                yield return MachineStartStop(ownerId, net);
                yield return EnterBox(batterId);
            }
            StartObserving();
        }

        void MovePlayer(int id, Vector3 position, Vector3 lookAt)
        {
            var look = Flat(lookAt - position);
            var rotation = Quaternion.LookRotation(look.sqrMagnitude > 0.01f ? look : Vector3.forward);
            if (id == LocalId) Networking.LocalPlayer.TeleportTo(position, rotation);
            else PuppetOf(id).Teleport(position, rotation);
        }

        Vector3 PositionOf(int id) => id == LocalId ? Networking.LocalPlayer.GetPosition() : PuppetOf(id).SimPosition;

        // The batter steps into the main BatterBoxLeft. ClientSim Net's puppets carry no collider,
        // so the remote batter's box gets the player trigger event VRChat sends for that player on
        // the batter's own client.
        IEnumerator EnterBox(int id)
        {
            var zone = MainZone(id);
            var box = Object(MainRig + "/HomePlate/BatterBoxLeft").GetComponentsInChildren<BoxCollider>(true).First();
            var spot = box.bounds.center - Vector3.up * box.bounds.extents.y;
            MovePlayer(id, spot, spot + zone.transform.forward);
            if (id != LocalId)
            {
                yield return null;
                MainBox(id).RunEvent("_onPlayerTriggerEnter", ("player", Player(id)));
            }
            yield return Await($"player {id} occupies the main box", () => Equals(Call(zone, "IsLocalOccupant"), true));
            yield return Await("every client knows the batter", () =>
                Clients.All(c => Equals(MainZone(c).GetProgramVariable("occupantPlayerId"), id)),
                () => string.Join(" | ", Clients.Select(c => $"{c}: {MainZone(c).GetProgramVariable("occupantPlayerId")}")), Settle(condition));
        }

        // ---------------------------------------------------------------- pitches

        // One pitch of the machine: its Owner presses START, and STOP once the batter's client released it.
        IEnumerator MachinePitch(int number)
        {
            yield return ReleaseMachinePitch(number);
            yield return MachineStopped(number);
        }

        // The same without the wait for the STOP to reach every client, which takes longer than the
        // pitch under S2 (issue #86). A contact is registered in 'released' (the batter's client just
        // released the pitch), and MachineStopped follows the contact.
        IEnumerator ReleaseMachinePitch(int number, Action released = null)
        {
            double before = View(batterId).releasedStart;
            yield return Click(PitcherStartStop, ownerId);
            yield return Await($"pitch {number}: machine released on the batter's client", () =>
            {
                double start = View(batterId).releasedStart;
                return start != 0 && !SameTime(start, before);
            }, () => $"released {View(batterId).releasedStart:0.000}, running {View(ownerId).pitcherRunning}", Settle(condition) + 15);
            released?.Invoke();
            yield return Click(PitcherStartStop, ownerId);
        }

        IEnumerator MachineStopped(int number) =>
            Await($"pitch {number}: machine stopped", () => Clients.All(id => !View(id).pitcherRunning), null, Settle(condition));

        // A hand pitch by the other player, from its own client: outside the zone for a ball.
        // distance and speed: where in front of the plate it leaves and how fast; a longer flight
        // is raised by the gravity drop so it still crosses at the zone's middle height.
        // Hand pitches leave from the mound: at 20 m/s (0.92 s) the pitch reaches the batter's
        // client before the judging plane even under S2's 500 ms worst case, so a contact at the
        // plane can be made there (from 4 m it always arrived past the plate).
        void HandPitch(int number, bool outside, float distance = 18.44f, float speed = 20f)
        {
            var zone = MainZone(batterId);
            var plate = (Transform)Call(zone, "PlateTransform");
            float height = ((float)Call(zone, "EffectiveTop") + (float)Call(zone, "EffectiveBottom")) * 0.5f;
            var release = plate.position + plate.forward * distance + plate.right * (outside ? 1.2f : 0f) + Vector3.up * (height + 0.1f);
            float flight = distance / speed;
            var velocity = -speed * plate.forward + (distance > 4f ? Vector3.up * (0.5f * -Physics.gravity.y * flight) : Vector3.zero);
            double releaseTime = Networking.GetServerTimeInSeconds();
            Pitch(MainBall(otherId), release, velocity, Vector3.zero, releaseTime,
                0, 0f, Vector3.zero, 0f, 0f, otherId, ++handNumber);
            Record($"pitch {number}: hand pitch by player {otherId}", outside ? "outside" : "inside", releaseTime.ToString("0.000"));
        }

        // The batter's pitch is 'lead' seconds or less before the judging plane on the batter's client.
        bool ReachedContactPoint(double lead) => ContactPointGap(lead) <= 0f;

        float ContactPointGap(double lead)
        {
            var ball = MainBall(batterId);
            var crossing = MainCrossing(batterId);
            if (!(bool)crossing.GetProgramVariable("tracking") && !(bool)crossing.GetProgramVariable("hasResult")) return float.PositiveInfinity;
            var forward = (Vector3)crossing.GetProgramVariable("_forward");
            float speed = Mathf.Max(1f, -Vector3.Dot(ball.GetComponent<Rigidbody>().velocity, forward));
            return PlaneDistance(crossing, ball.GetComponent<Rigidbody>().position) - (float)(speed * lead);
        }

        // A contact waiting for the ball, and then what became of it.
        class PlateContact
        {
            public int number;
            public Step step;
            public double lead, registered, server;
            public bool bunt, cancelled, applied, crossed, accepted;
            public Vector3 position, batted;
        }

        // The batter's contact where the ball's centre is 'lead' seconds before (+) or after (-) the
        // judging plane on the batter's client, from the ball's fixed-step history (BatContact's
        // own inputs): registers it, then waits until the ball got there and it was applied.
        IEnumerator Contact(int number, Step step, double lead, Vector3? battedVelocity = null, bool soft = false, int afterSequence = -1) =>
            ContactResult(RegisterContact(number, step, lead, battedVelocity, afterSequence), soft);

        // afterSequence: the batter's flight sequence before the pitch was released (its copy starts
        // later). when: what else the batter's ball has to show for the contact to be made.
        PlateContact RegisterContact(int number, Step step, double lead, Vector3? battedVelocity = null, int afterSequence = -1, Func<bool> when = null)
        {
            var ball = MainBall(batterId);
            var crossing = MainCrossing(batterId);
            var contact = new PlateContact { number = number, step = step, lead = lead,
                bunt = step == Step.BuntFoulStops || step == Step.BuntFair, registered = Networking.GetServerTimeInSeconds() };
            // The bat meets the ball inside the physics: on the first fixed step that reaches the
            // contact point, before the Ball samples that step (a frame here spans metres of the
            // pitch, and the batter's crossing would be reported first).
            FixedStepHook.Add(() =>
            {
                if (contact.cancelled) return true;
                // afterSequence: the batter's flight before this pitch, whose crossing result is not this pitch's.
                if (afterSequence >= 0 && (int)ball.GetProgramVariable("flightSequence") == afterSequence) return false;
                if (when != null && !when()) return false;
                if (!ReachedContactPoint(lead)) return false;
                var forward = (Vector3)crossing.GetProgramVariable("_forward");
                float speed = Mathf.Max(1f, -Vector3.Dot(ball.GetComponent<Rigidbody>().velocity, forward));
                int sequence = (int)ball.GetProgramVariable("flightSequence");
                var (time, at, velocity, spin) = HistoryAt(ball, crossing, (float)(speed * lead));
                contact.position = at;
                // Set before the batted flight is observed (Tick can run before this coroutine resumes):
                // the foul check measures from this contact, not the previous pitch's.
                contactPosition = at;
                contact.server = Networking.GetServerTimeInSeconds() - (Time.timeAsDouble - time);
                contact.crossed = (bool)crossing.GetProgramVariable("hasResult");
                contact.batted = battedVelocity ?? BattedVelocity(step, at);
                contact.accepted = (bool)Call(ball, "ApplyContactResult", sequence, time, at, velocity, spin,
                    contact.batted, Vector3.zero, batterId, contact.bunt ? 0.2f : 0.8f, contact.bunt);
                contact.applied = true;
                return true;
            });
            return contact;
        }

        // soft: a rejected contact is the step's finding (F5), not the end of the case.
        IEnumerator ContactResult(PlateContact contact, bool soft = false)
        {
            int number = contact.number;
            yield return Await($"pitch {number}: the batter's ball reaches the contact point", () => contact.applied,
                () => $"{ContactPointGap(contact.lead):0.00} m short of the contact point", 15);
            contactServerTime = contact.server;
            contactPosition = contact.position;
            contactSpeedKmh = contact.batted.magnitude * 3.6f;
            contactBunt = contact.bunt;
            Record($"pitch {number} contact registered before its time", "> 0 s", $"{contact.server - contact.registered:0.000} s");
            Record($"pitch {number} contact on the batter's client", $"{contact.step}, {contact.lead * 1000:0} ms before the plane",
                $"accepted {contact.accepted} at {contact.server:0.000}, the batter's crossing already reported {contact.crossed}");
            if (soft && !contact.accepted) stepFindings.Add($"pitch {number}: the batter's contact was rejected on its client");
            else Assert.That(contact.accepted, $"pitch {number}: the batter's contact was rejected");
            // A contact at or behind the judging plane (late contacts) sits on or behind home's apex,
            // outside the fair angle: the ruling goes by where the ball goes, so only record it.
            Record($"pitch {number} contact point", "near home", $"{contact.position}, fair angle {Fair(contact.position)}");
        }

        static float PlaneDistance(UdonBehaviour crossing, Vector3 position)
        {
            var origin = (Vector3)crossing.GetProgramVariable("_origin");
            var forward = (Vector3)crossing.GetProgramVariable("_forward");
            float depth = (float)crossing.GetProgramVariable("_depth");
            return Vector3.Dot(position - (origin + forward * depth * 0.5f), forward);
        }

        // The interpolated history sample where the ball's centre was 'ahead' metres before the plane.
        static (double, Vector3, Vector3, Vector3) HistoryAt(UdonBehaviour ball, UdonBehaviour crossing, float ahead)
        {
            var times = (double[])ball.GetProgramVariable("_times");
            var positions = (Vector3[])ball.GetProgramVariable("_positions");
            var velocities = (Vector3[])ball.GetProgramVariable("_velocities");
            var spins = (Vector3[])ball.GetProgramVariable("_angularVelocities");
            int next = (int)ball.GetProgramVariable("_nextSample"), count = (int)ball.GetProgramVariable("_sampleCount");
            int capacity = times.Length;
            float D(int i) => PlaneDistance(crossing, positions[i]);
            for (int k = 1; k < count; k++)
            {
                int b = (next - k + capacity) % capacity, a = (b - 1 + capacity) % capacity;
                if (D(a) >= ahead && D(b) <= ahead)
                {
                    float u = Mathf.Approximately(D(a), D(b)) ? 0f : (D(a) - ahead) / (D(a) - D(b));
                    return (times[a] + (times[b] - times[a]) * u, Vector3.Lerp(positions[a], positions[b], u),
                        Vector3.Lerp(velocities[a], velocities[b], u), spins[b]);
                }
            }
            int latest = (next - 1 + capacity) % capacity;
            return (times[latest], positions[latest], velocities[latest], spins[latest]);
        }

        // The batted velocity of each contact, from the ball's contact point at the plate.
        Vector3 BattedVelocity(Step step, Vector3 from)
        {
            switch (step)
            {
                // Starts inside the first-base line and rolls out across it well before first base.
                case Step.FoulGrounderOut: return OutsideFirstLine(4f) * 15f + Vector3.down * 3f;
                // A slow roller that crosses the line at once and stops in foul ground before first base.
                case Step.FoulStopsBeforeFirst: return OutsideFirstLine(25f) * 4f + Vector3.down * 2f;
                case Step.BuntFoulStops: return OutsideFirstLine(25f) * 3f + Vector3.down * 2f;
                // A fly landing in the outfield's foul ground beyond first base.
                case Step.FoulFlyOutfield: return OutsideFirstLine(12f) * 24f + Vector3.up * 16f;
                // A liner that first lands in foul ground past first base: decided at its landing.
                // (up 4 m/s landed about 26 m along the line, short of first base: up 6 m/s carries past it).
                case Step.FoulLinerPastFirst: return OutsideFirstLine(12f) * 30f + Vector3.up * 6f;
                // Hard up the middle: it passes the bases' distance along the lines within a few seconds.
                case Step.FairGrounder: return CenterField * 30f + Vector3.down * 3f;
                case Step.FlyCaught: return CenterField * 8f + Vector3.up * 5f;
                // Ballpark's centre fence stands about 120 m out: 198 km/h at 30 degrees clears it
                // by some 12 m, about 3.9 s after the hit (no spin, the Ball's drag).
                case Step.HomeRunCenter: return Launch(CenterField, HomeRunSpeed, 30f);
                case Step.HomeRunLeftPole: return PoleShot(from, leftPole);
                case Step.HomeRunRightPole: return PoleShot(from, rightPole);
                // A bunt rolling slowly between the mound and the third-base line, stopping fair well before the bases.
                case Step.BuntFair: return (CenterField + Flat(third - home).normalized).normalized * 2.5f + Vector3.down * 2f;
            }
            throw new ArgumentException(step.ToString());
        }

        const float HomeRunSpeed = 55f, PoleShotSpeed = 50f;

        static Vector3 Launch(Vector3 flatDirection, float speed, float degrees)
        {
            float a = degrees * Mathf.Deg2Rad;
            return flatDirection.normalized * (speed * Mathf.Cos(a)) + Vector3.up * (speed * Mathf.Sin(a));
        }

        // Straight at the pole's axis (a batted ball carries no spin here: no Magnus), raised so
        // the Ball's own flight (gravity, its drag, fixed steps) meets the pole's face halfway up
        // the part above the fence.
        Vector3 PoleShot(Vector3 from, Vector3 pole)
        {
            float drag = (float)MainBall(batterId).GetProgramVariable("dragCoefficient");
            Vector3 direction = Flat(pole - from);
            float reach = direction.magnitude - poleRadius - 0.037f;
            float target = pole.y + (poleBottom + poleTop) * 0.5f;
            float HeightAt(float degrees)
            {
                Vector3 p = from, v = Launch(direction, PoleShotSpeed, degrees);
                float dt = Time.fixedDeltaTime;
                for (int i = 0; i < 2000 && Flat(p - from).magnitude < reach; i++)
                {
                    v += (Physics.gravity - drag * v.magnitude * v) * dt;
                    p += v * dt;
                }
                return p.y;
            }
            float low = 5f, high = 45f;
            for (int i = 0; i < 30; i++)
            {
                float mid = (low + high) * 0.5f;
                if (HeightAt(mid) < target) low = mid; else high = mid;
            }
            Record("pole shot", $"{target:0.0} m up the pole {pole}", $"{(low + high) * 0.5f:0.00} degrees at {PoleShotSpeed} m/s from {from}");
            return Launch(direction, PoleShotSpeed, (low + high) * 0.5f);
        }

        // ---------------------------------------------------------------- expectations

        // The calls a step makes from the count before it, and the count after it (practice: an out,
        // a walk or a fair ball ends the plate appearance and the count starts again at 0-0; O
        // never counts). out_: the step puts the batter out (the OUT effect over the batter).
        static (int[] calls, int balls, int strikes, bool out_) Expect(Step step, int balls, int strikes)
        {
            switch (step)
            {
                case Step.Strike:
                    if (strikes < 2) return (new[] { CallStrike }, balls, strikes + 1, false);
                    return (new[] { CallStrikeThree, CallOut }, 0, 0, true);
                case Step.Ball:
                    if (balls < 3) return (new[] { CallBall }, balls + 1, strikes, false);
                    return (new[] { CallWalk }, 0, 0, false);
                case Step.BuntFoulStops:
                    // Spec: a bunt foul with two strikes is a strikeout; otherwise a strike like any foul.
                    if (strikes == 2) return (new[] { CallStrikeThree, CallOut }, 0, 0, true);
                    return (new[] { CallFoul }, balls, strikes + 1, false);
                case Step.FairGrounder:
                case Step.BuntFair:
                    return (new[] { CallFair }, 0, 0, false);
                case Step.FlyCaught:
                    return (new[] { CallOut }, 0, 0, true);
                case Step.HomeRunCenter:
                case Step.HomeRunLeftPole:
                case Step.HomeRunRightPole:
                    // A home run has no call (not even FAIR) and ends the plate appearance.
                    return (new int[0], 0, 0, false);
                default:
                    return (new[] { CallFoul }, balls, Math.Min(2, strikes + 1), false);
            }
        }

        // ---------------------------------------------------------------- one step

        IEnumerator PlayStep(int number, Step step, bool outside, double lead)
        {
            // The count every client shows before the step: the step's expectation starts from it.
            yield return Await($"pitch {number}: every client shows the same count", () =>
                Clients.Select(Count).Distinct().Count() == 1, () => string.Join(" | ", Clients.Select(id => id + ": " + Count(id))), Settle(condition));
            var practice = Practice(LocalId);
            int balls = (int)Call(practice, "GetShownBalls"), strikes = (int)Call(practice, "GetShownStrikes");
            var expected = Expect(step, balls, strikes);
            if (step == Step.FlyCaught) yield return PlaceFielder();
            var heardBefore = Clients.ToDictionary(id => id, id => heard[id].Count);
            var lampsBefore = lamps.ToDictionary(kv => kv.Key, kv => kv.Value.Count);
            var effectsBefore = Clients.ToDictionary(id => id, id => effectsShown[id].Count);
            var reviewsBefore = Clients.ToDictionary(id => id, id => (int)Call(Engine(id), "GetNoteTotal"));
            var soundsBefore = Clients.ToDictionary(id => id, id => contactSounds[id].Count);
            var presentationsBefore = Clients.ToDictionary(id => id, id => presentations[id].Count);
            var moviesBefore = Clients.ToDictionary(id => id, id => moviesShown[id].Count);
            var baseLampsBefore = baseLamps.ToDictionary(kv => kv.Key, kv => kv.Value.Count);
            bool homeRun = IsHomeRun(step);
            stepFindings.Clear();
            exitKind = 0;
            exitTime = 0;
            contactServerTime = 0;
            ResetFlight();

            bool batted = step != Step.Strike && step != Step.Ball;
            PlateContact contact = null;
            void Register() { if (batted) contact = RegisterContact(number, step, lead); }
            bool byHand = step == Step.Ball || outside;
            if (byHand)
            {
                HandPitch(number, true);
                Register();
            }
            else yield return ReleaseMachinePitch(number, Register);
            if (batted) yield return ContactResult(contact);
            if (!byHand) yield return MachineStopped(number);

            double earliest, deciding;
            if (!batted)
            {
                yield return Await($"pitch {number} crossed the plate on the master", () => crossingTime > 0, null, 10);
                earliest = deciding = crossingTime;
            }
            else
            {
                yield return Events(step, number);
                (earliest, deciding) = Deciding(step);
            }
            Record($"pitch {number} deciding event", "earliest/deciding", $"{earliest:0.000}/{deciding:0.000}");

            string want = $"{expected.balls}-{expected.strikes}-0";
            string Calls(int id) => string.Join(" ", heard[id].Skip(heardBefore[id]).Select(c => CallName(c.value)));
            string expectedCalls = string.Join(" ", expected.calls.Select(CallName));
            yield return SoftAwait(() => Clients.All(id => Calls(id) == expectedCalls && Count(id) == want && Screens(id) == want
                    && (!homeRun || presentations[id].Count > presentationsBefore[id])),
                deciding - Networking.GetServerTimeInSeconds() + Late(condition) + FollowingCallSeconds * (expected.calls.Length - 1) + 5);
            // Anything more (a late duplicate, a second ruling) shows within the call spacing.
            yield return AwaitSeconds(1.5);

            var verdicts = new List<string>();
            foreach (var id in Clients)
            {
                if (Calls(id) != expectedCalls) verdicts.Add($"player {id} called [{Calls(id)}]");
                if (Count(id) != want) verdicts.Add($"player {id} count {Count(id)}");
                if (Screens(id) != want) verdicts.Add($"player {id} screens {Screens(id)}");
            }
            // The ball phantom on the zone frame shows the batter's pitch result on every client.
            string phantomWant = step == Step.Strike ? "strike" : step == Step.Ball ? "ball" : "contact";
            foreach (var id in Clients)
                if (PhantomColour(id) != phantomWant) verdicts.Add($"player {id} phantom {PhantomColour(id)} (expected {phantomWant})");
            // ... at the same point: every client replays the pitch from the same data.
            float phantomSpread = Clients.Max(id => (PhantomPoint(id) - PhantomPoint(Clients.First())).magnitude);
            if (!(phantomSpread <= 0.03f)) verdicts.Add($"phantom points {phantomSpread:F3} m apart");
            verdicts.AddRange(CheckCallTiming(earliest, deciding, heardBefore));
            verdicts.AddRange(CheckLamps(want, $"{balls}-{strikes}-0", earliest, deciding, lampsBefore));
            verdicts.AddRange(CheckEffect(expected.out_, effectsBefore));
            verdicts.AddRange(CheckContactSound(soundsBefore, out string soundLine));
            verdicts.AddRange(CheckPresentation(homeRun, earliest, deciding, presentationsBefore, out string presentationLine));
            verdicts.AddRange(CheckPracticeMovies(homeRun, moviesBefore));
            if (homeRun) verdicts.AddRange(CheckBaseLamps(0, 0, deciding, baseLampsBefore));
            verdicts.AddRange(stepFindings);
            foreach (var id in Clients)
            {
                string reviews = ReviewsSince(id, reviewsBefore[id]);
                if (reviews.Length > 0) verdicts.Add($"player {id} engine notes {reviews}");
                if (reviews.Contains("NoPitchResult")) verdicts.Add(PitchEventDiag(id, reviewsBefore[id]));
            }

            string line = $"pitch {number} {step}{(outside ? " outside" : "")}{(lead != NormalLead ? $" lead {lead * 1000:0} ms" : "")}: " +
                $"from {balls}-{strikes} expect [{expectedCalls}] {want}{(expected.out_ ? " + OUT effect" : "")}; " +
                string.Join(" | ", Clients.Select(id => $"{id}: [{CallsTimed(id, heardBefore[id], deciding)}] count {Count(id)} screens {Screens(id)} phantom {PhantomColour(id)}")) +
                soundLine + presentationLine + (homeRun ? $"; exit {ExitName(exitKind)} at {exitPoint} (player {exitClient}'s engine)" : "") +
                $"; deciding {deciding:0.000} -> " + (verdicts.Count == 0 ? "ok" : "FAIL " + string.Join("; ", verdicts));
            result.steps.Add(line);
            Record($"pitch {number} verdict", "ok", verdicts.Count == 0 ? "ok" : string.Join("; ", verdicts));
            if (verdicts.Count > 0) failures.Add(line);
            Save();
            if (step == Step.FlyCaught)
            {
                // The machine pitches only a free ball: the fielder drops the caught ball first.
                yield return DropCaught(number);
                MovePlayer(otherId, FielderBench, home);
            }
        }

        // The fielder drops the ball caught in its glove at its feet: takes it in the bare hand,
        // then lets go with a still hand (ThrowAim: below the throw's arm speed). A puppet goes
        // through ClientSim Net's pickup (FreeBall); the master through its ClientSim hand.
        IEnumerator DropCaught(int number)
        {
            if (otherId != LocalId) { yield return FreeBall(number); yield break; }
            var ball = MainBall(LocalId);
            Hands(otherId, PositionOf(otherId) + Vector3.up * 1.0f);
            yield return AwaitSeconds(0.4);
            var hand = Resources.FindObjectsOfTypeAll<VRC.SDK3.ClientSim.ClientSimPlayerHand>().Where(h => h.gameObject.scene.IsValid())
                .First(h => typeof(VRC.SDK3.ClientSim.ClientSimPlayerHand).GetField("handType", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .GetValue(h).ToString().IndexOf("right", StringComparison.OrdinalIgnoreCase) >= 0);
            typeof(VRC.SDK3.ClientSim.ClientSimPlayerHand).GetMethod("Pickup", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(hand, new object[] { ball.GetComponent<VRC.SDK3.ClientSim.ClientSimPickupHelper>() });
            yield return Await($"pitch {number}: the fielder holds the ball in the hand on every client", () =>
                Clients.All(c => Equals(Call(MainBall(c), "ConfirmedHoldMode"), 2) && Equals(Call(MainBall(c), "ConfirmedHolderId"), otherId)),
                () => string.Join(" | ", Clients.Select(c => $"{c}: holder {Call(MainBall(c), "ConfirmedHolderId")} mode {Call(MainBall(c), "ConfirmedHoldMode")}")), Settle(condition));
            yield return AwaitSeconds(0.4);
            hand.ForceDrop();
            yield return Await($"pitch {number}: the ball is free on every client", () =>
                Clients.All(id => Equals(Call(MainBall(id), "ConfirmedHolderId"), 0) && !(bool)Call(MainBall(id), "IsHeld")),
                () => string.Join(" | ", Clients.Select(id => $"{id}: {Call(MainBall(id), "ConfirmedHolderId")}")), Settle(condition));
            yield return AwaitSeconds(1.0);
        }

        UdonBehaviour Phantom(int id)
        {
            object value = MainCrossing(id).GetProgramVariable("phantom");
            return value as UdonBehaviour ?? (value as Component)?.GetComponent<UdonBehaviour>();
        }

        // Relative to the plate's rig, so clients' worlds placed apart compare.
        Vector3 PhantomPoint(int id)
        {
            var phantom = Phantom(id);
            return phantom == null ? Vector3.one * float.NaN : MainCrossing(id).transform.InverseTransformPoint(phantom.transform.position);
        }

        // The main plate's ball phantom on one client, by the name of the colour it shows.
        string PhantomColour(int id)
        {
            var phantom = Phantom(id);
            if (phantom == null) return "none";
            if (!(bool)phantom.GetProgramVariable("visible")) return "hidden";
            Color shown = ((Renderer)phantom.GetProgramVariable("ballRenderer")).material.color;
            foreach (var name in new[] { "strike", "ball", "swing", "contact" })
                if ((Color)phantom.GetProgramVariable(name + "Color") == shown) return name;
            return shown.ToString();
        }

        string CallsTimed(int id, int from, double deciding) =>
            string.Join(" ", heard[id].Skip(from).Select(c => $"{CallName(c.value)} {c.serverTime - deciding:+0.000;-0.000}"));

        string Count(int id)
        {
            var s = Practice(id);
            return $"{Call(s, "GetShownBalls")}-{Call(s, "GetShownStrikes")}-{Call(s, "GetShownOuts")}";
        }

        // Both screens' lamps on one client, when they agree; else each.
        string Screens(int id)
        {
            var shown = displays.Select(d => LampCount(In(d, id))).Distinct().ToArray();
            return shown.Length == 1 ? shown[0] : string.Join("/", shown);
        }

        // Waits like Await, but a timeout is a finding of the step, not the end of the case.
        IEnumerator SoftAwait(Func<bool> condition, double timeoutSeconds)
        {
            var deadline = DeadlineAfter(Math.Max(1, timeoutSeconds));
            while (!Expired(deadline))
            {
                Tick();
                if (condition()) yield break;
                yield return null;
            }
        }

        IEnumerable<string> CheckCallTiming(double earliest, double deciding, Dictionary<int, int> heardBefore)
        {
            var firsts = new List<double>();
            foreach (var id in Clients)
            {
                var calls = heard[id].Skip(heardBefore[id]).ToArray();
                if (calls.Length == 0) continue;
                firsts.Add(calls[0].serverTime);
                if (calls[0].serverTime < earliest - EarlySlack)
                    yield return $"player {id} called {CallName(calls[0].value)} {earliest - calls[0].serverTime:0.000} s before its event";
                if (calls[0].serverTime > deciding + Late(condition))
                    yield return $"player {id} called {CallName(calls[0].value)} {calls[0].serverTime - deciding:0.000} s after its event";
                for (int i = 1; i < calls.Length; i++)
                    if (calls[i].serverTime - calls[i - 1].serverTime > FollowingCallSeconds)
                        yield return $"player {id} called {CallName(calls[i].value)} {calls[i].serverTime - calls[i - 1].serverTime:0.000} s after {CallName(calls[i - 1].value)}";
            }
            if (firsts.Count > 1 && firsts.Max() - firsts.Min() > Spread(condition))
                yield return $"the clients' calls are {firsts.Max() - firsts.Min():0.000} s apart";
        }

        // Each screen on each client shows only the count before the step and then the expected one
        // (nothing in between), the change neither before the deciding event nor late.
        IEnumerable<string> CheckLamps(string want, string from, double earliest, double deciding, Dictionary<(int, int), int> before)
        {
            foreach (var kv in lamps)
            {
                var changes = kv.Value.Skip(before.TryGetValue(kv.Key, out int n) ? n : 0).ToArray();
                string name = $"player {kv.Key.client} {displays[kv.Key.display].transform.parent.name}";
                var stray = changes.Where(c => c.count != want && c.count != from).Select(c => c.count).Distinct().ToArray();
                if (stray.Length > 0) yield return $"{name} showed {string.Join(", ", stray)} in between";
                if (want == from) continue;
                var shown = changes.FirstOrDefault(c => c.count == want);
                if (shown.count == null) continue;
                if (shown.serverTime < earliest - EarlySlack) yield return $"{name} lit {want} {earliest - shown.serverTime:0.000} s before its event";
                if (shown.serverTime > deciding + Late(condition)) yield return $"{name} lit {want} {shown.serverTime - deciding:0.000} s after its event";
            }
        }

        // The batter's contact sound on every other client: once per contact, the clip its kind
        // chooses (FeedbackImpactAudio.ContactClip: Bunt, critical by launch speed, else normal),
        // never without a contact. The batter's own client plays none here (no BatContact).
        IEnumerable<string> CheckContactSound(Dictionary<int, int> before, out string line)
        {
            var verdicts = new List<string>();
            var parts = new List<string>();
            foreach (var id in Clients)
            {
                var sounds = contactSounds[id].Skip(before[id]).ToArray();
                string timed = string.Join(" ", sounds.Select(x => contactServerTime > 0 ? $"{x.clip} {x.serverTime - contactServerTime:+0.000;-0.000}" : x.clip));
                parts.Add($"{id}{(id == batterId ? "(batter)" : "")}: [{timed}]");
                if (contactServerTime == 0 || id == batterId)
                {
                    if (sounds.Length > 0) verdicts.Add($"player {id} played the batter's contact sound {sounds.Length} time(s) without a remote contact");
                    continue;
                }
                var effects = contactEffects[id];
                if (!effects) { verdicts.Add($"player {id}: the batter's Bat has no contact effects"); continue; }
                string Name(string field) => effects.GetProgramVariable(field) is AudioClip c && c ? c.name : null;
                float critical = (float)effects.GetProgramVariable("criticalContactSpeedKmh");
                string expected = contactBunt ? Name("buntContactClip") : contactSpeedKmh >= critical ? Name("criticalContactClip") : null;
                expected = expected ?? Name("contactClip");
                if (sounds.Length == 0) verdicts.Add($"player {id} played no contact sound");
                else if (sounds.Length > 1) verdicts.Add($"player {id} played the contact sound {sounds.Length} times");
                if (sounds.Length > 0 && sounds[0].clip != expected)
                    verdicts.Add($"player {id} played {sounds[0].clip}, expected {expected ?? "(none)"} ({(contactBunt ? "Bunt" : $"{contactSpeedKmh:0} km/h")})");
            }
            line = "; sound " + string.Join(" | ", parts);
            return verdicts;
        }

        // An out shows the OUT effect over the batter once on every client; nothing else shows one.
        IEnumerable<string> CheckEffect(bool expectOut, Dictionary<int, int> before)
        {
            foreach (var id in Clients)
            {
                var shownNow = effectsShown[id].Skip(before[id]).ToArray();
                int shown = shownNow.Length;
                if (!expectOut)
                {
                    if (shown != 0) yield return $"player {id} showed {shown} effect(s) without an out";
                    continue;
                }
                if (shown != 1) { yield return $"player {id} showed {shown} OUT effect(s)"; continue; }
                var e = shownNow[0];
                if (e.player != batterId || e.kind != EffectOut) yield return $"player {id}: the effect shown was kind {e.kind} on player {e.player}, not OUT on the batter";
                else if (!(e.distance <= 1.0f)) yield return $"player {id}: the OUT effect was {e.distance:0.00} m from the batter";
            }
        }

        static bool IsHomeRun(Step step) => step == Step.HomeRunCenter || step == Step.HomeRunLeftPole || step == Step.HomeRunRightPole;

        const int EffectHomeRun = 5;   // MatchPresentationBehaviour.EffectHomeRun

        const int CrowdReactionHomeRun = 4;   // CrowdBehaviour.ReactionHomeRun
        const string HomeRunReaction = "HomeRun";

        // The crowd's home-run reaction (VVBCConfigRoot.crowdHomeRunClips), which MatchPresentation
        // hands to the crowd; null when the config has no home-run clip.
        static string HomeRunClip()
        {
            var root = GameObject.Find("VVBCConfigRoot");
            var config = root ? root.GetComponent<UdonBehaviour>() : null;
            return config && config.GetProgramVariable("crowdHomeRunClips") is AudioClip[] clips && clips.Length > 0 && clips[0] ? HomeRunReaction : null;
        }

        // A home run plays the home-run presentation once on every client (no umpire press: each
        // client from the ruling it applied), its crowd clip starting, within the call timing;
        // no other step plays any presentation.
        IEnumerable<string> CheckPresentation(bool homeRun, double earliest, double deciding, Dictionary<int, int> before, out string line)
        {
            var verdicts = new List<string>();
            var firsts = new List<double>();
            string clip = HomeRunClip();
            line = "; presentation " + string.Join(" | ", Clients.Select(id => $"{id}: [" + string.Join(" ", presentations[id].Skip(before[id])
                .Select(x => $"effect {x.effect} {x.clip} {x.serverTime - deciding:+0.000;-0.000}")) + "]"));
            foreach (var id in Clients)
            {
                var played = presentations[id].Skip(before[id]).ToArray();
                if (!homeRun)
                {
                    if (played.Length > 0) verdicts.Add($"player {id} played {played.Length} presentation(s) without a home run");
                    continue;
                }
                if (played.Length != 1) { verdicts.Add($"player {id} played the home-run presentation {played.Length} times"); if (played.Length == 0) continue; }
                var p = played[0];
                firsts.Add(p.serverTime);
                if (p.effect != EffectHomeRun) verdicts.Add($"player {id} played effect {p.effect}, not the home run ({EffectHomeRun})");
                if (clip == null) verdicts.Add("the config root has no crowd home-run clip");
                else if (p.clip != clip) verdicts.Add($"player {id}'s presentation played {p.clip}, expected {clip}");
                if (p.serverTime < earliest - EarlySlack) verdicts.Add($"player {id} played the home run {earliest - p.serverTime:0.000} s before its event");
                if (p.serverTime > deciding + Late(condition)) verdicts.Add($"player {id} played the home run {p.serverTime - deciding:0.000} s after its event");
            }
            if (firsts.Count > 1 && firsts.Max() - firsts.Min() > Spread(condition))
                verdicts.Add($"the clients' home-run presentations are {firsts.Max() - firsts.Min():0.000} s apart");
            return verdicts;
        }

        // ---------------------------------------------------------------- deciding events

        // The step's findings that are not a call, a count or a lamp (a home run's exit).
        readonly List<string> stepFindings = new List<string>();
        // The batted ball's exit from the field as the umpire engine tracking it recorded it.
        int exitKind, exitClient;
        double exitTime;
        Vector3 exitPoint;
        static readonly string[] ExitNames = { "none", "HomeRunBoundary", "General", "FoulPole", "UnknownEntry", "Distance" };
        static string ExitName(int kind) => kind >= 0 && kind < ExitNames.Length ? ExitNames[kind] : kind.ToString();

        // The engine that tracks the batted ball (its Owner's) recorded an exit after this contact.
        bool FindExit()
        {
            foreach (var id in Clients)
            {
                var engine = Engine(id);
                int kind = (int)Call(engine, "GetExitKind");
                double time = (double)Call(engine, "GetExitTime");
                if (kind == 0 || time <= contactServerTime) continue;
                exitKind = kind;
                exitTime = time;
                exitPoint = (Vector3)Call(engine, "GetExitPoint");
                exitClient = id;
                return true;
            }
            return false;
        }

        IEnumerator Events(Step step, int number)
        {
            string Observed() => $"foul {foulTime:0.000}, ground {groundTime:0.000}, stop {stopTime:0.000}, past 1B {passFirstTime:0.000}, " +
                $"past a base {pastBaseTime:0.000}, at {trackedBall.transform.position}" +
                $" (info: velocity {trackedBall.GetComponent<Rigidbody>().velocity.ToString("F3")} kinematic {trackedBall.GetComponent<Rigidbody>().isKinematic} sleeping {trackedBall.GetComponent<Rigidbody>().IsSleeping()} slowSince {slowSince:0.000} owner {Networking.GetOwner(trackedBall.gameObject)?.playerId} lineage {Lineage(trackedBall)}; flights{flightLog})";
            switch (step)
            {
                case Step.FoulGrounderOut:
                    yield return Await($"pitch {number}: grounder crosses the line, then passes first base or stops in foul ground",
                        () => foulTime > 0 && (passFirstTime > 0 || stopTime > 0), Observed, 25);
                    Assert.That(groundTime > 0 && groundTime <= foulTime, $"grounded before it crossed the line: {Observed()}");
                    break;
                case Step.FoulStopsBeforeFirst:
                case Step.BuntFoulStops:
                    yield return Await($"pitch {number}: roller stops", () => stopTime > 0, Observed, 25);
                    Assert.That(foulTime > 0 && !Fair(trackedBall.transform.position) && passFirstTime == 0,
                        $"stopped in foul ground before first base: {Observed()}");
                    break;
                case Step.FoulFlyOutfield:
                case Step.FoulLinerPastFirst:
                    yield return Await($"pitch {number}: ball lands", () => groundTime > 0, Observed, 20);
                    Assert.That(foulTime > 0 && foulTime <= groundTime && AlongFirstLine(trackedBall.transform.position) > firstDistance,
                        $"landed in foul ground past first base: {Observed()}");
                    break;
                case Step.FairGrounder:
                    yield return Await($"pitch {number}: grounder passes the bases' distance", () => pastBaseTime > 0, Observed, 20);
                    Assert.That(foulTime == 0, $"stayed fair: {Observed()}");
                    break;
                case Step.FlyCaught:
                    yield return Catch(number);
                    break;
                case Step.HomeRunCenter:
                case Step.HomeRunLeftPole:
                case Step.HomeRunRightPole:
                    // The deciding event is the exit the engine found in its own samples: a step
                    // without one is a finding (the timing then counts from the wait's end).
                    yield return SoftAwait(FindExit, 15);
                    if (exitTime == 0)
                    {
                        stepFindings.Add($"no umpire engine recorded the ball leaving the field ({Observed()})");
                        exitTime = Networking.GetServerTimeInSeconds();
                        break;
                    }
                    int wanted = step == Step.HomeRunCenter ? 1 : 3;
                    if (exitKind != wanted) stepFindings.Add($"the engine's exit was {ExitName(exitKind)} at {exitPoint}, not {ExitName(wanted)}");
                    if (groundTime > 0 && groundTime < exitTime) stepFindings.Add($"the master's ball touched the ground {exitTime - groundTime:0.000} s before its exit");
                    Record($"pitch {number}: exit", ExitName(wanted), $"{ExitName(exitKind)} at {exitPoint}, {exitTime - contactServerTime:0.000} s after the contact");
                    break;
            }
        }

        (double, double) Deciding(Step step)
        {
            switch (step)
            {
                case Step.FoulGrounderOut: return (foulTime, Min(passFirstTime, stopTime));
                case Step.FoulStopsBeforeFirst:
                case Step.BuntFoulStops: return (foulTime, stopTime);
                case Step.FoulFlyOutfield:
                case Step.FoulLinerPastFirst: return (groundTime, groundTime);
                case Step.FairGrounder: return (pastBaseTime, pastBaseTime);
                case Step.BuntFair: return (settleTime, settleTime);
                case Step.FlyCaught: return (catchTime, catchTime);
                case Step.HomeRunCenter:
                case Step.HomeRunLeftPole:
                case Step.HomeRunRightPole: return (exitTime, exitTime);
            }
            throw new ArgumentException(step.ToString());
        }

        static double Min(double a, double b) => a == 0 ? b : b == 0 ? a : Math.Min(a, b);

        // ---------------------------------------------------------------- fly catch

        static UdonBehaviour PlayerProgram(VRCPlayerApi player, string program) =>
            Networking.GetPlayerObjects(player).Where(g => g).SelectMany(g => g.GetComponentsInChildren<UdonBehaviour>(true))
                .Single(u => u.programSource && u.programSource.name == program);

        void Hands(int id, Vector3 position)
        {
            pose.Set(Player(id), HumanBodyBones.LeftHand, position, Quaternion.identity);
            pose.Set(Player(id), HumanBodyBones.RightHand, position, Quaternion.identity);
        }

        // The other player equips a glove from the Main Menu's glove locker on its own client the
        // first time, at the bench: the fly's landing spot is on the pitch's path, so the fielder
        // steps there only after contact (Catch).
        IEnumerator PlaceFielder()
        {
            if (gloveOn) yield break;
            UdonBehaviour glove = null;
            yield return Await("fielder glove VM started", () =>
            {
                var roots = Networking.GetPlayerObjects(Player(otherId));
                if (roots == null || !roots.Any(g => g)) return false;
                glove = In(PlayerProgram(Player(otherId), "GloveBehaviour"), otherId);
                return glove && glove.TryGetProgramVariable("equipped", out _);
            });
            Call(At("VVBCMainMenu/Menu/Logic/GloveLocker", "GloveLockerBehaviour", otherId), "ToggleEquip");
            yield return Await("fielder equipped the glove from the locker", () =>
                Equals(glove.GetProgramVariable("equipped"), true) && Equals(glove.GetProgramVariable("catchReady"), true));
            gloveOn = true;
        }

        // The fielder's hands meet the descending batted fly on its own client, before it lands.
        IEnumerator Catch(int number)
        {
            MovePlayer(otherId, FielderSpot, home);
            Hands(otherId, FielderSpot + Vector3.up * 1.4f);
            var ball = MainBall(LocalId);
            var fielderBall = MainBall(otherId);
            bool masterSawGround = false, fielderSawGround = false;
            yield return Await($"pitch {number}: fielder catches the fly", () =>
            {
                var pos = fielderBall.transform.position;
                var velocity = fielderBall.GetComponent<Rigidbody>().velocity;
                bool batted = (bool)Call(fielderBall, "BattedFlight");
                if (batted && Flat(pos - FielderSpot).magnitude < 4f && velocity.y < 0f && pos.y < PositionOf(otherId).y + 2.2f)
                    Hands(otherId, pos);
                if (catchTime == 0)
                {
                    if (Equals(Call(fielderBall, "ConfirmedHolderId"), otherId)) catchTime = Networking.GetServerTimeInSeconds();
                    else if (batted && (bool)Call(fielderBall, "FlightGrounded")) fielderSawGround = true;
                }
                if (!Equals(Call(ball, "ConfirmedHolderId"), otherId) && groundTime > 0) masterSawGround = true;
                return catchTime > 0 && Clients.All(id => Equals(Call(MainBall(id), "ConfirmedHolderId"), otherId));
            }, () => $"grounded master/fielder {Call(ball, "FlightGrounded")}/{Call(fielderBall, "FlightGrounded")}, ball {fielderBall.transform.position}, " +
                $"fielder {PositionOf(otherId)}, holders {string.Join("/", Clients.Select(id => Call(MainBall(id), "ConfirmedHolderId")))}", 12);
            Record($"pitch {number}: the master saw the ball on the ground before the catch arrived", "either", masterSawGround.ToString());
            Assert.That(!fielderSawGround, "the fielder's own flight touched the ground before its catch (the scenario's no-bounce catch failed)");
        }

        // ---------------------------------------------------------------- the cases

        IEnumerator Umpire(Net net, Batter batter, Owner owner)
        {
            yield return SetUpRoles(net, batter, owner, machineChecks: true);
            using (pose = new ScenarioPose())
            {
                for (int i = 0; i < PlateAppearance.Length; i++)
                    yield return PlayStep(i + 1, PlateAppearance[i], false, NormalLead);
            }
            // The steps' findings come first: the display check runs only when they all passed.
            if (failures.Count == 0)
            {
                trackingFlight = false;
                yield return SetToggle(PitcherDisplay, false, ownerId);
                yield return Agree("DISPLAY OFF: machine hidden", v => !v.machineShown && !v.pitcherRunning, Settle(net));
            }
            Finish();
        }

        IEnumerator LateContact(Net net, Batter batter)
        {
            yield return SetUpRoles(net, batter, Owner.Other);
            using (pose = new ScenarioPose())
            {
                for (int i = 0; i < LateContacts.Length; i++)
                    yield return PlayStep(i + 1, LateContacts[i].step, LateContacts[i].outside, LateContacts[i].lead);
            }
            Finish();
        }

        void Finish()
        {
            trackingFlight = false;
            Record("calls heard in two frames at once", "0", missedCalls.ToString());
            if (missedCalls > 0) failures.Add($"{missedCalls} call(s) were heard in the same editor frame as another");
            Save();
            Assert.That(failures, Is.Empty, $"{failures.Count} step(s) failed:\n" + string.Join("\n", failures));
            Pass();
        }
    }
}
