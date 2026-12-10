using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // The MatchManager's sync groups (docs/development/match-state.md#sync-groups-and-send-priority):
    // the event receiver, the practice state and the event log each sync on their own child, so
    // their sends never carry the controller's state. Moves them off the root of MatchManager.prefab
    // and repoints every reference in the prefab and in the scenes that use it.
    internal static class MatchManagerSyncGroups
    {
        private const string MatchManagerPath = "Packages/org.vvbc.core/Runtime/Prefabs/MatchManager.prefab";

        // Program name and the child that holds it.
        internal static readonly string[,] Groups =
        {
            { "MatchEventReceiverBehaviour", "EventReceiver" },
            { "PracticeGameStateBehaviour", "PracticeState" },
            { "PlayEventLogSyncBehaviour", "EventLog" },
        };

        // The scenes that use the prefab, by GUID (package code names no project paths); a scene
        // missing from this project resolves to no path and is skipped.
        private static readonly string[] SceneGuids =
        {
            "df2e77b4c08c54c4e9dbbed26f4eb665", // Ballpark
            "ab6dd09ea0cd3d54d89d5737fe13b300", // Simulation
            "0620fc6e6f953bf4580e5bff8c87e916", // Samples/Scenes/Match
            "2367f1d448720104fb83706f860e8586", // TestStadium
        };

        private static IEnumerable<string> Scenes()
        {
            foreach (var guid in SceneGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(path) && AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null) yield return path;
            }
        }

        // The child that holds a group's Behaviour (created when missing).
        internal static GameObject Child(GameObject root, string name)
        {
            var found = root.transform.Find(name);
            if (found != null) return found.gameObject;
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            return child;
        }

        internal static UdonBehaviour OnObject(GameObject go, string program)
        {
            foreach (var u in go.GetComponents<UdonBehaviour>())
                if (u.programSource != null && u.programSource.name == program) return u;
            return null;
        }

        // The variable table of one Behaviour onto another of the same program.
        private static void CopyVariables(UdonBehaviour from, UdonBehaviour to)
        {
            var source = new SerializedObject(from);
            var target = new SerializedObject(to);
            foreach (var name in new[] { "serializedPublicVariablesBytesString", "publicVariablesUnityEngineObjects", "publicVariablesSerializationDataFormat" })
            {
                var property = source.FindProperty(name);
                if (property != null) target.CopyFromSerializedProperty(property);
            }
            target.FindProperty("serializedProgramAsset").objectReferenceValue = source.FindProperty("serializedProgramAsset").objectReferenceValue;
            target.ApplyModifiedPropertiesWithoutUndo();
            to.SyncMethod = from.SyncMethod;
        }

        // Every Udon variable (and array element) holding `from` now holds `to`.
        private static int Repoint(IEnumerable<UdonBehaviour> behaviours, Object from, Object to)
        {
            int changed = 0;
            foreach (var u in behaviours)
            {
                var so = new SerializedObject(u);
                var list = so.FindProperty("publicVariablesUnityEngineObjects");
                if (list == null) continue;
                bool any = false;
                for (int i = 0; i < list.arraySize; i++)
                {
                    var element = list.GetArrayElementAtIndex(i);
                    if (element.objectReferenceValue != from) continue;
                    element.objectReferenceValue = to;
                    any = true;
                    changed++;
                }
                if (any) so.ApplyModifiedPropertiesWithoutUndo();
            }
            return changed;
        }

        [MenuItem("VVBC/Match/Split MatchManager Sync Groups (Prefab And Scenes)")]
        internal static void Migrate()
        {
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty)
                {
                    Debug.LogError("[VVBC] save or discard the open scenes first");
                    return;
                }
            var setup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                if (!SplitPrefab()) return;
                foreach (var path in Scenes()) RepointScene(path);
                RemoveOldFromPrefab();
                foreach (var path in Scenes()) CleanScene(path);
            }
            finally
            {
                if (setup.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(setup);
            }
        }

        // Step 1: a copy of each root Behaviour on its child; the prefab's own references move to it.
        private static bool SplitPrefab()
        {
            var root = PrefabUtility.LoadPrefabContents(MatchManagerPath);
            try
            {
                var all = root.GetComponentsInChildren<UdonBehaviour>(true);
                int moved = 0;
                for (int g = 0; g < Groups.GetLength(0); g++)
                {
                    var old = OnObject(root, Groups[g, 0]);
                    if (old == null) continue;
                    var child = Child(root, Groups[g, 1]);
                    var copy = OnObject(child, Groups[g, 0]) ?? child.AddComponent<UdonBehaviour>();
                    copy.programSource = old.programSource;
                    CopyVariables(old, copy);
                    moved++;
                }
                if (moved == 0)
                {
                    Debug.Log("[VVBC] MatchManager.prefab: sync groups already split");
                    return true;
                }
                all = root.GetComponentsInChildren<UdonBehaviour>(true);
                for (int g = 0; g < Groups.GetLength(0); g++)
                {
                    var old = OnObject(root, Groups[g, 0]);
                    if (old == null) continue;
                    var copy = OnObject(root.transform.Find(Groups[g, 1]).gameObject, Groups[g, 0]);
                    int n = Repoint(all, old, copy);
                    Debug.Log("[VVBC] MatchManager.prefab: " + Groups[g, 0] + " -> " + Groups[g, 1] + " (" + n + " references)");
                }
                PrefabUtility.SaveAsPrefabAsset(root, MatchManagerPath);
                return true;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        private static List<GameObject> Instances(UnityEngine.SceneManagement.Scene scene)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MatchManagerPath);
            var found = new List<GameObject>();
            foreach (var t in Object.FindObjectsOfType<Transform>(true))
            {
                if (t.gameObject.scene != scene || !PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject)) continue;
                if (PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) == prefab) found.Add(t.gameObject);
            }
            return found;
        }

        // Step 2: the scene's own values of the old Behaviours go to the new ones, and every
        // reference in the scene moves to them.
        private static void RepointScene(string path)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            var all = Object.FindObjectsOfType<UdonBehaviour>(true);
            int changed = 0;
            foreach (var instance in Instances(scene))
            {
                for (int g = 0; g < Groups.GetLength(0); g++)
                {
                    var old = OnObject(instance, Groups[g, 0]);
                    var childTransform = instance.transform.Find(Groups[g, 1]);
                    var copy = childTransform != null ? OnObject(childTransform.gameObject, Groups[g, 0]) : null;
                    if (old == null || copy == null) continue;
                    CopyVariables(old, copy);
                }
                for (int g = 0; g < Groups.GetLength(0); g++)
                {
                    var old = OnObject(instance, Groups[g, 0]);
                    var childTransform = instance.transform.Find(Groups[g, 1]);
                    var copy = childTransform != null ? OnObject(childTransform.gameObject, Groups[g, 0]) : null;
                    if (old == null || copy == null) continue;
                    changed += Repoint(all, old, copy);
                }
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[VVBC] " + path + ": " + changed + " references moved to the sync group children");
        }

        // Step 3: the old Behaviours leave the prefab root.
        private static void RemoveOldFromPrefab()
        {
            var root = PrefabUtility.LoadPrefabContents(MatchManagerPath);
            try
            {
                for (int g = 0; g < Groups.GetLength(0); g++)
                {
                    var old = OnObject(root, Groups[g, 0]);
                    if (old != null) Object.DestroyImmediate(old);
                }
                PrefabUtility.SaveAsPrefabAsset(root, MatchManagerPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // Step 4: overrides of the removed Behaviours are dropped from the scene.
        private static void CleanScene(string path)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            int dropped = 0;
            foreach (var instance in Instances(scene))
            {
                var modifications = PrefabUtility.GetPropertyModifications(instance);
                if (modifications == null) continue;
                var kept = modifications.Where(m => m.target != null).ToArray();
                dropped += modifications.Length - kept.Length;
                if (kept.Length != modifications.Length) PrefabUtility.SetPropertyModifications(instance, kept);
            }
            Debug.Log("[VVBC] " + path + ": " + dropped + " overrides of removed components dropped");
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
    }
}
