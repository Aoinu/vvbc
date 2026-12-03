using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Udon;

namespace VVBC.Simulation
{
    internal static class SimulationScene
    {
        internal const string Path = "Assets/VirtualVenueBaseballComponents/Simulation/Editor/Simulation.unity";

        internal static UdonBehaviour Find(Scene scene, string program)
        {
            return scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<UdonBehaviour>(true))
                .Single(u => u.programSource && u.programSource.name == program);
        }

        // Reuse the inspector's T# prefab override and serialization support.
        static object EditorCall(string type, string method, params object[] args) =>
            AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VVBC.Editor." + type))
                .First(t => t != null).GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, args);

        static void Link(UdonBehaviour u, string field, UdonBehaviour target) =>
            EditorCall("UdonFields", "Write", u, field, typeof(UdonBehaviour), target, "Simulation fixture");

        [MenuItem("VVBC/Simulation/Create Simulation Scene")]
        internal static void Create()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Create the fixture in Edit Mode.");
            var previous = SceneManager.GetActiveScene();
            var scene = EditorSceneManager.OpenScene("Packages/org.vvbc.core/Runtime/Samples/Scenes/Match.unity", OpenSceneMode.Additive);
            try
            {
                var plate = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Packages/org.vvbc.core/Runtime/Prefabs/HomePlate.prefab"), scene);
                var zone = Find(scene, "StrikeZoneBehaviour");
                var ball = Find(scene, "BallBehaviour");
                // The Match sample puts the floor on Default. Ball marks bounces on Environment.
                scene.GetRootGameObjects().Single(root => root.name == "Ground").layer =
                    LayerMask.NameToLayer("Environment");
                var reporter = Find(scene, "UmpirePitchReporterBehaviour");
                var adapter = Find(scene, "MatchBallQueryAdapterBehaviour");
                var controller = Find(scene, "MatchControllerBehaviour");
                var home = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<UdonBehaviour>(true))
                    .Single(u => u.programSource && u.programSource.name == "BaseZoneBehaviour" && u.transform.parent.name == "Home");
                plate.transform.position = home.transform.position;
                Link(zone, "ball", ball);
                EditorCall("HomePlateConnections", "Synchronize", zone);
                Link(reporter, "match", controller);
                Link(reporter, "ball", ball);
                EditorCall("UdonFields", "Write", reporter, "practiceField", typeof(bool), true, "Simulation fixture");
                Link(adapter, "ball", ball);
                Link(adapter, "strikeZone", zone);
                Link(controller, "practice", Find(scene, "PracticeGameStateBehaviour"));
                var bat = Find(scene, "BatBehaviour").gameObject;
                bat.SetActive(false);
                PrefabUtility.RecordPrefabInstancePropertyModifications(bat);
                var sync = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("TsukimiCode.UdonTools.Editor.TsukimiSyncMode"))
                    .First(t => t != null).GetMethod("ApplyToGameObject", BindingFlags.Static | BindingFlags.NonPublic);
                foreach (var go in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<UdonBehaviour>(true))
                    .Select(u => u.gameObject).Distinct())
                {
                    sync.Invoke(null, new object[] { go });
                    foreach (var u in go.GetComponents<UdonBehaviour>())
                        if (PrefabUtility.IsPartOfPrefabInstance(u)) PrefabUtility.RecordPrefabInstancePropertyModifications(u);
                }
                if (!EditorSceneManager.SaveScene(scene, Path, true)) throw new InvalidOperationException(Path);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
                if (previous.isLoaded) SceneManager.SetActiveScene(previous);
            }
        }
    }
}
