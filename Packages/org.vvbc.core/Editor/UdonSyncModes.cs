using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Editor
{
    // The sync mode a T# source declares lives on each UdonBehaviour component, and Unity writes it
    // only when the object is drawn, its program compiles or an open scene is built. A package
    // prefab that was never touched since keeps an older mode and ships it to every scene that
    // does not override it (docs/development/udon-pitfall-hardening.md, B-P1). The toolchain check
    // reports the UdonBehaviours that differ; this command writes the declared mode into the
    // package prefabs.
    internal static class UdonSyncModes
    {
        private const string PrefabFolder = "Packages/org.vvbc.core/Runtime/Prefabs";

        // The value a T# compile stores for [UdonBehaviourSyncMode] -> Networking.SyncType.
        // Any (0) and NoVariableSync (2) leave the mode to the component.
        private static bool TryDeclared(UdonBehaviour udon, out Networking.SyncType type)
        {
            type = Networking.SyncType.Unknown;
            if (udon == null || udon.programSource == null) return false;
            var declared = new SerializedObject(udon.programSource).FindProperty("declaredBehaviourSyncMode");
            if (declared == null) return false;
            switch (declared.intValue)
            {
                case 1: type = Networking.SyncType.None; return true;
                case 3: type = Networking.SyncType.Continuous; return true;
                case 4: type = Networking.SyncType.Manual; return true;
                default: return false;
            }
        }

        [MenuItem("Tools/VVBC/Udon/Apply Declared Sync Modes To Package Prefabs")]
        internal static void ApplyToPackagePrefabs()
        {
            var changed = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { PrefabFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    int count = 0;
                    foreach (var udon in root.GetComponentsInChildren<UdonBehaviour>(true))
                    {
                        // A nested prefab is written in its own file.
                        if (PrefabUtility.IsPartOfPrefabInstance(udon)) continue;
                        if (!TryDeclared(udon, out var type) || udon.SyncMethod == type) continue;
                        if (type != Networking.SyncType.None && Conflicts(udon, type))
                        {
                            Debug.LogWarning("[VVBC] " + path + ": " + udon.programSource.name +
                                " shares its GameObject with an UdonBehaviour that declares another sync mode; left as it is.");
                            continue;
                        }
                        udon.SyncMethod = type;
                        EditorUtility.SetDirty(udon);
                        count++;
                    }
                    if (count > 0)
                    {
                        PrefabUtility.SaveAsPrefabAsset(root, path);
                        changed.Add(path + " (" + count + ")");
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
            Debug.Log("[VVBC] Declared sync modes: " +
                (changed.Count == 0 ? "every package prefab already matches." : "wrote " + string.Join(", ", changed)));
        }

        // Synced UdonBehaviours on one GameObject have to share one mode.
        private static bool Conflicts(UdonBehaviour udon, Networking.SyncType type)
        {
            foreach (var other in udon.GetComponents<UdonBehaviour>())
            {
                if (other == udon) continue;
                if (TryDeclared(other, out var otherType) && otherType != Networking.SyncType.None && otherType != type) return true;
            }
            return false;
        }
    }
}
