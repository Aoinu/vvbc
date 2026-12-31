using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;

namespace VVBC.Editor
{
    // Puts the practice aids on the UI layer (docs/development/broadcast-camera.md#layers-and-exclusion-r8),
    // so the broadcast cameras, which never draw UI, leave them out while players still see them.
    // VVBC > Broadcast > Move Aids To UI Layer; safe to run again (after a builder recreated an aid).
    //
    // Renderers only: an object with a collider or an interactive canvas (VRCUiShape) keeps its
    // layer, and so does everything belonging to a nested prefab (its own prefab is listed instead).
    // A switch whose renderer sits on its collider's object gets its visual split into a child.
    internal static class BroadcastAidLayers
    {
        private const int UiLayer = 5;
        private const string Prefabs = "Packages/org.vvbc.core/Runtime/Prefabs/";

        // Prefab -> the subtrees (paths under the prefab root, "" = the root) whose renderers are aids.
        private static readonly (string prefab, string[] paths)[] Aids =
        {
            ("HomePlate.prefab", new[] { "BallPhantom", "StrikeZoneFrame", "PitchFade", "LandingIndicator" }),
            // FlightVisual/SpeedTrail is not an aid: the broadcast shows it for pitches (BallBehaviour swaps it
            // for FlightVisual/BroadcastTrail on hits and throws).
            ("Ball.prefab", new[] { "Visual/BallModel/Outline", "FlightVisual/FlightPath", "FlightVisual/Marker" }),
            ("HomePlateSet.prefab", new[] { "PermanentObjects/MachineVisibilitySwitch" }),
            ("ThrowAim.prefab", new[] { "Tracker" }),
            ("ManualPitchMound.prefab", new[] { "Cursor", "Feedback" }),
            ("LocalPracticeLane.prefab", new[] { "Controls/BattingSwitch", "Controls/PitchingSwitch" }),
            ("BattingResultPanel.prefab", new[] { "" }),
            ("BattingFeedback.prefab", new[] { "" }),
        };

        // Switch prefabs whose MeshRenderer shares the collider's GameObject.
        private static readonly string[] SplitSwitches = { "BatSpawnSwitch.prefab", "MoundRecallSwitch.prefab" };

        // Aids that are scene objects (not in a VVBC prefab) in the open scene, by program.
        private static readonly string[] ScenePrograms = { "CatcherLeadBehaviour" };

        [MenuItem("VVBC/Broadcast/Move Aids To UI Layer")]
        internal static void MoveAids()
        {
            var log = new List<string>();
            foreach (var (prefab, paths) in Aids) EditPrefab(Prefabs + prefab, root =>
            {
                int moved = 0;
                foreach (string path in paths)
                {
                    var target = path.Length == 0 ? root.transform : root.transform.Find(path);
                    if (target == null)
                    {
                        log.Add(prefab + ": missing " + path);
                        continue;
                    }
                    moved += MoveTree(target, root, true);
                }
                log.Add(prefab + ": " + moved + " object(s)");
                return moved > 0;
            });
            foreach (string prefab in SplitSwitches) EditPrefab(Prefabs + prefab, root =>
            {
                bool changed = SplitVisual(root);
                log.Add(prefab + (changed ? ": visual split onto UI" : ": already split"));
                return changed;
            });
            int sceneMoved = 0;
            foreach (var udon in Object.FindObjectsOfType<VRC.Udon.UdonBehaviour>(true))
            {
                if (udon.programSource == null || System.Array.IndexOf(ScenePrograms, udon.programSource.name) < 0) continue;
                if (PrefabUtility.IsPartOfPrefabInstance(udon.gameObject) && !PrefabUtility.IsAddedGameObjectOverride(udon.gameObject)) continue;
                sceneMoved += MoveTree(udon.transform, null, false);
                EditorSceneManager.MarkSceneDirty(udon.gameObject.scene);
            }
            log.Add("open scene: " + sceneMoved + " object(s)");
            AssetDatabase.SaveAssets();
            Debug.Log("[VVBC] Aids on the UI layer:\n" + string.Join("\n", log));
        }

        private static void EditPrefab(string path, System.Func<GameObject, bool> edit)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                if (edit(root)) PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // Sets UI on every object of the subtree that draws and is not interactive; returns how many changed.
        private static int MoveTree(Transform t, GameObject prefabRoot, bool inPrefab)
        {
            if (t.GetComponent<VRCUiShape>() != null || t.GetComponent<GraphicRaycaster>() != null) return 0;
            // A nested prefab's objects are that prefab's own (listed separately).
            if (inPrefab && t.gameObject != prefabRoot && PrefabUtility.IsPartOfPrefabInstance(t.gameObject)) return 0;
            int moved = 0;
            bool draws = t.GetComponent<Renderer>() != null || t.GetComponent<Canvas>() != null || t.GetComponent<CanvasRenderer>() != null;
            if (draws && t.GetComponent<Collider>() == null && t.gameObject.layer != UiLayer)
            {
                t.gameObject.layer = UiLayer;
                moved++;
            }
            for (int i = 0; i < t.childCount; i++) moved += MoveTree(t.GetChild(i), prefabRoot, inPrefab);
            return moved;
        }

        // Moves the root's mesh onto a "Visual" child on UI; the collider and behaviour stay on the root.
        private static bool SplitVisual(GameObject root)
        {
            var renderer = root.GetComponent<MeshRenderer>();
            var filter = root.GetComponent<MeshFilter>();
            if (renderer == null || filter == null) return false;
            var visual = new GameObject("Visual");
            visual.layer = UiLayer;
            visual.transform.SetParent(root.transform, false);
            visual.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var copy = visual.AddComponent<MeshRenderer>();
            copy.sharedMaterials = renderer.sharedMaterials;
            copy.shadowCastingMode = renderer.shadowCastingMode;
            copy.receiveShadows = renderer.receiveShadows;
            copy.lightProbeUsage = renderer.lightProbeUsage;
            copy.reflectionProbeUsage = renderer.reflectionProbeUsage;
            copy.enabled = renderer.enabled;
            Object.DestroyImmediate(renderer);
            Object.DestroyImmediate(filter);
            return true;
        }
    }
}
