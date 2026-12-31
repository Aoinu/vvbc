using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ClientSimNet;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // E2E cases played in the production Ballpark scene. Every case starts from the scene as loaded
    // and builds its own prerequisites, through the menu's Logic events where the menu has one.
    // Case names are F<flow>_S<aspect>_<what>: S1 every client agrees, S2 the same under 100-500 ms latency.
    public partial class BallparkTests : SimulationWorld
    {
        internal const string ScenePath = "Assets/VirtualVenueBaseballComponents/Scene/Ballpark.unity";
        internal override string ResultDirectory => "Library/VVBC/Simulation/Ballpark";
        protected override bool JoinRemoteAtStart => false;

        // Start-up logs of assets outside the repository that do not affect VVBC, with the reason.
        internal static readonly (string pattern, string reason)[] KnownLogs =
        {
            ("^BatBehaviour: assign body, objectSync,",
                "ClientSim Net removes VRCObjectSync from the remote clients' world copies (NetSimWorlds), so the Bat " +
                "in those copies fails its reference check. The startup case checks the scene's own Bats instead."),
        };

        // ---------------------------------------------------------------- network conditions

        protected enum Net { Agreement, Latency }

        // S2: 300 ± 200 ms uniform per message, no loss (ClientSim Net keeps Reliable order).
        const float LatencyMs = 300, JitterMs = 200;

        // Sets the condition first, so the remote player's join already runs under it.
        protected IEnumerator Connect(Net condition)
        {
            if (condition == Net.Latency) NetSimApi.SetNetwork(LatencyMs, JitterMs, 0);
            else NetSimApi.SetNetwork(0);
            Record("network", condition.ToString(), condition == Net.Latency ? $"{LatencyMs}±{JitterMs} ms" : "0 ms");
            yield return Join("VVBC Remote");
            if (!aiFielders) yield return AiFieldersOff(condition);
        }

        // Every flow plays without AI fielders (decided 2026-12-11): they are IF EMPTY by default and
        // are switched off through the umpire console right after the first remote player joined, so
        // the only fielders are the scenario's players (UmpireConsoleBehaviour.ActAiField; a press
        // steps IF EMPTY -> ALWAYS -> OFF). A flow about the AI fielders sets aiFielders first.
        protected bool aiFielders;

        protected IEnumerator AiFieldersOff(Net condition)
        {
            const int actAiField = 20, roleCount = 10, roleC = 1, aiRoles = 8, fieldOff = 1;
            var console = UmpireConsole(LocalId);
            yield return Await("the master is the umpire", () => (bool)Call(Match(LocalId), "IsLocalUmpire"), null, Settle(condition));
            for (int team = 0; team < 2; team++)
                for (int role = roleC; role < roleC + aiRoles; role++)
                    for (int press = 0; press < 3 && (int)Call(Match(LocalId), "GetAiFieldMode", team, role) != fieldOff; press++)
                    {
                        int before = (int)Call(Match(LocalId), "GetAiFieldMode", team, role);
                        Call(console, "Press", actAiField, team * roleCount + role);
                        int t = team, r = role;
                        yield return Await($"AI field duty of team {team} role {role} steps on", () => (int)Call(Match(LocalId), "GetAiFieldMode", t, r) != before, null, Settle(condition));
                    }
            yield return Await("every client shows the AI fielders off", () => Clients.All(id =>
                Enumerable.Range(0, 2).All(team => Enumerable.Range(roleC, aiRoles).All(role => (int)Call(Match(id), "GetAiFieldMode", team, role) == fieldOff))), null, Settle(condition));
            Record("AI fielders", "off", "off on every client");
        }

        // Waiting long enough for several round trips under S2.
        protected static double Settle(Net condition) => condition == Net.Latency ? 30 : 15;

        protected int LocalId => Networking.LocalPlayer.playerId;
        protected int RemoteId => remote.Player.playerId;
        // Players a case adds after the first remote one (Connect), each with its own client.
        protected readonly List<NetSimPuppet> extraPuppets = new List<NetSimPuppet>();
        protected IEnumerable<int> PlayerIds => new[] { LocalId }.Concat(remote != null ? new[] { RemoteId } : new int[0])
            .Concat(extraPuppets.Select(p => p.Player.playerId));

        protected NetSimPuppet PuppetOf(int id) =>
            remote != null && id == RemoteId ? remote : extraPuppets.Single(p => p.Player.playerId == id);

        // Adds one more remote player under the network condition already set.
        protected IEnumerator AddPuppet(string name)
        {
            var puppet = NetSimApi.AddPlayer(name);
            extraPuppets.Add(puppet);
            yield return RemoteWorld(name, puppet);
        }

        // ---------------------------------------------------------------- Ballpark objects

        // The main field's rig; the bullpens carry the same programs under Bullpens/.
        protected const string MainRig = "HomePlateSet/SharedRig";

        // Every object a case may use, by scene path and program. The startup case resolves them all,
        // so a moved or renamed object fails there with its path instead of inside a later case.
        internal static readonly (string path, string program)[] Inventory =
        {
            ("HomePlateSet", "HomePlateSetBehaviour"),
            (MainRig + "/Ball", "BallBehaviour"),
            (MainRig + "/BattingPitcherMachine", "BattingPitcherBehaviour"),
            (MainRig + "/HomePlate", "StrikeZoneBehaviour"),
            (MainRig + "/HomePlate/ContactZone", "BatContactBehaviour"),
            (MainRig + "/HomePlate/PitchCrossing", "PitchCrossingBehaviour"),
            (MainRig + "/HomePlate/UmpirePitchReporter", "UmpirePitchReporterBehaviour"),
            (MainRig + "/HomePlate/BatterBoxLeft", "BatterBoxBehaviour"),
            (MainRig + "/HomePlate/BatterBoxRight", "BatterBoxBehaviour"),
            (MainRig + "/HomePlate/LandingIndicator", "LandingIndicatorBehaviour"),
            ("MatchManager", "MatchControllerBehaviour"),
            ("MatchManager/PracticeState", "PracticeGameStateBehaviour"),
            ("MatchManager", "ProductionMatchOperatorAuthorityBehaviour"),
            ("MatchManager/UmpireAuthority", "UmpireAuthorityTokenBehaviour"),
            ("MatchManager", "UmpireEngineBehaviour"),
            ("MatchManager/EventReceiver", "MatchEventReceiverBehaviour"),
            ("MatchManager/EventLog", "PlayEventLogSyncBehaviour"),
            ("MatchManager/TodayRecord", "TodayRecordBehaviour"),
            ("MatchManager/UmpireCall", "UmpireCallBehaviour"),
            ("MatchManager/FieldModeAdapter", "FieldModeAdapterBehaviour"),
            ("MatchManager/TeamColors", "StadiumColorsBehaviour"),
            ("MatchManager/TagDetector", "TagContactDetectorBehaviour"),
            ("MatchManager/BallQuery", "MatchBallQueryAdapterBehaviour"),
            ("MatchManager/CatcherAdapter", "CatcherAdapterBehaviour"),
            ("MatchManager/GloveEquipment", "RosterGloveEquipmentBehaviour"),
            ("Roster/RosterManager", "RosterManagerBehaviour"),
            ("Bases", "BaseTouchDetectorBehaviour"),
            ("Bases/FieldGeometry", "FairFoulFieldGeometryBehaviour"),
            ("DugoutVoice", "DugoutVoiceBehaviour"),
            (ClubhouseFieldGate, "TeleportGateBehaviour"),
            (TutorialGate, "TeleportGateBehaviour"),
            (TutorialGuide, "TutorialGuideBehaviour"),
            (LockerRoomGate, "TeleportGateBehaviour"),
            (TutorialFieldGate, "TeleportGateBehaviour"),
            ("DugoutRosterPanels/Away", "RosterPanelBehaviour"),
            ("DugoutRosterPanels/Home", "RosterPanelBehaviour"),
            ("AutomaticKnock", "AutomaticKnockSetBehaviour"),
            ("AutomaticKnock/Knock", "AutomaticKnockBehaviour"),
            ("VVBCMainMenu/Menu", "MainMenuBehaviour"),
            ("VVBCMainMenu/Menu/Logic/FieldModeMenu", "FieldModeMenuBehaviour"),
            ("VVBCMainMenu/Menu/Logic/Home", "HomePageBehaviour"),
            ("VVBCMainMenu/Menu/Logic/PracticeStart", "PracticeStartBehaviour"),
            ("VVBCMainMenu/Menu/Logic/PitchSettings", "PitchSettingsBehaviour"),
            ("VVBCMainMenu/Menu/Logic/TeamProfilePanel", "TeamProfilePanelBehaviour"),
            ("VVBCMainMenu/Menu/Logic/KnockPanel", "AutomaticKnockPanelBehaviour"),
            ("VVBCMainMenu/Menu/Logic/GloveLocker", "GloveLockerBehaviour"),
            ("VVBCMainMenu/Menu/Logic/RosterPanel", "RosterPanelBehaviour"),
            ("VVBCMainMenu/Menu/Logic/UmpireConsole", "UmpireConsoleBehaviour"),
            ("VVBCMainMenu/Menu/Logic/TeamColorPanel", "TeamColorPanelBehaviour"),
            ("VVBCMainMenu/Menu/Logic/VVBCPlayerPictures", "PlayerPicturesBehaviour"),
            ("VVBCMainMenu/Menu/Logic/Profile", "ProfilePageBehaviour"),
            ("VVBCMainMenu/Menu/Logic/StadiumSettings", "StadiumSettingsBehaviour"),
            ("VVBCBroadcast/Logic/Controller", "BroadcastControllerBehaviour"),
            ("VVBCPlayerObjectTemplate/Glove", "GloveBehaviour"),
            ("VVBCPlayerObjectTemplate/Bat", "BatBehaviour"),
        };

        // The scene-placed VM (the local client's) of a program at a scene path.
        protected static UdonBehaviour At(string path, string program)
        {
            var go = Object(path);
            var matches = go.GetComponents<UdonBehaviour>()
                .Where(u => u.programSource && u.programSource.name == program).ToArray();
            Assert.AreEqual(1, matches.Length, $"{program} on {path}");
            return matches[0];
        }

        protected static GameObject Object(string path)
        {
            int slash = path.IndexOf('/');
            string rootName = slash < 0 ? path : path.Substring(0, slash);
            // The menu leaves its root when it starts (menu.md).
            if (rootName == "VVBCMainMenu" && slash > 0 && SceneManager.GetActiveScene().GetRootGameObjects().Any(r => r.name == "Menu"))
                return Object(path.Substring(slash + 1));
            var roots = SceneManager.GetActiveScene().GetRootGameObjects().Where(r => r.name == rootName).ToArray();
            Assert.AreEqual(1, roots.Length, "scene root " + rootName);
            var found = slash < 0 ? roots[0].transform : roots[0].transform.Find(path.Substring(slash + 1));
            Assert.That(found, "missing " + path);
            return found.gameObject;
        }

        // The same program's VM as one player's client runs it.
        protected static UdonBehaviour At(string path, string program, int playerId) => In(At(path, program), playerId);

        protected UdonBehaviour Match(int id) => At("MatchManager", "MatchControllerBehaviour", id);
        protected UdonBehaviour Roster(int id) => At("Roster/RosterManager", "RosterManagerBehaviour", id);
        protected UdonBehaviour MainPitcher(int id) => At(MainRig + "/BattingPitcherMachine", "BattingPitcherBehaviour", id);
        protected UdonBehaviour MainBall(int id) => At(MainRig + "/Ball", "BallBehaviour", id);
        protected UdonBehaviour MainSet(int id) => At("HomePlateSet", "HomePlateSetBehaviour", id);
        protected UdonBehaviour Knock(int id) => At("AutomaticKnock/Knock", "AutomaticKnockBehaviour", id);

        // ---------------------------------------------------------------- per-client readout

        // What one client shows of the shared state. Cases compare these across clients, and the
        // result file keeps one per player.
        [Serializable] protected class ClientView
        {
            public int playerId;
            public bool matchKnown, practiceMode, matchMode, rosterReady;
            public int matchPhase, matchRevision, rosterRevision;
            public bool pitcherRunning, knockRunning, knockShown, machineShown;
            // The pitcher's committed schedule (synced) and the start time of the last pitch this
            // client released (0 while none), which every client plays from the same snapshot.
            public int pitchId;
            public double pitchStart, releasedStart;
            public int ballHolder;
            public Vector3 ballPosition;

            // The fields every client must agree on once the state has settled.
            public string Shared() =>
                $"known {matchKnown}, practice {practiceMode}, match {matchMode}, phase {matchPhase}, rev {matchRevision}, " +
                $"roster {rosterReady}/{rosterRevision}, pitcher {pitcherRunning}, knock {knockRunning}/{knockShown}, " +
                $"machine {machineShown}, holder {ballHolder}, pitch {pitchId}@{pitchStart:0.000}";
        }

        protected ClientView View(int id)
        {
            var match = Match(id);
            var roster = Roster(id);
            var ball = MainBall(id);
            var pitcher = MainPitcher(id);
            int applied = (int)pitcher.GetProgramVariable("_appliedId");
            bool released = applied != 0 && (int)pitcher.GetProgramVariable("_releasedId") == applied;
            return new ClientView
            {
                playerId = id,
                matchKnown = (bool)Call(match, "IsStateKnown"),
                practiceMode = (bool)Call(match, "IsPracticeMode"),
                matchMode = (bool)Call(match, "IsMatchMode"),
                matchPhase = (int)Call(match, "GetPhase"),
                matchRevision = (int)Call(match, "GetMatchRevision"),
                rosterReady = (bool)Call(roster, "IsRosterReady"),
                rosterRevision = (int)Call(roster, "GetRevision"),
                pitcherRunning = (bool)Call(pitcher, "IsRunning"),
                pitchId = (int)pitcher.GetProgramVariable("_pitchId"),
                pitchStart = (double)pitcher.GetProgramVariable("_startTime"),
                releasedStart = released ? (double)pitcher.GetProgramVariable("_appliedStart") : 0,
                knockRunning = (bool)Call(Knock(id), "IsRunning"),
                knockShown = (bool)Call(Knock(id), "IsShown"),
                machineShown = (bool)Call(MainSet(id), "IsMachineShown"),
                ballHolder = (int)Call(ball, "ConfirmedHolderId"),
                ballPosition = ball.transform.position,
            };
        }

        protected override object CaptureClient(int playerId) => View(playerId);

        // Waits until every client shows the same shared state and it satisfies the expectation.
        protected IEnumerator Agree(string label, Func<ClientView, bool> expected, double timeoutSeconds)
        {
            string Describe() => string.Join(" | ", PlayerIds.Select(id => id + ": " + View(id).Shared()));
            yield return Await(label, () =>
            {
                var views = PlayerIds.Select(View).ToArray();
                return views.All(expected) && views.Select(v => v.Shared()).Distinct().Count() == 1;
            }, Describe, timeoutSeconds);
        }

        protected void Pass()
        {
            result.status = "pass";
            Save();
        }
    }
}
