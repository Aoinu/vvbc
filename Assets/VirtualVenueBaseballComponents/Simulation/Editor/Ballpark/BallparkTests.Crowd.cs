using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // The crowd's sound in the official match (F5, crowd-audio.md): every client's CrowdBehaviour is
    // watched every frame. A step's reactions and organ interludes are compared as sets, not in
    // order: each required one plays on every client, nothing outside the allowed ones plays, and
    // the clients hear the same. A required reaction that a higher one can drop (CrowdBehaviour
    // plays the highest of one pass and keeps a playing higher one) counts as heard when a higher
    // one played in the step or dropped it. A background reaction (Surprise, Sigh, Boo) lifts the
    // ambient instead of ducking it: its volume and pitch must move by the configured lift.
    public partial class BallparkTests
    {
        // CrowdBehaviour.Reaction* and Moment*.
        const int CrowdNone = 0, CrowdContact = 1, CrowdCheerSmall = 2, CrowdCheerLarge = 3, CrowdHomeRun = 4, CrowdSigh = 5,
            CrowdApplause = 6, CrowdSurprise = 7, CrowdBoo = 8, CrowdGameEnd = 9;
        const int OrganHalfInning = 1, OrganTime = 2, OrganGameStart = 3, OrganGameEnd = 4, OrganStrikeout = 5, OrganHomeRun = 6, OrganWalk = 7;

        static readonly string[] CrowdReactionNames = { "None", "Contact", "CheerSmall", "CheerLarge", "HomeRun", "Sigh", "Applause", "Surprise", "Boo", "GameEnd" };
        static readonly string[] OrganMomentNames = { "None", "HalfInning", "Time", "GameStart", "GameEnd", "Strikeout", "HomeRun", "Walk" };

        static string CrowdName(int kind) => kind >= 0 && kind < CrowdReactionNames.Length ? CrowdReactionNames[kind] : $"reaction {kind}";
        static string OrganName(int moment) => moment >= 0 && moment < OrganMomentNames.Length ? OrganMomentNames[moment] : $"moment {moment}";

        // CrowdBehaviour.Priority and IsBackground.
        static int CrowdPriority(int kind)
        {
            switch (kind)
            {
                case CrowdHomeRun: case CrowdGameEnd: return 4;
                case CrowdCheerLarge: case CrowdBoo: return 3;
                case CrowdCheerSmall: case CrowdApplause: case CrowdSigh: return 2;
                case CrowdSurprise: case CrowdContact: return 1;
            }
            return 0;
        }

        static bool IsBackgroundReaction(int kind) => kind == CrowdSurprise || kind == CrowdSigh || kind == CrowdBoo;

        // CrowdBehaviour.LiftAttack: how long a lift takes to reach its peak.
        static float LiftAttackSeconds(int kind) => kind == CrowdSurprise ? 0.15f : kind == CrowdSigh ? 0.6f : 0.3f;

        static int[] Either(params int[] kinds) => kinds;

        class CrowdLift
        {
            public int kind;
            public double serverTime;
            public float startVolume, startPitch, peakVolume, peakPitch, peakEnvelope;
        }

        // Per client: the crowd, the reactions and interludes started (-1: two in one editor frame,
        // the first unknown), the reactions dropped with the one then playing, each background
        // reaction's lift, and what the last frame saw. An interlude keeps the reaction playing as it started.
        Dictionary<int, UdonBehaviour> crowds;
        Dictionary<int, List<(double serverTime, int kind)>> crowdReactions;
        Dictionary<int, List<(double serverTime, int playing)>> crowdDrops;
        Dictionary<int, List<(double serverTime, int moment, int playing)>> crowdOrgan;
        Dictionary<int, List<CrowdLift>> crowdLifts;
        Dictionary<int, (int played, int dropped, int organ, float volume, float pitch)> crowdSeen;

        void StartCrowdObserving()
        {
            crowds = Clients.ToDictionary(id => id, id => Presentation(id).GetProgramVariable("crowd") as UdonBehaviour);
            crowdReactions = Clients.ToDictionary(id => id, id => new List<(double, int)>());
            crowdDrops = Clients.ToDictionary(id => id, id => new List<(double, int)>());
            crowdOrgan = Clients.ToDictionary(id => id, id => new List<(double, int, int)>());
            crowdLifts = Clients.ToDictionary(id => id, id => new List<CrowdLift>());
            crowdSeen = Clients.ToDictionary(id => id, id =>
            {
                var crowd = crowds[id];
                if (!crowd) return (0, 0, 0, 0f, 1f);
                var ambient = CrowdAmbient(crowd);
                return ((int)Call(crowd, "GetPlayedCount"), (int)Call(crowd, "GetDroppedCount"), (int)Call(crowd, "GetInterludeCount"),
                    ambient ? ambient.volume : 0f, ambient ? ambient.pitch : 1f);
            });
        }

        // The crowd's first ambient base voice (CrowdAudioBuilder: one central emitter).
        static AudioSource CrowdAmbient(UdonBehaviour crowd) =>
            crowd && crowd.GetProgramVariable("ambientBaseSources") is Array sources && sources.Length > 0 ? sources.GetValue(0) as AudioSource : null;

        void TickCrowd(int id, double now)
        {
            if (crowds == null || !crowds.TryGetValue(id, out var crowd) || !crowd) return;
            var seen = crowdSeen[id];
            var ambient = CrowdAmbient(crowd);
            float volume = ambient ? ambient.volume : 0f, pitch = ambient ? ambient.pitch : 1f;

            int played = (int)Call(crowd, "GetPlayedCount");
            if (played != seen.played)
            {
                int kind = (int)Call(crowd, "GetCurrentReaction");
                for (int i = seen.played; i < played - 1; i++) crowdReactions[id].Add((now, -1));
                crowdReactions[id].Add((now, kind));
                Record($"player {id}'s crowd plays a reaction", "-", $"{CrowdName(kind)} at {now:0.000}");
                // The lift starts with the reaction: the last frame's ambient is its start.
                if (IsBackgroundReaction(kind))
                    crowdLifts[id].Add(new CrowdLift { kind = kind, serverTime = now, startVolume = seen.volume, startPitch = seen.pitch, peakVolume = volume, peakPitch = pitch });
            }
            int dropped = (int)Call(crowd, "GetDroppedCount");
            if (dropped != seen.dropped)
            {
                int playing = (int)Call(crowd, "GetCurrentReaction");
                for (int i = seen.dropped; i < dropped; i++) crowdDrops[id].Add((now, playing));
                Record($"player {id}'s crowd drops a reaction", "-", $"while {CrowdName(playing)} plays, at {now:0.000}");
            }
            int organ = (int)Call(crowd, "GetInterludeCount");
            if (organ != seen.organ)
            {
                int moment = (int)Call(crowd, "GetInterludeMoment");
                for (int i = seen.organ; i < organ - 1; i++) crowdOrgan[id].Add((now, -1, CrowdNone));
                crowdOrgan[id].Add((now, moment, (int)Call(crowd, "GetCurrentReaction")));
                Record($"player {id}'s organ plays", "-", $"{OrganName(moment)} at {now:0.000}");
            }
            var lift = crowdLifts[id].LastOrDefault();
            if (lift != null && now - lift.serverTime < 6 && (int)Call(crowd, "GetLiftKind") == lift.kind)
            {
                lift.peakEnvelope = Mathf.Max(lift.peakEnvelope, (float)Call(crowd, "GetLiftEnvelope"));
                lift.peakVolume = Mathf.Max(lift.peakVolume, volume);
                if (Mathf.Abs(pitch - lift.startPitch) > Mathf.Abs(lift.peakPitch - lift.startPitch)) lift.peakPitch = pitch;
            }
            crowdSeen[id] = (played, dropped, organ, volume, pitch);
        }

        // ---------------------------------------------------------------- one step's crowd

        class CrowdExpectation
        {
            public List<int[]> reactions = new List<int[]>();
            public HashSet<int> mayReact = new HashSet<int>();
            public HashSet<int> organ = new HashSet<int>();
            public string Describe() =>
                string.Join(" ", reactions.Select(g => string.Join("/", g.Select(CrowdName)))) +
                (mayReact.Count > 0 ? " (may " + string.Join(" ", mayReact.Select(CrowdName)) + ")" : "") +
                (organ.Count > 0 ? "; organ " + string.Join(" ", organ.Select(OrganName)) : "");
        }

        static int TotalRuns(int[] m)
        {
            int runs = 0;
            for (int i = 0; i < 2 * St.MaxInnings; i++) runs += m[St.InningRuns + i];
            return runs;
        }

        // The step's reactions and organ: the outcome's, and those its state change makes
        // (crowd-audio.md#triggers): the start (the GameStart organ), a change of sides (Applause,
        // the HalfInning organ), the end (GameEnd, then its organ), a run that is not a home run
        // (CheerLarge), TIME (its organ, or a walk's that goes on), a walk (CheerSmall, or the CheerLarge of its
        // forced-in run; the Walk organ unless it won the game), a caught strikeout (Applause, the Strikeout organ), a home
        // run (HomeRun, its organ; a run before it may cheer), and a batted ball's contact cheer. Every out may applaud
        // (the first out of a double play, a force out).
        CrowdExpectation ExpectCrowd(StepWindow w, StepOutcome o)
        {
            var e = new CrowdExpectation();
            e.reactions.AddRange(o.crowd);
            foreach (var kind in o.crowdMay) e.mayReact.Add(kind);
            foreach (var moment in o.organ) e.organ.Add(moment);
            var before = w.wantBefore;
            if (before != null)
            {
                if (before[St.Phase] == St.NotStarted && want[St.Phase] == St.InProgress) e.organ.Add(OrganGameStart);
                if (before[St.Phase] == St.InProgress && want[St.Phase] == St.Ended)
                {
                    e.reactions.Add(Either(CrowdGameEnd));
                    e.organ.Add(OrganGameEnd);
                }
                if (before[St.Phase] == St.InProgress && want[St.Phase] == St.InProgress &&
                    want[St.Inning] * 2 + want[St.Half] > before[St.Inning] * 2 + before[St.Half])
                {
                    e.reactions.Add(Either(CrowdApplause));
                    e.organ.Add(OrganHalfInning);
                }
                if (TotalRuns(want) > TotalRuns(before))
                {
                    if (o.homeRun) e.mayReact.Add(CrowdCheerLarge);
                    else e.reactions.Add(Either(CrowdCheerLarge));
                }
            }
            if (o.calls.Any(c => c.call == CallTime)) e.organ.Add(OrganTime);
            if (o.calls.Any(c => c.call == CallWalk))
            {
                if (before == null || TotalRuns(want) == TotalRuns(before)) e.reactions.Add(Either(CrowdCheerSmall));
                bool walkOff = want[St.Half] != St.Top && want[St.Inning] >= (int)Match(LocalId).GetProgramVariable("regulationInnings") &&
                    TeamRuns(want, TeamHome) > TeamRuns(want, TeamAway);
                if (!walkOff) e.organ.Add(OrganWalk);
            }
            if (o.strikeoutOut)
            {
                e.reactions.Add(Either(CrowdApplause));
                e.organ.Add(OrganStrikeout);
            }
            if (o.homeRun)
            {
                e.reactions.Add(Either(CrowdHomeRun));
                e.organ.Add(OrganHomeRun);
            }
            if (contactServerTime >= w.opened) e.mayReact.Add(CrowdContact);
            if (o.calls.Any(c => c.call == CallOut)) e.mayReact.Add(CrowdApplause);
            return e;
        }

        bool CrowdGroupHeard(int id, StepWindow w, int[] group)
        {
            var played = crowdReactions[id].Skip(w.reactions[id]).Select(r => r.kind).ToArray();
            if (group.Any(k => played.Contains(k))) return true;
            // An applause still playing goes on over the change of sides (CrowdBehaviour.QueueBreak).
            if (group.Contains(CrowdApplause) &&
                crowdOrgan[id].Skip(w.organ[id]).Any(x => x.moment == OrganHalfInning && x.playing == CrowdApplause)) return true;
            int priority = group.Min(CrowdPriority);
            return played.Any(k => CrowdPriority(k) > priority) ||
                crowdDrops[id].Skip(w.drops[id]).Any(d => CrowdPriority(d.playing) >= priority);
        }

        // TIME leaves a walk's organ playing (CrowdBehaviour.OnTime): no Time piece within the longest clip after one.
        bool OrganHeard(int id, StepWindow w, int moment)
        {
            if (crowdOrgan[id].Skip(w.organ[id]).Any(x => x.moment == moment)) return true;
            if (moment != OrganTime || crowdOrgan[id].Count == 0) return false;
            var last = crowdOrgan[id].Last();
            return last.moment == OrganWalk && w.opened - last.serverTime < 17;
        }

        bool CrowdHeard(StepWindow w, CrowdExpectation e)
        {
            if (crowds == null) return true;
            return Clients.All(id => !crowds[id] ||
                (e.reactions.All(g => CrowdGroupHeard(id, w, g)) &&
                 e.organ.All(m => OrganHeard(id, w, m)) &&
                 crowdLifts[id].Skip(w.lifts[id]).All(l => Networking.GetServerTimeInSeconds() - l.serverTime > LiftAttackSeconds(l.kind) + 0.5)));
        }

        // How long the step may wait for its crowd: a change of sides after a strikeout waits for
        // the sting; the GameEnd organ follows the GameEnd reaction's clip.
        static double CrowdWaitSeconds(CrowdExpectation e) => e.organ.Contains(OrganGameEnd) ? 40 : e.organ.Count > 0 || e.reactions.Count > 0 ? 20 : 0;

        IEnumerable<string> CheckCrowd(StepWindow w, CrowdExpectation e, out string line)
        {
            var verdicts = new List<string>();
            if (crowds == null || Clients.All(id => !crowds[id]))
            {
                line = "; crowd not found";
                verdicts.Add("no client has a crowd (MatchPresentation.crowd)");
                return verdicts;
            }
            var allowed = new HashSet<int>(e.reactions.SelectMany(g => g).Concat(e.mayReact));
            var lifts = CrowdLiftTargets();
            var heardSets = new Dictionary<int, string>();
            var organSets = new Dictionary<int, string>();
            line = "; crowd expect [" + e.Describe() + "] " + string.Join(" | ", Clients.Select(id =>
                $"{id}: [{string.Join(" ", crowdReactions[id].Skip(w.reactions[id]).Select(r => $"{CrowdName(r.kind)} {r.serverTime - w.opened:+0.0}"))}]" +
                (crowdDrops[id].Count > w.drops[id] ? $" dropped {crowdDrops[id].Count - w.drops[id]}" : "") +
                $" organ [{string.Join(" ", crowdOrgan[id].Skip(w.organ[id]).Select(x => $"{OrganName(x.moment)} {x.serverTime - w.opened:+0.0}"))}]" +
                string.Concat(crowdLifts[id].Skip(w.lifts[id]).Select(l =>
                    $" lift {CrowdName(l.kind)} x{(l.startVolume > 0 ? l.peakVolume / l.startVolume : 0):0.00} pitch {l.peakPitch - l.startPitch:+0.000;-0.000}"))));
            foreach (var id in Clients)
            {
                if (!crowds[id]) { verdicts.Add($"player {id} has no crowd"); continue; }
                var played = crowdReactions[id].Skip(w.reactions[id]).ToArray();
                var organ = crowdOrgan[id].Skip(w.organ[id]).ToArray();
                foreach (var g in e.reactions)
                    if (!CrowdGroupHeard(id, w, g)) verdicts.Add($"player {id}'s crowd did not play {string.Join("/", g.Select(CrowdName))}");
                foreach (var r in played.Where(r => !allowed.Contains(r.kind)))
                    verdicts.Add($"player {id}'s crowd played {CrowdName(r.kind)}, not expected here");
                foreach (var m in e.organ)
                    if (!OrganHeard(id, w, m)) verdicts.Add($"player {id}'s organ did not play {OrganName(m)}");
                foreach (var x in organ.Where(x => !e.organ.Contains(x.moment)))
                    verdicts.Add($"player {id}'s organ played {OrganName(x.moment)}, not expected here");
                foreach (var l in crowdLifts[id].Skip(w.lifts[id]))
                {
                    if (!lifts.TryGetValue(l.kind, out var target)) continue;
                    float gain = Mathf.Pow(10f, target.db / 20f);
                    float ratio = l.startVolume > 0 ? l.peakVolume / l.startVolume : 0f;
                    float pitchMove = l.peakPitch - l.startPitch;
                    if (l.peakEnvelope < 0.8f) verdicts.Add($"player {id}'s {CrowdName(l.kind)} lift peaked at {l.peakEnvelope:0.00}");
                    if (target.db > 0 && ratio < 1f + 0.4f * (gain - 1f))
                        verdicts.Add($"player {id}'s ambient rose x{ratio:0.00} on {CrowdName(l.kind)}, expected about x{gain:0.00}");
                    if (Mathf.Abs(target.pitch) > 0 && pitchMove * Mathf.Sign(target.pitch) < 0.5f * Mathf.Abs(target.pitch) * 0.01f)
                        verdicts.Add($"player {id}'s ambient pitch moved {pitchMove:+0.000;-0.000} on {CrowdName(l.kind)}, expected {target.pitch * 0.01f:+0.000;-0.000}");
                }
                // The clients compare what every one must hear: optional reactions may differ.
                heardSets[id] = string.Join(" ", played.Select(r => r.kind).Where(k => !e.mayReact.Contains(k)).Distinct().OrderBy(k => k).Select(CrowdName));
                organSets[id] = string.Join(" ", organ.Select(x => x.moment).Distinct().OrderBy(m => m).Select(OrganName));
            }
            if (heardSets.Values.Distinct().Count() > 1)
                verdicts.Add("the clients' crowds played different reactions: " + string.Join(" | ", heardSets.Select(kv => $"{kv.Key}: [{kv.Value}]")));
            if (organSets.Values.Distinct().Count() > 1)
                verdicts.Add("the clients' organs played different moments: " + string.Join(" | ", organSets.Select(kv => $"{kv.Key}: [{kv.Value}]")));
            return verdicts;
        }

        // The configured lifts (VVBCConfigRoot.crowd*Lift*), dB and pitch percent.
        static Dictionary<int, (float db, float pitch)> CrowdLiftTargets()
        {
            var targets = new Dictionary<int, (float, float)>();
            var root = GameObject.Find("VVBCConfigRoot");
            var config = root ? root.GetComponent<UdonBehaviour>() : null;
            if (!config) return targets;
            foreach (var (kind, prefix) in new[] { (CrowdSurprise, "crowdSurprise"), (CrowdSigh, "crowdSigh"), (CrowdBoo, "crowdBoo") })
                if (config.GetProgramVariable(prefix + "LiftDb") is float db && config.GetProgramVariable(prefix + "LiftPitch") is float pitch)
                    targets[kind] = (db, pitch);
            return targets;
        }
    }
}
