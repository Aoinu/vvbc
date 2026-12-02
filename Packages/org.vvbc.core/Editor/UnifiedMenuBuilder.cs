using System;
using System.Collections.Generic;
using TMPro;
using TsukimiCode.UdonTools.Editor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Builds the content of the VVBC Main Menu (docs/development/menu.md, "Unified menu"): the
    // category column, the sub tabs and the five pages (Umpire, Roster, Manual Pitch, Glove,
    // Batting Info), all made of black.kit.vrcui parts (nested prefab instances, never copied),
    // plus the Behaviours that draw them, on an always-active Logic object.
    //
    // Layout in design units of the 2060 x 1143 canvas (1.55 m x 0.86 m). Every vrcui part is
    // placed at PartScale: its own proportions, paddings and borders are kept and only scaled.
    internal static class UnifiedMenuBuilder
    {
        private const string VrcUi = "Packages/black.kit.vrcui/Runtime/Prefabs/";
        private const string MenuFolder = "Packages/org.vvbc.core/Runtime/Menu/";
        private const string MatchFolder = "Packages/org.vvbc.core/Runtime/Match/";
        private const string RosterFolder = "Packages/org.vvbc.core/Runtime/Match/Roster/";
        private const string BallFolder = "Packages/org.vvbc.core/Runtime/Ball/";
        private const string FieldingFolder = "Packages/org.vvbc.core/Runtime/Ball/Fielding/";

        // ---- Layout (design units) ----
        internal const float W = 2060f, H = 1143f;
        internal const float HeaderH = 88f;
        internal const float CategoryW = 272f, CategoryGap = 16f;
        internal const float ContentX = CategoryW + CategoryGap, ContentW = W - ContentX;
        internal const float TabH = 64f, PageY = HeaderH + TabH, PageH = H - PageY;
        internal const float PadX = 48f, PadY = 24f;
        internal const float InnerW = ContentW - 2f * PadX, InnerH = PageH - 2f * PadY;
        // A vrcui part is laid out at 1 / PartScale of its size and scaled up by PartScale.
        internal const float PartScale = 2.5f;

        internal const float FontSmall = 18f, FontNormal = 24f, FontLarge = 32f, FontHuge = 64f;
        private static readonly Color TextColor = new Color(0.93f, 0.95f, 0.96f, 1f);
        private static readonly Color MutedText = new Color(0.62f, 0.70f, 0.74f, 1f);
        private static readonly Color AccentText = new Color(1f, 0.83f, 0.43f, 1f);

        private static TMP_FontAsset _font;
        private static string _up = "▲", _down = "▼", _prev = "◀", _next = "▶";

        // Umpire page state while building.
        private static UdonBehaviour _console;
        private static readonly List<Button> DeadButtons = new List<Button>();
        private static readonly List<Button> OrderMoveButtons = new List<Button>();
        private static readonly List<Button> UmpireButtons = new List<Button>();

        internal static readonly string[] ProgramNames =
        {
            "UnifiedMenuNavigationBehaviour", "BattingInfoPageBehaviour",
        };

        internal static void CreatePrograms()
        {
            foreach (var name in ProgramNames) UmpireConsoleBuilder.EnsureProgram(name, MenuFolder);
            UmpireConsoleBuilder.EnsureProgram("UmpireConsoleBehaviour", MatchFolder);
            UmpireConsoleBuilder.EnsureProgram("UmpireConsoleButtonBehaviour", MatchFolder);
            UmpireConsoleBuilder.EnsureProgram("RosterPanelBehaviour", RosterFolder);
            UmpireConsoleBuilder.EnsureProgram("ManualPitchPanelBehaviour", BallFolder);
            UmpireConsoleBuilder.EnsureProgram("GloveLockerBehaviour", FieldingFolder);
        }

        private static UdonBehaviour AddUdon(GameObject go, string className, string folder)
        {
            var program = UmpireConsoleBuilder.EnsureProgram(className, folder);
            var udon = go.AddComponent<UdonBehaviour>();
            udon.programSource = program;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            // Local only: the component's own default (Unknown) is run as Continuous.
            udon.SyncMethod = Networking.SyncType.None;
            return udon;
        }

        private static void Set(UdonBehaviour udon, string symbol, object value) => UmpireConsoleBuilder.Set(udon, symbol, value);

        // ---- Content ----

        // Builds everything below the header into `screen`; the Behaviours go on children of
        // `logicParent` (outside the hidden visual). Returns the navigation.
        internal static UdonBehaviour Build(RectTransform screen, Transform logicParent, UdonBehaviour mainMenu)
        {
            _font = ReadVrcUiFont();
            ChooseArrows();
            DeadButtons.Clear();
            OrderMoveButtons.Clear();
            UmpireButtons.Clear();

            var logic = new GameObject("Logic");
            logic.transform.SetParent(logicParent, false);
            UdonBehaviour Logic(string name, string className, string folder)
            {
                var go = new GameObject(name);
                go.transform.SetParent(logic.transform, false);
                return AddUdon(go, className, folder);
            }
            var navigation = Logic("Navigation", "UnifiedMenuNavigationBehaviour", MenuFolder);
            _console = Logic("UmpireConsole", "UmpireConsoleBehaviour", MatchFolder);
            var roster = Logic("RosterPanel", "RosterPanelBehaviour", RosterFolder);
            var pitch = Logic("ManualPitchPanel", "ManualPitchPanelBehaviour", BallFolder);
            var glove = Logic("GloveLocker", "GloveLockerBehaviour", FieldingFolder);
            var batting = Logic("BattingInfo", "BattingInfoPageBehaviour", MenuFolder);

            // Category column (left) and content host (right).
            var categories = Area(screen, "CategoryNavigation", 0f, HeaderH, CategoryW, H - HeaderH);
            Part("Atoms/Panels/Panel", categories, "Background", 0f, 0f, CategoryW, H - HeaderH).GetComponent<Image>().raycastTarget = false;
            var categoryGroup = categories.gameObject.AddComponent<ToggleGroup>();
            categoryGroup.allowSwitchOff = false;
            var host = Area(screen, "ContentHost", ContentX, HeaderH, ContentW, H - HeaderH);
            var tabs = Area(host, "TabNavigation", 0f, 0f, ContentW, TabH);
            var pageHost = Area(host, "PageHost", 0f, TabH, ContentW, PageH);
            Part("Atoms/Panels/PanelWithBorder", pageHost, "Background", 0f, 0f, ContentW, PageH).GetComponent<Image>().raycastTarget = false;

            var categoryToggles = new Toggle[4];
            var tabBars = new GameObject[4];
            var pageToggles = new Toggle[5];
            var pages = new GameObject[5];
            var views = new UdonBehaviour[5];
            string[] categoryNames = { "Match", "Player" };
            string[][] pageNames = { new[] { "Umpire", "Roster" }, new[] { "Pitcher", "Glove", "Batting" } };
            int[][] pageIds = { new[] { 0, 1 }, new[] { 2, 3, 4 } };
            for (int c = 0; c < 2; c++)
            {
                categoryToggles[c] = CategoryItem(categories, "Category" + categoryNames[c], 12f, 16f + c * 104f, CategoryW - 24f, 92f,
                    categoryNames[c], categoryGroup, navigation, c == 0);
                var bar = Area(tabs, categoryNames[c] + "Tabs", 0f, 0f, ContentW, TabH);
                var group = bar.gameObject.AddComponent<ToggleGroup>();
                group.allowSwitchOff = false;
                tabBars[c] = bar.gameObject;
                for (int i = 0; i < pageNames[c].Length; i++)
                {
                    int page = pageIds[c][i];
                    pageToggles[page] = TextTab(bar, "Tab" + pageNames[c][i], i * 248f, 0f, 236f, TabH, pageNames[c][i], group,
                        navigation, "_OnPageToggle", i == 0);
                }
                bar.gameObject.SetActive(c == 0);
            }

            pages[0] = BuildUmpirePage(pageHost);
            pages[1] = BuildRosterPage(pageHost, roster, mainMenu);
            pages[2] = BuildPitchPage(pageHost, pitch);
            pages[3] = BuildGlovePage(pageHost, glove);
            pages[4] = BuildBattingPage(pageHost, batting);
            for (int p = 1; p < 5; p++) pages[p].SetActive(false);
            views[0] = _console; views[1] = roster; views[2] = pitch; views[3] = glove; views[4] = batting;

            Set(navigation, "pages", pages);
            Set(navigation, "pageViews", views);
            Set(navigation, "pageToggles", pageToggles);
            Set(navigation, "categoryToggles", categoryToggles);
            Set(navigation, "categoryTabBars", tabBars);
            Set(navigation, "clickObserver", pitch);
            return navigation;
        }

        // ---- Umpire page (the umpire console's controls and data, in vrcui parts) ----
        //
        // Left: scoreboard on top, then the away order, the centre (PLAY / TIME, count, authority,
        // effects) and the home order. Right: the event log (ServerTime, Event, By, Target).

        private const float UmpireLeftW = 1100f, UmpireGap = 16f;
        private const float LogX = UmpireLeftW + UmpireGap, LogW = InnerW - LogX;
        private const float LogHeaderH = 36f, LogPad = 8f;
        // The console's log rows are the log's capacity (PlayEventLogSyncBehaviour.SetCapacity):
        // the same 28 rows as the world console, so the log keeps what it kept before.
        private const int LogRows = 28;
        private const float BoardH = 280f, OrdersY = BoardH + 12f, OrdersH = InnerH - OrdersY;
        private const float OrderW = 380f, CentreW = InnerW - LogW - UmpireGap - 2f * OrderW - 24f;

        private static GameObject BuildUmpirePage(RectTransform host)
        {
            var page = Page(host, "UmpirePage");
            BuildScoreboard(page);
            BuildOrders(page, 0, 0f);
            BuildCentre(page, OrderW + 12f);
            BuildOrders(page, 1, OrderW + 12f + CentreW + 12f);
            BuildLog(page);
            Set(_console, "deadButtons", DeadButtons.ToArray());
            Set(_console, "orderMoveButtons", OrderMoveButtons.ToArray());
            Set(_console, "umpireButtons", UmpireButtons.ToArray());
            return page.gameObject;
        }

        private static void BuildScoreboard(RectTransform parent)
        {
            var area = Area(parent, "Scoreboard", 0f, 0f, UmpireLeftW, BoardH);
            Part("Atoms/Panels/PanelWithBorder", area, "Background", 0f, 0f, UmpireLeftW, BoardH).GetComponent<Image>().raycastTarget = false;
            const float pad = 8f, teamW = 172f, cellW = 54f, runsW = 52f, statW = 74f, headerH = 32f, rowH = 76f;
            var headers = new TextMeshProUGUI[12];
            var cellTexts = new TextMeshProUGUI[24];
            var cellImages = new Image[24];
            var stats = new TextMeshProUGUI[6];
            var runs = new TextMeshProUGUI[2];
            var inputs = new TMP_InputField[2];
            float x0 = pad + teamW;
            for (int c = 0; c < 12; c++)
                headers[c] = Label(area, "Inning" + (c + 1), x0 + c * cellW, pad, cellW, headerH, (c + 1).ToString(), FontSmall, MutedText);
            float rx = x0 + 12 * cellW;
            Label(area, "R", rx, pad, runsW, headerH, "R", FontSmall, MutedText);
            string[] statNames = { "H", "E", "BB" };
            for (int s = 0; s < 3; s++) Label(area, statNames[s], rx + runsW + s * statW, pad, statW, headerH, statNames[s], FontSmall, MutedText);
            for (int team = 0; team < 2; team++)
            {
                float y = pad + headerH + team * rowH;
                inputs[team] = InputBox(area, "TeamName" + team, pad, y + 4f, teamW - 8f, rowH - 8f, team);
                for (int c = 0; c < 12; c++)
                {
                    int index = team * 12 + c;
                    float x = x0 + c * cellW;
                    var cell = ConsoleButton(area, "Cell" + index, x + 1f, y + 2f, cellW - 22f, rowH - 4f, "", FontLarge,
                        UmpireConsoleBehaviour.ActSelectCell, index, out cellTexts[index], DeadButtons);
                    cellImages[index] = Indicator(cell, "Fill");
                    ConsoleButton(area, "Plus" + index, x + cellW - 20f, y + 2f, 19f, rowH / 2f - 3f, "+", FontSmall,
                        UmpireConsoleBehaviour.ActRunsPlus, index, out _, DeadButtons);
                    ConsoleButton(area, "Minus" + index, x + cellW - 20f, y + rowH / 2f + 1f, 19f, rowH / 2f - 3f, "-", FontSmall,
                        UmpireConsoleBehaviour.ActRunsMinus, index, out _, DeadButtons);
                }
                runs[team] = Label(area, "Runs" + team, rx, y, runsW, rowH, "", FontLarge, AccentText);
                for (int s = 0; s < 3; s++)
                {
                    float sx = rx + runsW + s * statW;
                    int at = team * 3 + s;
                    stats[at] = Label(area, "Stat" + at, sx, y, statW - 26f, rowH, "", FontLarge, TextColor);
                    ConsoleButton(area, "StatPlus" + at, sx + statW - 25f, y + 2f, 23f, rowH / 2f - 3f, "+", FontSmall,
                        UmpireConsoleBehaviour.ActStatPlus, at, out _, DeadButtons);
                    ConsoleButton(area, "StatMinus" + at, sx + statW - 25f, y + rowH / 2f + 1f, 23f, rowH / 2f - 3f, "-", FontSmall,
                        UmpireConsoleBehaviour.ActStatMinus, at, out _, DeadButtons);
                }
            }
            // The bases (diamond: 2B top, 3B left, 1B right), the status line and the reset.
            float by = pad + headerH + 2 * rowH + 6f;
            var baseIcons = new Image[3];
            Vector2[] at3 = { new Vector2(72f, 30f), new Vector2(42f, 2f), new Vector2(12f, 30f) };
            for (int b = 0; b < 3; b++)
            {
                var button = ConsoleButton(area, "Base" + (b + 1), at3[b].x, by + at3[b].y, 30f, 30f, "", FontSmall,
                    UmpireConsoleBehaviour.ActBaseIcon, b + 1, out _, DeadButtons);
                button.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                baseIcons[b] = Indicator(button, "Fill");
            }
            var status = Label(area, "Status", 130f, by, UmpireLeftW - 130f - 150f, BoardH - by - pad, "", FontSmall, MutedText);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            status.enableWordWrapping = true;
            var reset = ConsoleButton(area, "Reset", UmpireLeftW - 140f - pad, by + 6f, 140f, 52f, "RESET", FontNormal,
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
        }

        private static readonly TextMeshProUGUI[] OrderNumbers = new TextMeshProUGUI[18];
        private static readonly Image[] OrderRows = new Image[18];
        private static readonly TextMeshProUGUI[] OrderNames = new TextMeshProUGUI[18];
        private static readonly Image[] RowBases = new Image[54];
        private static readonly TextMeshProUGUI[] HeaderTeams = new TextMeshProUGUI[2];
        private static readonly TextMeshProUGUI[] Pitchers = new TextMeshProUGUI[2];
        private static readonly TextMeshProUGUI[] PitchCounts = new TextMeshProUGUI[2];

        private static void BuildOrders(RectTransform parent, int team, float x)
        {
            var area = Area(parent, team == 0 ? "AwayOrder" : "HomeOrder", x, OrdersY, OrderW, OrdersH);
            Part("Atoms/Panels/PanelWithBorder", area, "Background", 0f, 0f, OrderW, OrdersH).GetComponent<Image>().raycastTarget = false;
            const float pad = 8f, headerH = 92f;
            float rowH = (OrdersH - headerH - 2f * pad) / 9f;
            float inner = OrderW - 2f * pad;
            HeaderTeams[team] = Label(area, "Team", pad + 4f, pad, inner - 8f, 34f, "", FontNormal, AccentText);
            HeaderTeams[team].alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(HeaderTeams[team]);
            Pitchers[team] = Label(area, "Pitcher", pad + 4f, pad + 40f, 196f, 46f, "", FontNormal, TextColor);
            Pitchers[team].alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(Pitchers[team]);
            PitchCounts[team] = Label(area, "PitchCount", pad + 204f, pad + 40f, 68f, 46f, "", FontLarge, TextColor);
            ConsoleButton(area, "PitchPlus", pad + 276f, pad + 40f, 42f, 46f, "+", FontNormal, UmpireConsoleBehaviour.ActPitchPlus, team, out _, DeadButtons);
            ConsoleButton(area, "PitchMinus", pad + 320f, pad + 40f, 42f, 46f, "-", FontNormal, UmpireConsoleBehaviour.ActPitchMinus, team, out _, DeadButtons);
            for (int row = 0; row < 9; row++)
            {
                int slot = team * 9 + row;
                float y = pad + headerH + row * rowH;
                var rowPanel = Part("Atoms/Panels/Panel", area, "Row" + row, pad, y + 1f, inner, rowH - 2f);
                OrderRows[slot] = rowPanel.GetComponent<Image>();
                OrderRows[slot].raycastTarget = false;
                ConsoleButton(area, "Number" + row, pad + 4f, y + 5f, 46f, rowH - 10f, (row + 1).ToString(), FontLarge,
                    UmpireConsoleBehaviour.ActOrderNumber, slot, out OrderNumbers[slot], DeadButtons);
                OrderNames[slot] = Label(area, "Name" + row, pad + 56f, y, 170f, rowH, "-", FontNormal, TextColor);
                OrderNames[slot].alignment = TextAlignmentOptions.MidlineLeft;
                AutoSize(OrderNames[slot]);
                ConsoleButton(area, "Up" + row, pad + 230f, y + 4f, 34f, rowH / 2f - 5f, _up, FontSmall, UmpireConsoleBehaviour.ActOrderUp, slot, out _, OrderMoveButtons);
                ConsoleButton(area, "Down" + row, pad + 230f, y + rowH / 2f + 1f, 34f, rowH / 2f - 5f, _down, FontSmall, UmpireConsoleBehaviour.ActOrderDown, slot, out _, OrderMoveButtons);
                // A small diamond: 1B right, 2B top, 3B left.
                float cy = y + rowH / 2f;
                Vector2[] at3 = { new Vector2(334f, cy - 10f), new Vector2(308f, cy - 26f), new Vector2(282f, cy - 10f) };
                for (int b = 0; b < 3; b++)
                {
                    var button = ConsoleButton(area, "Base" + row + "_" + (b + 1), at3[b].x, at3[b].y, 20f, 20f, "", FontSmall,
                        UmpireConsoleBehaviour.ActRowBase, slot * 3 + b, out _, DeadButtons);
                    button.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                    RowBases[slot * 3 + b] = Indicator(button, "Fill");
                }
            }
            if (team == 1)
            {
                Set(_console, "headerTeamTexts", HeaderTeams);
                Set(_console, "pitcherTexts", Pitchers);
                Set(_console, "pitchCountTexts", PitchCounts);
                Set(_console, "orderNumberTexts", OrderNumbers);
                Set(_console, "orderRowImages", OrderRows);
                Set(_console, "orderNameTexts", OrderNames);
                Set(_console, "rowBaseImages", RowBases);
            }
        }

        private static void BuildCentre(RectTransform parent, float x)
        {
            var area = Area(parent, "Centre", x, OrdersY, CentreW, OrdersH);
            Part("Atoms/Panels/PanelWithBorder", area, "Background", 0f, 0f, CentreW, OrdersH).GetComponent<Image>().raycastTarget = false;
            const float pad = 10f;
            float inner = CentreW - 2f * pad;
            var play = ConsoleButton(area, "PlayTime", pad, pad, inner, 140f, "PLAY", FontHuge, UmpireConsoleBehaviour.ActPlayTime, 0, out var playText, null);
            var playImage = Indicator(play, "Fill");
            ConsoleButton(area, "BallToPitcher", pad, 160f, inner, 56f, "BALL TO P", FontNormal, UmpireConsoleBehaviour.ActBallToPitcher, 0, out _, DeadButtons);
            var lamps = new Image[7];
            string[] rows = { "B", "S", "O" };
            int[] counts = { 3, 2, 2 };
            int lamp = 0;
            for (int r = 0; r < 3; r++)
            {
                float y = 228f + r * 48f;
                Label(area, rows[r], pad, y, 44f, 44f, rows[r], FontLarge, MutedText);
                for (int i = 0; i < counts[r]; i++)
                {
                    var button = ConsoleButton(area, rows[r] + i, 62f + i * 58f, y + 2f, 46f, 40f, "", FontSmall,
                        UmpireConsoleBehaviour.ActCountLamp, lamp, out _, DeadButtons);
                    lamps[lamp++] = Indicator(button, "Lamp");
                }
            }
            var umpire = Label(area, "Umpire", pad, 380f, inner, 36f, "UMPIRE: -", FontNormal, TextColor);
            AutoSize(umpire);
            var authority = ConsoleButton(area, "Authority", pad, 420f, inner, 56f, "CLAIM", FontNormal, UmpireConsoleBehaviour.ActAuthority, 0, out var authorityText, null);
            string[] effects = { "CHEER", "GROAN", "APPLAUSE", "FIREWORKS" };
            float half = (inner - 8f) / 2f;
            float effectH = (OrdersH - 488f - pad - 8f) / 2f;
            for (int e = 0; e < 4; e++)
                ConsoleButton(area, "Effect" + (e + 1), pad + (e % 2) * (half + 8f), 488f + (e / 2) * (effectH + 8f), half, effectH, effects[e], FontSmall,
                    UmpireConsoleBehaviour.ActEffect, e + 1, out _, UmpireButtons);
            Set(_console, "playTimeText", playText);
            Set(_console, "playTimeImage", playImage);
            Set(_console, "playTimeButton", play);
            Set(_console, "lampImages", lamps);
            Set(_console, "umpireNameText", umpire);
            Set(_console, "authorityText", authorityText);
            Set(_console, "authorityButton", authority);
        }

        private static void BuildLog(RectTransform parent)
        {
            var area = Area(parent, "EventLog", LogX, 0f, LogW, InnerH);
            Part("Atoms/Panels/PanelWithBorder", area, "Background", 0f, 0f, LogW, InnerH).GetComponent<Image>().raycastTarget = false;
            float[] widths = { 0.25f, 0.15f, 0.30f, 0.30f };
            string[] heads = { "ServerTime", "Event", "By", "Target" };
            float inner = LogW - 2f * LogPad;
            int rows = LogRows;
            float rowH = (InnerH - LogHeaderH - 2f * LogPad) / rows;
            var cols = new TextMeshProUGUI[4][];
            for (int k = 0; k < 4; k++) cols[k] = new TextMeshProUGUI[rows];
            var line = Part("Atoms/Panels/HorizontalLine", area, "HeaderLine", LogPad, LogPad + LogHeaderH - 2f, inner, 3f);
            line.GetComponent<Image>().raycastTarget = false;
            float x = LogPad;
            for (int k = 0; k < 4; k++)
            {
                float w = inner * widths[k];
                var head = Label(area, "Head" + k, x, LogPad, w, LogHeaderH, heads[k], FontSmall, MutedText);
                head.alignment = TextAlignmentOptions.MidlineLeft;
                for (int r = 0; r < rows; r++)
                {
                    var cell = Label(area, "Log" + r + "_" + k, x, LogPad + LogHeaderH + r * rowH, w - 4f, rowH, "", FontSmall, TextColor);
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

        // ---- Roster page: AWAY / HOME tabs, positions on the left, the batting order on the right ----

        private static readonly string[] RoleNames = { "P", "C", "1B", "2B", "3B", "SS", "LF", "CF", "RF", "DH" };

        private static GameObject BuildRosterPage(RectTransform host, UdonBehaviour roster, UdonBehaviour mainMenu)
        {
            var page = Page(host, "RosterPage");
            var group = Area(page, "TeamTabs", 0f, 0f, 520f, TabH).gameObject.AddComponent<ToggleGroup>();
            group.allowSwitchOff = false;
            var teamToggles = new Toggle[2];
            teamToggles[0] = TextTab((RectTransform)group.transform, "Away", 0f, 0f, 248f, TabH, "AWAY", group, roster, "_OnTeamToggle", true);
            teamToggles[1] = TextTab((RectTransform)group.transform, "Home", 260f, 0f, 248f, TabH, "HOME", group, roster, "_OnTeamToggle", false);
            var teamName = Label(page, "TeamName", 560f, 0f, 300f, TabH, "AWAY", FontLarge, TextColor);
            teamName.alignment = TextAlignmentOptions.MidlineLeft;
            var indicator = Part("Atoms/Panels/Panel", page, "TeamIndicator", 880f, 12f, 260f, TabH - 24f);
            var indicatorImage = indicator.GetComponent<Image>();
            indicatorImage.raycastTarget = false;
            var indicatorText = Label(indicator, "Label", 0f, 0f, 260f / PartScale, (TabH - 24f) / PartScale, "BATS FIRST", FontSmall / PartScale, TextColor);
            Stretch((RectTransform)indicatorText.transform);

            const float top = TabH + 16f, footerH = 56f;
            float bodyH = InnerH - top - footerH - 12f;
            const float colGap = 32f;
            float colW = (InnerW - colGap) / 2f;

            // Positions.
            var field = Area(page, "FieldPanel", 0f, top, colW, bodyH);
            Part("Atoms/Panels/PanelWithBorder", field, "Background", 0f, 0f, colW, bodyH).GetComponent<Image>().raycastTarget = false;
            Label(field, "Heading", 16f, 8f, colW - 32f, 40f, "POSITIONS", FontNormal, MutedText).alignment = TextAlignmentOptions.MidlineLeft;
            float rowH = (bodyH - 56f - 8f) / 10f;
            var roleButtons = new Button[10];
            var roleImages = new Image[10];
            var roleTexts = new TextMeshProUGUI[10];
            for (int role = 0; role < 10; role++)
            {
                float y = 56f + role * rowH;
                Label(field, "Role" + role, 16f, y, 80f, rowH, RoleNames[role], FontLarge, AccentText);
                roleButtons[role] = MenuButton(field, "Entry" + role, 104f, y + 4f, colW - 104f - 170f, rowH - 8f, "Entry", FontNormal, roster, "_Role" + role, out roleTexts[role]);
                roleImages[role] = Indicator(roleButtons[role], "Fill");
                MenuButton(field, "Teleport" + role, colW - 158f, y + 4f, 142f, rowH - 8f, "TP", FontNormal, roster, "_Tp" + role, out _);
                AutoSize(roleTexts[role]);
            }

            // Batting order.
            var order = Area(page, "BattingOrderPanel", colW + colGap, top, colW, bodyH);
            Part("Atoms/Panels/PanelWithBorder", order, "Background", 0f, 0f, colW, bodyH).GetComponent<Image>().raycastTarget = false;
            Label(order, "Heading", 16f, 8f, colW - 32f, 40f, "BATTING ORDER", FontNormal, MutedText).alignment = TextAlignmentOptions.MidlineLeft;
            float orderRowH = (bodyH - 56f - 8f) / 9f;
            var orderButtons = new Button[9];
            var orderImages = new Image[9];
            var orderNames = new TextMeshProUGUI[9];
            var orderRoles = new TextMeshProUGUI[9];
            var ups = new Button[9];
            var downs = new Button[9];
            for (int row = 0; row < 9; row++)
            {
                float y = 56f + row * orderRowH;
                Label(order, "Number" + row, 16f, y, 56f, orderRowH, (row + 1).ToString(), FontLarge, AccentText);
                orderButtons[row] = MenuButton(order, "Row" + row, 80f, y + 4f, colW - 80f - 300f, orderRowH - 8f, "Entry", FontNormal, roster, "_Order" + row, out orderNames[row]);
                orderImages[row] = Indicator(orderButtons[row], "Fill");
                AutoSize(orderNames[row]);
                orderRoles[row] = Label(order, "Role" + row, colW - 212f, y, 90f, orderRowH, "", FontNormal, TextColor);
                ups[row] = MenuButton(order, "Up" + row, colW - 116f, y + 4f, 48f, orderRowH - 8f, _up, FontSmall, roster, "_Up" + row, out _);
                downs[row] = MenuButton(order, "Down" + row, colW - 62f, y + 4f, 48f, orderRowH - 8f, _down, FontSmall, roster, "_Down" + row, out _);
            }

            var status = Label(page, "Status", 0f, InnerH - footerH, InnerW, footerH, "", FontNormal, TextColor);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(status);

            Set(roster, "teamToggles", teamToggles);
            Set(roster, "teamNameText", teamName);
            Set(roster, "teamIndicatorText", indicatorText);
            Set(roster, "teamIndicatorImage", indicatorImage);
            Set(roster, "roleButtons", roleButtons);
            Set(roster, "roleButtonImages", roleImages);
            Set(roster, "roleNameTexts", roleTexts);
            Set(roster, "orderButtons", orderButtons);
            Set(roster, "orderButtonImages", orderImages);
            Set(roster, "orderNameTexts", orderNames);
            Set(roster, "orderRoleTexts", orderRoles);
            Set(roster, "orderUpButtons", ups);
            Set(roster, "orderDownButtons", downs);
            Set(roster, "statusText", status);
            Set(roster, "closeAfterTeleport", mainMenu);
            // Dark theme colours for the panel's state fills (text stays light).
            Set(roster, "emptyColor", new Color(0.16f, 0.25f, 0.27f, 1f));
            Set(roster, "mineColor", new Color(0.62f, 0.47f, 0.10f, 1f));
            Set(roster, "otherColor", new Color(0.20f, 0.24f, 0.28f, 1f));
            Set(roster, "operableColor", new Color(0.55f, 0.28f, 0.20f, 1f));
            Set(roster, "pendingColor", new Color(0.16f, 0.36f, 0.55f, 1f));
            Set(roster, "syncingColor", new Color(0.25f, 0.25f, 0.25f, 1f));
            Set(roster, "rowColor", new Color(0.16f, 0.25f, 0.27f, 1f));
            Set(roster, "rowAltColor", new Color(0.13f, 0.21f, 0.23f, 1f));
            return page.gameObject;
        }

        // ---- Manual Pitch page ----

        private static GameObject BuildPitchPage(RectTransform host, UdonBehaviour pitch)
        {
            var page = Page(host, "ManualPitchPage");
            MenuButton(page, "PrevMound", 0f, 0f, 96f, TabH, _prev, FontNormal, pitch, "_PrevMound", out _);
            var mound = Label(page, "Mound", 108f, 0f, 760f, TabH, "", FontLarge, AccentText);
            mound.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(mound);
            MenuButton(page, "NextMound", 880f, 0f, 96f, TabH, _next, FontNormal, pitch, "_NextMound", out _);

            const float statusY = TabH + 16f, statusH = 190f;
            var statusBox = Part("Atoms/Panels/PanelWithBorder", page, "StatusPanel", 0f, statusY, InnerW, statusH);
            statusBox.GetComponent<Image>().raycastTarget = false;
            var status = Label(page, "Status", 20f, statusY + 10f, InnerW - 40f, statusH - 20f, "", FontNormal, TextColor);
            status.alignment = TextAlignmentOptions.TopLeft;
            status.enableWordWrapping = true;
            AutoSize(status);

            const float buttonsY = statusY + statusH + 16f, buttonH = 80f;
            string[] labels = { "Start Calibration", "Cancel Calibration", "Record Pose", "Recall Ball" };
            string[] events = { "StartCalibration", "CancelCalibration", "RecordPose", "RecallBall" };
            float bw = (InnerW - 3f * 16f) / 4f;
            for (int i = 0; i < 4; i++)
                MenuButton(page, events[i], i * (bw + 16f), buttonsY, bw, buttonH, labels[i], FontNormal, pitch, events[i], out _);

            const float capY = buttonsY + buttonH + 20f;
            var capText = Label(page, "CapLabel", 0f, capY, 520f, 56f, "Timing cap", FontNormal, TextColor);
            capText.alignment = TextAlignmentOptions.MidlineLeft;
            var slider = Part("Atoms/Sliders/WideSlider", page, "CapSlider", 540f, capY + 10f, InnerW - 540f, 36f).GetComponent<Slider>();
            slider.minValue = 0f;
            slider.maxValue = 100f;
            slider.wholeNumbers = false;
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            UnityEventTools.AddStringPersistentListener(slider.onValueChanged, pitch.SendCustomEvent, "_CapChanged");

            const float resultY = capY + 76f;
            float resultH = InnerH - resultY;
            var resultBox = Part("Atoms/Panels/PanelWithBorder", page, "ResultPanel", 0f, resultY, 560f, resultH);
            resultBox.GetComponent<Image>().raycastTarget = false;
            Label(page, "ResultHeading", 20f, resultY + 8f, 520f, 36f, "LAST RELEASE", FontSmall, MutedText).alignment = TextAlignmentOptions.MidlineLeft;
            var result = Label(page, "Result", 20f, resultY + 48f, 520f, resultH - 60f, "", FontNormal, TextColor);
            result.alignment = TextAlignmentOptions.TopLeft;
            result.enableWordWrapping = true;
            AutoSize(result);
            var detailBox = Part("Atoms/Panels/PanelWithBorder", page, "DetailPanel", 576f, resultY, InnerW - 576f, resultH);
            detailBox.GetComponent<Image>().raycastTarget = false;
            Label(page, "DetailHeading", 596f, resultY + 8f, InnerW - 616f, 36f, "ANALYSIS", FontSmall, MutedText).alignment = TextAlignmentOptions.MidlineLeft;
            var detail = Label(page, "Detail", 596f, resultY + 48f, InnerW - 616f, resultH - 60f, "", FontSmall, TextColor);
            detail.alignment = TextAlignmentOptions.TopLeft;
            detail.enableWordWrapping = true;
            AutoSize(detail);

            Set(pitch, "statusText", status);
            Set(pitch, "resultText", result);
            Set(pitch, "detailText", detail);
            Set(pitch, "moundText", mound);
            Set(pitch, "capSlider", slider);
            Set(pitch, "capText", capText);
            return page.gameObject;
        }

        // ---- Glove page ----

        private static GameObject BuildGlovePage(RectTransform host, UdonBehaviour glove)
        {
            var page = Page(host, "GlovePage");
            const float colGap = 32f;
            float colW = (InnerW - colGap) / 2f;
            var statusBox = Part("Atoms/Panels/PanelWithBorder", page, "StatusPanel", 0f, 0f, colW, InnerH);
            statusBox.GetComponent<Image>().raycastTarget = false;
            Label(page, "StatusHeading", 20f, 10f, colW - 40f, 40f, "GLOVE", FontNormal, MutedText).alignment = TextAlignmentOptions.MidlineLeft;
            var status = Label(page, "Status", 20f, 60f, colW - 40f, InnerH - 80f, "", FontNormal, TextColor);
            status.alignment = TextAlignmentOptions.TopLeft;
            status.enableWordWrapping = true;
            AutoSize(status);

            float x = colW + colGap, bh = 96f, gap = 18f;
            float half = (colW - gap) / 2f;
            var equip = MenuButton(page, "Equip", x, 0f, colW, bh, "Equip", FontNormal, glove, "ToggleEquip", out var equipText);
            MenuButton(page, "ThrowHand", x, bh + gap, colW, bh, "Throwing hand", FontNormal, glove, "ToggleThrowHand", out var handText);
            MenuButton(page, "Adjust", x, 2f * (bh + gap), colW, bh, "Adjust position", FontNormal, glove, "BeginAdjust", out _);
            MenuButton(page, "ScaleDown", x, 3f * (bh + gap), half, bh, "Size -", FontNormal, glove, "ScaleDown", out _);
            MenuButton(page, "ScaleUp", x + half + gap, 3f * (bh + gap), half, bh, "Size +", FontNormal, glove, "ScaleUp", out _);
            var save = MenuButton(page, "Save", x, 4f * (bh + gap), half, bh, "Save", FontNormal, glove, "ConfirmAdjust", out _);
            var cancel = MenuButton(page, "Cancel", x + half + gap, 4f * (bh + gap), half, bh, "Cancel", FontNormal, glove, "CancelAdjust", out _);
            MenuButton(page, "CatchArea", x, 5f * (bh + gap), colW, bh, "Catch area", FontNormal, glove, "ToggleCatchVolume", out var catchText);
            var hint = Label(page, "Hint", x, 6f * (bh + gap), colW, InnerH - 6f * (bh + gap),
                "Adjusting: grab the glove with your throwing hand, release it where it fits, then Save.", FontSmall, MutedText);
            hint.alignment = TextAlignmentOptions.TopLeft;
            hint.enableWordWrapping = true;

            Set(glove, "statusTmp", status);
            Set(glove, "equipTmp", equipText);
            Set(glove, "handTmp", handText);
            Set(glove, "catchVolumeTmp", catchText);
            Set(glove, "equipButton", equip);
            Set(glove, "saveButton", save);
            Set(glove, "cancelButton", cancel);
            return page.gameObject;
        }

        // ---- Batting Info page: the latest result, in three groups ----

        private static GameObject BuildBattingPage(RectTransform host, UdonBehaviour batting)
        {
            var page = Page(host, "BattingInfoPage");
            var status = Label(page, "Status", 0f, 0f, InnerW, 48f, "", FontNormal, MutedText);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            var values = new TextMeshProUGUI[VVBC.Menu.BattingInfoPageBehaviour.SlotCount];
            const float top = 64f, gap = 16f;
            float colW = (InnerW - 2f * gap) / 3f;
            float h = InnerH - top;
            void Group(int column, string heading, int[] slots, string[] names)
            {
                float x = column * (colW + gap);
                var box = Part("Atoms/Panels/PanelWithBorder", page, heading + "Panel", x, top, colW, h);
                box.GetComponent<Image>().raycastTarget = false;
                Label(page, heading + "Heading", x + 20f, top + 10f, colW - 40f, 40f, heading.ToUpperInvariant(), FontNormal, AccentText).alignment = TextAlignmentOptions.MidlineLeft;
                float rowH = Mathf.Min(70f, (h - 70f) / slots.Length);
                for (int i = 0; i < slots.Length; i++)
                {
                    float y = top + 62f + i * rowH;
                    var name = Label(page, heading + "Name" + i, x + 20f, y, colW * 0.45f, rowH, names[i], FontSmall, MutedText);
                    name.alignment = TextAlignmentOptions.MidlineLeft;
                    AutoSize(name);
                    var value = Label(page, heading + "Value" + i, x + 20f + colW * 0.45f, y, colW * 0.55f - 40f, rowH, "—", FontNormal, TextColor);
                    value.alignment = TextAlignmentOptions.MidlineRight;
                    AutoSize(value);
                    values[slots[i]] = value;
                }
            }
            Group(0, "Swing",
                new[] { 1, 2, 3, 4 },
                new[] { "Bat speed", "Peak speed", "Angular speed", "Peak angular" });
            Group(1, "Contact",
                new[] { 0, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14 },
                new[] { "Result", "Quality", "Swing type", "Impact point", "Normalized", "Timing (yaw)", "Contact time", "Closest (miss)", "Power raw", "Power cap", "Power final" });
            Group(2, "Ball",
                new[] { 15, 16, 17, 18 },
                new[] { "Exit speed", "Launch angle", "Direction (spray)", "Spin" });
            Set(batting, "valueTexts", values);
            Set(batting, "statusText", status);
            return page.gameObject;
        }

        // ---- Scene ----

        // Connects the open scene's Main Menu to the scene's match, roster, mounds and batting
        // feedback, then retires the world UIs the menu replaces: the umpire console, the two
        // roster panels, the glove locker (removed), the mound panels (hidden: their synced timing
        // cap stays) and the batting metrics display (hidden). Nothing those UIs held as state is
        // lost: they held none, and the roster panels' team respawn moves to the menu's panel.
        [MenuItem("VVBC/Menu/Connect Unified Menu In Open Scene")]
        internal static void ConnectInOpenScene()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
            GameObject menuRoot = null;
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/org.vvbc.core/Runtime/Prefabs/VVBCMainMenu.prefab");
            foreach (var root in scene.GetRootGameObjects())
                if (PrefabUtility.GetCorrespondingObjectFromSource(root) == asset) menuRoot = root;
            if (menuRoot == null) { Debug.LogWarning("[VVBC] no VVBCMainMenu in " + scene.name + " (VVBC > Menu > Place Menus In Open Scene)"); return; }

            UdonBehaviour InMenu(string program)
            {
                foreach (var u in menuRoot.GetComponentsInChildren<UdonBehaviour>(true))
                    if (u.programSource != null && u.programSource.name == program) return u;
                return null;
            }
            List<UdonBehaviour> Outside(string program)
            {
                var found = new List<UdonBehaviour>();
                foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                    if (u.gameObject.scene == scene && u.programSource != null && u.programSource.name == program &&
                        !u.transform.IsChildOf(menuRoot.transform)) found.Add(u);
                found.Sort((a, b) => string.CompareOrdinal(PathOf(a.transform), PathOf(b.transform)));
                return found;
            }
            UdonBehaviour First(string program) { var all = Outside(program); return all.Count > 0 ? all[0] : null; }
            void Link(UdonBehaviour target, string symbol, string program)
            {
                var value = First(program);
                if (target == null) return;
                if (value != null) SetInScene(target, symbol, value);
                else Debug.LogWarning("[VVBC] menu: no " + program + " in the scene for " + symbol);
            }

            var console = InMenu("UmpireConsoleBehaviour");
            Link(console, "match", "MatchControllerBehaviour");
            Link(console, "authority", "ProductionMatchOperatorAuthorityBehaviour");
            Link(console, "roster", "RosterManagerBehaviour");
            Link(console, "teamNames", "MatchTeamMetadataBehaviour");
            Link(console, "eventLog", "PlayEventLogSyncBehaviour");
            Link(console, "presentation", "MatchPresentationBehaviour");

            var roster = InMenu("RosterPanelBehaviour");
            Link(roster, "manager", "RosterManagerBehaviour");
            var oldPanels = Outside("RosterPanelBehaviour");
            if (roster != null && oldPanels.Count > 0)
            {
                // The old per-team panels' points become the menu panel's per-team points.
                var points = new Transform[2 * RosterRules.RoleCount];
                var spawns = new Transform[2];
                foreach (var old in oldPanels)
                {
                    int team = UdonFields.Read(old, "team", 0);
                    if (team < 0 || team > 1) continue;
                    old.publicVariables.TryGetVariableValue("positionTeleportPoints", out Transform[] own);
                    for (int role = 0; own != null && role < RosterRules.RoleCount && role < own.Length; role++)
                        points[team * RosterRules.RoleCount + role] = own[role];
                    old.publicVariables.TryGetVariableValue("respawnPoint", out Transform spawn);
                    spawns[team] = spawn;
                }
                SetInScene(roster, "teamTeleportPoints", points);
                if (spawns[0] != null || spawns[1] != null) SetInScene(roster, "teamRespawnPoints", spawns);
            }

            var pitch = InMenu("ManualPitchPanelBehaviour");
            var mounds = Outside("ManualPitchBehaviour");
            if (pitch != null)
                SetInScene(pitch, "mounds", mounds.ToArray());

            var batting = InMenu("BattingInfoPageBehaviour");
            foreach (var feedback in Outside("BattingFeedbackBehaviour"))
            {
                if (batting != null) SetInScene(feedback, "infoPage", batting);
                // The world metrics text is the old display: hidden and no longer written.
                if (feedback.publicVariables.TryGetVariableValue("metrics", out Text metrics) && metrics != null)
                {
                    var canvas = metrics.GetComponentInParent<Canvas>(true);
                    var hide = canvas != null ? canvas.gameObject : metrics.gameObject;
                    Undo.RecordObject(hide, "Retire metrics display");
                    hide.SetActive(false);
                    SetInScene(feedback, "metrics", null);
                }
            }

            // ---- Retire the world UIs ----
            int removed = 0, hidden = 0;
            void Remove(GameObject go)
            {
                if (go == null) return;
                if (PrefabUtility.IsPartOfPrefabInstance(go) && PrefabUtility.GetOutermostPrefabInstanceRoot(go) != go)
                {
                    // Inside another prefab instance: hide instead.
                    Undo.RecordObject(go, "Retire world UI");
                    go.SetActive(false);
                    hidden++;
                    return;
                }
                Undo.DestroyObjectImmediate(go);
                removed++;
            }
            foreach (var old in Outside("UmpireConsoleBehaviour"))
            {
                // The console's Behaviour sits on its "Console" child; the prefab root holds the screen and the handle.
                var instance = PrefabUtility.GetNearestPrefabInstanceRoot(old.gameObject);
                Remove(instance != null ? instance : old.transform.parent != null ? old.transform.parent.gameObject : old.gameObject);
            }
            foreach (var old in oldPanels) Remove(old.gameObject);
            foreach (var old in Outside("GloveLockerBehaviour"))
            {
                var instance = PrefabUtility.GetNearestPrefabInstanceRoot(old.gameObject);
                Remove(instance != null ? instance : old.gameObject);
            }
            foreach (var old in Outside("ManualPitchPanelBehaviour"))
            {
                // Under each mound: the Canvas goes, the ControlSettings child (synced timing cap) stays.
                foreach (var c in old.GetComponents<Behaviour>())
                {
                    if (c is Canvas || c is GraphicRaycaster || c is VRC.SDK3.Components.VRCUiShape)
                    {
                        Undo.RecordObject(c, "Retire mound panel");
                        c.enabled = false;
                    }
                }
                foreach (var col in old.GetComponents<Collider>())
                {
                    Undo.RecordObject(col, "Retire mound panel");
                    col.enabled = false;
                }
                hidden++;
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] menu connected in " + scene.name + ": " + mounds.Count + " mounds, " + removed + " world UIs removed, " + hidden + " hidden");
        }

        // Writes a variable with the type the program declares (behaviour references included),
        // recorded as a scene / prefab instance change.
        private static void SetInScene(UdonBehaviour udon, string symbol, object value)
        {
            Undo.RecordObject(udon, "Connect VVBC menu");
            Set(udon, symbol, value);
            UdonFields.MarkChanged(udon);
        }

        private static string PathOf(Transform t)
        {
            string path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        // ---- Elements (top-left design coordinates inside the parent) ----

        private static RectTransform Page(RectTransform host, string name)
        {
            var page = Area(host, name, 0f, 0f, ContentW, PageH);
            return Area(page, "Content", PadX, PadY, InnerW, InnerH);
        }

        internal static RectTransform Area(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            Place(rect, x, y, w, h, 1f);
            return rect;
        }

        private static void Place(RectTransform rect, float x, float y, float w, float h, float scale)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(w / scale, h / scale);
            rect.localScale = new Vector3(scale, scale, 1f);
            rect.anchoredPosition = new Vector2(x + w / 2f, -(y + h / 2f));
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }

        // A black.kit.vrcui part, nested, placed at PartScale.
        internal static RectTransform Part(string part, Transform parent, string name, float x, float y, float w, float h)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(VrcUi + part + ".prefab");
            if (asset == null) throw new InvalidOperationException("black.kit.vrcui part missing: " + part);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.name = name;
            SetLayerRecursively(go, parent.gameObject.layer);
            var rect = (RectTransform)go.transform;
            Place(rect, x, y, w, h, PartScale);
            return rect;
        }

        internal static TextMeshProUGUI Label(Transform parent, string name, float x, float y, float w, float h, string text, float size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, w, h, 1f);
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
            text.fontSizeMin = Mathf.Min(text.fontSize, 10f);
        }

        // A vrcui Button with its label set (the label is the part's own TextMeshPro).
        private static Button VrcButton(Transform parent, string name, float x, float y, float w, float h, string label, float size, out TextMeshProUGUI text)
        {
            var rect = Part("Atoms/Buttons/Button", parent, name, x, y, w, h);
            var button = rect.GetComponent<Button>();
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            text = rect.GetComponentInChildren<TextMeshProUGUI>(true);
            if (_font != null && text.font == null) text.font = _font;
            text.text = label;
            text.fontSize = size / PartScale;
            // A label longer than its button shrinks (to 60 %) before it is cut.
            text.enableAutoSizing = true;
            text.fontSizeMax = size / PartScale;
            text.fontSizeMin = size * 0.6f / PartScale;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.color = TextColor;
            return button;
        }

        // A button that sends one Udon event (its one onClick entry).
        private static Button MenuButton(Transform parent, string name, float x, float y, float w, float h, string label, float size,
            UdonBehaviour target, string eventName, out TextMeshProUGUI text)
        {
            var button = VrcButton(parent, name, x, y, w, h, label, size, out text);
            OnClick(button, target, eventName);
            return button;
        }

        // A console control: a vrcui Button with UmpireConsoleButtonBehaviour (action, index).
        private static Button ConsoleButton(Transform parent, string name, float x, float y, float w, float h, string label, float size,
            int action, int index, out TextMeshProUGUI text, List<Button> group)
        {
            var button = VrcButton(parent, name, x, y, w, h, label, size, out text);
            var relay = AddUdon(button.gameObject, "UmpireConsoleButtonBehaviour", MatchFolder);
            Set(relay, "console", _console);
            Set(relay, "action", action);
            Set(relay, "index", index);
            OnClick(button, relay, "_Press");
            if (group != null) group.Add(button);
            return button;
        }

        // A colour fill inside a button (a vrcui Panel under the label), for the states the
        // Behaviours draw as colours (cells, bases, lamps, rows).
        private static Image Indicator(Button button, string name)
        {
            var body = button.transform.Find("Body");
            Transform parent = body != null ? body : button.transform;
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(VrcUi + "Atoms/Panels/Panel.prefab");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.name = name;
            SetLayerRecursively(go, parent.gameObject.layer);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(2f, 2f);
            rect.offsetMax = new Vector2(-2f, -2f);
            rect.SetSiblingIndex(0);
            var image = go.GetComponent<Image>();
            image.raycastTarget = false;
            return image;
        }

        private static TMP_InputField InputBox(Transform parent, string name, float x, float y, float w, float h, int team)
        {
            var rect = Part("Atoms/Input/TmpInputText", parent, name, x, y, w, h);
            var input = rect.GetComponent<TMP_InputField>();
            input.characterLimit = 16;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.navigation = new Navigation { mode = Navigation.Mode.None };
            if (input.textComponent != null)
            {
                input.textComponent.fontSize = FontNormal / PartScale;
                input.textComponent.color = AccentText;
                input.textComponent.enableAutoSizing = true;
                input.textComponent.fontSizeMax = FontNormal / PartScale;
                input.textComponent.fontSizeMin = 4f;
                input.textComponent.alignment = TextAlignmentOptions.MidlineLeft;
            }
            if (input.placeholder is TextMeshProUGUI placeholder)
            {
                placeholder.text = team == 0 ? "AWAY" : "HOME";
                placeholder.fontSize = FontNormal / PartScale;
            }
            var relay = AddUdon(rect.gameObject, "UmpireConsoleButtonBehaviour", MatchFolder);
            Set(relay, "console", _console);
            Set(relay, "action", UmpireConsoleBehaviour.ActTeamName);
            Set(relay, "index", team);
            Set(relay, "input", input);
            UnityEventTools.AddStringPersistentListener(input.onEndEdit, relay.SendCustomEvent, "_Submit");
            return input;
        }

        private static Toggle CategoryItem(Transform parent, string name, float x, float y, float w, float h, string label,
            ToggleGroup group, UdonBehaviour navigation, bool on)
        {
            var rect = Part("Atoms/Nav/CategoryItem", parent, name, x, y, w, h);
            var toggle = rect.GetComponent<Toggle>();
            var text = rect.GetComponentInChildren<TextMeshProUGUI>(true);
            text.text = label;
            text.fontSize = FontLarge / PartScale;
            text.enableAutoSizing = false;
            var icon = rect.Find("Container/IconContainer");
            if (icon != null) icon.gameObject.SetActive(false);
            // Without the icon the label would start on the item's edge.
            text.margin = new Vector4(28f / PartScale, 0f, 0f, 0f);
            return SetUpToggle(toggle, group, navigation, "_OnCategoryToggle", on);
        }

        private static Toggle TextTab(RectTransform parent, string name, float x, float y, float w, float h, string label,
            ToggleGroup group, UdonBehaviour target, string eventName, bool on)
        {
            var rect = Part("Atoms/Nav/TextTabItem", parent, name, x, y, w, h);
            var toggle = rect.GetComponent<Toggle>();
            var text = rect.GetComponentInChildren<TextMeshProUGUI>(true);
            text.text = label;
            text.fontSize = FontNormal / PartScale;
            text.enableAutoSizing = false;
            var notify = rect.Find("Notify");
            if (notify != null) notify.gameObject.SetActive(false);
            return SetUpToggle(toggle, group, target, eventName, on);
        }

        private static Toggle SetUpToggle(Toggle toggle, ToggleGroup group, UdonBehaviour target, string eventName, bool on)
        {
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            toggle.group = group;
            toggle.SetIsOnWithoutNotify(on);
            if (toggle.graphic != null) toggle.graphic.canvasRenderer.SetAlpha(on ? 1f : 0f);
            UnityEventTools.AddStringPersistentListener(toggle.onValueChanged, target.SendCustomEvent, eventName);
            return toggle;
        }

        // The vrcui Button ships with one empty persistent onClick entry: it is reused, so the
        // button calls exactly one Udon event.
        internal static void OnClick(Button button, UdonBehaviour target, string eventName)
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

        // The font of vrcui's own labels, so the whole menu reads the same.
        private static TMP_FontAsset ReadVrcUiFont()
        {
            var button = AssetDatabase.LoadAssetAtPath<GameObject>(VrcUi + "Atoms/Buttons/Button.prefab");
            var label = button != null ? button.GetComponentInChildren<TextMeshProUGUI>(true) : null;
            return label != null && label.font != null ? label.font : TMP_Settings.defaultFontAsset;
        }

        // Arrow glyphs only where the font has them.
        private static void ChooseArrows()
        {
            bool Has(char c) => _font != null && _font.HasCharacter(c, true);
            _up = Has('▲') ? "▲" : "Up";
            _down = Has('▼') ? "▼" : "Dn";
            _prev = Has('◀') ? "◀" : "<";
            _next = Has('▶') ? "▶" : ">";
        }
    }
}
