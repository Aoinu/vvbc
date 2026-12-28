using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // What the broadcast of a match case puts on air (clientsim-simulation.md): the local client's director
    // and displays are read every frame, and every change of the shot, the sequence or the display starts a
    // new scene. A small picture of each scene is kept beside the case's result.
    public partial class BallparkTests
    {
        // BroadcastDirectorBehaviour.Shot*, Phase* and Graphics*, in their order.
        static readonly string[] BroadcastShots = { "C1", "C2", "C2Wide", "C2Follow", "C1Tight", "C1W", "C3Batter", "C3Pitcher", "C3Plate", "C3PlateWide",
            "C4Pitcher", "C4Batter", "C5", "C5Wide", "C5Follow", "C6", "C7", "C8", "C9", "C10", "C11", "C12", "C13", "C14", "C1Runner",
            "StealC5Wide", "StealC5", "StealC2Wide", "StealC2", "C3Home" };
        static readonly string[] BroadcastPhases = { "Idle", "Batted", "Wide", "Follow", "PlayOver", "Stands", "Dolly", "Home", "Intro", "Break", "GameEdge",
            "Trot", "OutLead", "OutBatter", "Steal", "Scoring", "Pitcher" };
        static readonly string[] BroadcastModes = { "Bug", "Batter", "Out", "HomeRun", "HomeRunCard", "Score", "Break", "DueUp", "Pitcher", "Lineups", "Final" };

        const double StillSeconds = 1.0, ScoreStandsSeconds = 2.5;
        // The displays' own lengths (broadcast-camera.md) less a few frames of an Editor with several clients.
        const double PageStands = 3.5, StandsStand = 2.5, ScoreStands = 4.0, LineupsStand = 4.5;
        const float TrotSpeed = 5f;
        // A person a close-up is about is in the picture this much of the time.
        const double SubjectShare = 0.8;
        const float ZoomChange = 0.08f;
        const int MostZoomTurns = 2;
        const int StillWidth = 640, StillHeight = 360;

        class BroadcastScene
        {
            public double start, end;
            public string shot, phase, mode;
            public bool wipe;
            // The person a close-up is about: the frames he was in the picture, and how high he stood in it.
            public int subject, frames, seen;
            public float smallest = float.MaxValue, largest;
            public bool pictured;
            // What the display says, read once it stands.
            public string text = "";
            public double Seconds => end - start;
            public override string ToString() => $"{shot} {phase} {mode}{(wipe ? " wipe" : "")} {Seconds:0.0} s" +
                (subject != 0 ? $", player {subject} in {(frames > 0 ? 100 * seen / frames : 0)} % of the pictures, {smallest:0.00}-{largest:0.00} high" : "");
        }

        List<BroadcastScene> broadcastScenes;
        UdonBehaviour broadcastDirector, broadcastBoards;
        Camera broadcastCamera;
        Transform ballTransform;
        System.Text.StringBuilder cameraTrace;
        // The zoom of the shot on air: since when, which way it goes, where it turned last (ln of the angle).
        string zoomShot;
        double zoomFrom;
        int zoomWay, zoomTurns;
        float zoomEnd;

        void StartBroadcastWatch()
        {
            broadcastScenes = new List<BroadcastScene>();
            cameraTrace = new System.Text.StringBuilder("t,fov,ax,ay,az,ballx,bally,ballz,shot,phase\n");
            zoomShot = null;
            zoomTurns = 0;
            broadcastDirector = At("VVBCBroadcast/Logic/Director", "BroadcastDirectorBehaviour");
            broadcastBoards = viewedBroadcast.GetProgramVariable("graphics") is UdonBehaviour graphics ? graphics.GetProgramVariable("boards") as UdonBehaviour : null;
            broadcastCamera = viewedBroadcast.GetProgramVariable("programCamera") as Camera;
            ballTransform = broadcastDirector.GetProgramVariable("ball") as Transform;
            Directory.CreateDirectory(StillFolder);
            File.WriteAllText(Path.Combine(StillFolder, "camera.csv"), "");
        }

        static string NameOf(string[] names, object index) => index is int i && i >= 0 && i < names.Length ? names[i] : $"{index}";

        void TickBroadcast()
        {
            if (broadcastScenes == null || !BroadcastViewOn || !viewedBroadcast || !(bool)viewedBroadcast.GetProgramVariable("started")) return;
            double now = Networking.GetServerTimeInSeconds();
            string shot = NameOf(BroadcastShots, broadcastDirector.GetProgramVariable("onAir")), phase = NameOf(BroadcastPhases, broadcastDirector.GetProgramVariable("_phase")),
                mode = NameOf(BroadcastModes, broadcastDirector.GetProgramVariable("_graphicsMode"));
            bool wipe = broadcastBoards && broadcastBoards.GetProgramVariable("wipe") is GameObject over && over.activeSelf;
            var scene = broadcastScenes.LastOrDefault();
            if (scene != null) scene.end = now;
            if (scene == null || scene.shot != shot || scene.phase != phase || scene.mode != mode || scene.wipe != wipe)
            {
                if (scene != null) Record("on air", "-", $"from {scene.start:0.00}: {scene}");
                scene = new BroadcastScene { start = now, end = now, shot = shot, phase = phase, mode = mode, wipe = wipe };
                broadcastScenes.Add(scene);
            }
            WatchZoom(now, shot, phase);
            scene.subject = shot == "C1Runner" || shot == "C14" ? (int)broadcastDirector.GetProgramVariable("_runnerId")
                : shot != "C3Batter" && shot != "C4Batter" ? 0 : phase == "OutBatter" ? (int)broadcastDirector.GetProgramVariable("_outBatter") : batterId;
            if (scene.subject != 0) SeeSubject(scene);
            if (scene.text.Length == 0 && now - scene.start >= (mode == "Score" ? ScoreStandsSeconds : StillSeconds)) scene.text = BoardText(mode);
            if (!scene.pictured && now - scene.start >= StillSeconds)
            {
                scene.pictured = true;
                SaveStill($"{scene.start:000.0}_{shot}_{phase}_{mode}");
            }
        }

        // The follow shots zoom in once and hold: how often the zoom of the one on air turned round (a change
        // of the picture's height of ZoomChange or more), and the angle of view of every frame in camera.csv.
        void WatchZoom(double now, string shot, string phase)
        {
            if (!broadcastCamera) return;
            var c = System.Globalization.CultureInfo.InvariantCulture;
            Vector3 f = broadcastCamera.transform.forward, b = ballTransform ? ballTransform.position : Vector3.zero;
            float fov = broadcastCamera.fieldOfView;
            cameraTrace.AppendLine(string.Join(",", new[] { (float)now, fov, f.x, f.y, f.z, b.x, b.y, b.z }.Select(v => v.ToString("0.000", c))) + $",{shot},{phase}");
            if (cameraTrace.Length > 20000) SaveCameraTrace();
            if (shot != zoomShot)
            {
                if (zoomTurns > MostZoomTurns)
                {
                    string line = $"the zoom of {zoomShot} from {zoomFrom:0.00} to {now:0.00} -> FAIL it turned round {zoomTurns} times";
                    result.steps.Add(line);
                    failures.Add(line);
                }
                if (zoomShot == "C2Follow" || zoomShot == "C5Follow") Record("on air", "-", $"zoom of {zoomShot} from {zoomFrom:0.00}: turned round {zoomTurns} times");
                zoomShot = shot;
                zoomFrom = now;
                zoomTurns = zoomWay = 0;
                zoomEnd = 0f;
                return;
            }
            if (shot != "C2Follow" && shot != "C5Follow") return;
            float size = Mathf.Log(fov);
            if (zoomEnd == 0f) zoomEnd = size;
            int way = size > zoomEnd ? 1 : -1;
            if (zoomWay != 0 && way == zoomWay) zoomEnd = size;
            else if (Mathf.Abs(size - zoomEnd) >= ZoomChange)
            {
                if (zoomWay != 0) zoomTurns++;
                zoomWay = way;
                zoomEnd = size;
            }
        }

        void SaveCameraTrace()
        {
            File.AppendAllText(Path.Combine(StillFolder, "camera.csv"), cameraTrace.ToString());
            cameraTrace.Clear();
        }

        void SeeSubject(BroadcastScene scene)
        {
            var player = Player(scene.subject);
            if (!Utilities.IsValid(player) || !broadcastCamera) return;
            Vector3 feet = broadcastCamera.WorldToViewportPoint(player.GetPosition());
            Vector3 head = broadcastCamera.WorldToViewportPoint(player.GetPosition() + Vector3.up * player.GetAvatarEyeHeightAsMeters());
            scene.frames++;
            if (head.z <= 0f || head.x < 0f || head.x > 1f || head.y < 0f || head.y > 1f) return;
            scene.seen++;
            scene.smallest = Mathf.Min(scene.smallest, head.y - feet.y);
            scene.largest = Mathf.Max(scene.largest, head.y - feet.y);
        }

        // The texts of a board as they stand on the picture.
        string BoardText(string mode)
        {
            if (!broadcastBoards) return "";
            // TextMeshPro, which this assembly does not reference.
            string TextOf(Component t) => (string)t.GetType().GetProperty("text").GetValue(t);
            string Of(string field) => broadcastBoards.GetProgramVariable(field) is Component[] all
                ? string.Join(",", all.Where(t => t && t.gameObject.activeInHierarchy).Select(TextOf)) : "";
            string One(string field) => broadcastBoards.GetProgramVariable(field) is Component t && t && t.gameObject.activeInHierarchy ? TextOf(t) : "";
            return mode == "Break" ? $"{One("breakTitle")} | {Of("summaryTexts")}" : mode == "DueUp" ? Of("dueNames") :
                mode == "Score" ? Of("scoreRuns") : mode == "Final" ? Of("finalRuns") : mode == "Lineups" ? Of("lineupNames") : "";
        }

        // ---------------------------------------------------------------- what must be on air

        bool BroadcastWatched => broadcastScenes != null && BroadcastViewOn;

        IEnumerable<BroadcastScene> ScenesSince(double from) => broadcastScenes.Where(s => s.end > from);

        // One display since a moment: how long it stood, on which shots, and what it said.
        (double seconds, string shots, string text) Shown(double from, Func<BroadcastScene, bool> which)
        {
            var scenes = ScenesSince(from).Where(which).ToArray();
            return (scenes.Sum(s => s.Seconds), string.Join(" ", scenes.Select(s => s.shot).Distinct()),
                scenes.OrderByDescending(s => s.Seconds).Select(s => s.text).FirstOrDefault() ?? "");
        }

        void BroadcastVerdict(string name, double from, List<string> findings)
        {
            string line = $"{name} -> " + (findings.Count == 0 ? "ok" : "FAIL " + string.Join("; ", findings)) +
                "; on air " + string.Join(" > ", ScenesSince(from).Select(s => s.ToString() + (s.text.Length > 0 ? $" [{s.text}]" : "")));
            result.steps.Add(line);
            if (findings.Count > 0) failures.Add(line);
            Save();
        }

        void ExpectDisplay(List<string> findings, string what, (double seconds, string shots, string text) shown, double stands, string shot, string text)
        {
            if (shown.seconds < stands) findings.Add($"{what} stood {shown.seconds:0.0} s, expected {stands:0.0} s or more");
            if (shown.seconds <= 0) return;
            if (shot != null && shown.shots != shot) findings.Add($"{what} was over [{shown.shots}], expected {shot}");
            if (text != null && shown.text != text) findings.Add($"{what} said [{shown.text}], expected [{text}]");
        }

        void ExpectSubject(List<string> findings, string what, int player, IEnumerable<BroadcastScene> scenes)
        {
            var close = scenes.Where(s => s.subject == player).ToArray();
            int frames = close.Sum(s => s.frames), seen = close.Sum(s => s.seen);
            if (frames == 0) findings.Add($"no {what}");
            else if (seen < SubjectShare * frames) findings.Add($"player {player} was in {100 * seen / frames} % of the {what}");
        }

        static string BroadcastOrdinal(int n) => n + (n == 1 ? "ST" : n == 2 ? "ND" : n == 3 ? "RD" : "TH");

        // A return throw to P is no pick-off, whoever is on base.
        void NoStealOnAir(string name, double from)
        {
            if (!BroadcastWatched) return;
            var cut = ScenesSince(from).FirstOrDefault(s => s.start >= from && s.phase == "Steal" && s.shot.EndsWith("Wide"));
            Record($"{name}: the broadcast stays", "no steal or pickoff shot", cut == null ? "ok" : $"FAIL {cut}");
            if (cut != null) BroadcastVerdict(name + ": the broadcast of the return throw", from, new List<string> { $"a steal shot [{cut}]" });
        }

        // The change of sides after the third out at 'from' (want is already the next half): the next pitch waits
        // for both pages, as players walking to their positions do. first: the batter who leads off.
        IEnumerator WatchBreak(string name, double from, int[] before, int first)
        {
            if (!BroadcastWatched) yield break;
            yield return SoftAwait(() => ScenesSince(from).Any(s => s.phase == "Pitcher" && s.Seconds >= StillSeconds), 30);
            var findings = new List<string>();
            bool top = before[St.Half] == St.Top;
            int team = top ? TeamAway : TeamHome;
            var page = Shown(from, s => s.phase == "Break" && s.mode == "Break");
            ExpectDisplay(findings, "the break's first page", page, PageStands, "C11", null);
            string title = (top ? "MIDDLE OF " : "END OF ") + BroadcastOrdinal(before[St.Inning]);
            if (page.seconds > 0 && !page.text.StartsWith($"{title} | {RunsIn(want, team, before[St.Inning])},"))
                findings.Add($"the break's first page said [{page.text}], expected {title} and {RunsIn(want, team, before[St.Inning])} runs");
            var due = Shown(from, s => s.phase == "Break" && s.mode == "DueUp");
            ExpectDisplay(findings, "the break's second page", due, PageStands, "C11", null);
            string leadsOff = Player(first).displayName;
            if (due.seconds > 0 && due.text.Split(',')[0] != leadsOff) findings.Add($"the break's second page names [{due.text}], expected {leadsOff} first");
            var card = Shown(from, s => s.phase == "Pitcher");
            ExpectDisplay(findings, "the new pitcher's card", card, StillSeconds, "C1", null);
            BroadcastVerdict(name + ": the broadcast of the change of sides", from, findings);
        }

        // The home run at 'from', its batter round the bases by now: the stands, the runner from center and from
        // the infield, the runs, and the pitching shot again.
        IEnumerator WatchHomeRun(string name, double from, int hitter)
        {
            if (!BroadcastWatched) yield break;
            yield return SoftAwait(() => ScenesSince(from).Any(s => s.mode == "Score" && s.phase != "Stands") && broadcastScenes.Last().mode != "Score", 20);
            var findings = new List<string>();
            ExpectDisplay(findings, "the home run's band", Shown(from, s => s.phase == "Stands" && s.mode == "HomeRun"), StandsStand, null, null);
            foreach (var (shot, what) in new[] { ("C1Runner", "close-up of the batter from center"), ("C14", "close-up of the batter from the infield") })
                ExpectSubject(findings, what, hitter, ScenesSince(from).Where(s => s.shot == shot && s.mode == "HomeRunCard"));
            foreach (var other in ScenesSince(from).Where(s => s.shot == "C14" && s.subject != hitter && s.Seconds >= StillSeconds))
                findings.Add($"the camera left the batter for player {other.subject} [{other}]");
            ExpectDisplay(findings, "the score", Shown(from, s => s.mode == "Score"), ScoreStands, null, $"{TeamRuns(want, TeamAway)},{TeamRuns(want, TeamHome)}");
            BroadcastVerdict(name + ": the broadcast of the home run", from, findings);
        }

        // The start: the line-ups over the wide shot. The first pitch waits for them.
        IEnumerator WatchLineups(string name, double from)
        {
            if (!BroadcastWatched) yield break;
            yield return SoftAwait(() => ScenesSince(from).Any(s => s.mode == "Lineups") && broadcastScenes.Last().mode != "Lineups", 20);
            var findings = new List<string>();
            var shown = Shown(from, s => s.mode == "Lineups");
            ExpectDisplay(findings, "the line-ups", shown, LineupsStand, "C11", null);
            foreach (var id in teamOf.Keys.Where(id => !shown.text.Split(',').Contains(Player(id).displayName)))
                findings.Add($"player {id} is not in the line-ups [{shown.text}]");
            BroadcastVerdict(name + ": the broadcast of the start", from, findings);
        }

        // The end: the final score over the wide shot, which stays.
        IEnumerator WatchFinal(string name, double from)
        {
            if (!BroadcastWatched) yield break;
            yield return SoftAwait(() => ScenesSince(from).Any(s => s.mode == "Final" && s.Seconds >= PageStands), 20);
            var findings = new List<string>();
            ExpectDisplay(findings, "the final score", Shown(from, s => s.mode == "Final"), PageStands, "C11", $"{TeamRuns(want, TeamAway)},{TeamRuns(want, TeamHome)}");
            BroadcastVerdict(name + ": the broadcast of the end", from, findings);
        }

        string StillFolder => Path.Combine("Library/VVBC/Simulation/Ballpark/broadcast", result.scenario);

        // Read back without waiting for the graphics card: a stall would change the timing of the case.
        void SaveStill(string name)
        {
            var feed = viewedBroadcast.GetProgramVariable("feed") as RenderTexture;
            if (!feed) return;
            Directory.CreateDirectory(StillFolder);
            string path = Path.Combine(StillFolder, name + ".jpg");
            var small = RenderTexture.GetTemporary(StillWidth, StillHeight, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(feed, small);
            AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, r =>
            {
                RenderTexture.ReleaseTemporary(small);
                if (r.hasError) return;
                File.WriteAllBytes(path, ImageConversion.EncodeArrayToJPG(r.GetData<byte>().ToArray(), UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, StillWidth, StillHeight, 0, 85));
            });
        }
    }
}
