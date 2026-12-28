using System;
using System.Collections.Generic;
using TMPro;
using TsukimiCode.UdonTools.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using VRC.SDKBase;
using VRC.SDKBase.Network;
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

        // Metres from the plate's rear tip toward the pitcher (past the boxes' front line, about 1.13 m)
        // and the widest a text may be before it is drawn smaller (clear of the foul lines).
        private const float NameZ = 1.45f, NameWidth = 2.2f, WarningZ = 1.80f, WarningWidth = 3f;
        // Between the strike zone frame's top edge and the letters of TIME / STANDBY.
        private const float TextGap = 0.05f;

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
            // The scene's network ID is kept by object: the new root takes over the old one's.
            var descriptor = Object.FindObjectOfType<VRC_SceneDescriptor>();
            NetworkIDPair id = descriptor != null && old != null
                ? descriptor.NetworkIDCollection.Find(pair => pair.gameObject == old.gameObject)
                : null;
            if (old != null) Object.DestroyImmediate(old.gameObject);

            var root = new GameObject(RootName);
            if (id != null)
            {
                id.gameObject = root;
                EditorUtility.SetDirty(descriptor);
            }
            root.transform.SetParent(plate, false);
            SetLayer(root);
            UdonBehaviour udon = AddUdon(root, program);

            // Plate space: +Z toward the pitcher. The ground texts read from the catcher's side.
            Quaternion flat = Quaternion.Euler(90f, 0f, 0f);
            Quaternion facePitcher = Quaternion.Euler(0f, 180f, 0f);
            TextMeshPro name = Text(root.transform, "OccupantName", new Vector3(0f, 0.02f, NameZ), flat, 2.5f, Color.white, "", NameWidth);
            TextMeshPro warning = Text(root.transform, "Warning", new Vector3(0f, 0.02f, WarningZ), flat, 2f, Red, "", WarningWidth);
            GameObject ground = Quad(root.transform, "WrongGround", new Vector3(0f, 0.01f, 0.22f), flat, new Vector3(3.2f, 2f, 1f), Material(GroundMaterialPath, new Color(1f, 0.1f, 0.08f, 0.35f)));

            // Both marks stand at the middle of the frame's top edge, where MatchBatterBoxBehaviour keeps
            // them; here on the frame of a batter of the default height.
            float depth = UdonFields.Read(zone, "plateDepth", 0.4318f);
            float width = UdonFields.Read(zone, "width", 0.4318f);
            Vector2 offset = UdonFields.Read(zone, "zoneCenterOffset", Vector2.zero);
            float height = UdonFields.Read(zone, "defaultBatterHeight", 1.8f);
            float bottom = height * UdonFields.Read(zone, "bottomHeightRatio", 0.27f);
            float top = height * UdonFields.Read(zone, "topHeightRatio", 0.535f);
            var markPosition = new Vector3(offset.x, offset.y + top, depth);
            Transform time = Mark(root.transform, "TimeMark", markPosition, facePitcher);
            Transform standby = Mark(root.transform, "StandbyMark", markPosition, facePitcher);
            Material cross = Material(CrossMaterialPath, Red);
            float angle = StrikeZoneGeometry.DiagonalAngle(width, top - bottom);
            var bar = new Vector3(StrikeZoneGeometry.DiagonalLength(width, top - bottom), 0.06f, 1f);
            var middle = new Vector3(0f, (bottom - top) * 0.5f, 0f);
            GameObject crossA = Quad(time, "CrossA", middle, Quaternion.Euler(0f, 0f, angle), bar, cross);
            GameObject crossB = Quad(time, "CrossB", middle, Quaternion.Euler(0f, 0f, -angle), bar, cross);
            StandAbove(Text(time, "TimeText", Vector3.zero, Quaternion.identity, 4f, Red, "TIME", 4f));
            StandAbove(Text(standby, "StandbyText", Vector3.zero, Quaternion.identity, 3.5f, Yellow, "STANDBY", 4f));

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
            UmpireConsoleBuilder.Set(udon, "crossA", crossA.transform);
            UmpireConsoleBuilder.Set(udon, "crossB", crossB.transform);
            UdonFields.MarkChanged(udon);
            UmpireConsoleBuilder.Set(zone, "occupantListener", udon);
            UdonFields.MarkChanged(zone);
            if (console != null && UdonFields.ReadReference(console, "match") == null) Debug.LogWarning("[VVBC] The umpire console is not connected (run Connect).");
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] MatchBatterBox placed on " + plate.parent.name + "/" + plate.name + " in " + scene.name + " with " + switches.Count + " main bat switch(es)"
                + (console == null ? ", no umpire console" : "") + (roster == null ? ", no roster" : "") + ".");
        }

        private static void SetLayer(GameObject go) { go.layer = UiLayer; }

        private static Transform Mark(Transform parent, string name, Vector3 position, Quaternion rotation)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = rotation;
            SetLayer(go);
            return go.transform;
        }

        // Moves a text up so that its letters stand TextGap above its parent's origin.
        private static void StandAbove(TextMeshPro text)
        {
            text.ForceMeshUpdate(true, true);
            text.transform.localPosition = new Vector3(0f, TextGap - text.textInfo.lineInfo[0].baseline, 0f);
        }

        private static TextMeshPro Text(Transform parent, string name, Vector3 position, Quaternion rotation, float size, Color color, string text, float width)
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
            // A text wider than this is drawn smaller; the standard size otherwise.
            tmp.rectTransform.sizeDelta = new Vector2(width, 0.6f);
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 0.1f;
            tmp.fontSizeMax = size;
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
            udon.SyncMethod = VRC.SDKBase.Networking.SyncType.None;
            udon.programSource = program;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            return udon;
        }
    }
}
