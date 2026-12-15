using TMPro;
using TsukimiCode.UdonTools.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Editor
{
    // Builds Runtime/Prefabs/BattingResultPanel.prefab (docs/development/batting-result-panel.md):
    // an always-active root with BattingResultPanelBehaviour and its World Space canvas (Visual,
    // 1000 x 600 units at 0.001 = 1.0 x 0.6 m, no collider, no VRCUiShape, inactive until shown),
    // and nests it under BattingFeedback.prefab with the feedback's resultPanel set. Scenes that
    // keep the feedback's variable table as an override get resultPanel and settings from
    // Connect Unified Menu In Open Scene.
    internal static class BattingResultPanelBuilder
    {
        private const string GameplayFolder = "Packages/org.vvbc.core/Runtime/Gameplay/";
        private const string MenuFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Menu/";
        private const string PrefabPath = "Packages/org.vvbc.core/Runtime/Prefabs/BattingResultPanel.prefab";
        private const string FeedbackPrefabPath = "Packages/org.vvbc.core/Runtime/Prefabs/BattingFeedback.prefab";
        internal const string PanelProgram = "BattingResultPanelBehaviour";
        internal const string SettingsProgram = "BattingPanelSettingsBehaviour";

        private static TMP_FontAsset _font;
        private static Sprite _square, _circle, _field, _bat, _white, _fan;
        // BattingResultPanelBehaviour.fanHalfDegrees (the fan image is drawn for it).
        private const float FanHalfDegrees = 40f;
        private const float ZoneCentreY = 35f;

        private static readonly Color Back = new Color(0.06f, 0.07f, 0.09f, 0.88f);
        private static readonly Color Chalk = new Color(1f, 1f, 1f, 0.85f);
        private static readonly Color Muted = new Color(0.75f, 0.78f, 0.82f, 1f);
        private static readonly Color Accent = new Color(1f, 0.82f, 0.25f, 1f);
        private static readonly Color MissRed = new Color(1f, 0.30f, 0.25f, 1f);

        internal static void CreatePrograms()
        {
            UmpireConsoleBuilder.EnsureProgram(PanelProgram, GameplayFolder);
            UmpireConsoleBuilder.EnsureProgram(SettingsProgram, MenuFolder);
        }

        [MenuItem("VVBC/Batting/Build Batting Result Panel")]
        internal static void Build()
        {
            CreatePrograms();
            _font = VVBCFonts.Default;
            _square = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            _circle = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
            _field = BattingResultPanelImages.Field();
            _bat = BattingResultPanelImages.Bat();
            _white = BattingResultPanelImages.White();
            FanThresholds(out float yellow, out float red);
            _fan = BattingResultPanelImages.Fan(FanHalfDegrees, yellow, red);

            var root = new GameObject("BattingResultPanel");
            try
            {
                var panel = AddUdon(root, PanelProgram, GameplayFolder);
                BuildVisual(root.transform, panel);
                UploadReadiness.ApplySuperSampledUi(root);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally { Object.DestroyImmediate(root); }
            NestInFeedback();
            AssetDatabase.SaveAssets();
            Debug.Log("[VVBC] built " + PrefabPath + " and nested it in " + FeedbackPrefabPath);
        }

        private static UdonBehaviour AddUdon(GameObject go, string className, string folder)
        {
            var program = UmpireConsoleBuilder.EnsureProgram(className, folder);
            var udon = go.AddComponent<UdonBehaviour>();
            udon.programSource = program;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            udon.SyncMethod = Networking.SyncType.None;
            return udon;
        }

        private static void Set(UdonBehaviour udon, string symbol, object value) => UmpireConsoleBuilder.Set(udon, symbol, value);

        // The feedback's band edges (BattingFeedback prefab), drawn into the fan image.
        private static void FanThresholds(out float yellow, out float red)
        {
            yellow = 15f; red = 30f;
            var contents = AssetDatabase.LoadAssetAtPath<GameObject>(FeedbackPrefabPath);
            if (contents == null) return;
            foreach (var u in contents.GetComponentsInChildren<UdonBehaviour>(true))
            {
                if (u.programSource == null || u.programSource.name != "BattingFeedbackBehaviour") continue;
                if (u.publicVariables.TryGetVariableValue("yellowDegrees", out float y)) yellow = y;
                if (u.publicVariables.TryGetVariableValue("redDegrees", out float r)) red = r;
            }
        }

        // One child of the BattingFeedback prefab; the feedback's resultPanel and the panel's feedback point at each other.
        private static void NestInFeedback()
        {
            var contents = PrefabUtility.LoadPrefabContents(FeedbackPrefabPath);
            try
            {
                UdonBehaviour feedback = null;
                foreach (var u in contents.GetComponentsInChildren<UdonBehaviour>(true))
                    if (u.programSource != null && u.programSource.name == "BattingFeedbackBehaviour") feedback = u;
                if (feedback == null) throw new System.InvalidOperationException("No BattingFeedbackBehaviour in " + FeedbackPrefabPath);
                var old = contents.transform.Find("BattingResultPanel");
                if (old != null) Object.DestroyImmediate(old.gameObject);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset, contents.transform);
                instance.name = "BattingResultPanel";
                UdonBehaviour panel = instance.GetComponent<UdonBehaviour>();
                Set(feedback, "resultPanel", panel);
                Set(panel, "feedback", feedback);
                PrefabUtility.SaveAsPrefabAsset(contents, FeedbackPrefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
        }

        // ---- Canvas ----

        private static void BuildVisual(Transform root, UdonBehaviour panel)
        {
            var visual = new GameObject("Visual", typeof(RectTransform), typeof(Canvas));
            visual.transform.SetParent(root, false);
            var canvas = visual.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rect = (RectTransform)visual.transform;
            rect.sizeDelta = new Vector2(1000f, 600f);
            rect.localScale = Vector3.one * 0.001f;
            visual.SetActive(false);
            var r = rect;

            Box(r, "Background", 0f, 0f, 1000f, 600f, Back, _square);
            Box(r, "Divider", 0f, 45f, 2f, 430f, new Color(1f, 1f, 1f, 0.15f), null);
            Box(r, "BandLine", 0f, -168f, 960f, 2f, new Color(1f, 1f, 1f, 0.15f), null);

            // ---- Swing timing (left): figure centre (-250, 45), 460 x 410 ----
            Text(r, "TimingTitle", -250f, 272f, 440f, 44f, "SWING TIMING", 30f, Accent, TextAlignmentOptions.Center);
            var timing = Area(r, "TimingFigure", -250f, 45f, 460f, 410f);
            // The captured field (BattingResultPanelImages): the scene's dirt, boxes and plate at 200 / m,
            // centred 0.10 m in front of the plate transform like the panel's points.
            Box(timing, "Field", 0f, 0f, 460f, 410f, Color.white, _field);
            var fan = Area(timing, "Fan", 0f, 0f, 0f, 0f);
            // One gradient image (fanRed: filled to fanHalfDegrees); fanYellow and fanGreen stay empty.
            var fanImage = Fan(fan, "FanGradient", Color.white);
            // The Bat sprite, 2.6 in across at 200 / m; the panel sets its length and turn.
            var bat = Box(timing, "Bat", 0f, 0f, 171f, 14f, Color.white, _bat);
            bat.rectTransform.pivot = new Vector2(0f, 0.5f);
            var ball = Box(timing, "Ball", 0f, 0f, 16f, 16f, Color.white, _circle);
            // The label sits on the field's lower edge, on a dark backing.
            Box(r, "TimingLabelBack", -250f, -145f, 240f, 42f, new Color(0f, 0f, 0f, 0.6f), _square);
            var timingLabel = Text(r, "TimingLabel", -250f, -145f, 440f, 40f, "ON TIME 0°", 30f, Color.white, TextAlignmentOptions.Center);

            // ---- Pitch (right): figure centre (250, 45), 460 x 410 ----
            Text(r, "PitchTitle", 250f, 272f, 440f, 44f, "PITCH", 30f, Accent, TextAlignmentOptions.Center);
            var pitch = Area(r, "PitchFigure", 250f, 45f, 460f, 410f);
            var zone = Area(pitch, "Zone", 0f, ZoneCentreY, 181f, 231f);
            var zoneFill = Box(zone, "Fill", 0f, 0f, 0f, 0f, new Color(1f, 1f, 1f, 0.10f), null);
            Stretch(zoneFill.rectTransform, 0f, 0f, 1f, 1f);
            for (int i = 1; i <= 2; i++)
            {
                Line(zone, "GridV" + i, i / 3f, 0f, i / 3f, 1f, 2f, true);
                Line(zone, "GridH" + i, 0f, i / 3f, 1f, i / 3f, 2f, false);
            }
            Line(zone, "Left", 0f, 0f, 0f, 1f, 4f, true);
            Line(zone, "Right", 1f, 0f, 1f, 1f, 4f, true);
            Line(zone, "Bottom", 0f, 0f, 1f, 0f, 4f, false);
            Line(zone, "Top", 0f, 1f, 1f, 1f, 4f, false);
            var pitchBall = Box(pitch, "Ball", 0f, ZoneCentreY, 31f, 31f, Color.white, _circle);
            var bounce = Text(pitchBall.rectTransform, "Bounce", 60f, 0f, 100f, 28f, "BOUNCE", 20f, Accent, TextAlignmentOptions.MidlineLeft);
            var label = Area(pitch, "Label", 0f, 0f, 120f, 60f);
            Box(label, "Back", 0f, 0f, 120f, 60f, new Color(0f, 0f, 0f, 0.6f), _square);
            var typeText = Text(label, "Type", 0f, 13f, 116f, 30f, "4SFB", 26f, Accent, TextAlignmentOptions.Center);
            var speedText = Text(label, "Speed", 0f, -14f, 116f, 28f, "140 km/h", 22f, Color.white, TextAlignmentOptions.Center);
            var strip = Area(pitch, "BatStrip", 0f, -175f, 380f, 40f);
            Box(strip, "Bat", 0f, 0f, 380f, 30f, Color.white, _bat);
            var sweet = Box(strip, "SweetSpot", 0f, 0f, 4f, 30f, Color.white, null);
            var stripContact = Box(strip, "Contact", 0f, 0f, 16f, 16f, MissRed, _circle);

            // ---- Result band (bottom) ----
            var contactBand = Area(r, "ContactBand", 0f, -232f, 1000f, 130f);
            var rating = Text(contactBand, "Rating", -255f, 30f, 450f, 44f, "CONTACT SWEET SPOT", 30f, Color.white, TextAlignmentOptions.MidlineLeft);
            var exit = Text(contactBand, "Exit", 80f, 30f, 230f, 44f, "EV 160.0 km/h", 28f, Color.white, TextAlignmentOptions.MidlineLeft);
            var launch = Text(contactBand, "Launch", 255f, 30f, 120f, 44f, "LA 27°", 28f, Color.white, TextAlignmentOptions.MidlineLeft);
            var barrel = Box(contactBand, "Barrel", 405f, 30f, 150f, 44f, MissRed, _square);
            Text(barrel.rectTransform, "Text", 0f, 0f, 150f, 44f, "BARREL", 26f, Color.white, TextAlignmentOptions.Center);
            var quality = Bar(contactBand, "Quality", -470f, -28f, "QUALITY", out var qualityText);
            var power = Bar(contactBand, "Power", 30f, -28f, "POWER", out var powerText);
            var missBand = Area(r, "MissBand", 0f, -232f, 1000f, 130f);
            var miss = Text(missBand, "Text", 0f, 0f, 900f, 60f, "CONTACT <color=#FF5040>MISSED</color>", 40f, Color.white, TextAlignmentOptions.Center);
            miss.richText = true;

            Set(panel, "visual", visual);
            Set(panel, "timingBat", bat.rectTransform);
            Set(panel, "timingBall", ball.rectTransform);
            Set(panel, "timingFan", fan);
            Set(panel, "fanRed", fanImage);
            Set(panel, "fanHalfDegrees", FanHalfDegrees);
            Set(panel, "timingLabel", timingLabel);
            Set(panel, "zoneFrame", zone);
            Set(panel, "pitchBall", pitchBall.rectTransform);
            Set(panel, "pitchLabel", label);
            Set(panel, "pitchTypeText", typeText);
            Set(panel, "pitchSpeedText", speedText);
            Set(panel, "bounceTag", bounce.gameObject);
            Set(panel, "batStrip", strip.gameObject);
            Set(panel, "batStripContact", stripContact.rectTransform);
            Set(panel, "batStripSweet", sweet.rectTransform);
            Set(panel, "contactBand", contactBand.gameObject);
            Set(panel, "missBand", missBand.gameObject);
            Set(panel, "ratingText", rating);
            Set(panel, "exitText", exit);
            Set(panel, "launchText", launch);
            Set(panel, "qualityText", qualityText);
            Set(panel, "powerText", powerText);
            Set(panel, "qualityFill", quality);
            Set(panel, "powerFill", power);
            Set(panel, "barrelBadge", barrel.gameObject);
            // The figure layout above: zone centre, pitch figure bounds above the Bat strip, timing half size.
            // The zone fills most of the pitch figure (420 / m: a 0.43 m plate is 181 units); the
            // ball is kept within about 0.2 m of it, not across the whole figure.
            Set(panel, "zoneScale", 420f);
            Set(panel, "zoneCenter", new Vector2(0f, ZoneCentreY));
            Set(panel, "pitchMin", new Vector2(-175f, -140f));
            Set(panel, "pitchMax", new Vector2(175f, 205f));
            Set(panel, "timingHalfSize", new Vector2(230f, 205f));
            Set(panel, "timingViewAhead", BattingResultPanelImages.TimingViewAhead);
        }

        // ---- Parts ----

        private static RectTransform Area(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(w, h);
            return rect;
        }

        private static Image Box(Transform parent, string name, float x, float y, float w, float h, Color color, Sprite sprite)
        {
            var rect = Area(parent, name, x, y, w, h);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            if (sprite == _square && sprite != null) image.type = Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static void Stretch(RectTransform rect, float x0, float y0, float x1, float y1)
        {
            rect.anchorMin = new Vector2(x0, y0);
            rect.anchorMax = new Vector2(x1, y1);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
        }

        // A line along the zone at a fraction of its size, so it follows the zone's size.
        private static void Line(RectTransform zone, string name, float x0, float y0, float x1, float y1, float width, bool vertical)
        {
            var image = Box(zone, name, 0f, 0f, 0f, 0f, Chalk, null);
            Stretch(image.rectTransform, x0, y0, x1, y1);
            image.rectTransform.sizeDelta = vertical ? new Vector2(width, 0f) : new Vector2(0f, width);
        }

        // A radial fill about the local up (the panel sets its amount and turn); 0.86 m at 200 / m.
        private static Image Fan(RectTransform parent, string name, Color color)
        {
            var image = Box(parent, name, 0f, 0f, 344f, 344f, color, _fan);
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Radial360;
            image.fillOrigin = (int)Image.Origin360.Top;
            image.fillClockwise = true;
            image.fillAmount = 0.2f;
            return image;
        }

        private static Image Bar(RectTransform parent, string name, float x, float y, string title, out TextMeshProUGUI value)
        {
            Text(parent, name + "Title", x + 75f, y, 150f, 40f, title, 24f, Muted, TextAlignmentOptions.MidlineLeft);
            Box(parent, name + "Track", x + 290f, y, 200f, 20f, new Color(1f, 1f, 1f, 0.15f), _white);
            var fill = Box(parent, name + "Fill", x + 290f, y, 200f, 20f, Accent, _white);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            fill.fillAmount = 0.8f;
            // Right after the track, clear of the next bar's title.
            value = Text(parent, name + "Value", x + 420f, y, 70f, 40f, "80%", 24f, Color.white, TextAlignmentOptions.MidlineRight);
            return fill;
        }

        private static TextMeshProUGUI Text(Transform parent, string name, float x, float y, float w, float h, string text, float size,
            Color color, TextAlignmentOptions alignment)
        {
            var rect = Area(parent, name, x, y, w, h);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (_font != null) label.font = _font;
            label.text = text;
            label.fontSize = size;
            label.color = color;
            label.alignment = alignment;
            label.enableWordWrapping = false;
            label.raycastTarget = false;
            return label;
        }
    }
}
