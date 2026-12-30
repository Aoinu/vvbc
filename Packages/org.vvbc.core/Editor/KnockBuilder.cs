using System;
using System.Collections.Generic;
using TMPro;
using TsukimiCode.UdonTools.Editor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Builds the automatic knock prefab (docs/development/automatic-knock.md): AutomaticKnock.prefab
    // (the set: knock, display ball, preset table; no Ball of its own and no panel: the main menu's
    // Fielding page is its UI) and places it in the open scene at its HomePlateSet, knocking that
    // lane's Ball.
    internal static class KnockBuilder
    {
        private const string PrefabFolder = "Packages/org.vvbc.core/Runtime/Prefabs/";
        private const string SetPath = PrefabFolder + "AutomaticKnock.prefab";
        private const string BallPath = PrefabFolder + "Ball.prefab";
        private const string BallFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Ball/";

        // Origin above the HomePlateSet root (rear tip of the plate, +Z toward the mound): in front
        // of the plate at a knocker's toss height.
        internal static readonly Vector3 OriginLocal = new Vector3(0f, 1f, 0.6f);

        private static readonly string[] Programs =
        {
            "AutomaticKnockBehaviour", "AutomaticKnockSetBehaviour", "AutomaticKnockPanelBehaviour", "KnockPresetTableBehaviour"
        };

        // ---- Program assets ----

        private static string ProgramFolder()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:TsukimiProgramAsset BallBehaviour"))
            {
                string found = AssetDatabase.GUIDToAssetPath(guid);
                if (found.EndsWith("/BallBehaviour.asset")) return found.Substring(0, found.LastIndexOf('/') + 1);
            }
            throw new InvalidOperationException("No BallBehaviour Program Asset found");
        }

        internal static TsukimiProgramAsset EnsureProgram(string className)
        {
            var script = AssetDatabase.LoadAssetAtPath<MonoScript>(BallFolder + className + ".cs");
            if (script == null) throw new InvalidOperationException("No script " + className);
            foreach (string guid in AssetDatabase.FindAssets("t:TsukimiProgramAsset " + className))
            {
                var existing = AssetDatabase.LoadAssetAtPath<TsukimiProgramAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (existing != null && existing.sourceCsScript == script) return existing;
            }
            var asset = ScriptableObject.CreateInstance<TsukimiProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, ProgramFolder() + className + ".asset");
            asset.CompileFromSource();
            AssetDatabase.SaveAssets();
            return asset;
        }

        [MenuItem("Tools/VVBC/Knock/Create Program Assets")]
        internal static void CreatePrograms()
        {
            foreach (string name in Programs) EnsureProgram(name);
        }

        private static UdonBehaviour AddUdon(GameObject go, string className)
        {
            var program = EnsureProgram(className);
            var udon = go.AddComponent<UdonBehaviour>();
            udon.programSource = program;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            return udon;
        }

        private static void Set(UdonBehaviour udon, string symbol, object value)
        {
            UmpireConsoleBuilder.Set(udon, symbol, value);
        }

        // ---- Prefabs ----

        [MenuItem("Tools/VVBC/Knock/Build Prefabs")]
        internal static void Build()
        {
            CreatePrograms();
            BuildSet();
            AssetDatabase.SaveAssets();
            Debug.Log("[VVBC] AutomaticKnock.prefab written");
        }

        // The ball model of Ball.prefab, without collider or behaviour: the stand-in for the staged ball.
        private static GameObject DisplayBall(Transform parent)
        {
            var ballPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BallPath);
            Transform model = ballPrefab.transform.Find("Visual/BallModel");
            var display = new GameObject("DisplayBall");
            display.transform.SetParent(parent, false);
            if (model != null)
            {
                var copy = new GameObject("Model");
                copy.transform.SetParent(display.transform, false);
                copy.transform.localRotation = model.localRotation;
                copy.transform.localScale = model.lossyScale;
                copy.AddComponent<MeshFilter>().sharedMesh = model.GetComponent<MeshFilter>().sharedMesh;
                copy.AddComponent<MeshRenderer>().sharedMaterials = model.GetComponent<MeshRenderer>().sharedMaterials;
            }
            display.SetActive(false);
            return display;
        }

        private static void BuildSet()
        {
            var root = new GameObject("AutomaticKnock");
            try
            {
                var set = AddUdon(root, "AutomaticKnockSetBehaviour");
                var origin = new GameObject("Origin").transform;
                origin.SetParent(root.transform, false);
                origin.localPosition = OriginLocal;
                // The knock drives the lane's Ball (wired by Place In Open Scene).
                var knockObject = new GameObject("Knock");
                knockObject.transform.SetParent(root.transform, false);
                var knock = AddUdon(knockObject, "AutomaticKnockBehaviour");
                Set(knock, "origin", origin);
                Set(knock, "displayBall", DisplayBall(origin));
                var anchor = new GameObject("BatterAnchor").transform;
                anchor.SetParent(root.transform, false);
                anchor.localPosition = new Vector3(-0.9f, 0f, 0.5f);
                anchor.localRotation = Quaternion.Euler(0f, 90f, 0f);
                Set(knock, "batterAnchor", anchor);

                var tableObject = new GameObject("PresetTable");
                tableObject.transform.SetParent(root.transform, false);
                AddUdon(tableObject, "KnockPresetTableBehaviour");

                Set(set, "knock", knock);
                PrefabUtility.SaveAsPrefabAsset(root, SetPath);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // ---- Scene ----

        // Places AutomaticKnock.prefab at the open scene's HomePlateSet (or at the scene origin) and
        // wires it both ways: the knock knocks the lane's Ball, the set and the lane see each other
        // (one runs at a time) and both follow the MatchManager's field mode. Run again on a placed
        // set to rewire it.
        [MenuItem("Tools/VVBC/Knock/Place In Open Scene")]
        internal static GameObject PlaceInScene()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SetPath);
            if (prefab == null) throw new InvalidOperationException("Build the prefabs first");
            var instance = GameObject.Find("AutomaticKnock");
            var lane = GameObject.Find("HomePlateSet");
            if (instance == null)
            {
                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                if (lane != null) instance.transform.SetPositionAndRotation(lane.transform.position, lane.transform.rotation);
                Undo.RegisterCreatedObjectUndo(instance, "Place Automatic Knock");
            }
            var set = Program(instance, "AutomaticKnockSetBehaviour");
            var knock = Program(instance, "AutomaticKnockBehaviour");
            var laneSet = lane != null ? Program(lane, "HomePlateSetBehaviour") : null;
            Transform laneBall = lane != null ? lane.transform.Find("SharedRig/Ball") : null;
            UdonBehaviour fieldMode = null;
            foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                if (u.gameObject.scene == instance.scene && u.programSource != null && u.programSource.name == "FieldModeAdapterBehaviour") fieldMode = u;
            const string label = "Place Automatic Knock";
            if (laneBall != null) UdonFields.Write(knock, "ball", typeof(UdonBehaviour), laneBall.GetComponent<UdonBehaviour>(), label);
            else Debug.LogWarning("[VVBC] no HomePlateSet/SharedRig/Ball: the knock has no Ball");
            if (laneSet != null)
            {
                UdonFields.Write(set, "lane", typeof(UdonBehaviour), laneSet, label);
                UdonFields.Write(laneSet, "knock", typeof(UdonBehaviour), set, label);
            }
            if (fieldMode != null)
            {
                UdonFields.Write(set, "fieldMode", typeof(UdonBehaviour), fieldMode, label);
                if (laneSet != null) UdonFields.Write(laneSet, "fieldMode", typeof(UdonBehaviour), fieldMode, label);
            }
            else Debug.LogWarning("[VVBC] no FieldModeAdapter in the scene: knock and machine run without the field mode");
            EditorSceneManager.MarkSceneDirty(instance.scene);
            return instance;
        }

        private static UdonBehaviour Program(GameObject root, string program)
        {
            foreach (var u in root.GetComponentsInChildren<UdonBehaviour>(true))
                if (u.programSource != null && u.programSource.name == program) return u;
            return null;
        }
    }
}
