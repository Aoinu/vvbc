using UnityEditor;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Editor
{
    // The parts of the FPS page (docs/development/fps-page.md) outside the menu: the frame rate
    // history texture with its materials, and the `Fps` child of the PlayerObject template.
    internal static class PlayerFpsBuilder
    {
        internal const string ProfilingFolder = "Packages/org.vvbc.core/Runtime/Profiling/";
        private const string HistoryPath = "Packages/org.vvbc.core/Runtime/Textures/FpsHistory.asset";
        private const string HistoryMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_FpsHistory.mat";
        private const string GraphMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_FpsGraph.mat";
        private const string TemplatePath = "Packages/org.vvbc.core/Runtime/Prefabs/VVBCPlayerObjectTemplate.prefab";
        private const string ChildName = "Fps";

        internal static void CreatePrograms()
        {
            UmpireConsoleBuilder.EnsureProgram("PlayerFpsBehaviour", ProfilingFolder);
            UmpireConsoleBuilder.EnsureProgram("FpsPageBehaviour", ProfilingFolder);
        }

        // One texel row, wide enough for one frame per texel or more up to 512 fps over 4 s.
        internal static CustomRenderTexture History()
        {
            var texture = AssetDatabase.LoadAssetAtPath<CustomRenderTexture>(HistoryPath);
            if (texture != null) return texture;
            texture = new CustomRenderTexture(2048, 1, RenderTextureFormat.R16, RenderTextureReadWrite.Linear)
            {
                material = Material(HistoryMaterialPath, "VVBC/Fps History"),
                updateMode = CustomRenderTextureUpdateMode.Realtime,
                initializationMode = CustomRenderTextureUpdateMode.OnLoad,
                initializationColor = Color.clear,
                doubleBuffered = true,
                useMipMap = false,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            AssetDatabase.CreateAsset(texture, HistoryPath);
            return texture;
        }

        internal static Material GraphMaterial() { return Material(GraphMaterialPath, "VVBC/Fps Graph"); }

        private static Material Material(string path, string shader)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(Shader.Find(shader));
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        [MenuItem("VVBC/Menu/Add Fps To Player Object Template")]
        internal static void AddToTemplate()
        {
            CreatePrograms();
            var root = PrefabUtility.LoadPrefabContents(TemplatePath);
            try
            {
                if (root.transform.Find(ChildName) != null) { Debug.Log("[VVBC] the PlayerObject template has " + ChildName + " already"); return; }
                var child = new GameObject(ChildName);
                child.transform.SetParent(root.transform, false);
                var program = UmpireConsoleBuilder.EnsureProgram("PlayerFpsBehaviour", ProfilingFolder);
                var udon = child.AddComponent<UdonBehaviour>();
                udon.programSource = program;
                var so = new SerializedObject(udon);
                so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
                so.ApplyModifiedPropertiesWithoutUndo();
                udon.SyncMethod = Networking.SyncType.Manual;
                PrefabUtility.SaveAsPrefabAsset(root, TemplatePath);
                Debug.Log("[VVBC] " + ChildName + " added to the PlayerObject template");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
