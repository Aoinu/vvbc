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
    // Builds the automatic knock prefabs (docs/development/automatic-knock.md):
    // AutomaticKnock.prefab (the set: shared knock, its Ball, display ball, preset table, panel)
    // and AutomaticKnockLocalRig.prefab (the Local practice copy), and places the set in the open
    // scene at its HomePlateSet. The panel's layout is the Layout values below (rebuild to apply).
    internal static class KnockBuilder
    {
        private const string PrefabFolder = "Packages/org.vvbc.core/Runtime/Prefabs/";
        private const string SetPath = PrefabFolder + "AutomaticKnock.prefab";
        private const string LocalRigPath = PrefabFolder + "AutomaticKnockLocalRig.prefab";
        private const string BallPath = PrefabFolder + "Ball.prefab";
        private const string BallFolder = "Packages/org.vvbc.core/Runtime/Ball/";

        // Origin above the HomePlateSet root (rear tip of the plate, +Z toward the mound): in front
        // of the plate at a knocker's toss height.
        internal static readonly Vector3 OriginLocal = new Vector3(0f, 1f, 0.6f);

        // ---- Layout (design units; 1 unit = 1 mm) ----
        internal const float W = 1600f, H = 900f;
        private const float FontSmall = 20f, FontNormal = 26f, FontLarge = 34f;
        private static readonly Color Panel = new Color(0.06f, 0.09f, 0.12f, 0.97f);
        private static readonly Color Section = new Color(0.09f, 0.13f, 0.17f, 1f);
        private static readonly Color ButtonColor = new Color(0.16f, 0.22f, 0.28f, 1f);
        private static readonly Color TextColor = new Color(0.95f, 0.97f, 0.98f, 1f);
        private static readonly Color HeaderText = new Color(0.69f, 0.76f, 0.80f, 1f);
        private static readonly Color Accent = new Color(1f, 0.83f, 0.43f, 1f);

        private static TMP_FontAsset _font;
        private static UdonBehaviour _panel;

        private static readonly string[] Programs =
        {
            "AutomaticKnockBehaviour", "AutomaticKnockSetBehaviour", "AutomaticKnockPanelBehaviour",
            "AutomaticKnockButtonBehaviour", "KnockPresetTableBehaviour"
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
            _font = TMP_Settings.defaultFontAsset;
            BuildLocalRig();
            BuildSet();
            AssetDatabase.SaveAssets();
            Debug.Log("[VVBC] AutomaticKnock.prefab and AutomaticKnockLocalRig.prefab written");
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

        // HomePlate's LandingIndicator (marker Quad, material, settings) bound to this rig's Ball with
        // no HomePlate. The ground is groundReference (a LocalRig takes the shared one at JOIN).
        private static UdonBehaviour LandingIndicator(GameObject root, UdonBehaviour ball, Transform groundReference)
        {
            var homePlate = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabFolder + "HomePlate.prefab");
            Transform source = homePlate.transform.Find("LandingIndicator");
            if (source == null) throw new InvalidOperationException("HomePlate.prefab has no LandingIndicator");
            var copy = Object.Instantiate(source.gameObject, root.transform, false);
            copy.name = "LandingIndicator";
            copy.transform.localPosition = Vector3.zero;
            copy.transform.localRotation = Quaternion.identity;
            var indicator = copy.GetComponent<UdonBehaviour>();
            Set(indicator, "zone", null);
            Set(indicator, "ball", ball);
            Set(indicator, "marker", copy.GetComponentInChildren<MeshRenderer>(true));
            Set(indicator, "groundReference", groundReference);
            return indicator;
        }

        // Knock + Ball + display ball under root, origin = originTransform.
        private static UdonBehaviour BuildRig(GameObject root, Transform originTransform, bool localOnly)
        {
            var ballPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BallPath);
            var ball = (GameObject)PrefabUtility.InstantiatePrefab(ballPrefab, root.transform);
            ball.name = "Ball";
            ball.transform.position = originTransform.position;
            var ballUdon = ball.GetComponent<UdonBehaviour>();
            if (localOnly) Set(ballUdon, "localOnly", true);
            var display = DisplayBall(originTransform);
            var knockObject = new GameObject("Knock");
            knockObject.transform.SetParent(root.transform, false);
            var knock = AddUdon(knockObject, "AutomaticKnockBehaviour");
            Set(knock, "ball", ballUdon);
            Set(knock, "origin", originTransform);
            Set(knock, "displayBall", display);
            Set(knock, "localOnly", localOnly);
            // The shared ground is the set root (home plate, on the ground); a LocalRig copies it at JOIN.
            Transform ground = localOnly ? null : root.transform.parent != null ? root.transform.parent : root.transform;
            Set(knock, "landingIndicator", LandingIndicator(root, ballUdon, ground));
            return knock;
        }

        private static void BuildLocalRig()
        {
            var root = new GameObject("AutomaticKnockLocalRig");
            try
            {
                // The rig is instantiated as a child of the shared origin: its own origin is its root.
                var origin = new GameObject("Origin").transform;
                origin.SetParent(root.transform, false);
                BuildRig(root, origin, true);
                PrefabUtility.SaveAsPrefabAsset(root, LocalRigPath);
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void BuildSet()
        {
            var root = new GameObject("AutomaticKnock");
            try
            {
                var set = AddUdon(root, "AutomaticKnockSetBehaviour");
                var shared = new GameObject("SharedRig");
                shared.transform.SetParent(root.transform, false);
                var origin = new GameObject("Origin").transform;
                origin.SetParent(shared.transform, false);
                origin.localPosition = OriginLocal;
                var knock = BuildRig(shared, origin, false);
                var anchor = new GameObject("BatterAnchor").transform;
                anchor.SetParent(root.transform, false);
                anchor.localPosition = new Vector3(-0.9f, 0f, 0.5f);
                anchor.localRotation = Quaternion.Euler(0f, 90f, 0f);
                Set(knock, "batterAnchor", anchor);

                var tableObject = new GameObject("PresetTable");
                tableObject.transform.SetParent(root.transform, false);
                var table = AddUdon(tableObject, "KnockPresetTableBehaviour");

                var panelRoot = BuildPanel(root.transform);
                panelRoot.localPosition = new Vector3(-4f, 1.45f, -2.5f);
                panelRoot.localRotation = Quaternion.Euler(0f, -120f, 0f);
                Set(_panel, "knockSet", set);
                Set(_panel, "knock", knock);
                Set(_panel, "presets", table);

                Set(set, "sharedKnock", knock);
                Set(set, "panel", _panel);
                Set(set, "localRigPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(LocalRigPath));
                PrefabUtility.SaveAsPrefabAsset(root, SetPath);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // ---- Panel ----

        private static readonly List<Image> PositionImages = new List<Image>();
        private static readonly List<Image> TypeImages = new List<Image>();

        private static Transform BuildPanel(Transform parent)
        {
            PositionImages.Clear();
            TypeImages.Clear();
            var screen = new GameObject("Panel", typeof(RectTransform));
            screen.transform.SetParent(parent, false);
            var canvas = screen.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            screen.AddComponent<CanvasScaler>();
            screen.AddComponent<GraphicRaycaster>();
            var rect = (RectTransform)screen.transform;
            rect.sizeDelta = new Vector2(W, H);
            rect.localScale = Vector3.one * 0.001f;
            screen.AddComponent<VRCUiShape>();
            var box = screen.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(W, H, 10f);

            _panel = AddUdon(screen, "AutomaticKnockPanelBehaviour");
            var t = screen.transform;
            Img(t, "Background", 0, 0, W, H, Panel, false);

            // Header
            Label(t, "Title", 24, 10, 760, 40, "VVBC / FIELDING PRACTICE", FontSmall, HeaderText, TextAlignmentOptions.MidlineLeft);
            Label(t, "Name", 24, 44, 760, 50, "Automatic Knock", FontLarge, TextColor, TextAlignmentOptions.MidlineLeft);
            var owner = Label(t, "Owner", 24, 96, 520, 34, "", FontSmall, HeaderText, TextAlignmentOptions.MidlineLeft);
            var mode = Label(t, "Mode", 560, 96, 260, 34, "", FontSmall, Accent, TextAlignmentOptions.MidlineLeft);
            var local = Button(t, "SwitchLocal", 1240, 16, 340, 60, "SWITCH TO LOCAL", FontNormal, AutomaticKnockPanelBehaviour.ActLocal, 0);
            var sharedButton = Button(t, "SwitchShared", 1240, 16, 340, 60, "SWITCH TO SHARED", FontNormal, AutomaticKnockPanelBehaviour.ActShared, 0);
            var join = Button(t, "JoinPractice", 890, 16, 330, 60, "JOIN PRACTICE", FontNormal, AutomaticKnockPanelBehaviour.ActJoin, 0);
            var end = Button(t, "EndPractice", 890, 16, 330, 60, "END PRACTICE", FontNormal, AutomaticKnockPanelBehaviour.ActEnd, 0);

            // Status and loop control
            Img(t, "StatusArea", 16, 140, W - 32, 90, Section, false);
            var status = Label(t, "Status", 36, 140, 960, 90, "STOPPED", FontLarge, TextColor, TextAlignmentOptions.MidlineLeft);
            var start = Button(t, "Start", 1060, 150, 250, 70, "START", FontLarge, AutomaticKnockPanelBehaviour.ActStart, 0);
            var stop = Button(t, "Stop", 1324, 150, 250, 70, "STOP", FontLarge, AutomaticKnockPanelBehaviour.ActStop, 0);

            // Presets
            Img(t, "PresetArea", 16, 244, W - 32, 170, Section, false);
            Label(t, "PresetLabel", 36, 250, 200, 36, "PRESET", FontSmall, HeaderText, TextAlignmentOptions.MidlineLeft);
            var preset = Label(t, "Preset", 240, 250, 600, 36, "PRESET: CUSTOM", FontSmall, Accent, TextAlignmentOptions.MidlineLeft);
            for (int type = 0; type < KnockPresetTableBehaviour.TypeCount; type++)
                TypeImages.Add(Button(t, "Type" + type, 36 + type * 250, 292, 236, 56, KnockMath.TypeName(type), FontNormal,
                    AutomaticKnockPanelBehaviour.ActType, type).GetComponent<Image>());
            for (int position = 0; position < KnockPresetTableBehaviour.PositionCount; position++)
                PositionImages.Add(Button(t, "Position" + position, 36 + position * 170, 352, 158, 56, KnockMath.PositionName(position), FontNormal,
                    AutomaticKnockPanelBehaviour.ActPosition, position).GetComponent<Image>());

            // Parameters: centre and random width
            Img(t, "ParameterArea", 16, 428, W - 32, 330, Section, false);
            string[] names = { "SPEED", "LAUNCH ANGLE", "DIRECTION", "SPIN RATE", "SPIN AXIS ROLL" };
            var values = new TextMeshProUGUI[KnockMath.SettingCount];
            Label(t, "CentreHeader", 300, 432, 560, 30, "VALUE", FontSmall, HeaderText, TextAlignmentOptions.Center);
            Label(t, "WidthHeader", 1000, 432, 560, 30, "RANDOM WIDTH (UNIFORM)", FontSmall, HeaderText, TextAlignmentOptions.Center);
            for (int p = 0; p < KnockMath.ParameterCount; p++)
            {
                float y = 466 + p * 58;
                Label(t, "Name" + p, 36, y, 260, 54, names[p], FontNormal, TextColor, TextAlignmentOptions.MidlineLeft);
                StepRow(t, "Centre" + p, 300, y, KnockMath.CenterIndex(p), true, out values[KnockMath.CenterIndex(p)]);
                StepRow(t, "Width" + p, 1000, y, KnockMath.WidthIndex(p), true, out values[KnockMath.WidthIndex(p)]);
            }

            // Timing
            Img(t, "TimingArea", 16, 772, W - 32, 74, Section, false);
            string[] timing = { "HOLD", "AFTER CATCH", "AFTER BOUNCE", "TIMEOUT" };
            for (int i = 0; i < 4; i++)
            {
                float x = 28 + i * 392;
                Label(t, "TimingName" + i, x, 772, 130, 74, timing[i], FontSmall, HeaderText, TextAlignmentOptions.MidlineLeft);
                StepRowCompact(t, "Timing" + i, x + 130, 782, KnockMath.HoldSeconds + i, out values[KnockMath.HoldSeconds + i]);
            }
            var shot = Label(t, "Shot", 24, 852, W - 48, 40, "LAST SHOT: -", FontSmall, HeaderText, TextAlignmentOptions.MidlineLeft);

            // Local Mode without practice: covers the controls (the header stays usable).
            var overlay = Img(t, "LocalOverlay", 0, 136, W, H - 136, new Color(0.02f, 0.03f, 0.05f, 0.94f), true).gameObject;
            Label(overlay.transform, "Text", 0, 0, W, H - 136, "LOCAL MODE\nPress JOIN PRACTICE to knock on your own.\nOther players' practice never affects yours.",
                FontLarge, TextColor, TextAlignmentOptions.Center).enableWordWrapping = true;
            overlay.SetActive(false);

            // Confirmation for Local -> Shared.
            var confirm = Img(t, "ConfirmShared", 0, 0, W, H, new Color(0f, 0f, 0f, 0.85f), true).gameObject;
            Img(confirm.transform, "Box", 300, 250, 1000, 400, Section, false);
            Label(confirm.transform, "Text", 340, 280, 920, 200, "Switching to Shared Mode will end all local practice sessions. Continue?",
                FontLarge, TextColor, TextAlignmentOptions.Center).enableWordWrapping = true;
            Button(confirm.transform, "Continue", 400, 520, 360, 80, "CONTINUE", FontLarge, AutomaticKnockPanelBehaviour.ActConfirmShared, 0);
            Button(confirm.transform, "Cancel", 840, 520, 360, 80, "CANCEL", FontLarge, AutomaticKnockPanelBehaviour.ActCancelShared, 0);
            confirm.SetActive(false);

            Set(_panel, "statusText", status);
            Set(_panel, "ownerText", owner);
            Set(_panel, "modeText", mode);
            Set(_panel, "presetText", preset);
            Set(_panel, "shotText", shot);
            Set(_panel, "valueTexts", values);
            Set(_panel, "positionImages", PositionImages.ToArray());
            Set(_panel, "typeImages", TypeImages.ToArray());
            Set(_panel, "startImage", start.GetComponent<Image>());
            Set(_panel, "stopImage", stop.GetComponent<Image>());
            Set(_panel, "localButton", local);
            Set(_panel, "sharedButton", sharedButton);
            Set(_panel, "joinButton", join);
            Set(_panel, "endButton", end);
            Set(_panel, "confirmShared", confirm);
            Set(_panel, "localOverlay", overlay);
            join.SetActive(false);
            end.SetActive(false);
            sharedButton.SetActive(false);
            return screen.transform;
        }

        // [--][-] value [+][++] in a 560-wide row.
        private static void StepRow(Transform t, string name, float x, float y, int setting, bool big, out TextMeshProUGUI value)
        {
            int action = AutomaticKnockPanelBehaviour.ActStep;
            Button(t, name + "MinusBig", x, y + 2, 80, 50, "<<", FontNormal, action, setting * 4 + 0);
            Button(t, name + "Minus", x + 86, y + 2, 80, 50, "<", FontNormal, action, setting * 4 + 1);
            value = Label(t, name + "Value", x + 170, y, 220, 54, "-", FontNormal, TextColor, TextAlignmentOptions.Center);
            Button(t, name + "Plus", x + 394, y + 2, 80, 50, ">", FontNormal, action, setting * 4 + 2);
            Button(t, name + "PlusBig", x + 480, y + 2, 80, 50, ">>", FontNormal, action, setting * 4 + 3);
        }

        // [-] value [+] in a 250-wide cell.
        private static void StepRowCompact(Transform t, string name, float x, float y, int setting, out TextMeshProUGUI value)
        {
            int action = AutomaticKnockPanelBehaviour.ActStep;
            Button(t, name + "Minus", x, y, 64, 54, "-", FontNormal, action, setting * 4 + 1);
            value = Label(t, name + "Value", x + 66, y, 120, 54, "-", FontSmall, TextColor, TextAlignmentOptions.Center);
            Button(t, name + "Plus", x + 188, y, 64, 54, "+", FontNormal, action, setting * 4 + 2);
        }

        private static void Place(RectTransform rect, float x, float y, float w, float h)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(w, h);
            rect.anchoredPosition = new Vector2(x + w / 2f, -(y + h / 2f));
        }

        private static Image Img(Transform parent, string name, float x, float y, float w, float h, Color color, bool raycast)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, w, h);
            var image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        private static TextMeshProUGUI Label(Transform parent, string name, float x, float y, float w, float h, string text, float size,
            Color color, TextAlignmentOptions alignment)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, w, h);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (_font != null) tmp.font = _font;
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.raycastTarget = false;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMax = size;
            tmp.fontSizeMin = 10f;
            return tmp;
        }

        private static GameObject Button(Transform parent, string name, float x, float y, float w, float h, string label, float size,
            int action, int index)
        {
            var image = Img(parent, name, x, y, w, h, ButtonColor, true);
            var button = image.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;
            Label(image.transform, "Label", 0, 0, w, h, label, size, TextColor, TextAlignmentOptions.Center);
            var relay = AddUdon(image.gameObject, "AutomaticKnockButtonBehaviour");
            Set(relay, "panel", _panel);
            Set(relay, "action", action);
            Set(relay, "index", index);
            UnityEventTools.AddStringPersistentListener(button.onClick, relay.SendCustomEvent, "_Press");
            return image.gameObject;
        }

        // ---- Scene ----

        // Places AutomaticKnock.prefab at the open scene's HomePlateSet (or at the scene origin), with
        // the knock Ball's ground layers taken from that lane's Ball so bounces are seen on the same field.
        [MenuItem("Tools/VVBC/Knock/Place In Open Scene")]
        internal static GameObject PlaceInScene()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SetPath);
            if (prefab == null) throw new InvalidOperationException("Build the prefabs first");
            var existing = GameObject.Find("AutomaticKnock");
            if (existing != null) return existing;
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            var lane = GameObject.Find("HomePlateSet");
            if (lane != null) instance.transform.SetPositionAndRotation(lane.transform.position, lane.transform.rotation);
            Transform laneBall = lane != null ? lane.transform.Find("SharedRig/Ball") : null;
            var knockBall = instance.transform.Find("SharedRig/Ball");
            if (laneBall != null && knockBall != null &&
                laneBall.GetComponent<UdonBehaviour>().publicVariables.TryGetVariableValue("groundLayers", out object layers))
                Set(knockBall.GetComponent<UdonBehaviour>(), "groundLayers", layers);
            Undo.RegisterCreatedObjectUndo(instance, "Place Automatic Knock");
            EditorSceneManager.MarkSceneDirty(instance.scene);
            return instance;
        }
    }
}
