using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Udon;

namespace VVBC.Editor
{
    // Editor-time wiring of HomePlate's child behaviours and the Ball. Values live
    // in UdonBehaviour.publicVariables and are written only when they change.
    internal static class HomePlateConnections
    {
        private static bool syncing;
        internal const string HomePlatePrefab = "Packages/org.vvbc.core/Runtime/Prefabs/HomePlate.prefab";
        internal const string HomePlateSetPrefab = "Packages/org.vvbc.core/Runtime/Prefabs/HomePlateSet.prefab";
        internal const string LocalLanePrefab = "Packages/org.vvbc.core/Runtime/Prefabs/LocalPracticeLane.prefab";
        internal const string LocalLanePartsPrefab = "Packages/org.vvbc.core/Runtime/Prefabs/LocalPracticeLaneParts.prefab";

        internal static bool IsProgram(UdonBehaviour value, string program)
        {
            return value != null && value.programSource != null && value.programSource.name == program;
        }

        private static UdonBehaviour Child(Transform root, string childName, string program)
        {
            var child = root.Find(childName);
            return child == null ? null : child.GetComponents<UdonBehaviour>().FirstOrDefault(b => IsProgram(b, program));
        }

        private static bool IsHomePlate(UdonBehaviour zone)
        {
            string path = EditorUtility.IsPersistent(zone) ? AssetDatabase.GetAssetPath(zone) :
                PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(zone);
            if (path == HomePlatePrefab || path == "Packages/org.vvbc.core/Runtime/Prefabs/HomePlateVisual.prefab") return true;
            var source = zone;
            while (source != null)
            {
                if (AssetDatabase.GetAssetPath(source) == HomePlatePrefab) return true;
                var next = PrefabUtility.GetCorrespondingObjectFromSource(source);
                if (next == source) break;
                source = next;
            }
            return zone.transform.Find("ContactZone") != null || zone.transform.Find("PitchCrossing") != null ||
                zone.transform.Find("BallPhantom") != null;
        }

        // Udon reads a stored null GameObject, Transform or UdonBehaviour as a reference to the
        // behaviour's own object, so a reference set at runtime must be absent from the table.
        internal static bool StoresNull(UdonBehaviour behaviour, params string[] symbols)
        {
            foreach (string symbol in symbols)
                if (behaviour.publicVariables.TryGetVariableValue(symbol, out object value) &&
                    (value == null || (value is UnityEngine.Object unityObject && unityObject == null)))
                    return true;
            return false;
        }

        internal static UdonBehaviour ReadReference(UdonBehaviour behaviour, string symbol)
        {
            return UdonFields.ReadReference(behaviour, symbol);
        }

        internal static void SetReference(UdonBehaviour behaviour, string symbol, UdonBehaviour value)
        {
            UdonFields.Write(behaviour, symbol, typeof(UdonBehaviour), value, "Connect HomePlate");
        }

        internal static string Check(UdonBehaviour zone)
        {
            if (!IsProgram(zone, "StrikeZoneBehaviour")) return null;
            var root = zone.transform;
            var contact = Child(root, "ContactZone", "BatContactBehaviour");
            var crossing = Child(root, "PitchCrossing", "PitchCrossingBehaviour");
            var phantom = Child(root, "BallPhantom", "BallPhantomBehaviour");
            var left = Child(root, "BatterBoxLeft", "BatterBoxBehaviour");
            var rightBox = Child(root, "BatterBoxRight", "BatterBoxBehaviour");
            // An old standalone StrikeZone is not a HomePlate instance.
            if (!IsHomePlate(zone)) return null;
            if (zone.SyncMethod != VRC.SDKBase.Networking.SyncType.Manual) return "HomePlate must use Manual Sync.";
            if (contact == null || crossing == null || phantom == null) return "HomePlate is missing a required child behaviour.";
            if (left == null || rightBox == null) return "HomePlate is missing a BatterBox behaviour.";
            foreach (var box in new[] { left, rightBox })
            {
                var colliders = box.GetComponents<Collider>();
                if (colliders.Length != 1 || !(colliders[0] is BoxCollider) || !colliders[0].isTrigger)
                    return "Each BatterBox requires exactly one BoxCollider trigger.";
                if (ReadReference(box, "homePlate") != zone) return "BatterBox HomePlate reference is incorrect.";
            }
            if (!UdonFields.Read(left, "isLeft", false) || UdonFields.Read(rightBox, "isLeft", false))
                return "BatterBox left/right settings are incorrect.";
            var allColliders = root.GetComponentsInChildren<Collider>(true);
            if (allColliders.Length != 2 || allColliders.Any(c => c.gameObject != left.gameObject && c.gameObject != rightBox.gameObject))
                return "Only the two BatterBox trigger colliders are allowed.";
            if (!UdonFields.Read(zone, "useBatterOccupancy", false)) return "HomePlate occupancy is disabled.";
            var origin = UdonFields.Read<Transform>(zone, "plateOrigin");
            if (origin != null && origin != root) return "HomePlate origin must be its root Transform.";
            var matrix = root.localToWorldMatrix;
            Vector3 right = matrix.MultiplyVector(Vector3.right);
            Vector3 up = matrix.MultiplyVector(Vector3.up);
            Vector3 forward = matrix.MultiplyVector(Vector3.forward);
            if (Mathf.Abs(right.sqrMagnitude - 1f) > 0.0001f || Mathf.Abs(forward.sqrMagnitude - 1f) > 0.0001f ||
                Vector3.Distance(up, Vector3.up) > 0.0001f || Mathf.Abs(Vector3.Dot(right, forward)) > 0.0001f ||
                Vector3.Distance(Vector3.Cross(right, up), forward) > 0.0001f)
                return "HomePlate requires unit effective scale and yaw-only rotation, including its parents.";
            if (ReadReference(contact, "strikeZone") != zone || ReadReference(crossing, "zone") != zone ||
                ReadReference(crossing, "phantom") != phantom || ReadReference(zone, "contactListener") != contact)
                return "HomePlate internal references are inconsistent.";
            var ball = ReadReference(zone, "ball");
            if (ball == null) return EditorUtility.IsPersistent(zone) || PrefabStageUtility.GetPrefabStage(zone.gameObject) != null
                ? null : "HomePlate has no Ball assigned.";
            if (!IsProgram(ball, "BallBehaviour")) return "HomePlate Ball must use BallBehaviour.";
            if (ball.gameObject.scene != zone.gameObject.scene) return "HomePlate and Ball must belong to the same scene.";
            var observer = ReadReference(ball, "motionObserver");
            if (observer != null && observer != crossing) return "The assigned Ball already belongs to another observer.";
            if (observer != crossing || ReadReference(contact, "flight") != ball || ReadReference(crossing, "flight") != ball)
                return "Ball references are inconsistent.";
            return null;
        }

        internal static string CheckPitcher(UdonBehaviour pitcher)
        {
            if (!IsProgram(pitcher, "BattingPitcherBehaviour")) return null;
            var zone = ReadReference(pitcher, "strikeZone");
            if (zone == null) return EditorUtility.IsPersistent(pitcher) || PrefabStageUtility.GetPrefabStage(pitcher.gameObject) != null
                ? null : "Pitcher has no HomePlate assigned.";
            if (!IsProgram(zone, "StrikeZoneBehaviour") ||
                Child(zone.transform, "ContactZone", "BatContactBehaviour") == null)
                return "Pitcher must reference a HomePlate StrikeZone.";
            if (zone.gameObject.scene != pitcher.gameObject.scene) return "Pitcher and HomePlate must belong to the same scene.";
            var error = Check(zone);
            if (error != null) return "Pitcher HomePlate: " + error;
            error = PitchingForms.Check(pitcher);
            return error == null ? null : pitcher.name + ": " + error;
        }

        // Every object reference held by a behaviour of this lane must stay inside the lane, so
        // copies of the prefab never share a Ball, a pitcher or a UI. sceneWide lets the lane reach
        // scene objects that belong to no other lane (the main field's match systems, the menu).
        internal static string CheckInsideRoot(Transform root, bool sceneWide = false)
        {
            foreach (var behaviour in root.GetComponentsInChildren<UdonBehaviour>(true))
            foreach (var symbol in behaviour.publicVariables.VariableSymbols)
            {
                if (!behaviour.publicVariables.TryGetVariableValue(symbol, out object value)) continue;
                foreach (var item in value is Array array ? array.Cast<object>() : new[] { value })
                {
                    Transform target = item is Component component && component != null ? component.transform
                        : item is GameObject gameObject && gameObject != null ? gameObject.transform : null;
                    // Assets (a prefab to instantiate, a clip) are shared on purpose; only objects of
                    // the same scene or prefab asset are lane objects.
                    if (target == null || EditorUtility.IsPersistent(target) != EditorUtility.IsPersistent(root) ||
                        (EditorUtility.IsPersistent(root) && AssetDatabase.GetAssetPath(target) != AssetDatabase.GetAssetPath(root)))
                        continue;
                    // The main field's lane is wired to the field's match systems, the knock and the
                    // menu, a local lane's mound to the menu's pitcher settings; neither may share
                    // another lane's objects.
                    if (sceneWide && !target.IsChildOf(root) && !InsideOtherLane(target, root)) continue;
                    if (!target.IsChildOf(root))
                        return behaviour.name + "." + symbol + " points outside " + root.name + " (" + target.name + ").";
                }
            }
            return null;
        }

        private static bool InsideOtherLane(Transform target, Transform root)
        {
            for (var t = target; t != null; t = t.parent)
                if (t != root && t.GetComponents<UdonBehaviour>().Any(b =>
                        IsProgram(b, "HomePlateSetBehaviour") || IsProgram(b, "LocalLaneBehaviour"))) return true;
            return false;
        }

        internal static string CheckSet(UdonBehaviour set)
        {
            if (!IsProgram(set, "HomePlateSetBehaviour")) return null;
            var root = set.transform;
            if (set.SyncMethod != VRC.SDKBase.Networking.SyncType.Manual) return "HomePlateSet must use Manual Sync.";
            var pitcher = ReadReference(set, "sharedPitcher");
            var zone = ReadReference(set, "sharedHomePlate");
            var page = ReadReference(set, "settingsPage");
            if (!IsProgram(pitcher, "BattingPitcherBehaviour") || !IsProgram(zone, "StrikeZoneBehaviour") ||
                !IsProgram(page, "PitchSettingsBehaviour")) return "HomePlateSet lane references are missing.";
            if (ReadReference(pitcher, "strikeZone") != zone) return "The shared pitcher must aim at the HomePlate of its lane.";
            if (ReadReference(page, "pitcher") != pitcher || ReadReference(page, "lane") != set)
                return "PitchSettingsPage must edit the shared pitcher of its lane and name the lane.";
            // The main field's lane (it has the knock) is shown from the main menu: its page is the
            // menu's Batting Pitcher tab, and it has no world panel or SHOW / HIDE switch.
            bool mainField = ReadReference(set, "knock") != null;
            if (ReadReference(page, "localLane") != null) return "A shared lane's page must not name a local lane.";
            string builderError = CheckPitchBuilder(page);
            if (builderError != null) return builderError;
            string machineError = mainField ? CheckMenuMachine(set, pitcher) : CheckMachineVisibility(set, page, pitcher);
            if (machineError != null) return machineError;
            if (UdonFields.Read(pitcher, "localOnly", false) || UdonFields.Read(zone, "localOnly", false))
                return "The SharedRig must not be local-only.";
            var ball = ReadReference(zone, "ball");
            if (ball == null) return "HomePlateSet HomePlate has no Ball.";
            if (UdonFields.Read(ball, "localOnly", false)) return "The shared Ball must not be local-only.";
            var occupantObjects = UdonFields.Read<GameObject[]>(zone, "occupantOnlyObjects");
            if (occupantObjects != null && occupantObjects.Any(o => o == null || !o.transform.IsChildOf(root)))
                return "The bat switches must belong to the lane.";
            return CheckPitcher(pitcher) ?? Check(zone) ?? CheckInsideRoot(root, mainField);
        }

        // The main field's lane: no world panel and no switch of its own (the menu shows it).
        internal static string CheckMenuMachine(UdonBehaviour set, UdonBehaviour pitcher)
        {
            if (UdonFields.Read<Canvas>(set, "settingsCanvas") != null || UdonFields.Read<Collider>(set, "settingsCollider") != null ||
                ReadReference(set, "visibilitySwitch") != null)
                return "The main field's lane is shown from the main menu: settingsCanvas, settingsCollider and visibilitySwitch stay empty.";
            var animator = UdonFields.Read<Animator>(pitcher, "animator");
            if (animator == null || animator.gameObject == pitcher.gameObject || animator.gameObject.activeSelf)
                return "The shared machine model must start inactive; the lane shows it.";
            return null;
        }

        // The batting machine starts Hidden: the lane shows and hides the page's own panel and the
        // shared machine model, and its SHOW / HIDE switch sits outside that panel.
        internal static string CheckMachineVisibility(UdonBehaviour set, UdonBehaviour page, UdonBehaviour pitcher)
        {
            var root = set.transform;
            var canvas = UdonFields.Read<Canvas>(set, "settingsCanvas");
            var collider = UdonFields.Read<Collider>(set, "settingsCollider");
            if (canvas == null || !page.transform.IsChildOf(canvas.transform) || !canvas.transform.IsChildOf(root))
                return "HomePlateSet settingsCanvas must be the Canvas of its PitchSettingsPanel.";
            if (collider == null || collider.gameObject != canvas.gameObject)
                return "HomePlateSet settingsCollider must be the pointer collider of its PitchSettingsPanel.";
            if (canvas.enabled || collider.enabled)
                return "The PitchSettingsPanel must start hidden (Canvas and collider disabled); the lane shows it.";
            var animator = UdonFields.Read<Animator>(pitcher, "animator");
            if (animator == null || animator.gameObject == pitcher.gameObject || animator.gameObject.activeSelf)
                return "The shared machine model must start inactive; the lane shows it.";
            var toggle = ReadReference(set, "visibilitySwitch");
            if (!IsProgram(toggle, "MachineVisibilitySwitchBehaviour") || !toggle.transform.IsChildOf(root))
                return "HomePlateSet visibilitySwitch must be a MachineVisibilitySwitchBehaviour of the lane.";
            if (toggle.transform.IsChildOf(canvas.transform))
                return "The machine visibility switch must stay outside the PitchSettingsPanel.";
            if (ReadReference(toggle, "lane") != set) return "The machine visibility switch must name its lane.";
            if (!toggle.gameObject.activeSelf || toggle.SyncMethod != VRC.SDKBase.Networking.SyncType.None)
                return "The machine visibility switch must be active and unsynced.";
            var colliders = toggle.GetComponents<Collider>();
            if (colliders.Length != 1 || !colliders[0].enabled) return "The machine visibility switch needs one enabled collider.";
            return null;
        }

        // The Pitch Builder needs one complete row per parameter (A, B, C), all on the page itself.
        internal static string CheckPitchBuilder(UdonBehaviour page)
        {
            var hint = UdonFields.Read<GameObject>(page, "noParameterHint");
            if (hint == null || !hint.transform.IsChildOf(page.transform.root))
                return "PitchSettingsPage noParameterHint is not connected to the page's own object.";
            foreach (var symbol in new[] { "parameterRows", "parameterSliders", "parameterNameTexts", "parameterLowTexts",
                "parameterHighTexts", "parameterValueTexts" })
            {
                var values = page.publicVariables.TryGetVariableValue(symbol, out object value) ? value as Array : null;
                if (values == null || values.Length != 3)
                    return "PitchSettingsPage " + symbol + " needs one entry per pitch parameter (3).";
                foreach (var item in values)
                {
                    Transform target = item is Component component && component != null ? component.transform
                        : item is GameObject gameObject && gameObject != null ? gameObject.transform : null;
                    if (target == null || !target.IsChildOf(page.transform.root))
                        return "PitchSettingsPage " + symbol + " is not connected to the page's own objects.";
                }
            }
            return null;
        }

        // What a local lane knows of the menu, by the program of each.
        internal static readonly (string symbol, string program)[] LaneMenuLinks =
        {
            ("pitchPanel", "ManualPitchPanelBehaviour"), ("pitcherSettings", "ManualPitchPlayerSettingsBehaviour"),
            ("menuSummon", "MainMenuSummonBehaviour"), ("battingInfoPage", "BattingInfoPageBehaviour"),
            ("battingPanelSettings", "BattingPanelSettingsBehaviour")
        };

        // A local practice lane (docs/development/local-practice-lane.md): every client has its own
        // copy, nothing in it is synced, and its mound pitches only in the lane's Pitching state.
        // The machine, HomePlate, Ball and mound are in the lane's parts prefab, instantiated at
        // Start: placed in the scene, their Manual-sync programs would receive the instance owner's
        // state when a player joins.
        internal static string CheckLocalLane(UdonBehaviour lane)
        {
            if (!IsProgram(lane, "LocalLaneBehaviour")) return null;
            var root = lane.transform;
            if (lane.SyncMethod != VRC.SDKBase.Networking.SyncType.None) return "LocalLane must not sync.";
            var behaviours = root.GetComponentsInChildren<UdonBehaviour>(true);
            if (behaviours.Any(b => b != lane && (IsProgram(b, "LocalLaneBehaviour") || IsProgram(b, "HomePlateSetBehaviour"))))
                return "LocalLane must not contain another lane.";
            if (root.GetComponentsInChildren<Component>(true).Any(c => c != null && c.GetType().Name == "VRCObjectSync"))
                return "LocalLane must not contain VRCObjectSync.";
            if (behaviours.Any(b => IsPartProgram(b)))
                return "The lane's machine, HomePlate, Ball and mound belong in its parts prefab: placed in the lane they would sync.";
            var parts = UdonFields.Read<GameObject>(lane, "partsPrefab");
            if (parts == null || !EditorUtility.IsPersistent(parts) || parts.transform.parent != null)
                return "LocalLane partsPrefab must be a prefab asset.";
            string partsError = CheckLaneParts(parts);
            if (partsError != null) return "LocalLane parts: " + partsError;
            // The lane's own static plate and the parts' one (with a catcher's box, past the net) in the same place.
            var ownPlate = root.Find("Visual/HomePlate");
            var partsPlate = parts.transform.Find("HomePlate/Visual");
            if (ownPlate != null && ownPlate.gameObject.activeSelf && partsPlate != null && partsPlate.gameObject.activeSelf)
                return "LocalLane partsPrefab draws a second home plate: use the scene's variant that hides HomePlate/Visual.";
            var page = ReadReference(lane, "settingsPage");
            if (!IsProgram(page, "PitchSettingsBehaviour") || !page.transform.IsChildOf(root) ||
                behaviours.Count(b => IsProgram(b, "PitchSettingsBehaviour")) != 1)
                return "LocalLane needs exactly one PitchSettingsPage, inside the lane.";
            if (ReadReference(page, "localLane") != lane || ReadReference(page, "pitcher") != null || ReadReference(page, "lane") != null)
                return "PitchSettingsPage must name only the local lane; the lane sets its machine at Start.";
            if (StoresNull(lane, "pitcher", "homePlate", "mound", "feedback") || StoresNull(page, "pitcher"))
                return "The lane's pitcher, homePlate, mound and feedback and the page's pitcher are set at Start: leave them out of " +
                    "the Udon table (a stored null reads as the behaviour itself).";
            if (StoresNull(lane, "battingInfoPage", "battingPanelSettings"))
                return "LocalLane battingInfoPage and battingPanelSettings must be wired or left out of the Udon table " +
                    "(a stored null reads as the lane itself).";
            // The feedback moves its 3D visuals only outside every Collider and Rigidbody hierarchy.
            if (root.GetComponentInParent<Collider>(true) != null || root.GetComponentInParent<Rigidbody>(true) != null)
                return "LocalLane must not sit on or under a Collider or Rigidbody: its batting feedback could not move.";
            string builderError = CheckPitchBuilder(page);
            if (builderError != null) return builderError;
            var canvas = UdonFields.Read<Canvas>(lane, "settingsCanvas");
            var collider = UdonFields.Read<Collider>(lane, "settingsCollider");
            if (canvas == null || !page.transform.IsChildOf(canvas.transform) || !canvas.transform.IsChildOf(root))
                return "LocalLane settingsCanvas must be the Canvas of its PitchSettingsPanel.";
            if (collider == null || collider.gameObject != canvas.gameObject)
                return "LocalLane settingsCollider must be the pointer collider of its PitchSettingsPanel.";
            if (canvas.enabled || collider.enabled)
                return "The PitchSettingsPanel must start hidden (Canvas and collider disabled); Batting shows it.";
            var switches = behaviours.Where(b => IsProgram(b, "LocalLaneSwitchBehaviour")).ToArray();
            var listed = lane.publicVariables.TryGetVariableValue("switches", out object listValue) ? listValue as Array : null;
            if (listed == null || listed.Length != switches.Length || switches.Any(s => !listed.Cast<object>().Contains(s)))
                return "LocalLane switches must list every switch of the lane.";
            int batting = 0, pitching = 0;
            bool onRequest = UdonFields.Read(lane, "createOnRequest", false);
            foreach (var toggle in switches)
            {
                if (ReadReference(toggle, "lane") != lane) return "A lane switch must name its lane.";
                if (toggle.transform.IsChildOf(canvas.transform)) return "The lane switches must stay outside the PitchSettingsPanel.";
                if (toggle.gameObject.activeSelf == onRequest || toggle.SyncMethod != VRC.SDKBase.Networking.SyncType.None)
                    return "A lane switch must be unsynced, and active except in a lane made on request.";
                var colliders = toggle.GetComponents<Collider>();
                if (colliders.Length != 1 || !colliders[0].enabled) return "A lane switch needs one enabled collider.";
                int state = UdonFields.Read(toggle, "state", 0);
                if (state == 1) batting++;
                else if (state == 2) pitching++;
                else return "A lane switch must turn on Batting (1) or Pitching (2).";
            }
            if (batting != 1 || pitching != 1) return "LocalLane needs one Batting switch and one Pitching switch.";
            var batSwitches = UdonFields.Read<GameObject[]>(lane, "batSwitches");
            if (batSwitches == null || batSwitches.Length == 0 || batSwitches.Any(o => o == null || !o.transform.IsChildOf(root)))
                return "LocalLane batSwitches must list the lane's bat switches.";
            // The menu lists the instantiated mound: Connect wires the menu's parts to the lane.
            if (!EditorUtility.IsPersistent(lane) && PrefabStageUtility.GetPrefabStage(lane.gameObject) == null)
            {
                var inScene = lane.gameObject.scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<UdonBehaviour>(true)).ToArray();
                foreach (var (symbol, program) in LaneMenuLinks)
                    if (inScene.Any(b => IsProgram(b, program)) && !IsProgram(ReadReference(lane, symbol), program))
                        return "LocalLane." + symbol + " is not wired: run Connect Unified Menu In Open Scene.";
            }
            // The menu's parts live outside the lane: the lane may reach scene objects no other lane owns.
            return CheckInsideRoot(root, true);
        }

        private static bool IsPartProgram(UdonBehaviour b) => IsProgram(b, "BattingPitcherBehaviour") ||
            IsProgram(b, "StrikeZoneBehaviour") || IsProgram(b, "BallBehaviour") || IsProgram(b, "ManualPitchBehaviour");

        // The parts prefab a LocalLane instantiates: one local-only machine, HomePlate and Ball, and
        // one mound, and one batting feedback with its result panel, wired to each other only. The lane
        // sets what leaves them at Start.
        internal static string CheckLaneParts(GameObject parts)
        {
            var root = parts.transform;
            if (root.localPosition != Vector3.zero || root.localRotation != Quaternion.identity || root.localScale != Vector3.one)
                return "the parts root must have an identity transform (the lane places it).";
            var behaviours = root.GetComponentsInChildren<UdonBehaviour>(true);
            if (behaviours.Any(b => IsProgram(b, "LocalLaneBehaviour") || IsProgram(b, "HomePlateSetBehaviour") ||
                    IsProgram(b, "PitchSettingsBehaviour") || IsProgram(b, "LocalLaneSwitchBehaviour")))
                return "the parts must not contain a lane, its page or its switches.";
            string[] programs = { "BattingPitcherBehaviour", "StrikeZoneBehaviour", "BallBehaviour", "ManualPitchBehaviour" };
            if (programs.Any(p => behaviours.Count(b => IsProgram(b, p)) != 1))
                return "the parts need exactly one machine, one HomePlate, one Ball and one mound.";
            var pitcher = behaviours.First(b => IsProgram(b, "BattingPitcherBehaviour"));
            var zone = behaviours.First(b => IsProgram(b, "StrikeZoneBehaviour"));
            var ball = behaviours.First(b => IsProgram(b, "BallBehaviour"));
            var mound = behaviours.First(b => IsProgram(b, "ManualPitchBehaviour"));
            if (ReadReference(pitcher, "strikeZone") != zone) return "the machine must aim at the parts' HomePlate.";
            if (ReadReference(zone, "ball") != ball) return "the HomePlate needs the parts' Ball.";
            if (!UdonFields.Read(pitcher, "localOnly", false) || !UdonFields.Read(zone, "localOnly", false) ||
                !UdonFields.Read(ball, "localOnly", false)) return "the machine, HomePlate and Ball must be local-only.";
            var animator = UdonFields.Read<Animator>(pitcher, "animator");
            if (animator == null || animator.gameObject == pitcher.gameObject || animator.gameObject.activeSelf)
                return "the machine model must start inactive; Batting shows it.";
            if (ReadReference(mound, "strikeZone") != zone) return "the mound must pitch to the parts' HomePlate.";
            if (ReadReference(mound, "fieldMode") != null || ReadReference(mound, "playerSettings") != null)
                return "the mound's fieldMode and playerSettings are set by the lane at Start; leave them empty.";
            if (StoresNull(mound, "fieldMode", "playerSettings", "statusListener"))
                return "the mound's fieldMode, playerSettings and statusListener must be left out of the Udon table " +
                    "(a stored null reads as the mound itself until the lane sets them).";
            var occupantObjects = UdonFields.Read<GameObject[]>(zone, "occupantOnlyObjects");
            if (occupantObjects != null && occupantObjects.Length > 0)
                return "the HomePlate's occupantOnlyObjects are the lane's bat switches, set at Start; leave them empty.";
            return CheckLaneFeedback(root, behaviours, zone, ball) ?? CheckPitcher(pitcher) ?? Check(zone) ?? CheckInsideRoot(root);
        }

        // The parts' batting feedback and result panel (docs/development/batting-result-panel.md).
        private static string CheckLaneFeedback(Transform root, UdonBehaviour[] behaviours, UdonBehaviour zone, UdonBehaviour ball)
        {
            var feedbacks = behaviours.Where(b => IsProgram(b, "BattingFeedbackBehaviour")).ToArray();
            var panels = behaviours.Where(b => IsProgram(b, "BattingResultPanelBehaviour")).ToArray();
            if (feedbacks.Length != 1 || panels.Length != 1) return "the parts need exactly one batting feedback and one batting result panel.";
            var feedback = feedbacks[0];
            var panel = panels[0];
            // LocalLaneBehaviour.FeedbackName: the lane finds the feedback by this name.
            if (feedback.transform.parent != root || feedback.name != LocalLaneBehaviour.FeedbackName)
                return "the batting feedback must be a direct child of the parts root named " + LocalLaneBehaviour.FeedbackName + ".";
            if (ReadReference(feedback, "contact") != Child(zone.transform, "ContactZone", "BatContactBehaviour") ||
                ReadReference(feedback, "flight") != ball)
                return "the batting feedback must follow the parts' Bat Contact and Ball.";
            if (ReadReference(feedback, "resultPanel") != panel || ReadReference(panel, "feedback") != feedback)
                return "the batting feedback and its result panel must name each other.";
            if (ReadReference(feedback, "infoPage") != null || ReadReference(panel, "settings") != null)
                return "the batting feedback's infoPage and the result panel's settings are set by the lane at Start; leave them empty.";
            if (StoresNull(feedback, "infoPage") || StoresNull(panel, "settings"))
                return "the batting feedback's infoPage and the result panel's settings must be left out of the Udon table " +
                    "(a stored null reads as the behaviour itself until the lane sets them).";
            if (root.GetComponent<Collider>() != null || root.GetComponent<Rigidbody>() != null ||
                feedback.GetComponentsInChildren<Collider>(true).Length > 0 || feedback.GetComponentsInChildren<Rigidbody>(true).Length > 0)
                return "the batting feedback must stay outside every Collider and Rigidbody hierarchy.";
            return null;
        }

        internal static void Synchronize(UdonBehaviour zone)
        {
            if (syncing || zone == null || EditorUtility.IsPersistent(zone)) return;
            var root = zone.transform;
            var contact = Child(root, "ContactZone", "BatContactBehaviour");
            var crossing = Child(root, "PitchCrossing", "PitchCrossingBehaviour");
            var phantom = Child(root, "BallPhantom", "BallPhantomBehaviour");
            if (contact == null || crossing == null || phantom == null) return;
            var ball = ReadReference(zone, "ball");
            var oldBall = ReadReference(crossing, "flight");
            if (ball != null && (ball.gameObject.scene != zone.gameObject.scene || !IsProgram(ball, "BallBehaviour") ||
                (ReadReference(ball, "motionObserver") != null && ReadReference(ball, "motionObserver") != crossing))) return;
            syncing = true;
            try
            {
                if (oldBall != null && oldBall != ball && ReadReference(oldBall, "motionObserver") == crossing)
                    SetReference(oldBall, "motionObserver", null);
                SetReference(contact, "flight", ball);
                SetReference(crossing, "flight", ball);
                if (ball != null) SetReference(ball, "motionObserver", crossing);
            }
            finally { syncing = false; }
        }

        [MenuItem("Tools/VVBC/HomePlate/Validate Open Scenes")]
        private static void ValidateOpenScenes()
        {
            int count = 0, errors = 0;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                foreach (var zone in root.GetComponentsInChildren<UdonBehaviour>(true))
                {
                    if (IsProgram(zone, "HomePlateSetBehaviour"))
                    {
                        count++;
                        string setError = CheckSet(zone);
                        if (setError != null)
                        {
                            errors++;
                            Debug.LogError("HomePlateSet " + zone.name + ": " + setError, zone);
                        }
                        continue;
                    }
                    if (IsProgram(zone, "LocalLaneBehaviour"))
                    {
                        count++;
                        string laneError = CheckLocalLane(zone);
                        if (laneError != null)
                        {
                            errors++;
                            Debug.LogError("LocalLane " + zone.name + ": " + laneError, zone);
                        }
                        continue;
                    }
                    if (IsProgram(zone, "BattingPitcherBehaviour"))
                    {
                        count++;
                        string pitcherError = CheckPitcher(zone);
                        if (pitcherError != null)
                        {
                            errors++;
                            Debug.LogError("Pitcher " + zone.name + ": " + pitcherError, zone);
                        }
                        continue;
                    }
                    if (!IsProgram(zone, "StrikeZoneBehaviour") || !IsHomePlate(zone)) continue;
                    count++;
                    string error = Check(zone);
                    if (error == null)
                    {
                        var ball = ReadReference(zone, "ball");
                        var contact = Child(zone.transform, "ContactZone", "BatContactBehaviour");
                        var crossing = Child(zone.transform, "PitchCrossing", "PitchCrossingBehaviour");
                        if (ReadReference(contact, "flight") != ball || ReadReference(crossing, "flight") != ball ||
                            ReadReference(ball, "motionObserver") != crossing) error = "Ball references are inconsistent.";
                    }
                    if (error == null) continue;
                    errors++;
                    Debug.LogError("HomePlate " + zone.name + ": " + error, zone);
                }
            }
            Debug.Log("HomePlate validation: " + count + " checked, " + errors + " errors.");
        }

        // The package prefabs themselves: the shared HomePlateSet and the LocalPracticeLane.
        [MenuItem("Tools/VVBC/HomePlate/Validate Package Prefabs")]
        internal static string ValidatePackagePrefabs()
        {
            var set = AssetDatabase.LoadAssetAtPath<GameObject>(HomePlateSetPrefab);
            var lane = AssetDatabase.LoadAssetAtPath<GameObject>(LocalLanePrefab);
            var controller = set == null ? null
                : set.GetComponents<UdonBehaviour>().FirstOrDefault(b => IsProgram(b, "HomePlateSetBehaviour"));
            var laneController = lane == null ? null
                : lane.GetComponents<UdonBehaviour>().FirstOrDefault(b => IsProgram(b, "LocalLaneBehaviour"));
            string error = set == null ? "HomePlateSet.prefab is missing."
                : lane == null ? "LocalPracticeLane.prefab is missing."
                : controller == null ? "HomePlateSet.prefab has no HomePlateSetBehaviour on its root."
                : laneController == null ? "LocalPracticeLane.prefab has no LocalLaneBehaviour on its root."
                : CheckSet(controller) ?? CheckLocalLane(laneController);
            if (error != null) Debug.LogError("HomePlate package prefabs: " + error);
            else Debug.Log("HomePlate package prefabs: valid.");
            return error;
        }
    }
}
