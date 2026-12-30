using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // The record of the day (docs/development/player-profile.md#todays-record): its own sync group on a child of
    // MatchManager.prefab, and in the open scene what it reads and who reads it.
    internal static class TodayRecordBuilder
    {
        private const string MatchManagerPath = "Packages/org.vvbc.core/Runtime/Prefabs/MatchManager.prefab";
        private const string RuntimeFolder = "Packages/org.vvbc.core/Runtime/";
        private const string BallPath = "HomePlateSet/SharedRig/Ball";
        private const string Program = nameof(TodayRecordBehaviour);
        private const string ChildName = "TodayRecord";

        [MenuItem("VVBC/Match/Build Today's Record (Prefab And Open Scene)")]
        internal static void Build()
        {
            UmpireConsoleBuilder.EnsureProgram(Program, RuntimeFolder);
            BuildPrefab();
            Connect(SceneManager.GetActiveScene());
        }

        private static void BuildPrefab()
        {
            var root = PrefabUtility.LoadPrefabContents(MatchManagerPath);
            try
            {
                var child = MatchManagerSyncGroups.Child(root, ChildName);
                var record = MatchManagerSyncGroups.OnObject(child, Program);
                if (record == null) record = UnifiedMenuBuilder.AddUdon(child, Program, RuntimeFolder);
                record.SyncMethod = Networking.SyncType.Manual;
                foreach (var udon in root.GetComponentsInChildren<UdonBehaviour>(true))
                    if (udon.programSource != null && udon.programSource.name == nameof(MatchControllerBehaviour)) UmpireConsoleBuilder.Set(record, "match", udon);
                PrefabUtility.SaveAsPrefabAsset(root, MatchManagerPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        internal static void Connect(Scene scene)
        {
            var record = InScene(scene, Program);
            if (record == null) throw new InvalidOperationException("No MatchManager with a " + ChildName + " in " + scene.name);
            var ball = GameObject.Find(BallPath);
            foreach (var udon in ball != null ? ball.GetComponents<UdonBehaviour>() : new UdonBehaviour[0])
                if (udon.programSource != null && udon.programSource.name == nameof(BallBehaviour)) Link(record, "ball", udon);
            Link(record, "match", InScene(scene, nameof(MatchControllerBehaviour)));
            Link(record, "roster", InScene(scene, nameof(RosterManagerBehaviour)));
            var pictures = InScene(scene, nameof(PlayerPicturesBehaviour));
            foreach (string reader in new[] { nameof(BroadcastStatsAdapterBehaviour), nameof(BackScreenIntroBehaviour) })
            {
                var udon = InScene(scene, reader);
                if (udon == null) continue;
                Link(udon, "record", record);
                Link(udon, "pictures", pictures);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] " + scene.name + ": the day's record connected (ball " + (ball != null ? "found" : "MISSING") + ")");
        }

        internal static UdonBehaviour InScene(Scene scene, string program)
        {
            foreach (var udon in Object.FindObjectsOfType<UdonBehaviour>(true))
                if (udon.gameObject.scene == scene && udon.programSource != null && udon.programSource.name == program) return udon;
            return null;
        }

        private static void Link(UdonBehaviour udon, string symbol, UdonBehaviour value)
        {
            if (value != null) UdonFields.Write(udon, symbol, typeof(UdonBehaviour), value, "Build the day's record");
        }
    }
}
