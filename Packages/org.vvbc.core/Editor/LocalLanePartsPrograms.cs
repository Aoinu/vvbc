using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Udon;

namespace VVBC.Editor
{
    // A local practice lane instantiates its parts prefab at runtime (docs/development/local-practice-lane.md).
    // An UdonBehaviour runs the program its serializedProgramAsset names; the SDK refreshes that
    // reference in scenes and in the project's own prefabs, but not in a prefab of a package. The
    // serialized programs are generated per machine (their folder is not tracked), so the parts
    // prefab is refreshed before Play and before a scene is built.
    [InitializeOnLoad]
    internal static class LocalLanePartsPrograms
    {
        static LocalLanePartsPrograms()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.ExitingEditMode) return;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded) { Refresh(scene); Report(scene); }
            }
        }

        // Refreshes the parts prefab of every local lane in the scene; returns the references written.
        internal static int Refresh(Scene scene)
        {
            int written = 0;
            foreach (string path in PartsPrefabPaths(scene)) written += Refresh(path);
            return written;
        }

        // A lane wired to the wrong objects runs without an error of its own (docs/development/local-practice-lane.md).
        internal static void Report(Scene scene)
        {
            foreach (var lane in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<UdonBehaviour>(true)))
            {
                string error = HomePlateConnections.CheckLocalLane(lane);
                if (error != null) Debug.LogError("[VVBC] LocalLane " + lane.name + ": " + error, lane);
            }
        }

        internal static IEnumerable<string> PartsPrefabPaths(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return Enumerable.Empty<string>();
            var all = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<UdonBehaviour>(true)).ToArray();
            // The tutorial makes its partner the same way (docs/development/tutorial.md).
            var tutorials = all.Where(b => HomePlateConnections.IsProgram(b, "TutorialFieldingBehaviour")).ToArray();
            return all.Where(b => HomePlateConnections.IsProgram(b, "LocalLaneBehaviour")).Concat(tutorials)
                .Select(b => UdonFields.Read<GameObject>(b, "partsPrefab"))
                .Concat(tutorials.Select(b => UdonFields.Read<GameObject>(b, "bodyPrefab")))
                .Where(parts => parts != null && EditorUtility.IsPersistent(parts))
                .Select(AssetDatabase.GetAssetPath)
                .Where(path => !string.IsNullOrEmpty(path))
                .Distinct();
        }

        // The behaviours of a prefab whose program reference is not their program source's.
        internal static UdonBehaviour[] Stale(GameObject prefab)
        {
            return prefab.GetComponentsInChildren<UdonBehaviour>(true).Where(IsStale).ToArray();
        }

        private static bool IsStale(UdonBehaviour behaviour)
        {
            var source = behaviour.programSource as AbstractUdonProgramSource;
            if (source == null) return false;
            var reference = new SerializedObject(behaviour).FindProperty("serializedProgramAsset").objectReferenceValue;
            return reference != source.SerializedProgramAsset;
        }

        // Writes the prefab only when a reference is stale; returns the references written.
        internal static int Refresh(string prefabPath)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null || Stale(prefab).Length == 0) return 0;
            int written = 0;
            var contents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                foreach (var behaviour in contents.GetComponentsInChildren<UdonBehaviour>(true))
                {
                    var source = behaviour.programSource as AbstractUdonProgramSource;
                    if (source == null) continue;
                    var so = new SerializedObject(behaviour);
                    var reference = so.FindProperty("serializedProgramAsset");
                    if (reference.objectReferenceValue == source.SerializedProgramAsset) continue;
                    reference.objectReferenceValue = source.SerializedProgramAsset;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    written++;
                }
                if (written > 0) PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
            if (written > 0) Debug.Log("[VVBC] refreshed " + written + " program references in " + prefabPath);
            return written;
        }
    }

    // After the SDK's own reference pass (callbackOrder 0).
    internal sealed class LocalLanePartsBuildPreprocessor : IProcessSceneWithReport
    {
        public int callbackOrder => 1;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null) return; // entering Play: done by the play mode hook
            LocalLanePartsPrograms.Refresh(scene);
            LocalLanePartsPrograms.Report(scene);
        }
    }
}
