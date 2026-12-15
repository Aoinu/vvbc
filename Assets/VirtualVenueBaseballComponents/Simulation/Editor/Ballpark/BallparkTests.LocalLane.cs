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
    // Local practice lanes (local-practice-lane.md): every client has the lane to itself. Several
    // players enter the same lane's batter box and mound before, after and at the same time as each
    // other, switch practices and bat; nothing one does may change another client's lane, and each
    // batter's pitches must reach a contact bound to its own Bat.
    public partial class BallparkTests
    {
        const string Lane = "Bullpens/Bullpen_1B/LocalPracticeLane_1B_1";
        const string LaneStartStop = Lane + "/Controls/PitchSettingsPanel/PitchSettingsPage/Header/StartStop";
        const int LaneOff = 0, LaneBatting = 1, LanePitching = 2;

        // Two batters share the box: one already stands in it before Batting, the other enters at the
        // same time as both press Batting; both bat, one leaves and re-enters mid-flight, one switches
        // rapidly. The master never uses the lane and must see nothing of it.
        [Category("LocalLane")] public IEnumerator L1_LocalLane_SharedBox() => LocalLaneSharedBox();
        // One player pitches on the lane's mound while another bats on the same lane; a player who
        // joins the instance afterwards finds the lane Off and bats on it.
        [Category("LocalLane")] public IEnumerator L1_LocalLane_MoundAndLateJoin() => LocalLaneMoundAndLateJoin();
        // The lane starts only after the local player's PlayerData was restored (it is inactive until
        // then), so its mound never receives OnPlayerRestored: the mound must still restore the stored
        // calibration and accept a new one. The lanes that started with the world restore by the event.
        [Category("LocalLane"), BeforeStart(nameof(HoldLocalLane))]
        public IEnumerator L1_LocalLane_LateLaneRestoresCalibration() => LocalLaneLateLaneRestoresCalibration();

        // The lane under test stays inactive as loaded, so its Start waits for the case.
        static void HoldLocalLane(Scene scene)
        {
            foreach (var lane in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<UdonBehaviour>(true))
                         .Where(u => u.programSource && u.programSource.name == "LocalLaneBehaviour" && u.name == "LocalPracticeLane_1B_1"))
                lane.gameObject.SetActive(false);
        }

        // The lane's parts are instantiated by each client's lane at Start (LocalLaneBehaviour
        // pitcher / homePlate / mound): every client's are its own objects, reached through its lane.
        UdonBehaviour LaneOf(int id) => At(Lane, "LocalLaneBehaviour", id);
        UdonBehaviour LaneSwitch(int id, int state) => At(Lane + (state == LaneBatting ? "/Controls/BattingSwitch" : "/Controls/PitchingSwitch"), "LocalLaneSwitchBehaviour", id);
        UdonBehaviour LaneZone(int id) => LaneOf(id).GetProgramVariable("homePlate") as UdonBehaviour;
        UdonBehaviour LaneBox(int id) => Program(LaneZone(id).transform.Find("BatterBoxLeft"), "BatterBoxBehaviour");
        UdonBehaviour LaneContact(int id) => Program(LaneZone(id).transform.Find("ContactZone"), "BatContactBehaviour");
        UdonBehaviour LanePitcher(int id) => LaneOf(id).GetProgramVariable("pitcher") as UdonBehaviour;
        UdonBehaviour LaneBall(int id) => LaneZone(id).GetProgramVariable("ball") as UdonBehaviour;
        UdonBehaviour LaneMound(int id) => LaneOf(id).GetProgramVariable("mound") as UdonBehaviour;

        static UdonBehaviour Program(Transform t, string program) =>
            t.GetComponents<UdonBehaviour>().First(u => u.programSource && u.programSource.name == program);

        // Udon keeps an UdonBehaviour[] field as Component[] on the heap.
        static UdonBehaviour[] Listeners(UdonBehaviour motion) =>
            (motion.GetProgramVariable("_contactListeners") as Array)?.Cast<object>().Select(o => o as UdonBehaviour).ToArray();

        static string Name(object o) => o is Component c && c ? c.transform.parent.name + "/" + c.name : (o == null ? "null" : "destroyed");

        // Runs an event on the player's own client, as VRChat would deliver it there.
        void RunAs(int id, UdonBehaviour vm, Action action)
        {
            if (id == LocalId) action();
            else NetSim.Instance.RunOnClient(PuppetOf(id), vm.gameObject, _ => action());
        }

        int LaneState(int id) => (int)Call(LaneOf(id), "State");

        // One client's view of its own lane.
        string LaneLine(int id)
        {
            var lane = LaneOf(id);
            var pitcher = LanePitcher(id);
            var ball = LaneBall(id);
            var contact = LaneContact(id);
            var mound = LaneMound(id);
            var motion = contact.GetProgramVariable("motion") as UdonBehaviour;
            return $"P{id}: state {LaneState(id)} machineActive {lane.GetProgramVariable("_machineActive")} " +
                $"box {Call(LaneZone(id), "IsLocalOccupant")} contact {Name(motion)} " +
                $"pitcher run {Call(pitcher, "IsRunning")} susp {pitcher.GetProgramVariable("_suspended")} applied {pitcher.GetProgramVariable("_appliedId")} released {pitcher.GetProgramVariable("_releasedId")}; " +
                $"ball flying {ball.GetProgramVariable("flying")} seq {ball.GetProgramVariable("flightSequence")} pos {ball.transform.position.ToString("F2")}; " +
                $"mound state {mound.GetProgramVariable("state")} held {mound.GetProgramVariable("_pitchingHeld")}";
        }

        string LaneLines() => string.Join(" || ", PlayerIds.Select(LaneLine));

        void Snapshot(string label)
        {
            string line = label + ": " + LaneLines();
            result.steps.Add(line);
            Debug.Log("[LocalLane] " + line);
            Save();
        }

        void PressLaneSwitch(int id, int state)
        {
            var sw = LaneSwitch(id, state);
            RunAs(id, sw, () => sw.RunEvent("_interact"));
            Record($"P{id} presses {(state == LaneBatting ? "Batting" : "Pitching")}", "-", $"state {LaneState(id)}");
        }

        // The state every client must hold now (players not named: Off).
        IEnumerator ExpectLaneStates(string label, Dictionary<int, int> expected)
        {
            int Want(int id) => expected.TryGetValue(id, out var s) ? s : LaneOff;
            // A client that joined just now may not have started its lane or mound yet: wait for all of it.
            yield return Await(label, () => PlayerIds.All(id => LaneMound(id) != null && LaneState(id) == Want(id)
                && Equals(LaneOf(id).GetProgramVariable("_machineActive"), true) == (Want(id) == LaneBatting)
                && Equals(LaneMound(id).GetProgramVariable("_pitchingHeld"), true) == (Want(id) != LanePitching)), LaneLines, 10);
            foreach (var id in PlayerIds)
            {
                int want = expected.TryGetValue(id, out var s) ? s : LaneOff;
                var lane = LaneOf(id);
                Assert.AreEqual(want == LaneBatting, Equals(lane.GetProgramVariable("_machineActive"), true), $"{label}: P{id} machine out only in Batting ({LaneLine(id)})");
                Assert.AreEqual(want != LanePitching, Equals(LaneMound(id).GetProgramVariable("_pitchingHeld"), true), $"{label}: P{id} mound held unless Pitching ({LaneLine(id)})");
                if (want != LaneBatting) Assert.IsFalse((bool)Call(LanePitcher(id), "IsRunning"), $"{label}: P{id} machine stopped outside Batting ({LaneLine(id)})");
            }
            Snapshot(label);
        }

        // Every client lists its own lane's mound in its menu, as Connect lists the scene's mounds,
        // and its mound takes its field mode and settings from the lane.
        void ExpectMenuListsLaneMound()
        {
            foreach (var id in PlayerIds)
            {
                var mound = LaneMound(id);
                Assert.That(mound, $"P{id}'s lane instantiated its mound");
                var settings = At("VVBCMainMenu/Menu/Logic/PitcherSettings", "ManualPitchPlayerSettingsBehaviour", id);
                var lists = new (string, UdonBehaviour, string)[]
                {
                    ("PitcherSettings.mounds", settings, "mounds"),
                    ("ManualPitchPanel.mounds", At("VVBCMainMenu/Menu/Logic/ManualPitchPanel", "ManualPitchPanelBehaviour", id), "mounds"),
                    ("LocationRoute.mounds", At("VVBCMainMenu/Menu/Logic/LocationRoute", "MenuLocationRouteBehaviour", id), "mounds"),
                    ("Summon.stickUsers", At("VVBCMainMenu", "MainMenuSummonBehaviour", id), "stickUsers"),
                };
                foreach (var (label, owner, symbol) in lists)
                {
                    var items = (owner.GetProgramVariable(symbol) as Array)?.Cast<object>().ToArray() ?? new object[0];
                    Assert.That(items.Contains(mound), $"P{id}: {label} lists its lane mound ({items.Length} items)");
                }
                Assert.AreEqual(settings, mound.GetProgramVariable("playerSettings"), $"P{id}: the lane mound's playerSettings");
                Assert.AreEqual(LaneOf(id), mound.GetProgramVariable("fieldMode"), $"P{id}: the lane mound's fieldMode");
            }
            Record("menus list each client's own lane mound", "all", "all");
        }

        IEnumerator StepIntoLaneBox(int id)
        {
            var box = LaneBox(LocalId).GetComponent<BoxCollider>();
            var spot = box.bounds.center - Vector3.up * box.bounds.extents.y;
            var rotation = Quaternion.LookRotation(Flat(LaneZone(LocalId).transform.forward));
            if (id == LocalId) Networking.LocalPlayer.TeleportTo(spot, rotation);
            else
            {
                PuppetOf(id).Teleport(spot, rotation);
                // Puppets carry no collider: deliver the trigger enter VRChat sends on their own client.
                var vm = LaneBox(id);
                var player = VRCPlayerApi.GetPlayerById(id);
                RunAs(id, vm, () => vm.RunEvent("_onPlayerTriggerEnter", ("player", player)));
            }
            yield return Await($"P{id} stands in its lane's box", () => (bool)Call(LaneZone(id), "IsLocalOccupant"), () => LaneLine(id), 5);
        }

        IEnumerator StepOutOfLaneBox(int id)
        {
            var vm = LaneBox(id);
            var player = VRCPlayerApi.GetPlayerById(id);
            if (id == LocalId) Networking.LocalPlayer.TeleportTo(Object(Lane).transform.position + Vector3.right * 4f, Quaternion.identity);
            else
            {
                PuppetOf(id).Teleport(Object(Lane).transform.position + Vector3.right * 4f, Quaternion.identity);
                RunAs(id, vm, () => vm.RunEvent("_onPlayerTriggerExit", ("player", player)));
            }
            yield return Await($"P{id} left its lane's box", () => !(bool)Call(LaneZone(id), "IsLocalOccupant"), () => LaneLine(id), 5);
        }

        IEnumerator PressLaneStart(int id)
        {
            yield return Click(LaneStartStop, id);
            yield return Await($"P{id}'s machine runs", () => (bool)Call(LanePitcher(id), "IsRunning"), () => LaneLine(id), 5);
        }

        // Every client's own contact is bound to its own Bat only while it stands in its box.
        void ExpectOwnContacts(string label)
        {
            var bound = new Dictionary<int, UdonBehaviour>();
            foreach (var id in PlayerIds)
            {
                var motion = LaneContact(id).GetProgramVariable("motion") as UdonBehaviour;
                bool inBox = (bool)Call(LaneZone(id), "IsLocalOccupant");
                if (inBox) Assert.That(motion, $"{label}: P{id} in its box has a contact bound ({LaneLine(id)})");
                if (motion) bound[id] = motion;
            }
            // Two clients never bind the same Bat: each binds its own player's PlayerObject.
            var owners = bound.ToDictionary(p => p.Key, p => Networking.GetOwner(p.Value.gameObject)?.playerId ?? -1);
            Record(label + ": contact bound to", "own Bat", string.Join(", ", bound.Select(p => $"P{p.Key}->{Name(p.Value)} (owner {owners[p.Key]})")));
            foreach (var p in owners) Assert.AreEqual(p.Key, p.Value, $"{label}: P{p.Key}'s contact binds its own Bat");
        }

        IEnumerator LocalLaneSharedBox()
        {
            yield return Connect(Net.Agreement);
            yield return AddPuppet("VVBC Lane Batter");
            int master = LocalId, first = RemoteId, second = extraPuppets[0].Player.playerId;
            Record("roles", "master idle, two batters", $"master {master}, first {first}, second {second}");
            var masterBallAt = LaneBall(master).transform.position;

            yield return ExpectLaneStates("start: Off everywhere", new Dictionary<int, int>());
            ExpectMenuListsLaneMound();

            // The first batter stands in the box before the lane is on.
            yield return StepIntoLaneBox(first);
            yield return ExpectLaneStates("first in box, still Off", new Dictionary<int, int>());

            // The second enters the box and both press Batting in the same frame.
            yield return StepIntoLaneBox(second);
            PressLaneSwitch(first, LaneBatting);
            PressLaneSwitch(second, LaneBatting);
            yield return ExpectLaneStates("both Batting", new Dictionary<int, int> { [first] = LaneBatting, [second] = LaneBatting });
            ExpectOwnContacts("both in box");

            yield return PressLaneStart(first);
            yield return PressLaneStart(second);
            yield return WatchLocalPitches(first, 2, true);
            yield return WatchLocalPitches(second, 2, true);

            // The first leaves the box while a pitch flies, then comes back.
            yield return Await($"P{first}'s pitch flies", () => Equals(LaneBall(first).GetProgramVariable("flying"), true), () => LaneLine(first), 20);
            yield return StepOutOfLaneBox(first);
            yield return AwaitSeconds(1.5);
            Snapshot("first left mid-flight");
            yield return StepIntoLaneBox(first);
            ExpectOwnContacts("first back in box");
            yield return WatchLocalPitches(first, 1, true);

            // The second switches rapidly: Pitching, Batting, Off, Batting within a few frames.
            PressLaneSwitch(second, LanePitching);
            yield return null;
            PressLaneSwitch(second, LaneBatting);
            PressLaneSwitch(second, LaneBatting);
            yield return null;
            PressLaneSwitch(second, LaneBatting);
            yield return ExpectLaneStates("second switched rapidly", new Dictionary<int, int> { [first] = LaneBatting, [second] = LaneBatting });
            yield return PressLaneStart(second);
            yield return WatchLocalPitches(second, 1, true);
            yield return WatchLocalPitches(first, 1, true);

            // Both end; the master's lane never moved.
            PressLaneSwitch(first, LaneBatting);
            PressLaneSwitch(second, LaneBatting);
            yield return ExpectLaneStates("both ended", new Dictionary<int, int>());
            Record("master's lane Ball", masterBallAt.ToString("F2"), LaneBall(master).transform.position.ToString("F2"));
            Assert.That((LaneBall(master).transform.position - masterBallAt).sqrMagnitude < 1e-6f, "the master's lane Ball never moved");
            Pass();
        }

        IEnumerator LocalLaneMoundAndLateJoin()
        {
            yield return Connect(Net.Agreement);
            int master = LocalId, pitcher = RemoteId;
            Record("roles", "master bats, remote pitches", $"master {master}, pitcher {pitcher}");
            using (pose = new ScenarioPose())
            {
                yield return EquipGlove(pitcher);

                // The master stands in the box and bats; at the same time the remote player pitches from
                // the same lane's mound.
                yield return StepIntoLaneBox(master);
                PressLaneSwitch(master, LaneBatting);
                PressLaneSwitch(pitcher, LanePitching);
                yield return ExpectLaneStates("Batting and Pitching on one lane", new Dictionary<int, int> { [master] = LaneBatting, [pitcher] = LanePitching });

                yield return EnterLaneMound(pitcher);
                // The master's copy of the mound is held: the pitcher's trigger entry there changes nothing.
                Assert.AreEqual(ManualInactive, (int)LaneMound(master).GetProgramVariable("state"), "the master's mound stays inactive");
                yield return PressLaneStart(master);
                yield return WatchLocalPitches(master, 2, true);
                Snapshot("master batted while the remote player pitched");

                // The pitcher steps off the mound and turns Pitching off.
                yield return LeaveLaneMound(pitcher);
                PressLaneSwitch(pitcher, LanePitching);
                yield return ExpectLaneStates("pitcher ended", new Dictionary<int, int> { [master] = LaneBatting });

                // A player who joins now finds the lane Off and bats on it while the master keeps batting.
                yield return AddPuppet("VVBC Late Batter");
                int late = extraPuppets[0].Player.playerId;
                yield return Await($"P{late}'s lane started", () => LaneOf(late) && LaneOf(late).TryGetProgramVariable("_started", out var s) && Equals(s, true), () => "not started", 15);
                // What each client's parts hold 2 s after a late join (VRChat sends a joiner the owner's
                // state of every synced scene object; the parts are not scene objects).
                yield return AwaitSeconds(2.0);
                foreach (var id in new[] { master, pitcher, late })
                    Record($"P{id} lane synced fields after P{late} joined", "fresh on P" + late,
                        $"pitcher playlistState {LanePitcher(id).GetProgramVariable("_playlistState")} pitchId {LanePitcher(id).GetProgramVariable("_pitchId")} owner {LanePitcher(id).GetProgramVariable("_pitchOwner")}; " +
                        $"ball seq {LaneBall(id).GetProgramVariable("_sequence")} kind {LaneBall(id).GetProgramVariable("_kind")} publisher {LaneBall(id).GetProgramVariable("_publisherId")} pos {LaneBall(id).transform.position.ToString("F2")}; " +
                        $"zone occupant {LaneZone(id).GetProgramVariable("occupantPlayerId")}");
                // The late joiner's parts were instantiated on its client: nothing of the owner's arrived.
                Assert.AreEqual(0, (int)LanePitcher(late).GetProgramVariable("_playlistState"), $"P{late}'s machine adopted no running state");
                Assert.AreEqual(0, (int)LanePitcher(late).GetProgramVariable("_pitchId"), $"P{late}'s machine adopted no pitch");
                Assert.AreEqual(0, (int)LaneBall(late).GetProgramVariable("_sequence"), $"P{late}'s Ball adopted no snapshot");
                Assert.AreEqual(-1, (int)LaneZone(late).GetProgramVariable("occupantPlayerId"), $"P{late}'s HomePlate adopted no occupant");
                ExpectMenuListsLaneMound();
                yield return ExpectLaneStates("late joiner sees Off", new Dictionary<int, int> { [master] = LaneBatting });
                yield return StepIntoLaneBox(late);
                PressLaneSwitch(late, LaneBatting);
                yield return ExpectLaneStates("late joiner Batting", new Dictionary<int, int> { [master] = LaneBatting, [late] = LaneBatting });
                ExpectOwnContacts("master and late joiner in box");
                yield return PressLaneStart(late);
                yield return WatchLocalPitches(late, 2, true);
                yield return WatchLocalPitches(master, 1, true);
            }
            Pass();
        }

        IEnumerator EnterLaneMound(int id)
        {
            var mound = LaneMound(id);
            var at = mound.transform.position;
            var forward = Flat(LaneZone(LocalId).transform.position - at).normalized;
            PuppetOf(id).Teleport(at, Quaternion.LookRotation(forward));
            pose.Set(Player(id), HumanBodyBones.Chest, at + Vector3.up * 1.35f, Quaternion.LookRotation(forward));
            pose.Set(Player(id), HumanBodyBones.Head, at + Vector3.up * 1.6f, Quaternion.LookRotation(forward));
            RunAs(id, mound, () => mound.RunEvent("_onPlayerTriggerEnter", ("player", Player(id))));
            mound.SetProgramVariable("_vr", true);
            RunAs(id, mound, () => Call(mound, "Evaluate"));
            yield return Await($"P{id} is in pitcher mode on the lane's mound", () => (int)mound.GetProgramVariable("state") != ManualInactive,
                () => $"state {mound.GetProgramVariable("state")}, in mound {mound.GetProgramVariable("_inMound")}, held {mound.GetProgramVariable("_pitchingHeld")}", 10);
            Snapshot($"P{id} on the lane's mound");
        }

        IEnumerator LeaveLaneMound(int id)
        {
            var mound = LaneMound(id);
            RunAs(id, mound, () => mound.RunEvent("_onPlayerTriggerExit", ("player", Player(id))));
            yield return Await($"P{id} left pitcher mode", () => (int)mound.GetProgramVariable("state") == ManualInactive, () => LaneLine(id), 10);
        }

        // Hits the flying lane pitch on the batter's client 0.8 m in front of the plate, from the
        // ball's latest fixed-step sample, toward the mound and up (ClientSim cannot swing the
        // PlayerObject Bat).
        IEnumerator HitLocalPitch(int id, int number, UdonBehaviour ball, List<string> problems)
        {
            var plate = LaneZone(id).transform;
            var forward = Flat(plate.forward);
            bool applied = false, accepted = false;
            int sequence = (int)ball.GetProgramVariable("flightSequence");
            FixedStepHook.Add(() =>
            {
                if (!ball || !(bool)ball.GetProgramVariable("flying") || (int)ball.GetProgramVariable("flightSequence") != sequence) { applied = true; return true; }
                var body = ball.GetComponent<Rigidbody>();
                if (Vector3.Dot(body.position - plate.position, forward) > 0.8f) return false;
                var times = (double[])ball.GetProgramVariable("_times");
                var positions = (Vector3[])ball.GetProgramVariable("_positions");
                var velocities = (Vector3[])ball.GetProgramVariable("_velocities");
                var spins = (Vector3[])ball.GetProgramVariable("_angularVelocities");
                int latest = ((int)ball.GetProgramVariable("_nextSample") - 1 + times.Length) % times.Length;
                accepted = (bool)Call(ball, "ApplyContactResult", sequence, times[latest], positions[latest], velocities[latest], spins[latest],
                    forward * 26f + Vector3.up * 9f, Vector3.zero, id, 0.8f, false);
                applied = true;
                return true;
            });
            yield return Await($"P{id} pitch {number}: the lane ball reaches the hitting point", () => applied, () => LaneLine(id), 15);
            string line = $"P{id} pitch {number} hit: accepted {accepted} | {LaneLine(id)}";
            result.steps.Add(line);
            Debug.Log("[LocalLane] " + line);
            if (!accepted) problems.Add(line);
            yield return AwaitSeconds(1.0);
        }

        // Each released lane pitch on the batter's own client: the batter's contact must be bound,
        // registered and active on its Bat while the ball flies, and the ball must report to it.
        IEnumerator WatchLocalPitches(int id, int count, bool hit = false)
        {
            // Only pitches released from now on: one already flying may be past the hitting point.
            int seen = 0, lastReleased = (int)LanePitcher(id).GetProgramVariable("_releasedId");
            var problems = new List<string>();
            double end = UnityEditor.EditorApplication.timeSinceStartup + (hit ? 40 : 25) * count;
            while (seen < count)
            {
                Tick();
                var pitcher = LanePitcher(id);
                var ball = LaneBall(id);
                var contact = LaneContact(id);
                int released = (int)pitcher.GetProgramVariable("_releasedId");
                bool flying = (bool)ball.GetProgramVariable("flying");
                if (flying && released != lastReleased && released == (int)pitcher.GetProgramVariable("_appliedId"))
                {
                    lastReleased = released;
                    seen++;
                    yield return null;
                    yield return null;
                    var motion = contact.GetProgramVariable("motion") as UdonBehaviour;
                    var listeners = motion ? Listeners(motion) : null;
                    var active = motion ? motion.GetProgramVariable("_contactListenerActive") as bool[] : null;
                    int at = listeners == null ? -1 : Array.IndexOf(listeners, contact);
                    bool ok = motion && at >= 0 && active[at] && ball.GetProgramVariable("contactListener") as UdonBehaviour == contact;
                    string line = $"P{id} pitch {seen}: contact bound {(bool)motion}, registered {at >= 0}, active {(at >= 0 && active[at])}, " +
                        $"ball->contact {(ball.GetProgramVariable("contactListener") as UdonBehaviour == contact)} | {LaneLine(id)}";
                    result.steps.Add(line);
                    Debug.Log("[LocalLane] " + line);
                    if (!ok) problems.Add(line);
                    Save();
                    if (hit) yield return HitLocalPitch(id, seen, ball, problems);
                }
                if (UnityEditor.EditorApplication.timeSinceStartup > end)
                {
                    Record($"P{id}: {count} lane pitches", count.ToString(), $"{seen} ({LaneLine(id)})");
                    Assert.Fail($"P{id}: only {seen} of {count} lane pitches released: {LaneLine(id)}");
                }
                yield return null;
            }
            Record($"P{id}: {count} lane pitches with a ready contact{(hit ? ", hit" : "")}", "all ready", problems.Count == 0 ? "all ready" : string.Join(" / ", problems));
            Assert.IsEmpty(problems, $"P{id}: lane pitches without a ready contact or an accepted hit");
        }

        IEnumerator LocalLaneLateLaneRestoresCalibration()
        {
            yield return Connect(Net.Agreement);
            int id = LocalId;
            var settings = At("VVBCMainMenu/Menu/Logic/PitcherSettings", "ManualPitchPlayerSettingsBehaviour", id);
            yield return Await("the local player's PlayerData is restored", () => (bool)settings.GetProgramVariable("restored"),
                () => "settings restored " + settings.GetProgramVariable("restored"));
            var lane = LaneOf(id);
            Assert.IsFalse(lane.gameObject.activeInHierarchy, "the lane is still held");
            Assert.IsNull(LaneMound(id), "the lane has not created its parts before the restore");

            // The main field's mound received the event: the late mound must end up the same.
            var reference = At("ManualPitchMound", "ManualPitchBehaviour", id);
            Assert.IsTrue((bool)reference.GetProgramVariable("_restored"), "the main mound received OnPlayerRestored");

            lane.gameObject.SetActive(true);
            yield return Await("the late lane's mound restored", () => LaneMound(id) != null &&
                (bool)LaneMound(id).GetProgramVariable("_restored"), () => LaneMound(id) == null ? "no mound" :
                "restored " + LaneMound(id).GetProgramVariable("_restored"), 5);
            var mound = LaneMound(id);
            // Saving is refused while _restored is false; restored, it reads what the main mound read.
            Assert.AreEqual((bool)Call(reference, "HasCalibration"), (bool)Call(mound, "HasCalibration"), "same stored calibration as the main mound");
            if ((bool)Call(mound, "HasCalibration"))
                Assert.Less(Vector3.Distance((Vector3)reference.GetProgramVariable("_calPosition"), (Vector3)mound.GetProgramVariable("_calPosition")), 0.0001f, "restored position");
            Record("late lane mound restored", "restored", $"restored {mound.GetProgramVariable("_restored")}, calibrated {Call(mound, "HasCalibration")}");

            // The lanes that started with the world got the event themselves.
            foreach (var other in UnityEngine.Object.FindObjectsOfType<UdonBehaviour>(true)
                         .Where(u => u.programSource && u.programSource.name == "LocalLaneBehaviour" && u != lane && u.gameObject.scene == lane.gameObject.scene))
            {
                var otherMound = other.GetProgramVariable("mound") as UdonBehaviour;
                Assert.That(otherMound, $"{other.name} created its mound");
                Assert.IsTrue((bool)otherMound.GetProgramVariable("_restored"), $"{other.name}'s mound received OnPlayerRestored");
            }
            var listed = (settings.GetProgramVariable("mounds") as Array)?.Cast<object>().ToArray() ?? new object[0];
            Assert.That(listed.Contains(mound), "the pitcher settings list the late lane's mound");
            Assert.AreEqual(settings, mound.GetProgramVariable("playerSettings"), "the late mound's playerSettings");
            Pass();
        }
    }
}
