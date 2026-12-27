using UnityEditor;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Editor
{
    // The `PlayRecord` child of the PlayerObject template (docs/development/play-record.md). The menu
    // page is UnifiedMenuBuilder's.
    internal static class PlayRecordBuilder
    {
        internal const string RuntimeFolder = "Packages/org.vvbc.core/Runtime/";
        private const string TemplatePath = RuntimeFolder + "Prefabs/VVBCPlayerObjectTemplate.prefab";
        private const string ChildName = "PlayRecord";

        internal static void CreatePrograms()
        {
            UmpireConsoleBuilder.EnsureProgram("PlayRecordBehaviour", RuntimeFolder);
            UmpireConsoleBuilder.EnsureProgram("RecordPageBehaviour", RuntimeFolder);
        }

        [MenuItem("VVBC/Menu/Add Play Record To Player Object Template")]
        internal static void AddToTemplate()
        {
            CreatePrograms();
            var root = PrefabUtility.LoadPrefabContents(TemplatePath);
            try
            {
                if (root.transform.Find(ChildName) != null) { Debug.Log("[VVBC] the PlayerObject template has " + ChildName + " already"); return; }
                var child = new GameObject(ChildName);
                child.transform.SetParent(root.transform, false);
                var program = UmpireConsoleBuilder.EnsureProgram("PlayRecordBehaviour", RuntimeFolder);
                var udon = child.AddComponent<UdonBehaviour>();
                udon.programSource = program;
                var so = new SerializedObject(udon);
                so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
                so.ApplyModifiedPropertiesWithoutUndo();
                // No synced variables; a method other than None is what lets it take network events.
                udon.SyncMethod = Networking.SyncType.Manual;
                PrefabUtility.SaveAsPrefabAsset(root, TemplatePath);
                Debug.Log("[VVBC] " + ChildName + " added to the PlayerObject template");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
