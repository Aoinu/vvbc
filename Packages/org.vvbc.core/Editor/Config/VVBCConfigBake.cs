using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TsukimiCode.UdonTools.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDKBase.Editor.BuildPipeline;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Bakes the scene's VVBCConfigAsset into its VVBCConfigRoot (docs/development/config-system.md):
    // when the scene is saved (also the save the VRChat SDK makes before a build) and when Play mode
    // is entered. Never while values are edited in the Inspector. Only values that differ are
    // written, without Undo. The VRChat build check only validates.
    [InitializeOnLoad]
    internal static class VVBCConfigBake
    {
        // The VVBCConfigRootBehaviour Program Asset (by GUID: the package check rejects literal asset folder paths).
        internal const string RootProgramGuid = "6e7c0ba66be224244b394ae9b96ec866";
        static string RootProgramPath => AssetDatabase.GUIDToAssetPath(RootProgramGuid);
        internal const string DefaultConfigPath = "Packages/org.vvbc.core/Editor/Config/VVBC Default Config.asset";
        private const string PackageRuntimePrefix = "Packages/org.vvbc.core/Runtime/";
        private const string LogPrefix = "[VVBC Config] ";

        private static FieldInfo[] _fields;

        static VVBCConfigBake()
        {
            EditorSceneManager.sceneSaving -= OnSceneSaving;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        // The baked settings: every AudioClip, AudioClip[], float and Color field of the asset, by field name.
        internal static FieldInfo[] Fields
        {
            get
            {
                if (_fields == null)
                    _fields = typeof(VVBCConfigAsset).GetFields(BindingFlags.Instance | BindingFlags.Public)
                        .Where(f => f.FieldType == typeof(AudioClip) || f.FieldType == typeof(AudioClip[]) || f.FieldType == typeof(float) || f.FieldType == typeof(Color)).ToArray();
                return _fields;
            }
        }

        private static void OnSceneSaving(Scene scene, string path)
        {
            if (Application.isPlaying) return;
            // The save writes the scene as it is now, so nothing is marked dirty.
            Bake(scene, markDirty: false, reportMissingRoot: true);
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.ExitingEditMode) return;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded) Bake(scene, markDirty: true, reportMissingRoot: true);
            }
        }

        // Returns the number of values written.
        internal static int Bake(Scene scene, bool markDirty, bool reportMissingRoot)
        {
            var errors = new List<string>();
            UdonBehaviour root = CheckScene(scene, errors, out VVBCConfigAsset config);
            if (root == null || config == null || errors.Count > 0)
            {
                if (errors.Count > 0 && (reportMissingRoot || root != null))
                    foreach (string error in errors) Debug.LogWarning(LogPrefix + error, root);
                return 0;
            }
            int written = 0;
            foreach (FieldInfo field in Fields)
            {
                object value = field.GetValue(config);
                // A copy of an array: the root must not share the asset's own array.
                if (value is AudioClip[] clips) value = (AudioClip[])clips.Clone();
                if (UdonFields.WriteGenerated(root, field.Name, field.FieldType, value)) written++;
            }
            if (written > 0 && markDirty)
            {
                EditorUtility.SetDirty(root);
                EditorSceneManager.MarkSceneDirty(scene);
            }
            if (written > 0)
                Debug.Log(LogPrefix + "Baked " + written + " value(s) from '" + AssetDatabase.GetAssetPath(config) +
                    "' into " + scene.name + "/" + VVBCConfigRootBehaviour.ObjectName + ".", root);
            return written;
        }

        // The scene's root, or null when it has none or more than one. errors lists every problem a
        // bake or a build must not ignore; a scene without VVBC package Behaviours needs no root.
        internal static UdonBehaviour CheckScene(Scene scene, List<string> errors, out VVBCConfigAsset config)
        {
            config = null;
            if (!scene.IsValid() || !scene.isLoaded) return null;
            var rootProgram = AssetDatabase.LoadAssetAtPath<TsukimiProgramAsset>(RootProgramPath);
            if (rootProgram == null)
            {
                errors.Add("The VVBCConfigRoot Program Asset is missing at " + RootProgramPath + ".");
                return null;
            }
            var roots = new List<UdonBehaviour>();
            bool usesPackage = false;
            foreach (GameObject top in scene.GetRootGameObjects())
            foreach (UdonBehaviour udon in top.GetComponentsInChildren<UdonBehaviour>(true))
            {
                if (udon.programSource == rootProgram) roots.Add(udon);
                else if (!usesPackage && udon.programSource != null &&
                         AssetDatabase.GetAssetPath(udon.programSource).StartsWith(PackageRuntimePrefix, StringComparison.Ordinal))
                    usesPackage = true;
            }
            if (roots.Count == 0)
            {
                if (usesPackage)
                    errors.Add("Scene '" + scene.name + "' uses VVBC Behaviours but has no " + VVBCConfigRootBehaviour.ObjectName +
                        ". Add one with Tools/VVBC/Config/Add Config Root to Active Scene.");
                return null;
            }
            if (roots.Count > 1)
            {
                errors.Add("Scene '" + scene.name + "' has " + roots.Count + " VVBCConfigRoot Behaviours; keep exactly one.");
                return null;
            }

            UdonBehaviour root = roots[0];
            GameObject go = root.gameObject;
            if (go.transform.parent != null || go.name != VVBCConfigRootBehaviour.ObjectName)
                errors.Add("The VVBCConfigRoot Behaviour must be on a root GameObject named '" + VVBCConfigRootBehaviour.ObjectName +
                    "' (found '" + PathOf(go.transform) + "').");
            if (!go.activeSelf) errors.Add("The " + VVBCConfigRootBehaviour.ObjectName + " GameObject must stay active (it is found by name).");
            if (go.GetComponents<UdonBehaviour>().Length != 1)
                errors.Add("The " + VVBCConfigRootBehaviour.ObjectName + " GameObject must hold no other UdonBehaviour.");
            if (PrefabUtility.IsPartOfPrefabInstance(go))
                errors.Add("The " + VVBCConfigRootBehaviour.ObjectName + " must not be a prefab instance (its values are baked per scene).");
            if (rootProgram.SerializedProgramAssetNoCreate == null)
                errors.Add("The VVBCConfigRoot Program has not been compiled.");
            else
                foreach (FieldInfo field in Fields)
                {
                    Type type = UdonFields.ExportedSymbolType(root, field.Name);
                    if (type != field.FieldType)
                        errors.Add("The VVBCConfigRoot Program has no public " + field.FieldType.Name + " '" + field.Name +
                            "'. Recompile it, or align VVBCConfigRootBehaviour with VVBCConfigAsset.");
                }
            config = ConfigFor(scene, errors);
            return root;
        }

        // The one asset that lists the scene, else the package default.
        internal static VVBCConfigAsset ConfigFor(Scene scene, List<string> errors)
        {
            var listing = new List<VVBCConfigAsset>();
            if (!string.IsNullOrEmpty(scene.path))
                foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(VVBCConfigAsset)))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (path == DefaultConfigPath) continue;
                    var asset = AssetDatabase.LoadAssetAtPath<VVBCConfigAsset>(path);
                    if (asset != null && asset.scenes != null &&
                        asset.scenes.Any(s => s != null && AssetDatabase.GetAssetPath(s) == scene.path))
                        listing.Add(asset);
                }
            if (listing.Count > 1)
            {
                errors.Add("Scene '" + scene.name + "' is listed by more than one VVBC config asset: " +
                    string.Join(", ", listing.Select(AssetDatabase.GetAssetPath)) + ".");
                return null;
            }
            if (listing.Count == 1) return listing[0];
            var fallback = AssetDatabase.LoadAssetAtPath<VVBCConfigAsset>(DefaultConfigPath);
            if (fallback == null) errors.Add("The package default config asset is missing at " + DefaultConfigPath + ".");
            return fallback;
        }

        private static string PathOf(Transform t)
        {
            return t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;
        }

        // ---- Menu ----

        [MenuItem("Tools/VVBC/Config/Add Config Root to Active Scene")]
        private static void AddRootToActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            var errors = new List<string>();
            if (CheckScene(scene, errors, out _) != null)
            {
                Debug.Log(LogPrefix + "Scene '" + scene.name + "' already has a " + VVBCConfigRootBehaviour.ObjectName + ".");
                return;
            }
            UdonBehaviour root = CreateRoot(scene);
            Selection.activeObject = root.gameObject;
            Bake(scene, markDirty: true, reportMissingRoot: true);
        }

        internal static UdonBehaviour CreateRoot(Scene scene)
        {
            var program = AssetDatabase.LoadAssetAtPath<TsukimiProgramAsset>(RootProgramPath);
            if (program == null) throw new InvalidOperationException("No Program Asset at " + RootProgramPath);
            var go = new GameObject(VVBCConfigRootBehaviour.ObjectName);
            Undo.RegisterCreatedObjectUndo(go, "Add VVBC Config Root");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.SetAsFirstSibling();
            var udon = Undo.AddComponent<UdonBehaviour>(go);
            udon.programSource = program;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(scene);
            return udon;
        }

        [MenuItem("Tools/VVBC/Config/Bake Open Scenes")]
        private static void BakeOpenScenes()
        {
            int total = 0;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded) total += Bake(scene, markDirty: true, reportMissingRoot: true);
            }
            Debug.Log(LogPrefix + "Bake finished: " + total + " value(s) written.");
        }

        [MenuItem("Tools/VVBC/Config/Validate Open Scenes")]
        internal static bool ValidateOpenScenes()
        {
            var errors = new List<string>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded) CheckScene(scene, errors, out _);
            }
            foreach (string error in errors) Debug.LogError(LogPrefix + error);
            if (errors.Count == 0) Debug.Log(LogPrefix + "Open scenes are valid.");
            return errors.Count == 0;
        }
    }

    // Runs before the SDK saves the open scenes (which bakes them): it only checks that every open
    // scene that uses VVBC has one valid root and a config asset, and stops the build otherwise.
    public sealed class VVBCConfigBuildCheck : IVRCSDKBuildRequestedCallback
    {
        public int callbackOrder => 20;

        public bool OnBuildRequested(VRCSDKRequestedBuildType requestedBuildType)
        {
            if (requestedBuildType != VRCSDKRequestedBuildType.Scene) return true;
            var errors = new List<string>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded) VVBCConfigBake.CheckScene(scene, errors, out _);
            }
            foreach (string error in errors) Debug.LogError("[VVBC Config] Build stopped: " + error);
            return errors.Count == 0;
        }
    }
}
