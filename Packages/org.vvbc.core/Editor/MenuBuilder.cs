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
    // Builds the VVBC menus (docs/development/menu.md): VVBCMainMenu.prefab (with its summon
    // input) and VVBCMenuDisappearEffect.prefab, from black.kit.vrcui parts (nested, never
    // copied), and places it in the open scene.
    internal static class MenuBuilder
    {
        private const string PrefabFolder = "Packages/org.vvbc.core/Runtime/Prefabs/";
        private const string MainMenuPath = PrefabFolder + "VVBCMainMenu.prefab";
        private const string EffectPath = PrefabFolder + "VVBCMenuDisappearEffect.prefab";
        private const string MenuFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Menu/";
        private const string VrcUi = "Packages/black.kit.vrcui/Runtime/Prefabs/";

        private const int LayerDefault = 0;
        private const int LayerPickup = 13;

        // ---- Sizes (canvas design units; metres = units x scale) ----
        // 2060 x 1143 design units = 1.55 m x 0.86 m (fixed for every page).
        internal const float MainW = UnifiedMenuBuilder.W, MainH = UnifiedMenuBuilder.H, MainScale = 1.55f / UnifiedMenuBuilder.W;
        internal const float HeaderH = UnifiedMenuBuilder.HeaderH;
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
            Program("MainMenuBehaviour");
            Program("MainMenuSummonBehaviour");
            UnifiedMenuBuilder.CreatePrograms();
        }

        [MenuItem("VVBC/Menu/Build Menu Prefabs")]
        internal static void BuildAll()
        {
            CreatePrograms();
            BuildEffect();
            BuildMainMenu();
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
        // VVBCMainMenu            container (the effect must not move with the menu),
        //                         MainMenuSummonBehaviour (right-stick flick / desktop key)
        // ├── Menu                Pickup layer: kinematic Rigidbody, VRC Pickup, grab BoxCollider
        // │   │                   behind the panel and a little larger (held anywhere),
        // │   │                   MainMenuBehaviour; its origin is the panel centre
        // │   ├── FlightCollider  covers the panel, enabled only while flying
        // │   └── Visual          hidden while resetting
        // │       └── UiBody      kinematic Rigidbody (desktop); in VR the Screen moves up to Visual
        // │           └── Screen  World Space Canvas, VRCUiShape
        // │               ├── Background, Header (Title, Subtitle, ResetPosition, Close), Divider
        // │               ├── CategoryNavigation  Match / Player (UnifiedMenuBuilder)
        // │               └── ContentHost         TabNavigation, PageHost (the five pages)
        // │   └── Logic           always active: navigation and the page views
        // └── DisappearEffect     VVBCMenuDisappearEffect.prefab

        // Grab collider of the 1.55 m x 0.86 m panel, 3 cm behind it, with a 10 cm rim on every side:
        // the face is pointed at as UI on device (VR included), so the grip picks the menu up only
        // where the grab collider reaches beyond the panel (2026-12-17).
        private static readonly Vector3 GrabCenter = new Vector3(0f, 0f, 0.03f);
        private static readonly Vector3 GrabSize = new Vector3(1.75f, 1.06f, 0.05f);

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
                // The grab collider: the whole back of the panel and a little beyond its edges, so
                // the menu is held wherever it is grabbed. The pointer presses the Screen's own
                // collider in front of it.
                var handle = menu.AddComponent<BoxCollider>();
                handle.center = GrabCenter;
                handle.size = GrabSize;
                var pickup = menu.AddComponent<VRCPickup>();
                pickup.AutoHold = VRC_Pickup.AutoHoldMode.No;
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

                // UiBody's kinematic Rigidbody keeps the Screen's UI colliders out of the pickup's
                // grab shape (desktop: a click presses buttons). In VR MainMenuBehaviour moves the
                // Screen under Visual at Start, so the whole panel becomes grabbable (grip grabs,
                // trigger presses).
                var uiBody = new GameObject("UiBody");
                uiBody.layer = LayerDefault;
                uiBody.transform.SetParent(visual.transform, false);
                var uiBodyRigidbody = uiBody.AddComponent<Rigidbody>();
                uiBodyRigidbody.isKinematic = true;
                uiBodyRigidbody.useGravity = false;
                var screen = MakeCanvas(uiBody.transform, "Screen", MainW, MainH, MainScale, LayerDefault);
                VrcUiPart("Atoms/Panels/Panel", screen, "Background");

                var header = Area(screen, "Header", 0f, 1f, 1f, 1f, new Vector2(24f, -HeaderH), new Vector2(-24f, 0f));
                MakeText(header, "Title", "VVBC", 52f, TitleColor, FontStyles.Bold, TextAlignmentOptions.MidlineLeft,
                    new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(220f, 0f));
                MakeText(header, "Subtitle", "Main Menu", 26f, SubtitleColor, FontStyles.Normal, TextAlignmentOptions.MidlineLeft,
                    new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(210f, 0f), new Vector2(560f, 0f));
                var reset = MakeButton(header, "ResetPosition", "Reset Position", 26f,
                    new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-460f, -30f), new Vector2(-180f, 30f));
                var close = MakeButton(header, "Close", "Close", 26f,
                    new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-164f, -30f), new Vector2(0f, 30f));
                var divider = VrcUiPart("Atoms/Panels/HorizontalLine", screen, "Divider");
                divider.anchorMin = new Vector2(0f, 1f);
                divider.anchorMax = new Vector2(1f, 1f);
                divider.offsetMin = new Vector2(0f, -HeaderH - 3f);
                divider.offsetMax = new Vector2(0f, -HeaderH);

                var effect = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(EffectPath), root.transform);
                effect.name = "DisappearEffect";

                var logic = AddUdon(menu, "MainMenuBehaviour");
                UmpireConsoleBuilder.Set(logic, "pickup", pickup);
                UmpireConsoleBuilder.Set(logic, "body", body);
                UmpireConsoleBuilder.Set(logic, "handleCollider", handle);
                UmpireConsoleBuilder.Set(logic, "flightCollider", flightBox);
                UmpireConsoleBuilder.Set(logic, "visual", visual);
                UmpireConsoleBuilder.Set(logic, "effectAnchor", screen);
                UmpireConsoleBuilder.Set(logic, "uiScreen", screen);
                UmpireConsoleBuilder.Set(logic, "disappearEffect", effect.GetComponent<ParticleSystem>());
                OnClick(reset, logic, "_ResetPosition");
                OnClick(close, logic, "_Close");
                var navigation = UnifiedMenuBuilder.Build(screen, menu.transform, logic);
                UmpireConsoleBuilder.Set(logic, "contentListener", navigation);

                var summon = AddUdon(root, "MainMenuSummonBehaviour");
                UmpireConsoleBuilder.Set(summon, "mainMenu", logic);

                TriggerUiShapeColliders(root);
                UploadReadiness.ApplySuperSampledUi(root);
                PrefabUtility.SaveAsPrefabAsset(root, MainMenuPath);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // ---- Scene ----

        // Places the Main Menu in the open scene (once). Its start pose is wherever it stands
        // in the scene; the summon input is part of the prefab.
        [MenuItem("VVBC/Menu/Place Menus In Open Scene")]
        internal static void PlaceInScene()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (FindInstance(MainMenuPath) == null)
                Instantiate(MainMenuPath, new Vector3(2.6f, 1.45f, 3.4f), Quaternion.Euler(0f, 90f, 0f));
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] Main Menu placed in " + scene.name);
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

        internal static RectTransform MakeCanvas(Transform parent, string name, float w, float h, float scale, int layer)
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

        // VRC_UiShape (Awake) adds a BoxCollider when its object has none and leaves it solid. The
        // vrcui parts (CategoryItem, ConfirmModal) carry their own VRCUiShape: their solid colliders
        // would block players and catch the thrown menu's flight collider. Each shape gets a trigger
        // collider here, which SetupCollision keeps (it only sizes it).
        internal static void TriggerUiShapeColliders(GameObject root)
        {
            foreach (var shape in root.GetComponentsInChildren<VRCUiShape>(true))
            {
                var box = shape.GetComponent<BoxCollider>();
                if (box == null)
                {
                    box = shape.gameObject.AddComponent<BoxCollider>();
                    var size = ((RectTransform)shape.transform).rect.size;
                    box.size = new Vector3(size.x, size.y, 0f);
                }
                box.isTrigger = true;
            }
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
            var font = VVBCFonts.Default;
            if (font != null) tmp.font = font;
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
