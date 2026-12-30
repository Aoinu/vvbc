using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Builds the broadcast's overlay (docs/development/broadcast-camera.md#graphics): the score bug, the
    // pitch panel, the cards and the boards (the .Cards and .Boards files), on a world-space canvas alone
    // under the field.
    // Part of VVBC > Broadcast > Build In Open Scene; VVBC > Broadcast > Rebuild Graphics replaces only
    // the overlay of a built broadcast.
    //
    // The plates and marks are sprites of Runtime/Textures/BroadcastGraphics.png, the colours of the cards
    // and boards those of BroadcastBoards.png, and everything in a team's colour those of BroadcastTeams.png
    // (amounts: VVBC/Broadcast Team Plate gives them the colours the teams wear), written from the design by
    // Tools/VVBC.BroadcastGraphics; the motions are baked into the Animator Controllers in
    // Runtime/Animations/Broadcast. Positions are design pixels (1920 x 1080) from the top left, y down.
    internal static partial class BroadcastGraphicsBuilder
    {
        internal const string PitchAdapterName = "PitchAdapter";
        private const string GraphicsName = "Graphics";
        // Each an image (.png) with its table (.json).
        private const string BugAtlas = "Packages/org.vvbc.core/Runtime/Textures/BroadcastGraphics";
        private const string BoardsAtlas = "Packages/org.vvbc.core/Runtime/Textures/BroadcastBoards";
        private const string TeamsAtlas = "Packages/org.vvbc.core/Runtime/Textures/BroadcastTeams";
        private const string TeamMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_BroadcastTeamPlate.mat";
        private const string FontPath = "Packages/org.vvbc.core/Runtime/Fonts/BarlowSemiCondensed/BarlowSemiCondensed-Bold SDF.asset";
        private const string NamesMaterialPath = "Packages/org.vvbc.core/Runtime/Fonts/BarlowSemiCondensed/BarlowSemiCondensed-Bold SDF Names.mat";
        private const string AnimationsFolder = "Packages/org.vvbc.core/Runtime/Animations";
        private const string MotionFolder = AnimationsFolder + "/Broadcast";

        // The design's colours; the plates' own are in the image.
        private static readonly Color Ink = new Color32(0x0A, 0x13, 0x1B, 0xFF);
        private static readonly Color Text = new Color32(0xF4, 0xF8, 0xFA, 0xFF);
        private static readonly Color Mute = new Color32(0xAF, 0xC1, 0xCD, 0xFF);
        private static readonly Color Gold = new Color32(0xFF, 0xD3, 0x6E, 0xFF);

        private const float BugX = 1412f, BugWidth = 460f, StripsHeight = 68f, CoreHeight = 104f;
        private const float PanelX = 48f, Bottom = 1044f, ZoneWidth = 240f, ZoneHeight = 288f, BoxHeight = 62f, ListWidth = 204f, RowHeight = 34f, TileHeight = 88f;
        private const float TileTop = ZoneHeight - TileHeight;
        // The shadow sprite is a 60 px box with this much around it.
        private const float ShadowMargin = 30f;
        private const TextAlignmentOptions Left = TextAlignmentOptions.BaselineLeft, Centre = TextAlignmentOptions.Baseline,
            Right = TextAlignmentOptions.BaselineRight;

        private static Dictionary<string, Sprite> _sprites;
        private static TMP_FontAsset _font;
        private static HashSet<Sprite> _teamSprites;
        private static Material _teamMaterial;

        [MenuItem("VVBC/Broadcast/Rebuild Graphics")]
        internal static void RebuildInOpenScene()
        {
            var root = GameObject.Find(BroadcastBuilder.RootName);
            if (root == null) throw new InvalidOperationException("No " + BroadcastBuilder.RootName + " in the open scene: VVBC > Broadcast > Build In Open Scene");
            var logic = root.transform.Find("Logic");
            var adapterObject = logic.Find(PitchAdapterName);
            var pitchAdapter = adapterObject != null ? adapterObject.GetComponent<UdonBehaviour>() : null;
            if (pitchAdapter == null)
            {
                pitchAdapter = BroadcastBuilder.AddUdon(BroadcastBuilder.Child(logic, PitchAdapterName).gameObject, "BroadcastPitchAdapterBehaviour",
                    BroadcastBuilder.RootFolder);
                Undo.RegisterCreatedObjectUndo(pitchAdapter.gameObject, "Rebuild VVBC broadcast graphics");
            }
            BroadcastBuilder.Set(pitchAdapter, "ball", BroadcastBuilder.FindBall());

            var old = root.transform.Find(GraphicsName);
            int place = old != null ? old.GetSiblingIndex() : root.transform.childCount;
            // The scene's network IDs are kept by object: the new ones take over those of the old ones.
            var descriptor = Object.FindObjectOfType<VRC_SceneDescriptor>();
            var ids = descriptor != null && old != null
                ? descriptor.NetworkIDCollection.Where(pair => pair.gameObject != null && pair.gameObject.transform.IsChildOf(old))
                    .Select(pair => (pair, path: AnimationUtility.CalculateTransformPath(pair.gameObject.transform, old))).ToArray()
                : null;
            if (ids != null) Undo.RecordObject(descriptor, "Rebuild VVBC broadcast graphics");
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            var graphics = Build(root.transform, logic.Find("Adapter").GetComponent<UdonBehaviour>(), pitchAdapter, BroadcastBuilder.EnsureStats(logic));
            graphics.transform.SetSiblingIndex(place);
            if (ids != null)
            {
                foreach (var (pair, path) in ids)
                {
                    var taker = graphics.transform.Find(path);
                    if (taker != null) pair.gameObject = taker.gameObject;
                    else descriptor.NetworkIDCollection.Remove(pair);
                }
                EditorUtility.SetDirty(descriptor);
            }
            Undo.RegisterCreatedObjectUndo(graphics.gameObject, "Rebuild VVBC broadcast graphics");
            foreach (var user in new[] { "Director", "Controller" })
            {
                var udon = logic.Find(user).GetComponent<UdonBehaviour>();
                BroadcastBuilder.Set(udon, "graphics", graphics);
                EditorUtility.SetDirty(udon);
            }
            UploadReadiness.ApplySuperSampledUi(graphics.gameObject);
            EditorSceneManager.MarkSceneDirty(root.scene);
            Debug.Log("[VVBC] Broadcast graphics rebuilt in " + root.scene.name);
        }

        // On the UI layer, which only the graphics camera draws at that spot (into the program feed).
        internal static UdonBehaviour Build(Transform root, UdonBehaviour source, UdonBehaviour pitches, UdonBehaviour stats)
        {
            _sprites = new Dictionary<string, Sprite>();
            ImportSprites(BugAtlas, true);
            ImportSprites(BoardsAtlas, false);
            var others = new HashSet<Sprite>(_sprites.Values);
            ImportSprites(TeamsAtlas, false, false);
            _teamSprites = new HashSet<Sprite>(_sprites.Values.Where(sprite => !others.Contains(sprite)));
            _teamMaterial = AssetDatabase.LoadAssetAtPath<Material>(TeamMaterialPath);
            if (_teamMaterial == null) throw new InvalidOperationException("No material " + TeamMaterialPath);
            _font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            if (_font == null) throw new InvalidOperationException("No font " + FontPath);

            var go = new GameObject(GraphicsName, typeof(RectTransform));
            go.layer = BroadcastBuilder.UiLayer;
            go.transform.SetParent(root, false);
            go.transform.SetPositionAndRotation(BroadcastBuilder.GraphicsSpot, Quaternion.identity);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 4f;
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(BroadcastBuilder.GraphicsW, BroadcastBuilder.GraphicsH);
            rect.localScale = Vector3.one * BroadcastBuilder.GraphicsScale;

            var graphics = BroadcastBuilder.AddUdon(go, "BroadcastGraphicsBehaviour", BroadcastBuilder.BroadcastFolder);
            Set(graphics, "source", source);
            // From the back to the front: the score bug stands on the home-run band, the wipe covers everything.
            var boards = BuildBoards(rect, source, stats);
            var lines = BuildScoreBug(rect, graphics);
            Set(graphics, "pitchPanel", BuildPitchPanel(rect, source, pitches));
            var lowerThird = BuildLowerThird(rect, source, pitches, stats);
            BuildTag(lines, lowerThird);
            BuildWipe(rect, boards);
            Set(graphics, "boards", boards);
            Set(graphics, "lowerThird", lowerThird);
            return graphics;
        }

        // ---- Score bug ----

        // Shadow, the pitcher's and the batter's line, and the score over them: folded, the two lines
        // stand behind the score. Returns the two lines.
        private static RectTransform BuildScoreBug(RectTransform canvas, UdonBehaviour graphics)
        {
            var bug = Box(canvas, "ScoreBug", BugX, Bottom - CoreHeight - StripsHeight, BugWidth, StripsHeight + CoreHeight);
            var slide = Box(bug, "Slide", 0f, 0f, BugWidth, StripsHeight + CoreHeight);
            Shadow(slide, 0f, 6f, BugWidth, StripsHeight + CoreHeight - 6f);

            var strips = Plate(slide, "Lines", 0f, 0f, BugWidth, StripsHeight, "Strips");
            // The two chips in the teams' colours: the pitcher's side over the batter's.
            Set(graphics, "strips", Plate(strips, "Chips", 0f, 0f, 36f, StripsHeight, "Chips_top").GetComponent<Image>());
            Label(strips, "P", 0f, 0f, 36f, 34f, 25f, Text, Centre, "P");
            Set(graphics, "stripsSprites", Sprites("Chips_top", "Chips_bot"));
            Set(graphics, "pitcherText", Name(strips, "Pitcher", 48f, 0f, 284f, 34f, 25f));
            Set(graphics, "pitchCountText", Label(strips, "PitchCount", 330f, 0f, 54f, 34f, 28f, Text, Right, "", true));
            Set(graphics, "pitchesLabel", Label(strips, "PitchesLabel", 390f, 2f, 60f, 34f, 17f, Mute, Left, ""));
            Set(graphics, "orderText", Label(strips, "Order", 0f, 34f, 36f, 34f, 25f, Text, Centre, ""));
            Set(graphics, "batterText", Name(strips, "Batter", 48f, 34f, 284f, 34f, 25f));
            Set(graphics, "positionText", Label(strips, "Position", 380f, 34f, 68f, 34f, 25f, Gold, Right, ""));

            // Behind the openings of the score's plate, before the folded lines.
            Plate(slide, "AwayColor", 0f, StripsHeight, 204f, 52f, "V_away");
            Plate(slide, "HomeColor", 0f, StripsHeight + 52f, 204f, 52f, "V_home");
            var core = Plate(slide, "Score", 0f, StripsHeight, BugWidth, CoreHeight, "Core_top");
            Set(graphics, "core", core.GetComponent<Image>());
            Set(graphics, "coreSprites", Sprites("Core_top", "Core_bot"));
            Set(graphics, "awayLabel", Name(core, "AwayName", 20f, 0f, 176f, 52f, 29f));
            Set(graphics, "awayRuns", Label(core, "AwayRuns", 204f, -1f, 66f, 52f, 50f, Text, Centre, "0"));
            Set(graphics, "homeLabel", Name(core, "HomeName", 20f, 52f, 176f, 52f, 29f));
            Set(graphics, "homeRuns", Label(core, "HomeRuns", 204f, 51f, 66f, 52f, 50f, Text, Centre, "0"));
            Set(graphics, "inningText", Label(core, "Inning", 312f, 66f, 34f, 36f, 36f, Text, Left, "1"));
            // Lit lamps and bases over the dark ones of the plate.
            Set(graphics, "ballLamps", Lamps(core, "Ball", "B", 0, 3));
            Set(graphics, "strikeLamps", Lamps(core, "Strike", "S", 1, 2));
            Set(graphics, "outLamps", Lamps(core, "Out", "O", 2, 2));
            float reach = (22f + 4f) * Mathf.Sqrt(0.5f);
            Set(graphics, "bases", new[] { Base(core, "First", 314f + reach, 21f + reach), Base(core, "Second", 314f, 21f), Base(core, "Third", 314f - reach, 21f + reach) });
            // Over the inning, the bases and the lamps.
            var threeOuts = Plate(core, "ThreeOuts", 272f, 0f, 188f, CoreHeight, "V_red");
            Label(threeOuts, "Text", 8f, -1f, 172f, CoreHeight, 56f, Text, Centre, "3 OUT");
            Set(graphics, "threeOuts", threeOuts.gameObject);
            threeOuts.gameObject.SetActive(false);
            Plate(slide, "FoldedEdge", 0f, StripsHeight, BugWidth, 3f, "GoldLine");

            Set(graphics, "bug", bug.gameObject);
            Set(graphics, "bugMotion", AddAnimator(bug, BugMotion()));
            bug.gameObject.SetActive(false);
            return strips;
        }

        private static Image[] Lamps(RectTransform core, string name, string letter, int row, int count)
        {
            Label(core, letter, 366f, 7f + row * 30f, 18f, 30f, 24f, Text, Centre, letter);
            var lamps = new Image[count];
            // The sprite is the 19 px lamp and 1 px around it.
            for (int i = 0; i < count; i++) lamps[i] = Plate(core, name + (i + 1), 388f + i * 22f - 1f, 13f + row * 30f - 1f, 21f, 21f, "Lamp_" + name).GetComponent<Image>();
            return lamps;
        }

        private static Image Base(RectTransform core, string name, float x, float y) => Plate(core, name, x - 17f, y - 17f, 34f, 34f, "Base").GetComponent<Image>();

        private static AnimatorController BugMotion()
        {
            const float right = 520f;
            var rect = typeof(RectTransform);
            Func<float, float> arrive = t => right * (1f - Out(Part(t, 0.05f, 0.45f)));
            Func<float, float> fold = t => Out(Part(t, 0.12f, 0.28f)), unfold = t => 1f - Out(Part(t, 0f, 0.28f));
            return Bake("ScoreBug", new[] { "In", "InFolded", "Fold", "Unfold" }, new[] { 0.5f, 0.5f, 0.4f, 0.28f }, new[]
            {
                new Channel("Slide", rect, "m_AnchoredPosition.x", arrive, arrive, Still(0f), Still(0f)),
                Folding("Slide/Lines", rect, "m_AnchoredPosition.y", 0f, -StripsHeight, fold, unfold),
                Folding("Slide/Shadow", rect, "m_AnchoredPosition.y", ShadowMargin - 6f, ShadowMargin - StripsHeight, fold, unfold),
                Folding("Slide/Shadow", rect, "m_SizeDelta.y", StripsHeight + CoreHeight - 6f + ShadowMargin * 2f, CoreHeight + ShadowMargin * 2f, fold, unfold),
                new Channel("Slide/FoldedEdge", typeof(Image), "m_Color.a", Still(0f), Still(1f), t => fold(t) > 0.96f ? 1f : 0f, Still(0f)),
            });
        }

        private static Channel Folding(string path, Type type, string property, float open, float folded, Func<float, float> fold, Func<float, float> unfold)
        {
            return new Channel(path, type, property, Still(open), Still(folded), t => Mathf.LerpUnclamped(open, folded, fold(t)),
                t => Mathf.LerpUnclamped(open, folded, unfold(t)));
        }

        // ---- Pitch panel ----

        private static UdonBehaviour BuildPitchPanel(RectTransform canvas, UdonBehaviour source, UdonBehaviour pitches)
        {
            var root = Box(canvas, "PitchPanel", PanelX, Bottom - ZoneHeight, ZoneWidth + ListWidth, ZoneHeight);
            var panel = BroadcastBuilder.AddUdon(root.gameObject, "BroadcastPitchPanelBehaviour", BroadcastBuilder.BroadcastFolder);
            Set(panel, "source", source);
            Set(panel, "pitches", pitches);
            var body = Box(root, "Body", 0f, 0f, ZoneWidth + ListWidth, ZoneHeight);
            var slide = Box(body, "Slide", 0f, 0f, ZoneWidth + ListWidth, ZoneHeight);

            // The list's shadow lies under the zone.
            Shadow(slide, 0f, 6f, ZoneWidth, ZoneHeight - 6f);
            BuildList(slide, panel);
            BuildZone(slide, panel);

            string[] types = new string[BroadcastRules.PitchTypes + 1];
            foreach (var look in new[] { ("markSprites", "MarkZone_"), ("lastSprites", "MarkLast_"), ("darkSprites", "MarkDark_"), ("goldSprites", "MarkGold_") })
            {
                for (int i = 0; i < types.Length; i++) types[i] = look.Item2 + i;
                Set(panel, look.Item1, Sprites(types));
            }
            Set(panel, "body", body.gameObject);
            Set(panel, "motion", AddAnimator(body, PanelMotion()));
            body.gameObject.SetActive(false);
            return panel;
        }

        private static void BuildZone(RectTransform slide, UdonBehaviour panel)
        {
            var zone = Plate(slide, "Zone", 0f, 0f, ZoneWidth, ZoneHeight, "Zone");
            // The batter's box in his team's colour, over the lowest part of the zone.
            Set(panel, "zone", Plate(zone, "BatterBox", 0f, ZoneHeight - BoxHeight, ZoneWidth, BoxHeight, "Box_R_home").GetComponent<Image>());
            Set(panel, "zoneSprites", Sprites("Box_L_away", "Box_L_home", "Box_R_away", "Box_R_home"));

            var trail = Box(zone, "Trail", 0f, 0f, ZoneWidth, ZoneHeight);
            var group = trail.gameObject.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
            var dots = new RectTransform[BroadcastRules.TrailDots];
            for (int i = 0; i < dots.Length; i++)
            {
                // The sprite is a 14 px dot in 16 px.
                float side = (5f + i * 0.95f) * 16f / 14f;
                dots[i] = Plate(trail, "Dot" + i, 0f, 0f, side, side, "Dot");
                dots[i].pivot = new Vector2(0.5f, 0.5f);
                dots[i].GetComponent<Image>().color = new Color(1f, 1f, 1f, DotAlpha(i));
            }
            Set(panel, "dots", dots);

            var marks = new RectTransform[BroadcastPitchPanelBehaviour.Capacity];
            var images = new Image[marks.Length];
            var numbers = new TextMeshProUGUI[marks.Length];
            for (int i = 0; i < marks.Length; i++) marks[i] = Mark(zone, "Mark" + (i + 1), 0f, 0f, 30f, 66f, "MarkZone_0", out images[i], out numbers[i]);
            Set(panel, "marks", marks);
            Set(panel, "markImages", images);
            Set(panel, "markNumbers", numbers);
            Set(panel, "last", Mark(zone, "Last", 0f, 0f, 38f, 86f, "MarkLast_0", out var lastImage, out var lastNumber));
            Set(panel, "lastImage", lastImage);
            Set(panel, "lastNumber", lastNumber);
        }

        private static void BuildList(RectTransform slide, UdonBehaviour panel)
        {
            var list = Box(slide, "List", ZoneWidth, 0f, ListWidth, ZoneHeight);
            // Standing on the panel's bottom; the panel sets its height, the motion the shadow's in it.
            var bounds = Box(list, "Bounds", 0f, 0f, ListWidth, TileHeight - 8f);
            bounds.anchorMin = bounds.anchorMax = bounds.pivot = Vector2.zero;
            bounds.anchoredPosition = Vector2.zero;
            var shadow = Shadow(bounds, 0f, 0f, ListWidth, TileHeight - 8f);
            shadow.anchorMin = shadow.pivot = Vector2.zero;
            shadow.anchorMax = Vector2.one;
            shadow.anchoredPosition = new Vector2(-ShadowMargin, -ShadowMargin);
            shadow.sizeDelta = Vector2.one * (ShadowMargin * 2f);

            // The rows slide out from behind the tile.
            int count = BroadcastPitchPanelBehaviour.RowCount;
            var stack = Box(list, "Rows", 0f, 0f, ListWidth, ZoneHeight);
            var rows = new GameObject[count];
            var plates = new Image[count];
            var marks = new Image[count];
            var numbers = new TextMeshProUGUI[count];
            var names = new TextMeshProUGUI[count];
            var speeds = new TextMeshProUGUI[count];
            for (int r = 0; r < count; r++)
            {
                var row = Plate(stack, "Row" + (r + 1), 0f, TileTop - RowHeight * (r + 1), ListWidth, RowHeight, "Row_even");
                rows[r] = row.gameObject;
                plates[r] = row.GetComponent<Image>();
                Mark(row, "Mark", 28f, 17f, 24f, 48f, "MarkGold_0", out marks[r], out numbers[r]);
                names[r] = Label(row, "Type", 56f, 0f, 88f, RowHeight, 22f, Text, Left, "");
                speeds[r] = Label(row, "Speed", 142f, 0f, 48f, RowHeight, 26f, Text, Right, "", true);
            }
            Set(panel, "rows", rows);
            Set(panel, "rowPlates", plates);
            Set(panel, "rowSprites", Sprites("Row_first", "Row_odd", "Row_even"));
            Set(panel, "rowMarks", marks);
            Set(panel, "rowNumbers", numbers);
            Set(panel, "rowNames", names);
            Set(panel, "rowSpeeds", speeds);

            // The gold tile lies over the dark one in a window that opens and closes from the left.
            var dark = Plate(list, "DarkTile", 0f, TileTop, ListWidth, TileHeight, "Tile_dark");
            var window = Box(list, "GoldWindow", 0f, TileTop, ListWidth, TileHeight);
            window.gameObject.AddComponent<RectMask2D>();
            var gold = Plate(window, "GoldTile", 0f, 0f, ListWidth, TileHeight, "Tile_gold");
            var tiles = new[] { dark, gold };
            var tileMarks = new RectTransform[2];
            var tileImages = new Image[2];
            var tileNumbers = new TextMeshProUGUI[2];
            var tileNames = new TextMeshProUGUI[2];
            var tileSpeeds = new TextMeshProUGUI[2];
            var tileUnits = new TextMeshProUGUI[2];
            for (int i = 0; i < 2; i++)
            {
                tileMarks[i] = Mark(tiles[i], "Mark", 38f, 44f, 36f, 72f, i == 0 ? "MarkDark_0" : "MarkGold_0", out tileImages[i], out tileNumbers[i]);
                tileNames[i] = Label(tiles[i], "Type", 74f, 7f, 124f, 32f, 28f, i == 0 ? Text : Ink, Left, "");
                tileSpeeds[i] = Label(tiles[i], "Speed", 73f, 35f, 74f, 48f, 48f, i == 0 ? Gold : Ink, Left, "", true);
                tileUnits[i] = Label(tiles[i], "Unit", 148f, 41f, 50f, 48f, 22f, i == 0 ? Mute : Ink, Left, "km/h");
            }
            Set(panel, "list", list.gameObject);
            Set(panel, "listShadow", bounds);
            Set(panel, "darkTile", dark.gameObject);
            Set(panel, "tilePlates", new[] { dark.GetComponent<Image>(), gold.GetComponent<Image>() });
            Set(panel, "tileSprites", Sprites("Tile_dark", "Tile_dark_cut", "Tile_gold", "Tile_gold_cut"));
            Set(panel, "tileMarks", tileMarks);
            Set(panel, "tileMarkImages", tileImages);
            Set(panel, "tileNumbers", tileNumbers);
            Set(panel, "tileNames", tileNames);
            Set(panel, "tileSpeeds", tileSpeeds);
            Set(panel, "tileUnits", tileUnits);
        }

        // A pitch's mark round (x, y): the shape in its `cell`, turned round by the panel for a
        // left-hander, and the number over it.
        private static RectTransform Mark(RectTransform parent, string name, float x, float y, float diameter, float cell, string sprite, out Image image,
            out TextMeshProUGUI number)
        {
            var mark = Box(parent, name, x, y, diameter, diameter);
            mark.pivot = new Vector2(0.5f, 0.5f);
            var shape = Plate(mark, "Shape", diameter / 2f, diameter / 2f, cell, cell, sprite);
            shape.pivot = new Vector2(0.5f, 0.5f);
            image = shape.GetComponent<Image>();
            number = Label(mark, "Number", 0f, 0f, diameter, diameter, Mathf.Round(diameter * 0.72f), Text, Centre, "");
            return mark;
        }

        // The design's see-through white (0.25 .. 0.85 over a dark plate), for a feed mixed in linear light.
        private static float DotAlpha(int i) => Mathf.Pow(Mathf.Lerp(0.1f, 1f, 0.25f + 0.075f * i), 2.2f);

        // A pitch (docs/development/broadcast-camera.md#pitch-panel): the path runs in, the mark lands,
        // the rows move up, the gold tile opens; Settle closes it again and takes the path away.
        private static AnimatorController PanelMotion()
        {
            var rect = typeof(RectTransform);
            Func<float, float> rows = t => Out(Part(t, 0.34f, 0.32f)), open = t => Out(Part(t, 0.42f, 0.34f)), close = t => Cubed(Part(t, 0f, 0.3f));
            Func<float, float> land = t => { float m = Part(t, 0.2f, 0.26f); return m > 0f ? Back(m) * (1f + 0.5f * (1f - m)) : 0f; };
            Func<float, float> width = t => ListWidth * open(t);
            const float grown = ShadowMargin * 2f;
            var one = Still(1f);
            var zero = Still(0f);
            var full = Still(grown);
            var channels = new List<Channel>
            {
                new Channel("Slide", rect, "m_AnchoredPosition.x", t => -520f * (1f - Out(Part(t, 0.15f, 0.45f))), zero, zero, zero),
                new Channel("Slide/Zone/Trail", typeof(CanvasGroup), "m_Alpha", zero, one, one, t => 1f - Part(t, 0f, 0.3f)),
                new Channel("Slide/Zone/Last", rect, "m_LocalScale.x", one, land, land, one),
                new Channel("Slide/Zone/Last", rect, "m_LocalScale.y", one, land, land, one),
                new Channel("Slide/List/Rows", rect, "m_AnchoredPosition.y", zero, zero, t => -RowHeight * (1f - rows(t)), zero),
                // The list's shadow grows with it; under a first pitch there is no dark tile, so it opens with the gold one.
                new Channel("Slide/List/Bounds/Shadow", rect, "m_SizeDelta.x", full, t => grown - ListWidth + width(t), full, full),
                new Channel("Slide/List/Bounds/Shadow", rect, "m_SizeDelta.y", full, full, t => grown - RowHeight * (1f - rows(t)), full),
                new Channel("Slide/List/Bounds/Shadow", typeof(Image), "m_Color.a", one, t => Part(t, 0.42f, 0.1f), one, one),
                new Channel("Slide/List/GoldWindow", rect, "m_SizeDelta.x", zero, width, width, t => ListWidth * (1f - close(t))),
                new Channel("Slide/List/GoldWindow", rect, "m_AnchoredPosition.x", zero, zero, zero, t => ListWidth * close(t)),
                new Channel("Slide/List/GoldWindow/GoldTile", rect, "m_AnchoredPosition.x", zero, zero, zero, t => -ListWidth * close(t)),
            };
            for (int i = 0; i < BroadcastRules.TrailDots; i++)
            {
                float alpha = DotAlpha(i), from = 0.02f + i * 0.022f;
                Func<float, float> run = t => t < from ? 0f : alpha;
                channels.Add(new Channel("Slide/Zone/Trail/Dot" + i, typeof(Image), "m_Color.a", Still(alpha), run, run, Still(alpha)));
            }
            return Bake("PitchPanel", new[] { "In", "First", "Pitch", "Settle" }, new[] { 0.6f, 0.76f, 0.76f, 0.3f }, channels);
        }

        // ---- Parts ----

        // Every box hangs on its parent's top left corner by its own.
        private static RectTransform Box(RectTransform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = BroadcastBuilder.UiLayer;
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(w, h);
            rect.anchoredPosition = new Vector2(x, -y);
            return rect;
        }

        private static RectTransform Plate(RectTransform parent, string name, float x, float y, float w, float h, string sprite)
        {
            var rect = Box(parent, name, x, y, w, h);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = Sprite(sprite);
            if (_teamSprites.Contains(image.sprite)) image.material = _teamMaterial;
            image.raycastTarget = false;
            return rect;
        }

        // The shadow round a box; the box itself is left out.
        private static RectTransform Shadow(RectTransform parent, float x, float y, float w, float h)
        {
            var rect = Plate(parent, "Shadow", x - ShadowMargin, y - ShadowMargin, w + ShadowMargin * 2f, h + ShadowMargin * 2f, "Shadow");
            var image = rect.GetComponent<Image>();
            image.type = Image.Type.Sliced;
            image.fillCenter = false;
            return rect;
        }

        // One line in the design's box. Its base line is 0.4 em under the box's middle, for every font
        // (names in Japanese come from a fallback font); it is condensed towards its own side.
        private static TextMeshProUGUI Label(RectTransform parent, string name, float x, float y, float w, float h, float size, Color color,
            TextAlignmentOptions alignment, string text, bool tags = false)
        {
            float side = alignment == Left ? 0f : alignment == Right ? 1f : 0.5f;
            var rect = Box(parent, name, 0f, 0f, w, h);
            rect.pivot = new Vector2(side, 0.5f);
            rect.anchoredPosition = new Vector2(x + w * side, -(y + h / 2f + size * 0.4f));
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = _font;
            label.fontSize = size;
            label.color = color;
            label.alignment = alignment;
            label.enableWordWrapping = false;
            // Not cut off: a line of a fallback font is higher than its box and would disappear.
            label.overflowMode = TextOverflowModes.Overflow;
            label.richText = tags;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        // A team's or player's name. The label is set in bold for the fallback font, whose characters
        // are lighter than Barlow Bold; the names' material and the spacing leave Barlow as it is.
        private static TextMeshProUGUI Name(RectTransform parent, string name, float x, float y, float w, float h, float size)
        {
            var label = Label(parent, name, x, y, w, h, size, Text, Left, "");
            label.fontSharedMaterial = NamesMaterial();
            label.fontStyle = FontStyles.Bold;
            label.characterSpacing = -_font.boldSpacing;
            return label;
        }

        private static Material NamesMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(NamesMaterialPath);
            if (material != null) return material;
            material = new Material(_font.material);
            material.SetFloat(ShaderUtilities.ID_WeightBold, material.GetFloat(ShaderUtilities.ID_WeightNormal));
            AssetDatabase.CreateAsset(material, NamesMaterialPath);
            return material;
        }

        private static void Set(UdonBehaviour udon, string symbol, object value) => BroadcastBuilder.Set(udon, symbol, value);

        // ---- Sprites ----

        [Serializable] private class SpriteTable { public int size = 0; public int scale = 0; public SpriteEntry[] sprites = null; }
        [Serializable] private class SpriteEntry { public string name = null; public int x = 0, y = 0, w = 0, h = 0, border = 0; }

        private static Sprite Sprite(string name)
        {
            if (!_sprites.TryGetValue(name, out var sprite)) throw new InvalidOperationException("No broadcast sprite " + name);
            return sprite;
        }

        private static Sprite[] Sprites(params string[] names) => Array.ConvertAll(names, Sprite);

        // Cuts the image as the table next to it says; imported again only when something changed. The
        // stretched colours of the boards have no smaller versions: those would mix them with each other.
        // colors = false: the image holds amounts.
        private static void ImportSprites(string atlas, bool mipmaps, bool colors = true)
        {
            string image = atlas + ".png";
            var table = JsonUtility.FromJson<SpriteTable>(File.ReadAllText(atlas + ".json"));
            var importer = (TextureImporter)AssetImporter.GetAtPath(image);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit = 100f * table.scale;
            importer.alphaIsTransparency = true;
            importer.sRGBTexture = colors;
            importer.mipmapEnabled = mipmaps;
            importer.streamingMipmaps = mipmaps;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = mipmaps ? FilterMode.Trilinear : FilterMode.Bilinear;
            importer.maxTextureSize = table.size;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteGenerateFallbackPhysicsShape = false;
            importer.SetTextureSettings(settings);
            var platform = importer.GetPlatformTextureSettings("Standalone");
            platform.overridden = true;
            platform.maxTextureSize = table.size;
            // BC7 leaves the gradients of the boards a little transparent; their sheet is small.
            platform.format = mipmaps ? TextureImporterFormat.BC7 : TextureImporterFormat.RGBA32;
            importer.SetPlatformTextureSettings(platform);
            importer.spritesheet = Array.ConvertAll(table.sprites, s => new SpriteMetaData
            {
                name = s.name,
                rect = new Rect(s.x, table.size - s.y - s.h, s.w, s.h),
                alignment = (int)SpriteAlignment.Center,
                pivot = new Vector2(0.5f, 0.5f),
                border = Vector4.one * s.border,
            });
            if (EditorUtility.IsDirty(importer)) importer.SaveAndReimport();
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(image))
                if (asset is Sprite sprite) _sprites[sprite.name] = sprite;
        }

        // ---- Motions ----

        // The design's curves: a part of the motion as 0..1, a quick start with a long end, a late
        // start, and an overshoot.
        private static float Part(float t, float from, float length) => Mathf.Clamp01((t - from) / length);

        private static float Out(float x) => x >= 1f ? 1f : 1f - Mathf.Pow(2f, -9f * x) * (1f - x);

        private static float Cubed(float x) => x * x * x;

        private static float Back(float x) => x <= 0f ? 0f : 1f + 2.2f * Mathf.Pow(x - 1f, 3f) + 1.2f * Mathf.Pow(x - 1f, 2f);

        private static Func<float, float> Still(float value) => _ => value;

        // One animated value in every state: no state depends on what another one left.
        private readonly struct Channel
        {
            internal readonly EditorCurveBinding Binding;
            internal readonly Func<float, float>[] States;

            internal Channel(string path, Type type, string property, params Func<float, float>[] states)
            {
                Binding = EditorCurveBinding.FloatCurve(path, type, property);
                States = states;
            }
        }

        // The Animator is switched on by the Behaviours for the time of a motion.
        private static Animator AddAnimator(RectTransform target, AnimatorController controller)
        {
            var animator = target.gameObject.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.enabled = false;
            foreach (var clip in controller.animationClips)
                foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                    if (AnimationUtility.GetAnimatedObject(target.gameObject, binding) == null)
                        throw new InvalidOperationException(controller.name + "/" + clip.name + ": nothing at " + binding.path);
            return animator;
        }

        // The controller keeps its asset (and its clips theirs) over a rebuild.
        private static AnimatorController Bake(string name, string[] states, float[] lengths, IReadOnlyList<Channel> channels)
        {
            if (!AssetDatabase.IsValidFolder(MotionFolder)) AssetDatabase.CreateFolder(AnimationsFolder, "Broadcast");
            string path = MotionFolder + "/Broadcast" + name + ".controller";
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (controller == null) controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            var machine = controller.layers[0].stateMachine;
            foreach (var child in machine.states)
                if (Array.IndexOf(states, child.state.name) < 0) machine.RemoveState(child.state);
            for (int s = 0; s < states.Length; s++)
            {
                AnimatorState state = null;
                foreach (var child in machine.states) if (child.state.name == states[s]) state = child.state;
                if (state == null) state = machine.AddState(states[s], new Vector3(260f, 60f * s, 0f));
                state.writeDefaultValues = false;
                var clip = state.motion as AnimationClip;
                if (clip == null)
                {
                    clip = new AnimationClip { name = states[s] };
                    AssetDatabase.AddObjectToAsset(clip, controller);
                    state.motion = clip;
                }
                clip.ClearCurves();
                clip.frameRate = 60f;
                var bindings = new EditorCurveBinding[channels.Count];
                var curves = new AnimationCurve[channels.Count];
                for (int c = 0; c < channels.Count; c++)
                {
                    bindings[c] = channels[c].Binding;
                    curves[c] = Sample(channels[c].States[s], lengths[s]);
                }
                AnimationUtility.SetEditorCurves(clip, bindings, curves);
                EditorUtility.SetDirty(clip);
                if (s == 0) machine.defaultState = state;
            }
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
            return controller;
        }

        // One key per frame while the value changes, straight lines between them.
        private static AnimationCurve Sample(Func<float, float> value, float length)
        {
            int frames = Mathf.CeilToInt(length * 60f);
            var values = new float[frames + 1];
            for (int i = 0; i <= frames; i++) values[i] = value(Mathf.Min(i / 60f, length));
            var keys = new List<Keyframe>();
            for (int i = 0; i <= frames; i++)
            {
                bool same = i > 0 && i < frames && Mathf.Approximately(values[i], values[i - 1]) && Mathf.Approximately(values[i], values[i + 1]);
                if (!same) keys.Add(new Keyframe(i / 60f, values[i], 0f, 0f));
            }
            for (int k = 0; k + 1 < keys.Count; k++)
            {
                Keyframe a = keys[k], b = keys[k + 1];
                a.outTangent = b.inTangent = (b.value - a.value) / (b.time - a.time);
                keys[k] = a;
                keys[k + 1] = b;
            }
            return new AnimationCurve(keys.ToArray());
        }
    }
}
