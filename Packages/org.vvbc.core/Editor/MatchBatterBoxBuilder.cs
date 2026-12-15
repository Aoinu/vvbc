using System;
using System.Collections.Generic;
using TMPro;
using TsukimiCode.UdonTools.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Places the main field's MatchBatterBox (docs/development/batter-box-match.md) in the open
    // scene: under the main HomePlate (the one whose UmpirePitchReporter is the practice field), the
    // occupant's name and the warning on the ground, the red ground, and TIME / STANDBY at the strike
    // zone, all on the UI layer; then wires the Behaviour to the MatchManager, the roster, the strike
    // zone (whose occupantListener points back to it), the umpire console and the main field's bat
    // spawn switches. Running it again rebuilds the objects in place.
    internal static class MatchBatterBoxBuilder
    {
        private const string Runtime = "Packages/org.vvbc.core/Runtime/";
        private const string ProgramName = "MatchBatterBoxBehaviour";
        private const string ScriptPath = Runtime + ProgramName + ".cs";
        private const string GroundMaterialPath = Runtime + "Materials/MT_BatterBoxWrong.mat";
        private const string CrossMaterialPath = Runtime + "Materials/MT_BatterBoxTime.mat";
        private const string RootName = "MatchBatterBox";
        private const int UiLayer = 5;

        private static readonly Color Red = new Color(0.95f, 0.15f, 0.12f, 1f);
        private static readonly Color Yellow = new Color(1f, 0.85f, 0.1f, 1f);

        [MenuItem("VVBC/Match/Place Batter Box Displays In Open Scene")]
        internal static void PlaceInOpenScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            UdonBehaviour reporter = null;
            UdonBehaviour match = null;
            UdonBehaviour roster = null;
            UdonBehaviour console = null;
            foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
            {
                if (u.gameObject.scene != scene || u.programSource == null) continue;
                string n = u.programSource.name;
                if (n == "UmpirePitchReporterBehaviour" && UdonFields.Read(u, "practiceField", false)) reporter = u;
                else if (n == "MatchControllerBehaviour") match = u;
                else if (n == "RosterManagerBehaviour") roster = u;
                else if (n == "UmpireConsoleBehaviour") console = u;
            }
            if (reporter == null) { Debug.LogWarning("[VVBC] No main field (an UmpirePitchReporter with practiceField) in " + scene.name); return; }
            UdonBehaviour zone = UdonFields.ReadReference(reporter, "strikeZone");
            if (zone == null || match == null) { Debug.LogWarning("[VVBC] The main field has no strike zone, or the scene no MatchManager."); return; }

            TsukimiProgramAsset program = EnsureProgram();
            Transform plate = zone.transform;
            Transform old = plate.Find(RootName);
            if (old != null) Object.DestroyImmediate(old.gameObject);

            var root = new GameObject(RootName);
            root.transform.SetParent(plate, false);
            SetLayer(root);
            UdonBehaviour udon = AddUdon(root, program);

            // Plate space: +Z toward the pitcher. The ground texts read from the catcher's side.
            Quaternion flat = Quaternion.Euler(90f, 0f, 0f);
            Quaternion facePitcher = Quaternion.Euler(0f, 180f, 0f);
            TextMeshPro name = Text(root.transform, "OccupantName", new Vector3(0f, 0.02f, 0.95f), flat, 2.5f, Color.white, "");
            TextMeshPro warning = Text(root.transform, "Warning", new Vector3(0f, 0.02f, 1.35f), flat, 2f, Red, "");
            GameObject ground = Quad(root.transform, "WrongGround", new Vector3(0f, 0.01f, 0.22f), flat, new Vector3(3.2f, 2f, 1f), Material(GroundMaterialPath, new Color(1f, 0.1f, 0.08f, 0.35f)));

            var time = new GameObject("TimeMark").transform;
            time.SetParent(root.transform, false);
            time.localRotation = facePitcher;
            SetLayer(time.gameObject);
            Material cross = Material(CrossMaterialPath, Red);
            Quad(time, "CrossA", new Vector3(0f, 0.8f, 0f), Quaternion.Euler(0f, 0f, 45f), new Vector3(0.75f, 0.06f, 1f), cross);
            Quad(time, "CrossB", new Vector3(0f, 0.8f, 0f), Quaternion.Euler(0f, 0f, -45f), new Vector3(0.75f, 0.06f, 1f), cross);
            Text(time, "TimeText", new Vector3(0f, 1.4f, 0f), Quaternion.identity, 4f, Red, "TIME");
            TextMeshPro standby = Text(root.transform, "StandbyMark", new Vector3(0f, 1.4f, 0f), facePitcher, 3.5f, Yellow, "STANDBY");

            name.gameObject.SetActive(false);
            warning.gameObject.SetActive(false);
            ground.SetActive(false);
            time.gameObject.SetActive(false);
            standby.gameObject.SetActive(false);

            var switches = new List<UdonBehaviour>();
            Transform set = plate;
            while (set != null && set.Find("PermanentObjects") == null) set = set.parent;
            if (set != null)
                foreach (var u in set.Find("PermanentObjects").GetComponentsInChildren<UdonBehaviour>(true))
                    if (u.programSource != null && u.programSource.name == "BatSpawnSwitchBehaviour") switches.Add(u);

            UmpireConsoleBuilder.Set(udon, "match", match);
            if (roster != null) UmpireConsoleBuilder.Set(udon, "roster", roster);
            UmpireConsoleBuilder.Set(udon, "strikeZone", zone);
            if (console != null) UmpireConsoleBuilder.Set(udon, "console", console);
            UmpireConsoleBuilder.Set(udon, "mainBatSwitches", switches.ToArray());
            UmpireConsoleBuilder.Set(udon, "occupantText", name);
            UmpireConsoleBuilder.Set(udon, "warningText", warning);
            UmpireConsoleBuilder.Set(udon, "wrongGround", ground);
            UmpireConsoleBuilder.Set(udon, "timeMark", time.gameObject);
            UmpireConsoleBuilder.Set(udon, "standbyMark", standby.gameObject);
            UdonFields.MarkChanged(udon);
            UmpireConsoleBuilder.Set(zone, "occupantListener", udon);
            UdonFields.MarkChanged(zone);
            if (console != null && UdonFields.ReadReference(console, "match") == null) Debug.LogWarning("[VVBC] The umpire console is not connected (run Connect).");
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] MatchBatterBox placed on " + plate.parent.name + "/" + plate.name + " in " + scene.name + " with " + switches.Count + " main bat switch(es)"
                + (console == null ? ", no umpire console" : "") + (roster == null ? ", no roster" : "") + ".");
        }

        private static void SetLayer(GameObject go) { go.layer = UiLayer; }

        private static TextMeshPro Text(Transform parent, string name, Vector3 position, Quaternion rotation, float size, Color color, string text)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = rotation;
            SetLayer(go);
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.font = VVBCFonts.Default;
            tmp.text = text;
            tmp.fontSize = size;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = false;
            tmp.rectTransform.sizeDelta = new Vector2(4f, 0.6f);
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            UploadReadiness.ApplySuperSampledUi(go);
            return tmp;
        }

        private static GameObject Quad(Transform parent, string name, Vector3 position, Quaternion rotation, Vector3 scale, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = rotation;
            go.transform.localScale = scale;
            SetLayer(go);
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return go;
        }

        // An unlit, double-sided, alpha-blended color (Sprites/Default).
        private static Material Material(string path, Color color)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(Shader.Find("Sprites/Default")) { color = color };
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static TsukimiProgramAsset EnsureProgram()
        {
            var script = AssetDatabase.LoadAssetAtPath<MonoScript>(ScriptPath);
            if (script == null) throw new InvalidOperationException("No script " + ScriptPath);
            string folder = null;
            foreach (string guid in AssetDatabase.FindAssets("t:TsukimiProgramAsset"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var existing = AssetDatabase.LoadAssetAtPath<TsukimiProgramAsset>(path);
                if (existing != null && existing.sourceCsScript == script) return existing;
                if (path.EndsWith("/UmpirePitchReporterBehaviour.asset")) folder = path.Substring(0, path.LastIndexOf('/') + 1);
            }
            if (folder == null) throw new InvalidOperationException("No UmpirePitchReporterBehaviour Program Asset found");
            var asset = ScriptableObject.CreateInstance<TsukimiProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, folder + ProgramName + ".asset");
            asset.CompileFromSource();
            AssetDatabase.SaveAssets();
            return asset;
        }

        private static UdonBehaviour AddUdon(GameObject go, TsukimiProgramAsset program)
        {
            var udon = go.AddComponent<UdonBehaviour>();
            udon.programSource = program;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            return udon;
        }
    }
}
