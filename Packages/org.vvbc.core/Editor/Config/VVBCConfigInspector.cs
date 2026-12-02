using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRC.Udon;

namespace VVBC.Editor
{
    // The VVBCConfigRoot Inspector: where its values come from, any problem that would stop a
    // build, and a manual bake. The values themselves are shown read-only.
    internal static class VVBCConfigInspector
    {
        internal const string ProgramName = "VVBCConfigRootBehaviour";

        internal static void Draw(UdonBehaviour behaviour)
        {
            EditorGUILayout.HelpBox("Generated: these values are baked from the VVBC config asset on scene save, on entering " +
                "Play mode and before a VRChat build. Edit the asset, not this component.", MessageType.Info);
            var errors = new List<string>();
            var scene = behaviour.gameObject.scene;
            VVBCConfigBake.CheckScene(scene, errors, out VVBCConfigAsset config);
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("Config Asset", config, typeof(VVBCConfigAsset), false);
            foreach (string error in errors) EditorGUILayout.HelpBox(error, MessageType.Error);
            using (new EditorGUI.DisabledScope(config == null || errors.Count > 0))
                if (GUILayout.Button("Bake Now")) VVBCConfigBake.Bake(scene, markDirty: true, reportMissingRoot: true);
            EditorGUILayout.Space();
        }
    }
}
