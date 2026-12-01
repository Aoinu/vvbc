using System;
using TMPro;
using TsukimiCode.UdonTools.Editor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Builds the VVBC menus (docs/development/menu.md): VVBCQuickMenu.prefab,
    // VVBCMainMenu.prefab and VVBCMenuDisappearEffect.prefab, from black.kit.vrcui parts (nested,
    // never copied), and places / connects them in the open scene.
    internal static class MenuBuilder
    {
        private const string PrefabFolder = "Packages/org.vvbc.core/Runtime/Prefabs/";
        private const string QuickMenuPath = PrefabFolder + "VVBCQuickMenu.prefab";
        private const string MainMenuPath = PrefabFolder + "VVBCMainMenu.prefab";
        private const string EffectPath = PrefabFolder + "VVBCMenuDisappearEffect.prefab";
        private const string MenuFolder = "Packages/org.vvbc.core/Runtime/Menu/";
        private const string VrcUi = "Packages/black.kit.vrcui/Runtime/Prefabs/";

        private const int LayerDefault = 0;
        private const int LayerUiMenu = 12;
        private const int LayerPickup = 13;

        // ---- Sizes (canvas design units; metres = units x scale) ----
        internal const float QuickW = 640f, QuickH = 150f, QuickScale = 0.0006f;
        internal const float MainW = 1200f, MainH = 720f, MainScale = 0.001f;
        internal const float HeaderH = 110f;
        private static readonly Color TitleColor = new Color(0.95f, 0.97f, 0.98f, 1f);
        private static readonly Color SubtitleColor = new Color(0.62f, 0.72f, 0.77f, 1f);

        private static TsukimiProgramAsset Program(string className)
        {
            return UmpireConsoleBuilder.EnsureProgram(className, MenuFolder);
        }

        private static UdonBehaviour AddUdon(GameObject go, string className)
        {
            var program = Program(className);
            var udon = go.AddComponent<UdonBehaviour>();
            udon.programSource = program;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            // Local only: the component's own default (Unknown) is run as Continuous.
            udon.SyncMethod = Networking.SyncType.None;
            return udon;
        }

        [MenuItem("VVBC/Menu/Create Menu Program Assets")]
        internal static void CreatePrograms()
        {
            Program("QuickMenuPanelBehaviour");
            Program("MainMenuBehaviour");
        }

        [MenuItem("VVBC/Menu/Build Menu Prefabs")]
        internal static void BuildAll()
        {
            CreatePrograms();
            BuildEffect();
            BuildMainMenu();
            BuildQuickMenu();
            AssetDatabase.SaveAssets();
        }

        // ---- VVBCMenuDisappearEffect.prefab: a local one-shot burst, world simulation space ----

        private static void BuildEffect()
        {
            var root = new GameObject("VVBCMenuDisappearEffect");
            try
            {
                var ps = root.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main;
                main.playOnAwake = false;
                main.loop = false;
                main.duration = 0.8f;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.8f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 2.2f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.06f);
                main.startColor = new ParticleSystem.MinMaxGradient(
                    new Color(0.19f, 0.74f, 0.84f, 1f), new Color(0.85f, 0.97f, 1f, 1f));
                main.gravityModifier = 0.15f;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 120;
                main.stopAction = ParticleSystemStopAction.None;
                var emission = ps.emission;
                emission.rateOverTime = 0f;
                emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 80) });
                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.scale = new Vector3(MainW * MainScale, MainH * MainScale, 0.02f);
                var colour = ps.colorOverLifetime;
                colour.enabled = true;
                var fade = new Gradient();
                fade.SetKeys(
                    new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
                colour.color = fade;
                var size = ps.sizeOverLifetime;
                size.enabled = true;
                size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));
                var renderer = root.GetComponent<ParticleSystemRenderer>();
                renderer.sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Default-ParticleSystem.mat");
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                PrefabUtility.SaveAsPrefabAsset(root, EffectPath);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // ---- VVBCMainMenu.prefab ----
        //
        // VVBCMainMenu            container (the effect must not move with the menu)
        // ├── Menu                Pickup layer: kinematic Rigidbody, VRC Pickup, handle BoxCollider,
        // │   │                   MainMenuBehaviour; its origin is the panel centre
        // │   ├── FlightCollider  covers the panel, enabled only while flying
        // │   └── Visual          hidden while resetting
        // │       ├── HandleBar   the visible handle (no collider)
        // │       └── Screen      World Space Canvas, VRCUiShape, kinematic Rigidbody of its own
        // │           ├── Background, Header (Title, Subtitle, ResetPosition), Divider
        // │           └── Content  empty: pages, tabs and settings go here
        // └── DisappearEffect     VVBCMenuDisappearEffect.prefab

        private static void BuildMainMenu()
        {
            var root = new GameObject("VVBCMainMenu");
            try
            {
                float w = MainW * MainScale, h = MainH * MainScale;
                var menu = new GameObject("Menu");
                menu.transform.SetParent(root.transform, false);
                menu.layer = LayerPickup;
                var body = menu.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.useGravity = false;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                body.angularDrag = 0.5f;
                var handle = menu.AddComponent<BoxCollider>();
                handle.center = new Vector3(0f, -h / 2f - 0.035f, 0f);
                handle.size = new Vector3(0.6f, 0.05f, 0.05f);
                var pickup = menu.AddComponent<VRCPickup>();
                pickup.AutoHold = VRC_Pickup.AutoHoldMode.Yes;
                pickup.orientation = VRC_Pickup.PickupOrientation.Any;
                pickup.allowManipulationWhenEquipped = true;
                pickup.pickupable = true;
                pickup.InteractionText = "VVBC Menu";
                pickup.UseText = "";

                var flight = new GameObject("FlightCollider");
                flight.layer = LayerPickup;
                flight.transform.SetParent(menu.transform, false);
                var flightBox = flight.AddComponent<BoxCollider>();
                flightBox.size = new Vector3(w, h, 0.03f);
                flightBox.enabled = false;

                var visual = new GameObject("Visual");
                visual.layer = LayerPickup;
                visual.transform.SetParent(menu.transform, false);
                var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bar.name = "HandleBar";
                Object.DestroyImmediate(bar.GetComponent<Collider>());
                bar.layer = LayerPickup;
                bar.transform.SetParent(visual.transform, false);
                bar.transform.localPosition = handle.center;
                bar.transform.localScale = new Vector3(0.6f, 0.03f, 0.03f);

                var screen = MakeCanvas(visual.transform, "Screen", MainW, MainH, MainScale, LayerDefault);
                var screenBody = screen.gameObject.AddComponent<Rigidbody>();
                screenBody.isKinematic = true;
                screenBody.useGravity = false;
                VrcUiPart("Atoms/Panels/Panel", screen, "Background");

                var header = Area(screen, "Header", 0f, 1f, 1f, 1f, new Vector2(24f, -HeaderH), new Vector2(-24f, 0f));
                MakeText(header, "Title", "VVBC", 52f, TitleColor, FontStyles.Bold, TextAlignmentOptions.MidlineLeft,
                    new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(220f, 0f));
                MakeText(header, "Subtitle", "Main Menu", 26f, SubtitleColor, FontStyles.Normal, TextAlignmentOptions.MidlineLeft,
                    new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(210f, 0f), new Vector2(560f, 0f));
                var reset = MakeButton(header, "ResetPosition", "Reset Position", 26f,
                    new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-260f, -34f), new Vector2(0f, 34f));
                var divider = VrcUiPart("Atoms/Panels/HorizontalLine", screen, "Divider");
                divider.anchorMin = new Vector2(0f, 1f);
                divider.anchorMax = new Vector2(1f, 1f);
                divider.offsetMin = new Vector2(24f, -HeaderH - 3f);
                divider.offsetMax = new Vector2(-24f, -HeaderH);
                Area(screen, "Content", 0f, 0f, 1f, 1f, new Vector2(24f, 24f), new Vector2(-24f, -HeaderH - 16f));

                var effect = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(EffectPath), root.transform);
                effect.name = "DisappearEffect";

                var logic = AddUdon(menu, "MainMenuBehaviour");
                UmpireConsoleBuilder.Set(logic, "pickup", pickup);
                UmpireConsoleBuilder.Set(logic, "body", body);
                UmpireConsoleBuilder.Set(logic, "handleCollider", handle);
                UmpireConsoleBuilder.Set(logic, "flightCollider", flightBox);
                UmpireConsoleBuilder.Set(logic, "visual", visual);
                UmpireConsoleBuilder.Set(logic, "effectAnchor", screen);
                UmpireConsoleBuilder.Set(logic, "disappearEffect", effect.GetComponent<ParticleSystem>());
                OnClick(reset, logic, "_ResetPosition");

                PrefabUtility.SaveAsPrefabAsset(root, MainMenuPath);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // ---- VVBCQuickMenu.prefab ----
        //
        // VVBCQuickMenu       QuickMenuPanelBehaviour; moved to the view while shown
        // └── Panel           World Space Canvas on UiMenu (the pointer reaches it while the VRChat
        //     │               menu is open), VRCUiShape; inactive until the Quick Menu opens
        //     ├── Background, Title, Subtitle
        //     └── Actions     horizontal row of buttons: Open Main Menu

        private static void BuildQuickMenu()
        {
            var root = new GameObject("VVBCQuickMenu");
            try
            {
                root.layer = LayerUiMenu;
                var panel = MakeCanvas(root.transform, "Panel", QuickW, QuickH, QuickScale, LayerUiMenu);
                VrcUiPart("Atoms/Panels/PanelWithBorder", panel, "Background");
                MakeText(panel, "Title", "VVBC", 54f, TitleColor, FontStyles.Bold, TextAlignmentOptions.MidlineLeft,
                    new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(24f, 0f), new Vector2(190f, 0f));
                MakeText(panel, "Subtitle", "Virtual Venue\nBaseball", 20f, SubtitleColor, FontStyles.Normal, TextAlignmentOptions.MidlineLeft,
                    new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(206f, 0f), new Vector2(340f, 0f));
                var actions = Area(panel, "Actions", 1f, 0f, 1f, 1f, new Vector2(-300f, 24f), new Vector2(-24f, -24f));
                var row = actions.gameObject.AddComponent<HorizontalLayoutGroup>();
                row.childAlignment = TextAnchor.MiddleRight;
                row.spacing = 12f;
                row.childControlWidth = true;
                row.childControlHeight = true;
                row.childForceExpandWidth = false;
                row.childForceExpandHeight = true;
                var open = MakeButton(actions, "OpenMainMenu", "Open Main Menu", 26f,
                    Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
                var layout = open.gameObject.AddComponent<LayoutElement>();
                layout.preferredWidth = 276f;
                SetLayerRecursively(panel.gameObject, LayerUiMenu);

                var logic = AddUdon(root, "QuickMenuPanelBehaviour");
                UmpireConsoleBuilder.Set(logic, "panel", panel.gameObject);
                OnClick(open, logic, "_OpenMainMenu");
                panel.gameObject.SetActive(false);

                PrefabUtility.SaveAsPrefabAsset(root, QuickMenuPath);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // ---- Scene ----

        // Places both menus in the open scene (once each) and connects the Quick Menu to the Main
        // Menu. The Main Menu's start pose is wherever it stands in the scene.
        [MenuItem("VVBC/Menu/Place Menus In Open Scene")]
        internal static void PlaceInScene()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var main = FindInstance(MainMenuPath) ?? Instantiate(MainMenuPath, new Vector3(2.6f, 1.45f, 3.4f), Quaternion.Euler(0f, 90f, 0f));
            var quick = FindInstance(QuickMenuPath) ?? Instantiate(QuickMenuPath, Vector3.zero, Quaternion.identity);
            var quickUdon = quick.GetComponent<UdonBehaviour>();
            var mainUdon = main.transform.Find("Menu").GetComponent<UdonBehaviour>();
            Undo.RecordObject(quickUdon, "Connect VVBC menus");
            UmpireConsoleBuilder.Set(quickUdon, "mainMenu", mainUdon);
            PrefabUtility.RecordPrefabInstancePropertyModifications(quickUdon);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] Menus placed and connected in " + scene.name);
        }

        private static GameObject FindInstance(string prefabPath)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            foreach (var root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
                if (PrefabUtility.GetCorrespondingObjectFromSource(root) == asset) return root;
            return null;
        }

        private static GameObject Instantiate(string prefabPath, Vector3 position, Quaternion rotation)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));
            go.transform.SetPositionAndRotation(position, rotation);
            Undo.RegisterCreatedObjectUndo(go, "Place VVBC menu");
            return go;
        }

        // ---- UI helpers ----

        private static RectTransform MakeCanvas(Transform parent, string name, float w, float h, float scale, int layer)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = layer;
            go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<UnityEngine.Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 2f;
            go.AddComponent<GraphicRaycaster>();
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(w, h);
            rect.localScale = Vector3.one * scale;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(w, h, 1f);
            go.AddComponent<VRCUiShape>();
            return rect;
        }

        private static RectTransform VrcUiPart(string part, Transform parent, string name)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(VrcUi + part + ".prefab");
            if (asset == null) throw new InvalidOperationException("black.kit.vrcui part missing: " + part);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.name = name;
            SetLayerRecursively(go, parent.gameObject.layer);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        private static RectTransform Area(Transform parent, string name, float minX, float minY, float maxX, float maxY,
            Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(minX, minY);
            rect.anchorMax = new Vector2(maxX, maxY);
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            return rect;
        }

        private static TextMeshProUGUI MakeText(Transform parent, string name, string text, float size, Color color, FontStyles style,
            TextAlignmentOptions alignment, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) tmp.font = TMP_Settings.defaultFontAsset;
            tmp.text = text;
            tmp.fontSize = size;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.enableWordWrapping = false;
            tmp.raycastTarget = false;
            return tmp;
        }

        // A VRCUI Button with its label set; navigation off so movement input never drives it.
        private static Button MakeButton(Transform parent, string name, string label, float size,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var rect = VrcUiPart("Atoms/Buttons/Button", parent, name);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            var button = rect.GetComponent<Button>();
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var text = rect.GetComponentInChildren<TextMeshProUGUI>(true);
            text.text = label;
            text.fontSize = size;
            text.enableAutoSizing = false;
            return button;
        }

        // The VRCUI Button ships with one empty persistent onClick entry: it is reused, so the
        // button calls exactly one Udon event.
        private static void OnClick(Button button, UdonBehaviour target, string eventName)
        {
            var click = button.onClick;
            if (click.GetPersistentEventCount() > 0 && click.GetPersistentTarget(0) == null)
                UnityEventTools.RegisterStringPersistentListener(click, 0, target.SendCustomEvent, eventName);
            else
                UnityEventTools.AddStringPersistentListener(click, target.SendCustomEvent, eventName);
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform) SetLayerRecursively(child.gameObject, layer);
        }
    }
}
