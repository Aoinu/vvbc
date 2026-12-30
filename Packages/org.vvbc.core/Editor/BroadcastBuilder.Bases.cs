using System;
using Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // The shots of steals and of runs coming in (docs/development/broadcast-camera.md#steals-and-runs),
    // the recorder of the match's results, and the backstop net the broadcast does not draw.
    //
    // VVBC > Broadcast > Update In Open Scene brings a broadcast built before them up to date: it adds
    // what is missing and rebuilds the graphics, and leaves the rest of the scene and its network IDs.
    internal static partial class BroadcastBuilder
    {
        private const string StatsAdapterName = "StatsAdapter";
        // Catcher, first base, the runner and second base in one picture.
        private static readonly Vector3 StealC5Angles = new Vector3(18f, 184.5f, 0f);
        private const float StealC5Fov = 16f;
        // Home plate, second base, the runner and third base.
        private static readonly Vector3 StealC2Aim = new Vector3(9f, 0.5f, -21.5f);
        private const float StealC2Fov = 17f;

        [MenuItem("VVBC/Broadcast/Update In Open Scene")]
        internal static void UpdateInOpenScene()
        {
            var root = GameObject.Find(RootName);
            if (root == null) throw new InvalidOperationException("No " + RootName + " in the open scene: VVBC > Broadcast > Build In Open Scene");
            var logic = root.transform.Find("Logic");
            var rig = root.transform.Find("Rig");
            var director = logic.Find("Director").GetComponent<UdonBehaviour>();
            Undo.RegisterFullObjectHierarchyUndo(rig.gameObject, "Update VVBC broadcast");
            Undo.RecordObject(director, "Update VVBC broadcast");

            director.publicVariables.TryGetVariableValue("shots", out CinemachineVirtualCamera[] old);
            const int first = BroadcastDirectorBehaviour.ShotStealC5Wide;
            if (old == null || old.Length < first) throw new InvalidOperationException("The broadcast is older than the steal shots' order: build it again");
            if (old.Length < BroadcastDirectorBehaviour.ShotCount)
            {
                var shots = new CinemachineVirtualCamera[BroadcastDirectorBehaviour.ShotCount];
                Array.Copy(old, shots, first);
                AddBaseShots(rig.Find("Targets"), rig.Find("Shots"), shots, director);
                Set(director, "shots", shots);
            }
            UpdateCamerasAndZoneFrame(logic, rig, director);
            var camera = rig.Find("ProgramCamera").GetComponent<Camera>();
            camera.cullingMask = CullingMask;
            camera.GetComponent<CinemachineBrain>().m_CustomBlends = Blends();
            HideBackstopNet();
            EditorUtility.SetDirty(director);
            BroadcastGraphicsBuilder.RebuildInOpenScene();
            Debug.Log("[VVBC] Broadcast updated in " + root.scene.name);
        }

        // The low cameras' place, the dugouts an out batter disappears into and the pitching shot's strike zone
        // frame; everything else in the scene stays.
        [MenuItem("VVBC/Broadcast/Update Cameras And Zone Frame In Open Scene")]
        internal static void UpdateCamerasInOpenScene()
        {
            var root = GameObject.Find(RootName);
            if (root == null) throw new InvalidOperationException("No " + RootName + " in the open scene: VVBC > Broadcast > Build In Open Scene");
            var logic = root.transform.Find("Logic");
            var rig = root.transform.Find("Rig");
            var director = logic.Find("Director").GetComponent<UdonBehaviour>();
            Undo.RegisterFullObjectHierarchyUndo(rig.gameObject, "Update VVBC cameras");
            Undo.RecordObject(director, "Update VVBC cameras");
            UpdateCamerasAndZoneFrame(logic, rig, director);
            EditorUtility.SetDirty(director);
            EditorSceneManager.MarkSceneDirty(root.scene);
        }

        private static void UpdateCamerasAndZoneFrame(Transform logic, Transform rig, UdonBehaviour director)
        {
            foreach (var shot in rig.Find("Shots").GetComponentsInChildren<CinemachineVirtualCamera>(true))
            {
                if (shot.name.StartsWith("C3")) shot.transform.position = C3Position;
                else if (shot.name.StartsWith("C4")) shot.transform.position = C4Position;
                if (shot.name == "C3PlateWide") shot.m_Lens.FieldOfView = PlateWideFov;
                else if (shot.name == "C3Plate") SetZoom(shot, PlateMinFov, PlateMaxFov);
                else if (shot.name == "C3Home") SetZoom(shot, HomeMinFov, PlateMaxFov);
            }
            var shotRoot = rig.Find("Shots");
            HoldFollowShots(rig.Find("Targets"), shotRoot.Find("C2Follow").GetComponent<CinemachineVirtualCamera>(),
                shotRoot.Find("C5Follow").GetComponent<CinemachineVirtualCamera>(), director);
            SetDugouts(director);
            EnsureZoneFrame(logic, director);
        }

        // C2Follow and C5Follow frame two points the director sets, so that their width holds still
        // (BroadcastDirectorBehaviour.Width.cs); the composer eases to a new width over about a second.
        private static void HoldFollowShots(Transform targets, CinemachineVirtualCamera c2, CinemachineVirtualCamera c5, UdonBehaviour director)
        {
            var found = targets.Find("FrameGroup");
            if (found == null)
            {
                var top = Child(targets, "FrameTop");
                top.position = Vector3.up * 2f;
                var bottom = Child(targets, "FrameBottom");
                bottom.position = Vector3.zero;
                found = TargetGroup(targets, "FrameGroup", (top, 1f, 0f), (bottom, 1f, 0f)).transform;
            }
            var frame = found.GetComponent<CinemachineTargetGroup>();
            foreach (var (shot, maxFov) in new[] { (c2, BroadcastDirectorBehaviour.C2FollowMaxFov), (c5, BroadcastDirectorBehaviour.C5FollowMaxFov) })
            {
                if (shot.GetCinemachineComponent<CinemachineGroupComposer>() == null) Framed(shot, frame, 0.5f, 1f, 2f, false);
                var composer = shot.GetCinemachineComponent<CinemachineGroupComposer>();
                shot.LookAt = found;
                composer.m_GroupFramingSize = BroadcastDirectorBehaviour.FrameShare;
                composer.m_FrameDamping = 2.5f;
                composer.m_MinimumFOV = BroadcastDirectorBehaviour.FollowMinFov;
                composer.m_MaximumFOV = maxFov;
                EditorUtility.SetDirty(shot);
                EditorUtility.SetDirty(composer);
            }
            Set(director, "frameTop", targets.Find("FrameTop"));
            Set(director, "frameBottom", targets.Find("FrameBottom"));
        }

        private static void SetZoom(CinemachineVirtualCamera shot, float min, float max)
        {
            var composer = shot.GetCinemachineComponent<CinemachineGroupComposer>();
            composer.m_MinimumFOV = min;
            composer.m_MaximumFOV = max;
        }

        // The dugout voice zones' boxes (docs/development/dugout-voice.md).
        private static void SetDugouts(UdonBehaviour director)
        {
            var boxes = new System.Collections.Generic.List<BoxCollider>();
            foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                if (u.programSource != null && u.programSource.name == "DugoutVoiceZoneBehaviour" && u.TryGetComponent(out BoxCollider box)) boxes.Add(box);
            if (boxes.Count == 0) Debug.LogWarning("[VVBC] Broadcast: no dugout voice zones; an out batter is followed into the dugout");
            boxes.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            Set(director, "dugouts", boxes.ToArray());
        }

        // The five shots after the others, with the points of the play the director moves.
        private static void AddBaseShots(Transform targets, Transform shotRoot, CinemachineVirtualCamera[] shots, UdonBehaviour director)
        {
            var playBase = Child(targets, "PlayBase");
            playBase.position = new Vector3(0f, 1f, 0f);
            var playRunner = Child(targets, "PlayRunner");
            playRunner.position = new Vector3(0f, 1f, 0f);
            var play = TargetGroup(targets, "PlayGroup", (playBase, 1f, 1.5f), (playRunner, 1f, 1.2f));
            shots[BroadcastDirectorBehaviour.ShotStealC5Wide] = Vcam(shotRoot, "StealC5Wide", C5Position, C5Position + Quaternion.Euler(StealC5Angles) * Vector3.forward, StealC5Fov);
            shots[BroadcastDirectorBehaviour.ShotStealC5] = Framed(Vcam(shotRoot, "StealC5", C5Position, new Vector3(-3.5f, 0.8f, -34f), 10f), play, 0.45f, 5f, 11f, false);
            shots[BroadcastDirectorBehaviour.ShotStealC2Wide] = Vcam(shotRoot, "StealC2Wide", C2Position, StealC2Aim, StealC2Fov);
            shots[BroadcastDirectorBehaviour.ShotStealC2] = Framed(Vcam(shotRoot, "StealC2", C2Position, new Vector3(17.5f, 0.8f, -20.2f), 10f), play, 0.45f, 6.5f, 12f, false);
            shots[BroadcastDirectorBehaviour.ShotC3Home] = Framed(Vcam(shotRoot, "C3Home", C3Position, new Vector3(2.6f, 1f, -2.6f), PlateWideFov), play, 0.6f, HomeMinFov, PlateMaxFov, false);
            for (int i = BroadcastDirectorBehaviour.ShotStealC5Wide; i < BroadcastDirectorBehaviour.ShotCount; i++)
                shots[i].m_StandbyUpdate = CinemachineVirtualCameraBase.StandbyUpdateMode.Never;
            Set(director, "playBase", playBase);
            Set(director, "playRunner", playRunner);
        }

        // The recorder (BroadcastStatsAdapterBehaviour) next to the adapter, wired to the same Behaviours.
        internal static UdonBehaviour EnsureStats(Transform logic)
        {
            var adapter = logic.Find("Adapter").GetComponent<UdonBehaviour>();
            var child = logic.Find(StatsAdapterName);
            var stats = child != null ? child.GetComponent<UdonBehaviour>() : null;
            if (stats == null)
            {
                stats = AddUdon(Child(logic, StatsAdapterName).gameObject, "BroadcastStatsAdapterBehaviour", RootFolder);
                Undo.RegisterCreatedObjectUndo(stats.gameObject, "VVBC broadcast stats");
            }
            Undo.RecordObject(adapter, "VVBC broadcast stats");
            foreach (string name in new[] { "ball", "match", "roster" })
            {
                adapter.publicVariables.TryGetVariableValue(name, out UdonBehaviour used);
                Set(stats, name, used);
            }
            Set(stats, "source", adapter);
            Set(adapter, "stats", stats);
            // The day of each player and the pictures (TodayRecordBuilder connects them too, whichever is built last).
            foreach (var (name, program) in new[] { ("record", nameof(TodayRecordBehaviour)), ("pictures", nameof(PlayerPicturesBehaviour)) })
            {
                var used = TodayRecordBuilder.InScene(logic.gameObject.scene, program);
                if (used != null) Set(stats, name, used);
            }
            EditorUtility.SetDirty(adapter);
            return stats;
        }

        // The backstop net and its supports go to the layer the broadcast leaves out. The net's collider
        // moves to a child on the layer it had (the renderer keeps its object and so its baked light):
        // what the net stops does not change.
        private static void HideBackstopNet()
        {
            int hidden = 0;
            foreach (var renderer in Object.FindObjectsOfType<MeshRenderer>(true))
            {
                var go = renderer.gameObject;
                if (!go.name.StartsWith("BackstopNet", StringComparison.Ordinal) || go.layer == UnseenLayer) continue;
                foreach (var collider in go.GetComponents<Collider>())
                {
                    if (!collider.enabled) continue;
                    var body = new GameObject(go.name + "Collider") { layer = go.layer, tag = go.tag };
                    Undo.RegisterCreatedObjectUndo(body, "Hide the backstop net from the broadcast");
                    body.transform.SetParent(go.transform, false);
                    EditorUtility.CopySerialized(collider, body.AddComponent(collider.GetType()));
                    Undo.RecordObject(collider, "Hide the backstop net from the broadcast");
                    collider.enabled = false;
                    if (PrefabUtility.IsPartOfPrefabInstance(collider)) PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
                }
                Undo.RecordObject(go, "Hide the backstop net from the broadcast");
                go.layer = UnseenLayer;
                if (PrefabUtility.IsPartOfPrefabInstance(go)) PrefabUtility.RecordPrefabInstancePropertyModifications(go);
                hidden++;
            }
            Debug.Log("[VVBC] Broadcast: " + hidden + " parts of the backstop net moved to layer " + UnseenLayer);
        }
    }
}
