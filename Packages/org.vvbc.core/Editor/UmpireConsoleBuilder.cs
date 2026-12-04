using System;
using System.Collections.Generic;
using TMPro;
using TsukimiCode.UdonTools.Editor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Builds UmpireConsole.prefab (docs/development/umpire-console.md) and adds the console's
    // components to MatchManager.prefab. The console's layout follows the region ratios of the
    // design (left 65 % / log 35 %; scoreboard 30 % / controls 70 %; orders 35 / 30 / 35) in a
    // 1600 x 900 design canvas; the UmpireConsoleBehaviour scales it to its metres at Start.
    // Margins, font sizes and the log row height are the Layout values below (rebuild to apply).
    internal static class UmpireConsoleBuilder
    {
        private const string PrefabPath = "Packages/org.vvbc.core/Runtime/Prefabs/UmpireConsole.prefab";
        private const string MatchManagerPath = "Packages/org.vvbc.core/Runtime/Prefabs/MatchManager.prefab";
        private const string MatchFolder = "Packages/org.vvbc.core/Runtime/Match/";
        private const string RuntimeFolder = "Packages/org.vvbc.core/Runtime/";

        // ---- Layout (design units) ----
        internal const float W = 1600f, H = 900f;
        internal const float Pad = 6f;
        internal const float LogRowHeight = 30f;
        internal const float LogHeaderHeight = 36f;
        internal const float FontSmall = 16f, FontNormal = 20f, FontLarge = 28f, FontHuge = 64f;
        private static readonly Color Panel = new Color(0.06f, 0.09f, 0.12f, 0.97f);
        private static readonly Color Cell = new Color(0.08f, 0.12f, 0.16f, 1f);
        private static readonly Color ButtonColor = new Color(0.16f, 0.22f, 0.28f, 1f);
        private static readonly Color TextColor = new Color(0.95f, 0.97f, 0.98f, 1f);
        private static readonly Color HeaderText = new Color(0.69f, 0.76f, 0.80f, 1f);

        private static TMP_FontAsset _font;
        private static UdonBehaviour _console;
        private static readonly List<Button> DeadButtons = new List<Button>();
        private static readonly List<Button> OrderMoveButtons = new List<Button>();
        private static readonly List<Button> UmpireButtons = new List<Button>();

        // ---- Program assets ----

        // The package's Program Asset folder: where the controller's Program Asset is.
        private static string ProgramFolder()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:TsukimiProgramAsset MatchControllerBehaviour"))
            {
                string found = AssetDatabase.GUIDToAssetPath(guid);
                if (found.EndsWith("/MatchControllerBehaviour.asset")) return found.Substring(0, found.LastIndexOf('/') + 1);
            }
            throw new InvalidOperationException("No MatchControllerBehaviour Program Asset found");
        }

        internal static TsukimiProgramAsset EnsureProgram(string className)
        {
            return EnsureProgram(className, MatchFolder);
        }

        // The Program Asset of the T# class in `sourceFolder`, created and compiled when missing.
        internal static TsukimiProgramAsset EnsureProgram(string className, string sourceFolder)
        {
            var script = AssetDatabase.LoadAssetAtPath<MonoScript>(sourceFolder + className + ".cs");
            if (script == null) throw new InvalidOperationException("No script " + className);
            foreach (string guid in AssetDatabase.FindAssets("t:TsukimiProgramAsset " + className))
            {
                var existing = AssetDatabase.LoadAssetAtPath<TsukimiProgramAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (existing != null && existing.sourceCsScript == script) return existing;
            }
            string path = ProgramFolder() + className + ".asset";
            TsukimiProgramAsset asset;
            asset = ScriptableObject.CreateInstance<TsukimiProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, path);
            asset.CompileFromSource();
            AssetDatabase.SaveAssets();
            return asset;
        }

        [MenuItem("VVBC/Match/Create Umpire Console Program Assets")]
        internal static void CreatePrograms()
        {
            foreach (var name in new[] { "UmpireConsoleBehaviour", "UmpireConsoleButtonBehaviour", "PlayEventLogSyncBehaviour",
                "MatchPresentationBehaviour", "MatchTeamMetadataBehaviour", "PracticeGameStateBehaviour" })
                EnsureProgram(name);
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

        // Writes a public variable with the type the compiled program declares for it.
        internal static void Set(UdonBehaviour udon, string symbol, object value)
        {
            var asset = (TsukimiProgramAsset)udon.programSource;
            var program = asset.SerializedProgramAsset.RetrieveProgram();
            if (program == null || !program.SymbolTable.HasAddressForSymbol(symbol))
                throw new InvalidOperationException(asset.name + " has no variable " + symbol);
            Type type = program.SymbolTable.GetSymbolType(symbol);
            object stored = Convert(value, type);
            var table = udon.publicVariables;
            if (!table.TrySetVariableValue(symbol, stored))
            {
                var variable = (VRC.Udon.Common.Interfaces.IUdonVariable)Activator.CreateInstance(
                    typeof(VRC.Udon.Common.UdonVariable<>).MakeGenericType(type), symbol, stored);
                if (!table.TryAddVariable(variable)) throw new InvalidOperationException("Cannot set " + symbol);
            }
        }

        private static object Convert(object value, Type type)
        {
            if (value == null) return null;
            if (type.IsArray && value is Array source)
            {
                Type element = type.GetElementType();
                Array target = Array.CreateInstance(element, source.Length);
                for (int i = 0; i < source.Length; i++) target.SetValue(Convert(source.GetValue(i), element), i);
                return target;
            }
            if (value is Component c && !type.IsInstanceOfType(c))
            {
                if (type == typeof(UdonBehaviour) || type == typeof(Component) || type == typeof(Object))
                    return c.GetComponent<UdonBehaviour>();
                return c.GetComponent(type);
            }
            return value;
        }

        // ---- Prefab ----

        [MenuItem("VVBC/Match/Build Umpire Console Prefab")]
        internal static void Build()
        {
            CreatePrograms();
            _font = VVBCFonts.Default;
            DeadButtons.Clear();
            OrderMoveButtons.Clear();
            UmpireButtons.Clear();

            var root = new GameObject("UmpireConsole");
            try
            {
                BuildRoot(root);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log("[VVBC] UmpireConsole.prefab written");
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void BuildRoot(GameObject root)
        {
            // The handle (root): a kinematic pickup with a bar under the screen. The screen has a
            // kinematic Rigidbody of its own so its UI collider is not part of the pickup's grab
            // shape: pointing at a button presses it, the bar picks the console up.
            root.layer = 13; // Pickup
            var body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            var bar = root.AddComponent<BoxCollider>();
            bar.center = new Vector3(0f, -0.675f / 2f - 0.03f, 0f);
            bar.size = new Vector3(0.6f, 0.04f, 0.04f);
            var pickup = root.AddComponent<VRCPickup>();
            pickup.AutoHold = VRC_Pickup.AutoHoldMode.Yes;
            pickup.orientation = VRC_Pickup.PickupOrientation.Any;
            pickup.allowManipulationWhenEquipped = true;
            pickup.pickupable = true;
            pickup.InteractionText = "Umpire console";
            pickup.UseText = "";
            var barVisual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            barVisual.name = "HandleBar";
            Object.DestroyImmediate(barVisual.GetComponent<Collider>());
            barVisual.transform.SetParent(root.transform, false);
            barVisual.transform.localPosition = bar.center;
            barVisual.transform.localScale = bar.size;

            var screen = new GameObject("Screen", typeof(RectTransform));
            screen.transform.SetParent(root.transform, false);
            var canvas = screen.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            screen.AddComponent<CanvasScaler>();
            screen.AddComponent<GraphicRaycaster>();
            var screenBody = screen.AddComponent<Rigidbody>();
            screenBody.isKinematic = true;
            screenBody.useGravity = false;
            var rect = (RectTransform)screen.transform;
            rect.sizeDelta = new Vector2(W, H);
            rect.localScale = Vector3.one * (1.2f / W);
            screen.AddComponent<VRCUiShape>();

            var logic = new GameObject("Console");
            logic.transform.SetParent(root.transform, false);
            _console = AddUdon(logic, "UmpireConsoleBehaviour");
            Set(_console, "canvasRoot", rect);

            Img(screen.transform, "Background", 0, 0, W, H, Panel, false);
            BuildScoreboard(screen.transform);
            BuildOrders(screen.transform, 0, 0f);
            BuildCentre(screen.transform);
            BuildOrders(screen.transform, 1, 364f + 312f);
            BuildLog(screen.transform);
            Set(_console, "deadButtons", DeadButtons.ToArray());
            Set(_console, "orderMoveButtons", OrderMoveButtons.ToArray());
            Set(_console, "umpireButtons", UmpireButtons.ToArray());
        }

        // ---- Scoreboard (left 65 %, top 30 %: 1040 x 270) ----

        private static void BuildScoreboard(Transform parent)
        {
            var area = Area(parent, "Scoreboard", 0, 0, 1040, 270);
            const float teamW = 150f, cellW = 52f, runsW = 44f, statW = 72f, headerH = 30f, rowH = 76f;
            var headers = new TextMeshProUGUI[12];
            var cellTexts = new TextMeshProUGUI[24];
            var cellImages = new Image[24];
            var stats = new TextMeshProUGUI[6];
            var runs = new TextMeshProUGUI[2];
            var inputs = new TMP_InputField[2];
            float x0 = teamW;
            for (int c = 0; c < 12; c++) headers[c] = Label(area, "Inning" + (c + 1), x0 + c * cellW, 0, cellW, headerH, (c + 1).ToString(), FontSmall, HeaderText);
            float rx = x0 + 12 * cellW;
            Label(area, "R", rx, 0, runsW, headerH, "R", FontSmall, HeaderText);
            string[] statNames = { "H", "E", "BB" };
            for (int s = 0; s < 3; s++) Label(area, statNames[s], rx + runsW + s * statW, 0, statW, headerH, statNames[s], FontSmall, HeaderText);
            for (int team = 0; team < 2; team++)
            {
                float y = headerH + team * rowH;
                inputs[team] = InputBox(area, "TeamName" + team, Pad, y + Pad, teamW - 2 * Pad, rowH - 2 * Pad, team);
                for (int c = 0; c < 12; c++)
                {
                    int index = team * 12 + c;
                    float x = x0 + c * cellW;
                    var cellButton = ButtonWithText(area, "Cell" + index, x + 1, y + 1, cellW - 20, rowH - 2, "", FontLarge,
                        UmpireConsoleBehaviour.ActSelectCell, index, out cellTexts[index], DeadButtons);
                    cellImages[index] = cellButton.GetComponent<Image>();
                    ButtonWithText(area, "Plus" + index, x + cellW - 19, y + 1, 18, rowH / 2 - 2, "+", FontSmall,
                        UmpireConsoleBehaviour.ActRunsPlus, index, out _, DeadButtons);
                    ButtonWithText(area, "Minus" + index, x + cellW - 19, y + rowH / 2, 18, rowH / 2 - 2, "-", FontSmall,
                        UmpireConsoleBehaviour.ActRunsMinus, index, out _, DeadButtons);
                }
                runs[team] = Label(area, "Runs" + team, rx, y, runsW, rowH, "", FontLarge, new Color(1f, 0.83f, 0.43f, 1f));
                for (int s = 0; s < 3; s++)
                {
                    float sx = rx + runsW + s * statW;
                    stats[team * 3 + s] = Label(area, "Stat" + (team * 3 + s), sx, y, statW - 26, rowH, "", FontLarge, TextColor);
                    ButtonWithText(area, "StatPlus" + (team * 3 + s), sx + statW - 25, y + 1, 23, rowH / 2 - 2, "+", FontSmall,
                        UmpireConsoleBehaviour.ActStatPlus, team * 3 + s, out _, DeadButtons);
                    ButtonWithText(area, "StatMinus" + (team * 3 + s), sx + statW - 25, y + rowH / 2, 23, rowH / 2 - 2, "-", FontSmall,
                        UmpireConsoleBehaviour.ActStatMinus, team * 3 + s, out _, DeadButtons);
                }
            }
            // The bases (diamond: 2B top, 3B left, 1B right), status line and reset.
            float by = headerH + 2 * rowH + Pad;
            var baseIcons = new Image[3];
            Vector2[] at = { new Vector2(60, 34), new Vector2(34, 4), new Vector2(8, 34) };
            for (int b = 0; b < 3; b++)
            {
                var button = ButtonWithText(area, "Base" + (b + 1), at[b].x, by + at[b].y - 4, 24, 24, "", FontSmall,
                    UmpireConsoleBehaviour.ActBaseIcon, b + 1, out _, DeadButtons);
                button.transform.localRotation = Quaternion.Euler(0, 0, 45f);
                baseIcons[b] = button.GetComponent<Image>();
            }
            var status = Label(area, "Status", 110, by, 620, 270 - by - Pad, "", FontSmall, HeaderText);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            status.enableWordWrapping = true;
            var mode = ButtonWithText(area, "FieldMode", 1040 - 120 - Pad - 6 - 170, by + 4, 170, 40, "MODE: -", FontSmall,
                UmpireConsoleBehaviour.ActFieldMode, 0, out var modeLabel, null);
            var reset = ButtonWithText(area, "Reset", 1040 - 120 - Pad, by + 4, 120, 40, "RESET", FontNormal,
                UmpireConsoleBehaviour.ActResetMatch, 0, out var resetLabel, null);
            Set(_console, "inningHeaders", headers);
            Set(_console, "cellTexts", cellTexts);
            Set(_console, "cellImages", cellImages);
            Set(_console, "runsTotals", runs);
            Set(_console, "statTexts", stats);
            Set(_console, "teamNameInputs", inputs);
            Set(_console, "baseIcons", baseIcons);
            Set(_console, "statusText", status);
            Set(_console, "resetButton", reset);
            Set(_console, "resetLabel", resetLabel);
            Set(_console, "modeButton", mode);
            Set(_console, "modeLabel", modeLabel);
        }

        // ---- Orders (35 % columns: 364 x 630 from y 270) ----

        private static TextMeshProUGUI[] _orderNumbers = new TextMeshProUGUI[18];
        private static Image[] _orderRows = new Image[18];
        private static TextMeshProUGUI[] _orderNames = new TextMeshProUGUI[18];
        private static Image[] _rowBases = new Image[54];
        private static TextMeshProUGUI[] _headerTeams = new TextMeshProUGUI[2];
        private static TextMeshProUGUI[] _pitchers = new TextMeshProUGUI[2];
        private static TextMeshProUGUI[] _pitchCounts = new TextMeshProUGUI[2];

        private static void BuildOrders(Transform parent, int team, float x)
        {
            var area = Area(parent, team == 0 ? "AwayOrder" : "HomeOrder", x, 270, 364, 630);
            const float headerH = 90f, rowH = 60f;
            _headerTeams[team] = Label(area, "Team", Pad, Pad, 352, 30, "", FontNormal, new Color(1f, 0.83f, 0.43f, 1f));
            _headerTeams[team].alignment = TextAlignmentOptions.MidlineLeft;
            _pitchers[team] = Label(area, "Pitcher", Pad, 40, 200, 44, "", FontNormal, TextColor);
            _pitchers[team].alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(_pitchers[team]);
            _pitchCounts[team] = Label(area, "PitchCount", 210, 40, 70, 44, "", FontLarge, TextColor);
            ButtonWithText(area, "PitchPlus", 284, 40, 36, 44, "+", FontNormal, UmpireConsoleBehaviour.ActPitchPlus, team, out _, DeadButtons);
            ButtonWithText(area, "PitchMinus", 322, 40, 36, 44, "-", FontNormal, UmpireConsoleBehaviour.ActPitchMinus, team, out _, DeadButtons);
            for (int row = 0; row < 9; row++)
            {
                int slot = team * 9 + row;
                float y = headerH + row * rowH;
                _orderRows[slot] = Img(area, "Row" + row, Pad, y + 1, 352, rowH - 2, Cell, false);
                var number = ButtonWithText(area, "Number" + row, Pad + 2, y + 4, 40, rowH - 8, (row + 1).ToString(), FontLarge,
                    UmpireConsoleBehaviour.ActOrderNumber, slot, out _orderNumbers[slot], DeadButtons);
                _orderNames[slot] = Label(area, "Name" + row, 52, y, 170, rowH, "-", FontNormal, TextColor);
                _orderNames[slot].alignment = TextAlignmentOptions.MidlineLeft;
                AutoSize(_orderNames[slot]);
                ButtonWithText(area, "Up" + row, 226, y + 4, 30, rowH / 2 - 4, "▲", FontSmall, UmpireConsoleBehaviour.ActOrderUp, slot, out _, OrderMoveButtons);
                ButtonWithText(area, "Down" + row, 226, y + rowH / 2, 30, rowH / 2 - 4, "▼", FontSmall, UmpireConsoleBehaviour.ActOrderDown, slot, out _, OrderMoveButtons);
                // A small diamond: 1B right, 2B top, 3B left.
                Vector2[] at = { new Vector2(330, 22), new Vector2(304, 4), new Vector2(278, 22) };
                for (int b = 0; b < 3; b++)
                {
                    var button = ButtonWithText(area, "Base" + row + "_" + (b + 1), at[b].x, y + at[b].y + 4, 18, 18, "", FontSmall,
                        UmpireConsoleBehaviour.ActRowBase, slot * 3 + b, out _, DeadButtons);
                    button.transform.localRotation = Quaternion.Euler(0, 0, 45f);
                    _rowBases[slot * 3 + b] = button.GetComponent<Image>();
                }
            }
            if (team == 1)
            {
                Set(_console, "headerTeamTexts", _headerTeams);
                Set(_console, "pitcherTexts", _pitchers);
                Set(_console, "pitchCountTexts", _pitchCounts);
                Set(_console, "orderNumberTexts", _orderNumbers);
                Set(_console, "orderRowImages", _orderRows);
                Set(_console, "orderNameTexts", _orderNames);
                Set(_console, "rowBaseImages", _rowBases);
            }
        }

        // ---- Centre (30 %: 312 x 630) ----

        private static void BuildCentre(Transform parent)
        {
            var area = Area(parent, "Centre", 364, 270, 312, 630);
            var play = ButtonWithText(area, "PlayTime", Pad, Pad, 300, 150, "PLAY", FontHuge, UmpireConsoleBehaviour.ActPlayTime, 0, out var playText, null);
            ButtonWithText(area, "BallToPitcher", Pad, 164, 300, 54, "BALL TO P", FontNormal, UmpireConsoleBehaviour.ActBallToPitcher, 0, out _, DeadButtons);
            var lamps = new Image[7];
            string[] rows = { "B", "S", "O" };
            int[] counts = { 3, 2, 2 };
            int lamp = 0;
            for (int r = 0; r < 3; r++)
            {
                float y = 228 + r * 44;
                Label(area, rows[r], Pad, y, 40, 40, rows[r], FontLarge, HeaderText);
                for (int i = 0; i < counts[r]; i++)
                {
                    var button = ButtonWithText(area, rows[r] + i, 56 + i * 52, y + 2, 40, 36, "", FontSmall,
                        UmpireConsoleBehaviour.ActCountLamp, lamp, out _, DeadButtons);
                    lamps[lamp++] = button.GetComponent<Image>();
                }
            }
            var umpire = Label(area, "Umpire", Pad, 364, 300, 34, "UMPIRE: -", FontNormal, TextColor);
            AutoSize(umpire);
            var authority = ButtonWithText(area, "Authority", Pad, 400, 300, 50, "CLAIM", FontNormal, UmpireConsoleBehaviour.ActAuthority, 0, out var authorityText, null);
            string[] effects = { "CHEER", "GROAN", "APPLAUSE", "FIREWORKS", "HOMER" };
            for (int e = 0; e < effects.Length; e++)
                ButtonWithText(area, "Effect" + (e + 1), Pad + (e % 2) * 152, 462 + (e / 2) * 56, 146, 50, effects[e], FontNormal,
                    UmpireConsoleBehaviour.ActEffect, e + 1, out _, UmpireButtons);
            Set(_console, "playTimeText", playText);
            Set(_console, "playTimeImage", play.GetComponent<Image>());
            Set(_console, "playTimeButton", play);
            Set(_console, "lampImages", lamps);
            Set(_console, "umpireNameText", umpire);
            Set(_console, "authorityText", authorityText);
            Set(_console, "authorityButton", authority);
        }

        // ---- Event log (right 35 %, full height: 560 x 900) ----

        private static void BuildLog(Transform parent)
        {
            var area = Area(parent, "EventLog", 1040, 0, 560, 900);
            Img(area, "LogBackground", 0, 0, 560, 900, new Color(0.04f, 0.06f, 0.08f, 1f), false);
            float[] widths = { 0.25f, 0.15f, 0.30f, 0.30f };
            string[] heads = { "ServerTime", "Event", "By", "Target" };
            float inner = 560 - 2 * Pad;
            int rows = Mathf.FloorToInt((900 - LogHeaderHeight - 2 * Pad) / LogRowHeight);
            var cols = new TextMeshProUGUI[4][];
            for (int k = 0; k < 4; k++) cols[k] = new TextMeshProUGUI[rows];
            float x = Pad;
            for (int k = 0; k < 4; k++)
            {
                float w = inner * widths[k];
                var head = Label(area, "Head" + k, x, Pad, w, LogHeaderHeight, heads[k], FontSmall, HeaderText);
                head.alignment = TextAlignmentOptions.MidlineLeft;
                for (int r = 0; r < rows; r++)
                {
                    var cell = Label(area, "Log" + r + "_" + k, x, Pad + LogHeaderHeight + r * LogRowHeight, w - 4, LogRowHeight, "", FontSmall, TextColor);
                    cell.alignment = TextAlignmentOptions.MidlineLeft;
                    AutoSize(cell);
                    cols[k][r] = cell;
                }
                x += w;
            }
            Set(_console, "logTimes", cols[0]);
            Set(_console, "logEvents", cols[1]);
            Set(_console, "logActors", cols[2]);
            Set(_console, "logTargets", cols[3]);
        }

        // ---- Elements (top-left design coordinates inside the parent) ----

        private static RectTransform Area(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            Place(rect, x, y, w, h);
            return rect;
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

        private static TextMeshProUGUI Label(Transform parent, string name, float x, float y, float w, float h, string text, float size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, w, h);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (_font != null) tmp.font = _font;
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static void AutoSize(TextMeshProUGUI text)
        {
            text.enableAutoSizing = true;
            text.fontSizeMax = text.fontSize;
            text.fontSizeMin = 8f;
        }

        private static Button ButtonWithText(Transform parent, string name, float x, float y, float w, float h, string label, float size,
            int action, int index, out TextMeshProUGUI text, List<Button> group)
        {
            var image = Img(parent, name, x, y, w, h, ButtonColor, true);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            text = Label(image.transform, "Label", 0, 0, w, h, label, size, TextColor);
            var relay = AddUdon(image.gameObject, "UmpireConsoleButtonBehaviour");
            Set(relay, "console", _console);
            Set(relay, "action", action);
            Set(relay, "index", index);
            UnityEventTools.AddStringPersistentListener(button.onClick, relay.SendCustomEvent, "_Press");
            if (group != null) group.Add(button);
            return button;
        }

        private static TMP_InputField InputBox(Transform parent, string name, float x, float y, float w, float h, int team)
        {
            var image = Img(parent, name, x, y, w, h, Cell, true);
            var area = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
            area.transform.SetParent(image.transform, false);
            var areaRect = (RectTransform)area.transform;
            areaRect.anchorMin = Vector2.zero;
            areaRect.anchorMax = Vector2.one;
            areaRect.offsetMin = new Vector2(6, 2);
            areaRect.offsetMax = new Vector2(-6, -2);
            var text = Label(area.transform, "Text", 0, 0, w - 12, h - 4, "", FontNormal, new Color(1f, 0.83f, 0.43f, 1f));
            var textRect = (RectTransform)text.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = textRect.offsetMax = Vector2.zero;
            AutoSize(text);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            var input = image.gameObject.AddComponent<TMP_InputField>();
            input.textViewport = areaRect;
            input.textComponent = text;
            input.characterLimit = 16;
            input.lineType = TMP_InputField.LineType.SingleLine;
            var relay = AddUdon(image.gameObject, "UmpireConsoleButtonBehaviour");
            Set(relay, "console", _console);
            Set(relay, "action", UmpireConsoleBehaviour.ActTeamName);
            Set(relay, "index", team);
            Set(relay, "input", input);
            UnityEventTools.AddStringPersistentListener(input.onEndEdit, relay.SendCustomEvent, "_Submit");
            return input;
        }

        // ---- MatchManager additions ----

        [MenuItem("VVBC/Match/Add Umpire Console Components To MatchManager")]
        internal static void AddToMatchManager()
        {
            CreatePrograms();
            var root = PrefabUtility.LoadPrefabContents(MatchManagerPath);
            try
            {
                UdonBehaviour Find(string program)
                {
                    foreach (var u in root.GetComponentsInChildren<UdonBehaviour>(true))
                        if (u.programSource != null && u.programSource.name == program) return u;
                    return null;
                }
                var controller = Find("MatchControllerBehaviour");
                var authority = Find("ProductionMatchOperatorAuthorityBehaviour");
                var receiver = Find("MatchEventReceiverBehaviour");
                var ballQuery = Find("MatchBallQueryAdapterBehaviour");
                if (controller == null || authority == null || receiver == null)
                    throw new InvalidOperationException("MatchManager.prefab lacks the controller, authority or receiver");
                var names = Find("MatchTeamMetadataBehaviour") ?? AddUdon(root, "MatchTeamMetadataBehaviour");
                Set(names, "operatorAuthority", authority);
                var log = Find("PlayEventLogSyncBehaviour") ?? AddUdon(root, "PlayEventLogSyncBehaviour");
                Set(log, "match", controller);
                Set(log, "receiver", receiver);
                if (ballQuery != null) Set(log, "ballQuery", ballQuery);
                var practice = Find("PracticeGameStateBehaviour") ?? AddUdon(root, "PracticeGameStateBehaviour");
                Set(practice, "match", controller);
                if (ballQuery != null) Set(practice, "ballQuery", ballQuery);
                Set(controller, "practice", practice);
                var presentation = Find("MatchPresentationBehaviour");
                if (presentation == null)
                {
                    var child = new GameObject("Presentation");
                    child.transform.SetParent(root.transform, false);
                    var source = child.AddComponent<AudioSource>();
                    source.playOnAwake = false;
                    source.spatialBlend = 0f;
                    presentation = AddUdon(child, "MatchPresentationBehaviour");
                    Set(presentation, "audioSource", source);
                }
                Set(presentation, "operatorAuthority", authority);
                foreach (var u in root.GetComponentsInChildren<UdonBehaviour>(true))
                    if (u.programSource != null && u.programSource.name == "UmpireCallBehaviour") Set(u, "presentation", presentation);
                // The field mode for the Ball-side sets (HomePlateSet, AutomaticKnock): Ball/ cannot see Match/.
                var fieldMode = Find("FieldModeAdapterBehaviour");
                if (fieldMode == null)
                {
                    var child = new GameObject("FieldModeAdapter");
                    child.transform.SetParent(root.transform, false);
                    var program = EnsureProgram("FieldModeAdapterBehaviour", RuntimeFolder);
                    fieldMode = child.AddComponent<UdonBehaviour>();
                    fieldMode.programSource = program;
                    var so = new SerializedObject(fieldMode);
                    so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                Set(fieldMode, "match", controller);
                foreach (var source in root.GetComponentsInChildren<AudioSource>(true))
                    if (source.gameObject.name == "UmpireCall") source.spatialBlend = 0f;
                PrefabUtility.SaveAsPrefabAsset(root, MatchManagerPath);
                Debug.Log("[VVBC] MatchManager.prefab: team names, event log and presentation added");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // The main field's practice umpire in the open scene: the selected HomePlate (or any object
        // under it) becomes the practice field — its pitch reporter reports practice pitches and its
        // batter's box gives the practice batter — and the MatchManager's controller instance gets
        // the practice state (scene instances keep their own variable tables). Every other HomePlate's
        // reporter stays official-only.
        [MenuItem("VVBC/Match/Make Selected HomePlate The Practice Field")]
        internal static void MakePracticeField()
        {
            var selected = Selection.activeGameObject;
            if (selected == null) return;
            Transform plate = selected.transform;
            UdonBehaviour reporter = null;
            for (Transform t = plate; t != null && reporter == null; t = t.parent)
                foreach (var u in t.GetComponentsInChildren<UdonBehaviour>(true))
                    if (u.programSource != null && u.programSource.name == "UmpirePitchReporterBehaviour") { reporter = u; break; }
            if (reporter == null) { Debug.LogWarning("[VVBC] select a HomePlate with an UmpirePitchReporter"); return; }
            var scene = selected.scene;
            UdonBehaviour FindInScene(string program)
            {
                foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                    if (u.gameObject.scene == scene && u.programSource != null && u.programSource.name == program) return u;
                return null;
            }
            foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                if (u.gameObject.scene == scene && u.programSource != null && u.programSource.name == "UmpirePitchReporterBehaviour")
                    UdonFields.Write(u, "practiceField", typeof(bool), u == reporter, "Practice field");
            var zone = UdonFields.ReadReference(reporter, "strikeZone");
            var adapter = FindInScene("MatchBallQueryAdapterBehaviour");
            if (adapter != null && zone != null) UdonFields.Write(adapter, "strikeZone", typeof(UdonBehaviour), zone, "Practice field");
            var controller = FindInScene("MatchControllerBehaviour");
            var practice = FindInScene("PracticeGameStateBehaviour");
            if (controller != null && practice != null) UdonFields.Write(controller, "practice", typeof(UdonBehaviour), practice, "Practice field");
            Debug.Log("[VVBC] practice field: " + reporter.transform.parent.name + (zone == null ? " (no strike zone found)" : "") + (practice == null ? " (no PracticeGameState in the scene)" : ""));
        }

        // Connects a scene's console instance to the scene's MatchManager and RosterManager.
        [MenuItem("VVBC/Match/Connect Selected Umpire Console")]
        internal static void ConnectSelected()
        {
            var selected = Selection.activeGameObject;
            if (selected == null) return;
            UdonBehaviour console = null;
            foreach (var u in selected.GetComponentsInChildren<UdonBehaviour>(true))
                if (u.programSource != null && u.programSource.name == "UmpireConsoleBehaviour") console = u;
            if (console == null) { Debug.LogWarning("[VVBC] select an UmpireConsole instance"); return; }
            UdonBehaviour FindInScene(string program)
            {
                foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                    if (u.gameObject.scene == selected.scene && u.programSource != null && u.programSource.name == program) return u;
                return null;
            }
            void Link(string symbol, string program)
            {
                var target = FindInScene(program);
                if (target != null) UdonFields.Write(console, symbol, typeof(UdonBehaviour), target, "Connect Umpire Console");
                else Debug.LogWarning("[VVBC] no " + program + " in the scene for " + symbol);
            }
            Link("match", "MatchControllerBehaviour");
            Link("authority", "ProductionMatchOperatorAuthorityBehaviour");
            Link("roster", "RosterManagerBehaviour");
            Link("teamNames", "MatchTeamMetadataBehaviour");
            Link("eventLog", "PlayEventLogSyncBehaviour");
            Link("presentation", "MatchPresentationBehaviour");
        }
    }
}
