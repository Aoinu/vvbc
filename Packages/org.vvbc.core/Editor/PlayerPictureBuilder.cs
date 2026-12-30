using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Editor
{
    // The PlayerObject template that keeps each player's picture address (docs/development/player-profile.md).
    // Connecting the menu puts it into the scene.
    internal static class PlayerPictureBuilder
    {
        private const string RuntimeFolder = "Packages/org.vvbc.core/Runtime/";
        private const string TemplatePath = RuntimeFolder + "Prefabs/VVBCPlayerPictureTemplate.prefab";

        internal static void CreatePrograms()
        {
            string[] programs = { nameof(PlayerPictureBehaviour), nameof(PlayerPicturesBehaviour), nameof(ImageQueueBehaviour) };
            foreach (var program in programs) UmpireConsoleBuilder.EnsureProgram(program, RuntimeFolder);
        }

        private static GameObject Template()
        {
            if (File.Exists(TemplatePath)) return AssetDatabase.LoadAssetAtPath<GameObject>(TemplatePath);
            var root = new GameObject(Path.GetFileNameWithoutExtension(TemplatePath));
            try
            {
                var udon = UnifiedMenuBuilder.AddUdon(root, nameof(PlayerPictureBehaviour), RuntimeFolder);
                udon.SyncMethod = Networking.SyncType.Manual;
                root.AddComponent<VRCPlayerObject>();
                root.AddComponent<VRCEnablePersistence>();
                return PrefabUtility.SaveAsPrefabAsset(root, TemplatePath);
            }
            finally { Object.DestroyImmediate(root); }
        }

        internal static void PlaceIn(Scene scene)
        {
            foreach (var picture in Object.FindObjectsOfType<UdonBehaviour>(true))
                if (picture.gameObject.scene == scene && picture.programSource != null &&
                    picture.programSource.name == nameof(PlayerPictureBehaviour)) return;
            var placed = (GameObject)PrefabUtility.InstantiatePrefab(Template(), scene);
            Undo.RegisterCreatedObjectUndo(placed, "Place player pictures");
        }
    }
}
