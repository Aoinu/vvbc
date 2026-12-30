using System.Collections.Generic;
using TMPro;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Editor
{
    // The Umpire category: Umpire, Match settings, Perk rules (docs/development/menu.md,
    // umpire-console.md), and the overlay of a page that belongs to the other field mode.
    internal static partial class UnifiedMenuBuilder
    {
        private static readonly Color OnTimeColor = Hex("#221A05");

        // A flat button that sends one action to the umpire console.
        private static Button ConsoleButton(Transform parent, string name, float x, float y, float w, float h, string text, int action, int index,
            List<Button> rule, out TextMeshProUGUI label, float size = TextButton, string icon = null, Look look = Look.Plain)
        {
            var button = Flat(parent, name, x, y, w, h, text, look, null, null, out label, size, icon);
            Relay(button, action, index);
            if (rule != null) rule.Add(button);
            return button;
        }

        private static void Relay(Button button, int action, int index)
        {
            var relay = AddUdon(button.gameObject, "UmpireConsoleButtonBehaviour", MatchFolder);
            Set(relay, "console", _console);
            Set(relay, "action", action);
            Set(relay, "index", index);
            OnClick(button, relay, "_Press");
        }

        // Follows the width of what it is in, `left` and `right` from its edges.
        private static void FollowWidth(Component part, float left, float right)
        {
            var rect = (RectTransform)part.transform;
            rect.anchorMin = new Vector2(0f, rect.anchorMin.y);
            rect.anchorMax = new Vector2(1f, rect.anchorMax.y);
            rect.sizeDelta = new Vector2(-left - right, rect.sizeDelta.y);
            rect.anchoredPosition = new Vector2((left - right) / 2f, rect.anchoredPosition.y);
        }

        // The team colours shown: Away and Home in turn (TeamColorPanelBehaviour.swatches).
        private static readonly List<Image> Swatches = new List<Image>();
        private static Image[] RosterChips = new Image[0];
        private static readonly List<Image> Stripes = new List<Image>();
        // The lists of the patterns, one for each page with swatches, and what each takes the place of.
        private static readonly List<(GameObject behind, GameObject list)> ColorPages = new List<(GameObject, GameObject)>();
        private static readonly List<TextMeshProUGUI> ColorTitles = new List<TextMeshProUGUI>();
        private static readonly List<Button> ColorChoices = new List<Button>();
        private static readonly List<GameObject> ColorMarks = new List<GameObject>(), ColorLocks = new List<GameObject>();
        private static readonly List<Image> ColorFills = new List<Image>(), ColorStripes = new List<Image>();

        private static void ClearTeamColors()
        {
            Swatches.Clear();
            Stripes.Clear();
            ColorPages.Clear();
            ColorTitles.Clear();
            ColorChoices.Clear();
            ColorMarks.Clear();
            ColorLocks.Clear();
            ColorFills.Clear();
            ColorStripes.Clear();
        }

        // ---- Umpire (docs/development/umpire-console.md) ----

        // Left: scoreboard on top, then the away order, the centre (PLAY, TIME, count, authority,
        // effects) and the home order. Right: the event log.
        private const float BoardW = 1100f, BoardH = 280f, PartGap = 12f;
        private const float OrdersY = BoardH + PartGap, OrdersH = InnerH - OrdersY;
        private const float OrderW = 380f, CentreW = BoardW - 2f * (OrderW + PartGap);
        private const float LogX = BoardW + 16f, LogW = InnerW - LogX;
        private static readonly Color CellColor = Hex("#141F29"), LampOff = Hex("#2E3842"), BaseOff = Hex("#3C4853");

        private static GameObject BuildUmpirePage(RectTransform host)
        {
            var page = Page(host, "UmpirePage");
            DeadButtons.Clear();
            OrderMoveButtons.Clear();
            UmpireButtons.Clear();
            BuildScoreboard(page);
            // The list of a team's colours takes the place of what is under the scoreboard.
            var orders = Area(page, "Orders", 0f, OrdersY, BoardW, OrdersH);
            BuildOrder(orders, 0, 0f);
            BuildCentre(orders, OrderW + PartGap);
            BuildOrder(orders, 1, OrderW + CentreW + 2f * PartGap);
            var list = ColorList(page, 0f, OrdersY, BoardW, 6, 170f);
            ColorPages.Add((orders.gameObject, list.gameObject));
            BuildLog(page);
            BuildMatchAsk(page);
            Set(_console, "deadButtons", DeadButtons.ToArray());
            Set(_console, "orderMoveButtons", OrderMoveButtons.ToArray());
            Set(_console, "umpireButtons", UmpireButtons.ToArray());
            Set(_console, "plainColor", ButtonColor);
            Set(_console, "textColor", TextColor);
            return page.gameObject;
        }

        private static RectTransform Panel(Transform parent, string name, float x, float y, float w, float h)
        {
            var card = Card.At(parent, name, x, y, w);
            card.End(h);
            return card.Root;
        }

        // A square on its corner, coloured by its view.
        private static Image Diamond(Transform parent, string name, float x, float y, float side, int action, int index)
        {
            var button = ConsoleButton(parent, name, x, y, side, side, "", action, index, DeadButtons, out _);
            button.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var image = button.GetComponent<Image>();
            SetCornerRadius(image, 4f);
            return image;
        }

        // A team's name on the scoreboard: written by the umpire.
        private static TMP_InputField InputBox(Transform parent, string name, float x, float y, float w, float h, int team)
        {
            var input = TextField(parent, name, x, y, w, h, team == 0 ? "Away" : "Home", 16);
            var relay = AddUdon(input.gameObject, "UmpireConsoleButtonBehaviour", MatchFolder);
            Set(relay, "console", _console);
            Set(relay, "action", UmpireConsoleBehaviour.ActTeamName);
            Set(relay, "index", team);
            Set(relay, "input", input);
            UnityEventTools.AddStringPersistentListener(input.onEndEdit, relay.SendCustomEvent, "_Submit");
            return input;
        }

        private static void BuildScoreboard(RectTransform page)
        {
            var area = Panel(page, "Scoreboard", 0f, 0f, BoardW, BoardH);
            // Inning columns: nine shown (more in extra innings, up to 12) share the inning area;
            // the current inning's is wider and alone has the run buttons
            // (UmpireConsoleBehaviour.LayoutInnings moves them when the inning or the count changes).
            const float pad = 8f, teamW = 156f, runsW = 52f, statW = 86f, statButtonW = 40f, headerH = 32f, rowH = 76f;
            const float inningsW = BoardW - 2f * pad - teamW - runsW - 3f * statW;
            const float currentW = 120f, plusW = 44f, smallH = rowH / 2f - 3f, x0 = pad + teamW;
            const int innings = UmpireConsoleBehaviour.Innings;
            float cellW = UmpireConsoleBehaviour.NarrowColumnWidth(inningsW, currentW, UmpireConsoleBehaviour.BaseColumns);
            var headers = new TextMeshProUGUI[innings];
            var cellTexts = new TextMeshProUGUI[2 * innings];
            var cellImages = new Image[2 * innings];
            var columns = new RectTransform[innings];
            var cellRects = new RectTransform[2 * innings];
            var runButtons = new GameObject[innings];
            var stats = new TextMeshProUGUI[6];
            var runs = new TextMeshProUGUI[2];
            var inputs = new TMP_InputField[2];
            void Small(Transform parent, string name, float x, float y, float w, string text, int action, int index)
            {
                ConsoleButton(parent, name, x, y, w, smallH, text, action, index, DeadButtons, out _, TextSub);
            }
            for (int c = 0; c < innings; c++)
            {
                float w = c == 0 ? currentW : cellW;
                columns[c] = Area(area, "InningColumn" + (c + 1), UmpireConsoleBehaviour.ColumnLeft(x0, cellW, currentW, c, 0), pad, w, headerH + 2f * rowH);
                headers[c] = Text(columns[c], "Inning", 0f, 0f, w, headerH, (c + 1).ToString(), TextMin, SubText, TextAlignmentOptions.Center);
                FollowWidth(headers[c], 0f, 0f);
                for (int team = 0; team < 2; team++)
                {
                    int at = team * innings + c;
                    var cell = ConsoleButton(columns[c], "Cell" + team, 1f, headerH + team * rowH + 2f, w - 2f - (c == 0 ? plusW : 0f), rowH - 4f, "",
                        UmpireConsoleBehaviour.ActSelectCell, at, DeadButtons, out cellTexts[at], TextRow);
                    cellImages[at] = cell.GetComponent<Image>();
                    cellImages[at].color = CellColor;
                    cellRects[at] = (RectTransform)cell.transform;
                    cellTexts[at].fontSizeMin = TextRow * 0.5f;
                    FollowWidth(cellTexts[at], 1f, 1f);
                    FollowWidth(cell.targetGraphic, 0f, 0f);
                }
                var group = Area(columns[c], "RunButtons", w - plusW - 1f, headerH, plusW, 2f * rowH);
                group.anchorMin = group.anchorMax = new Vector2(1f, 1f);
                group.anchoredPosition = new Vector2(-plusW / 2f - 1f, -(headerH + rowH));
                runButtons[c] = group.gameObject;
                for (int team = 0; team < 2; team++)
                {
                    int at = team * innings + c;
                    Small(group, "Plus" + team, 0f, team * rowH + 2f, plusW, "+", UmpireConsoleBehaviour.ActRunsPlus, at);
                    Small(group, "Minus" + team, 0f, team * rowH + rowH / 2f + 1f, plusW, "−", UmpireConsoleBehaviour.ActRunsMinus, at);
                }
                group.gameObject.SetActive(c == 0);
                columns[c].gameObject.SetActive(c < UmpireConsoleBehaviour.BaseColumns);
            }
            const float rx = x0 + inningsW;
            Text(area, "R", rx, pad, runsW, headerH, "R", TextMin, SubText, TextAlignmentOptions.Center);
            string[] statNames = { "H", "E", "BB" };
            for (int s = 0; s < 3; s++)
                Text(area, statNames[s], rx + runsW + s * statW, pad, statW - statButtonW, headerH, statNames[s], TextMin, SubText, TextAlignmentOptions.Center);
            for (int team = 0; team < 2; team++)
            {
                float y = pad + headerH + team * rowH;
                inputs[team] = InputBox(area, "TeamName" + team, pad, y + 4f, teamW - 8f, rowH - 8f, team);
                runs[team] = Text(area, "Runs" + team, rx, y, runsW, rowH, "", 34f, AccentText, TextAlignmentOptions.Center);
                for (int s = 0; s < 3; s++)
                {
                    float sx = rx + runsW + s * statW, bx = sx + statW - statButtonW - 1f;
                    int at = team * 3 + s;
                    stats[at] = Text(area, "Stat" + at, sx, y, statW - statButtonW - 2f, rowH, "", TextRow, TextColor, TextAlignmentOptions.Center);
                    Small(area, "StatPlus" + at, bx, y + 2f, statButtonW, "+", UmpireConsoleBehaviour.ActStatPlus, at);
                    Small(area, "StatMinus" + at, bx, y + rowH / 2f + 1f, statButtonW, "−", UmpireConsoleBehaviour.ActStatMinus, at);
                }
            }
            // The bases (diamond: 2B top, 3B left, 1B right), the status line, the team colours and the end of the match.
            const float by = pad + headerH + 2f * rowH + 6f, lowH = BoardH - by - pad;
            var bases = new Image[3];
            Vector2[] at3 = { new Vector2(72f, 30f), new Vector2(42f, 2f), new Vector2(12f, 30f) };
            for (int b = 0; b < 3; b++) bases[b] = Diamond(area, "Base" + (b + 1), at3[b].x, by + at3[b].y, 30f, UmpireConsoleBehaviour.ActBaseIcon, b + 1);
            const float colorW = 92f, colorGap = 4f, matchW = 140f, colorsX = BoardW - matchW - 2f * pad - 3f * colorW - 2f * colorGap;
            string[] teams = { "Away", "Home" };
            for (int team = 0; team < 2; team++)
            {
                var button = ConsoleButton(area, "TeamColor" + team, colorsX + team * 2f * (colorW + colorGap), by, colorW, lowH, teams[team],
                    UmpireConsoleBehaviour.ActTeamColor, team, UmpireButtons, out var name, TextMin);
                Place(name.rectTransform, 4f, lowH - 38f, colorW - 8f, 34f, 1f);
                Swatches.Add(TwoColors(button.transform, "Colors", 10f, 8f, colorW - 20f, lowH - 48f, 8f, out var stripe));
                Stripes.Add(stripe);
                button.targetGraphic.transform.SetAsLastSibling();
            }
            var swap = ConsoleButton(area, "SwapColors", colorsX + colorW + colorGap, by, colorW, lowH, "@umpire.swapColors",
                UmpireConsoleBehaviour.ActSwapColors, 0, UmpireButtons, out var swapText, TextMin);
            swapText.enableWordWrapping = true;
            var status = Text(area, "Status", 130f, by, colorsX - 130f - pad, lowH, "", TextSub, TextColor);
            status.enableWordWrapping = true;
            var matchButton = ConsoleButton(area, "Match", BoardW - matchW - pad, by + 6f, matchW, 60f, "", UmpireConsoleBehaviour.ActAskMatch, 0, null, out var matchLabel, TextMin);
            matchLabel.fontSizeMin = 20f;
            Set(_console, "inningHeaders", headers);
            Set(_console, "cellTexts", cellTexts);
            Set(_console, "cellImages", cellImages);
            Set(_console, "inningColumns", columns);
            Set(_console, "inningCellRects", cellRects);
            Set(_console, "inningRunButtons", runButtons);
            Set(_console, "inningColumnsLeft", x0);
            Set(_console, "inningAreaWidth", inningsW);
            Set(_console, "currentInningColumnWidth", currentW);
            Set(_console, "inningRunButtonsWidth", plusW);
            Set(_console, "runsTotals", runs);
            Set(_console, "statTexts", stats);
            Set(_console, "teamNameInputs", inputs);
            Set(_console, "baseIcons", bases);
            Set(_console, "statusText", status);
            Set(_console, "matchButton", matchButton);
            Set(_console, "matchButtonLabel", matchLabel);
        }

        // The question before the match ends or a new one begins, over the whole page: the shade takes
        // the presses meant for what is under it.
        private static void BuildMatchAsk(RectTransform page)
        {
            const float w = 900f, h = 420f, pad = 40f, gap = 20f, buttonW = (w - 2f * pad - gap) / 2f;
            var shade = Box(page, "MatchAsk", -PadX, -PadY, ContentW, PageH, new Color(0.04f, 0.05f, 0.07f, 0.86f), 1f, true);
            var window = Panel(shade.transform, "Window", (ContentW - w) / 2f, (PageH - h) / 2f, w, h);
            Set(_console, "askWindow", shade.gameObject);
            Set(_console, "askTitle", Text(window, "Title", pad, 28f, w - 2f * pad, 60f, "", TextMain, TextColor, TextAlignmentOptions.Center));
            Set(_console, "askScore", Text(window, "Score", pad, 100f, w - 2f * pad, 56f, "", 36f, AccentText, TextAlignmentOptions.Center));
            var note = Paragraph(window, "Note", pad, 172f, w - 2f * pad, 100f, "", TextButton, SubText);
            note.alignment = TextAlignmentOptions.Top;
            Set(_console, "askNote", note);
            ConsoleButton(window, "Cancel", pad, h - pad - 88f, buttonW, 88f, "@umpire.cancel", UmpireConsoleBehaviour.ActCancelMatch, 0, null, out _, TextRow);
            ConsoleButton(window, "Confirm", pad + buttonW + gap, h - pad - 88f, buttonW, 88f, "", UmpireConsoleBehaviour.ActConfirmMatch, 0, null, out var confirm, TextRow, look: Look.Danger);
            Set(_console, "askConfirmLabel", confirm);
            shade.gameObject.SetActive(false);
        }

        private static readonly TextMeshProUGUI[] OrderNumbers = new TextMeshProUGUI[18];
        private static readonly Image[] OrderRows = new Image[18];
        private static readonly TextMeshProUGUI[] OrderNames = new TextMeshProUGUI[18];
        private static readonly Image[] RowBases = new Image[54];
        private static readonly TextMeshProUGUI[] HeaderTeams = new TextMeshProUGUI[2];
        private static readonly TextMeshProUGUI[] Pitchers = new TextMeshProUGUI[2];
        private static readonly TextMeshProUGUI[] PitchCounts = new TextMeshProUGUI[2];

        private static void BuildOrder(RectTransform parent, int team, float x)
        {
            var area = Panel(parent, team == 0 ? "AwayOrder" : "HomeOrder", x, 0f, OrderW, OrdersH);
            const float pad = 8f, headerH = 92f, inner = OrderW - 2f * pad, rowH = (OrdersH - headerH - 2f * pad) / 9f;
            HeaderTeams[team] = Text(area, "Team", pad + 4f, pad, inner - 8f, 34f, "", TextButton, AccentText);
            Pitchers[team] = Text(area, "Pitcher", pad + 4f, pad + 40f, 196f, 46f, "", TextSub, TextColor);
            PitchCounts[team] = Text(area, "PitchCount", pad + 204f, pad + 40f, 68f, 46f, "", TextRow, TextColor, TextAlignmentOptions.Center);
            ConsoleButton(area, "PitchPlus", pad + 276f, pad + 40f, 42f, 46f, "+", UmpireConsoleBehaviour.ActPitchPlus, team, DeadButtons, out _);
            ConsoleButton(area, "PitchMinus", pad + 320f, pad + 40f, 42f, 46f, "−", UmpireConsoleBehaviour.ActPitchMinus, team, DeadButtons, out _);
            for (int row = 0; row < 9; row++)
            {
                int slot = team * 9 + row;
                float y = pad + headerH + row * rowH, cy = y + rowH / 2f, arrowH = rowH / 2f - 5f;
                OrderRows[slot] = Box(area, "Row" + row, pad, y + 1f, inner, rowH - 2f, CellColor, 10f);
                ConsoleButton(area, "Number" + row, pad + 4f, y + 5f, 46f, rowH - 10f, (row + 1).ToString(),
                    UmpireConsoleBehaviour.ActOrderNumber, slot, DeadButtons, out OrderNumbers[slot], 30f);
                OrderNames[slot] = Text(area, "Name" + row, pad + 58f, y, 168f, rowH, "-", TextButton, TextColor);
                ConsoleButton(area, "Up" + row, pad + 230f, y + 4f, 36f, arrowH, ArrowUp, UmpireConsoleBehaviour.ActOrderUp, slot, OrderMoveButtons, out _, 18f);
                ConsoleButton(area, "Down" + row, pad + 230f, y + rowH / 2f + 1f, 36f, arrowH, ArrowDown, UmpireConsoleBehaviour.ActOrderDown, slot, OrderMoveButtons, out _, 18f);
                // A small diamond: 1B right, 2B top, 3B left.
                Vector2[] at3 = { new Vector2(338f, cy - 6f), new Vector2(313f, cy - 22f), new Vector2(288f, cy - 6f) };
                for (int b = 0; b < 3; b++)
                    RowBases[slot * 3 + b] = Diamond(area, "Base" + row + "_" + (b + 1), at3[b].x, at3[b].y, 20f, UmpireConsoleBehaviour.ActRowBase, slot * 3 + b);
            }
            if (team == 0) return;
            Set(_console, "headerTeamTexts", HeaderTeams);
            Set(_console, "pitcherTexts", Pitchers);
            Set(_console, "pitchCountTexts", PitchCounts);
            Set(_console, "orderNumberTexts", OrderNumbers);
            Set(_console, "orderRowImages", OrderRows);
            Set(_console, "orderNameTexts", OrderNames);
            Set(_console, "rowBaseImages", RowBases);
        }

        private static void BuildCentre(RectTransform parent, float x)
        {
            var area = Panel(parent, "Centre", x, 0f, CentreW, OrdersH);
            const float pad = 10f, inner = CentreW - 2f * pad, half = (inner - 8f) / 2f;
            Set(_console, "stateLamp", Box(area, "StateLamp", 74f, 19f, 22f, 22f, AccentText, 11f));
            Set(_console, "stateText", Text(area, "State", 112f, 8f, CentreW - 122f, 44f, "", TextRow, AccentText));
            Set(_console, "playButton", ConsoleButton(area, "Play", pad, 58f, half, 92f, "PLAY", UmpireConsoleBehaviour.ActPlay, 0, null, out _, 44f, null, Look.Main));
            var time = ConsoleButton(area, "Time", pad + half + 8f, 58f, half, 92f, "TIME", UmpireConsoleBehaviour.ActTime, 0, null, out var timeText, 44f, null, Look.Main);
            time.GetComponent<Image>().color = AccentText;
            timeText.color = OnTimeColor;
            Set(_console, "timeButton", time);
            ConsoleButton(area, "BallToPitcher", pad, 160f, inner, 56f, "@umpire.toPitcher", UmpireConsoleBehaviour.ActBallToPitcher, 0, DeadButtons, out _);
            var lamps = new Image[UmpireConsoleBehaviour.Lamps];
            string[] rows = { "B", "S", "O" };
            int[] counts = { 3, 2, 2 };
            int lamp = 0;
            for (int r = 0; r < 3; r++)
            {
                float y = 228f + r * 48f;
                Text(area, rows[r], pad, y, 44f, 44f, rows[r], TextRow, SubText, TextAlignmentOptions.Center);
                for (int i = 0; i < counts[r]; i++, lamp++)
                    lamps[lamp] = ConsoleButton(area, rows[r] + (i + 1), 62f + i * 58f, y + 2f, 46f, 40f, "", UmpireConsoleBehaviour.ActCountLamp, lamp, DeadButtons, out _).GetComponent<Image>();
            }
            Set(_console, "lampImages", lamps);
            Set(_console, "umpireNameText", Text(area, "Umpire", pad, 380f, inner, 36f, "", TextSub, TextColor, TextAlignmentOptions.Center));
            var authority = ConsoleButton(area, "Authority", pad, 420f, inner, 56f, "", UmpireConsoleBehaviour.ActAuthority, 0, null, out var authorityText);
            Set(_console, "authorityText", authorityText);
            Set(_console, "authorityImage", authority.GetComponent<Image>());
            Set(_console, "authorityButton", authority);
            string[] effects = { "cheer", "groan", "applause", "fireworks", "homeRun" };
            const float effectH = (OrdersH - 488f - pad - 16f) / 3f;
            for (int e = 0; e < effects.Length; e++)
                ConsoleButton(area, "Effect" + (e + 1), pad + e % 2 * (half + 8f), 488f + e / 2 * (effectH + 8f), half, effectH, "@umpire." + effects[e],
                    UmpireConsoleBehaviour.ActEffect, e + 1, UmpireButtons, out _, TextSub);
        }

        private static void BuildLog(RectTransform page)
        {
            // The rows are the log's capacity (PlayEventLogSyncBehaviour.SetCapacity).
            const int rows = 28;
            const float pad = 8f, headH = 36f, inner = LogW - 2f * pad, rowH = (InnerH - headH - 2f * pad) / rows;
            var area = Panel(page, "EventLog", LogX, 0f, LogW, InnerH);
            float[] widths = { 0.22f, 0.24f, 0.27f, 0.27f };
            string[] heads = { "@umpire.time", "@umpire.event", "@umpire.by", "@umpire.target" };
            string[] fields = { "logTimes", "logEvents", "logActors", "logTargets" };
            Box(area, "Line", pad, pad + headH - 2f, inner, 2f, LineColor, 1f);
            float x = pad + 4f;
            for (int k = 0; k < heads.Length; k++)
            {
                float w = inner * widths[k];
                // A Japanese line is 1.45 times its size high.
                Text(area, "Head" + k, x, pad, w - 8f, headH - 2f, heads[k], TextMin, SubText).fontSizeMin = 20f;
                var cells = new TextMeshProUGUI[rows];
                for (int r = 0; r < rows; r++)
                {
                    cells[r] = Text(area, "Log" + r + "_" + k, x, pad + headH + r * rowH, w - 8f, rowH, "", TextMin, k == 0 ? SubText : TextColor);
                    cells[r].fontSizeMin = 16f;
                }
                Set(_console, fields[k], cells);
                x += w;
            }
        }

        // ---- Match settings ----

        private static GameObject BuildMatchSettingsPage(RectTransform host, UdonBehaviour fieldMode, UdonBehaviour record, UdonBehaviour profile)
        {
            var page = Page(host, "MatchSettingsPage");
            const float rightW = 700f, leftW = InnerW - rightW - CardGap, gap = 16f;

            var card = Card.At(page, "Mode", 0f, 0f, leftW);
            var row = card.Row("Mode", 92f);
            const float modeW = 472f, half = (modeW - 12f) / 2f;
            RowName(row, "@matchSettings.mode", leftW - 2f * RowPad - modeW - 16f);
            var track = Box(row, "Choices", leftW - RowPad - modeW, 12f, modeW, 68f, TrackColor, 16f);
            var practice = SegmentButton(track.transform, "Practice", 4f, 4f, half, 60f, "@matchSettings.practice", fieldMode, "_SetPractice", out var practiceFill, out _);
            var match = SegmentButton(track.transform, "Match", 8f + half, 4f, half, 60f, "@matchSettings.match", fieldMode, "_SetMatch", out var matchFill, out _);
            Set(fieldMode, "practiceButton", practice);
            Set(fieldMode, "practiceImage", practiceFill);
            Set(fieldMode, "matchButton", match);
            Set(fieldMode, "matchImage", matchFill);
            Set(fieldMode, "normalColor", TrackColor);
            Set(fieldMode, "selectedColor", ChosenColor);
            float y = BuildTeams(page, card.End() - CardGap + gap, leftW, gap, profile);

            // The play record (docs/development/play-record.md).
            var collect = Card.At(page, "Record", 0f, y, leftW);
            Set(record, "collectButton", PressRow(collect, "Collect", "@matchSettings.collect", record, "_CollectPressed", out var reason, out _, 84f, false, null, AccentColor));
            Set(record, "reasonText", reason);
            y = collect.End() - 12f;
            const float toldW = leftW - 2f * RowPad;
            float toldH = (InnerH - y) / 2f;
            Set(record, "statusText", Paragraph(page, "RecordStatus", RowPad, y, toldW, toldH, "", TextMin, SubText));
            Set(record, "warningText", Paragraph(page, "RecordWarning", RowPad, y + toldH, toldW, toldH, "", TextMin, AccentText));

            var right = Area(page, "AiColumn", InnerW - rightW, 0f, rightW, InnerH);
            float below = BuildAiTable(right, fieldMode, rightW);
            // Everyone but the umpire can take over; the reason nothing can be changed stands beside it.
            var claim = Flat(right, "TakeOver", rightW - 440f, below, 440f, 72f, "", Look.Main, fieldMode, "_Claim", out var claimText, 30f);
            Set(fieldMode, "claimButton", claim);
            Set(fieldMode, "claimImage", claim.GetComponent<Image>());
            Set(fieldMode, "claimText", claimText);
            Set(fieldMode, "claimColor", AccentColor);
            Set(fieldMode, "claimAgainColor", AccentText);
            Set(fieldMode, "quietColor", SubText);
            Set(fieldMode, "teamColors", _teamColors);
            var why = Text(right, "Reason", RowPad, below, rightW - 440f - RowPad - 12f, 72f, "", TextButton, AccentText);
            why.enableWordWrapping = true;
            Set(fieldMode, "reasonText", why);

            var list = ColorList(page, InnerW - rightW, 0f, rightW, 3, 126f);
            ColorPages.Add((right.gameObject, list.gameObject));
            return page.gameObject;
        }

        // Both teams' logo, name and colour (TeamProfilePanelBehaviour, TeamColorPanelBehaviour).
        private static float BuildTeams(RectTransform page, float y, float w, float gap, UdonBehaviour profile)
        {
            const float pad = 20f, side = 208f, fieldH = 64f, labelW = 140f, left = 28f + side + 28f;
            string[] teams = { "Away", "Home" };
            var names = new TMP_InputField[2];
            var urls = new VRC.SDK3.Components.VRCUrlInputField[2];
            var logos = new RawImage[2];
            var logoTexts = new TextMeshProUGUI[2];
            var rows = new Button[2];
            var fills = new Image[2];
            var texts = new TextMeshProUGUI[2];
            for (int team = 0; team < 2; team++)
            {
                y = Heading(page, teams[team] + "Heading", 0f, y, w, teams[team]);
                var card = Card.At(page, teams[team], 0f, y, w);
                var row = card.Row("Team", side + 2f * pad);
                var frame = Box(row, "Logo", 28f, pad, side, side, LineColor, 16f);
                Box(frame.transform, "Inside", 2f, 2f, side - 4f, side - 4f, TrackColor, 14f);
                logoTexts[team] = Text(frame.transform, "Text", 12f, 12f, side - 24f, side - 24f, "", TextButton, OffText, TextAlignmentOptions.Center);
                logoTexts[team].enableWordWrapping = true;
                logos[team] = Area(frame.transform, "Picture", 8f, 8f, side - 16f, side - 16f).gameObject.AddComponent<RawImage>();
                logos[team].raycastTarget = false;
                logos[team].enabled = false;
                float x = left + labelW + 20f, fieldW = w - x - 28f;
                string[] labels = { "@matchSettings.name", "@matchSettings.logo", "@matchSettings.color" };
                for (int i = 0; i < labels.Length; i++)
                    Text(row, "Label" + i, left, pad + i * (fieldH + 8f), labelW, fieldH, labels[i], TextButton, SubText);
                names[team] = TextField(row, "TeamName", x, pad, fieldW, fieldH, teams[team], 16);
                UnityEventTools.AddStringPersistentListener(names[team].onEndEdit, profile.SendCustomEvent, "_NameEdited" + team);
                urls[team] = UrlField(row, "LogoUrl", x, pad + fieldH + 8f, fieldW, fieldH, "https://");
                UnityEventTools.AddStringPersistentListener(urls[team].onEndEdit, profile.SendCustomEvent, "_LogoEdited" + team);
                fills[team] = Box(row, "Color", x, pad + 2f * (fieldH + 8f), fieldW, fieldH, ButtonColor, 12f);
                Swatches.Add(TwoColors(fills[team].transform, "Colors", 12f, 10f, 76f, 44f, 10f, out var stripe));
                Stripes.Add(stripe);
                texts[team] = Text(fills[team].transform, "Label", 108f, 0f, fieldW - 170f, fieldH, "", TextButton, TextColor);
                IconImage(fills[team].transform, "Arrow", fieldW - 48f, 19f, 26f, ChevronIcon).color = SubText;
                rows[team] = fills[team].gameObject.AddComponent<Button>();
                Veil(rows[team], fieldW, fieldH, 12f, CardColor);
                Relay(rows[team], UmpireConsoleBehaviour.ActTeamColor, team);
                y = card.End() - CardGap + gap;
            }
            Set(profile, "nameInputs", names);
            Set(profile, "logoInputs", urls);
            Set(profile, "logoImages", logos);
            Set(profile, "logoTexts", logoTexts);
            Set(_teamColors, "rows", rows);
            Set(_teamColors, "rowFills", fills);
            Set(_teamColors, "rowTexts", texts);
            Set(_teamColors, "rowColor", ButtonColor);
            Set(_teamColors, "openColor", ChosenColor);
            return y;
        }

        // One cell per team and role: a press steps its duty (docs/development/ai-fielders.md#settings).
        private static float BuildAiTable(RectTransform page, UdonBehaviour fieldMode, float w)
        {
            const float headH = 60f, rowH = 82f, cellW = 210f, cellH = 64f;
            var card = Card.At(page, "AiFielders", 0f, 0f, w);
            var head = card.Row("Head", headH);
            Text(head, "Name", RowPad, 0f, 230f, headH, "@matchSettings.ai", TextButton, SubText);
            string[] teams = { "Away", "Home" };
            float cells = w - 20f - 2f * cellW - 12f;
            for (int team = 0; team < 2; team++)
                Text(head, teams[team], cells + team * (cellW + 12f), 0f, cellW, headH, teams[team], TextButton, SubText, TextAlignmentOptions.Center);
            const int count = FieldModeMenuBehaviour.AiRoles;
            var buttons = new Button[2 * count];
            var texts = new TextMeshProUGUI[2 * count];
            for (int r = 0; r < count; r++)
            {
                int role = RosterRules.RoleC + r;
                var row = card.Row(RoleNames[role], rowH, 0f);
                RowName(row, RoleNames[role], 160f);
                for (int team = 0; team < 2; team++)
                {
                    int i = team * count + r;
                    buttons[i] = ConsoleButton(row, teams[team], cells + team * (cellW + 12f), (rowH - cellH) / 2f, cellW, cellH, "",
                        UmpireConsoleBehaviour.ActAiField, team * RosterRules.RoleCount + role, null, out texts[i]);
                }
            }
            Set(fieldMode, "aiButtons", buttons);
            Set(fieldMode, "aiTexts", texts);
            return card.End();
        }

        // A page's list of the colour patterns (docs/development/team-colors.md): its title, the
        // patterns with the ones too close to the other team's locked, and what the lock means.
        private static RectTransform ColorList(RectTransform page, float x, float y, float w, int perRow, float ch)
        {
            const float headH = 56f, pad = 14f, gap = 8f, noteH = 40f;
            const int count = TeamColorRules.PatternCount;
            int rows = (count + perRow - 1) / perRow;
            float bodyH = 2f * pad + rows * ch + (rows - 1) * gap;
            var list = Area(page, "TeamColors", x, y, w, headH + 8f + bodyH + 8f + noteH);
            ColorTitles.Add(Text(list, "Title", RowPad, 0f, w - RowPad - 170f, headH, "", TextButton, SubText));
            ConsoleButton(list, "Close", w - 150f, 0f, 150f, headH, "@menu.close", UmpireConsoleBehaviour.ActTeamColor, -1, null, out _);
            var body = Panel(list, "Patterns", 0f, headH + 8f, w, bodyH);
            float cw = (w - 2f * pad - (perRow - 1) * gap) / perRow, chipW = Mathf.Min(150f, cw - 24f), chipH = ch - 70f;
            for (int i = 0; i < count; i++)
            {
                var cell = Area(body, "Pattern" + i, pad + i % perRow * (cw + gap), pad + i / perRow * (ch + gap), cw, ch);
                var mark = Box(cell, "Mark", 0f, 0f, cw, ch, AccentColor, 16f);
                Box(mark.transform, "Inside", 3f, 3f, cw - 6f, ch - 6f, ChosenColor, 13f);
                mark.gameObject.SetActive(false);
                float cx = (cw - chipW) / 2f;
                var fill = TwoColors(cell, "Colors", cx, 14f, chipW, chipH, 10f, out var stripe);
                fill.color = TeamColorBuilder.ColorOf(i, TeamColorRules.RoleSurface);
                stripe.color = TeamColorBuilder.ColorOf(i, TeamColorRules.RoleAccent);
                Text(cell, "Name", 6f, ch - 48f, cw - 12f, 40f, "@color." + i, 25f, TextColor, TextAlignmentOptions.Center);
                var button = cell.gameObject.AddComponent<Button>();
                Veil(button, cw, ch, 16f, CardColor);
                Relay(button, UmpireConsoleBehaviour.ActPickColor, i);
                var lockIcon = IconImage(cell, "Lock", (cw - 34f) / 2f, 14f + (chipH - 34f) / 2f, 34f, LockIcon);
                lockIcon.gameObject.SetActive(false);
                ColorChoices.Add(button);
                ColorMarks.Add(mark.gameObject);
                ColorLocks.Add(lockIcon.gameObject);
                ColorFills.Add(fill);
                ColorStripes.Add(stripe);
            }
            float noteY = headH + 8f + bodyH + 8f;
            IconImage(list, "LockNote", RowPad, noteY + 6f, 28f, LockIcon).color = SubText;
            Text(list, "Note", RowPad + 42f, noteY, w - 2f * RowPad - 42f, noteH, "@matchSettings.similar", TextSub, SubText);
            list.gameObject.SetActive(false);
            return list;
        }

        // A team's colour with its second colour at the right.
        private static Image TwoColors(Transform parent, string name, float x, float y, float w, float h, float radius, out Image stripe)
        {
            var body = Box(parent, name, x, y, w, h, Color.white, radius);
            float third = Mathf.Round(w / 3f);
            stripe = Box(body.transform, "Second", w - third, 0f, third, h, Color.white, radius);
            return body;
        }

        // The swatches of every page built (after them all).
        private static void FinishTeamColors()
        {
            Swatches.AddRange(RosterChips); // last: they have no stripe
            for (int i = 0; i < Swatches.Count; i++)
            {
                int pattern = i % 2 == RosterRules.TeamHome ? TeamColorRules.DefaultHome : TeamColorRules.DefaultAway;
                Swatches[i].color = TeamColorBuilder.ColorOf(pattern, TeamColorRules.RoleSurface);
                if (i < Stripes.Count) Stripes[i].color = TeamColorBuilder.ColorOf(pattern, TeamColorRules.RoleAccent);
            }
            Set(_teamColors, "swatches", Swatches.ToArray());
            Set(_teamColors, "stripes", Stripes.ToArray());
            Set(_teamColors, "behind", ColorPages.ConvertAll(p => p.behind).ToArray());
            Set(_teamColors, "lists", ColorPages.ConvertAll(p => p.list).ToArray());
            Set(_teamColors, "titles", ColorTitles.ToArray());
            Set(_teamColors, "choices", ColorChoices.ToArray());
            Set(_teamColors, "marks", ColorMarks.ToArray());
            Set(_teamColors, "locks", ColorLocks.ToArray());
            Set(_teamColors, "fills", ColorFills.ToArray());
            Set(_teamColors, "fillStripes", ColorStripes.ToArray());
        }

        // ---- Perk rules (docs/development/perk-build.md 6.2) ----

        private static GameObject BuildPerkRulesPage(RectTransform host, UdonBehaviour view)
        {
            var page = Page(host, "PerkRulesPage");
            const float topH = 72f, bodyY = topH + 24f, resetW = 420f, modeW = 560f;
            Set(view, "modeToggles", Segments(page, "Mode", 0f, 0f, modeW, topH, new[] { "@rules.ban", "@rules.grant" }, view, new[] { "_OnModeToggle" }, 0));
            Set(view, "statusText", Text(page, "Status", modeW + 24f, 0f, InnerW - modeW - resetW - 48f, topH, "", TextButton, AccentText, TextAlignmentOptions.MidlineRight));
            Set(view, "resetButton", SegmentButton(page, "Reset", InnerW - resetW, 0f, resetW, topH, "", view, "_Reset", out var resetFill, out var resetText));
            Set(view, "resetFill", resetFill);
            Set(view, "resetText", resetText);
            Set(view, "sectionToggles", Segments(page, "Categories", 0f, bodyY, InnerW, topH,
                new[] { "@perks.batting", "@perks.pitching", "@perks.running", "@perks.fielding", "@perks.visual" }, view, new[] { "_OnSectionToggle" }, 0));
            var firsts = CardPerks(out var table, out var categories, out int cards);
            var toggles = new Toggle[cards * PerkCards.SlotCount];
            var labels = new TextMeshProUGUI[toggles.Length];
            var fills = new Image[toggles.Length];
            var sections = new GameObject[PerkCatalog.CategoryCount];
            for (int k = 0; k < sections.Length; k++)
            {
                var card = Card.At(page, PerkCatalog.CategoryName(k).Replace(" ", ""), 0f, bodyY + topH + 16f, InnerW);
                for (int c = 0; c < cards; c++)
                    if (categories[c] == k) PerkRow(card, c, firsts[c], table, 108f, 160f, null, view, toggles, labels, fills);
                card.End();
                sections[k] = card.Root.gameObject;
                sections[k].SetActive(k == 0);
            }
            Set(view, "sections", sections);
            Set(view, "stageToggles", toggles);
            Set(view, "stageLabels", labels);
            Set(view, "stageFills", fills);
            Set(view, "plainColor", ButtonColor);
            Set(view, "againColor", AccentText);
            Set(view, "textColor", TextColor);
            return page.gameObject;
        }

        // ---- The overlay of a page of the other field mode ----

        // Takes every press: why the page cannot be used, the switch to its mode, taking over as
        // umpire, and why the switch is not possible.
        private static GameObject Overlay(RectTransform page, UdonBehaviour fieldMode, string message, string switchText,
            out Button switchButton, out Button claimButton, out Image claimImage, out TextMeshProUGUI claimText, out TextMeshProUGUI reason)
        {
            var root = Box(page, "FieldModeOverlay", -PadX, 0f, ContentW, InnerH + PadY, Ground, 1f, true).rectTransform;
            root.SetAsLastSibling();
            const float bw = 460f, bh = 96f;
            float cy = InnerH / 2f - 60f;
            Text(root, "Message", 0f, cy - 130f, ContentW, 70f, message, 44f, TextColor, TextAlignmentOptions.Center);
            // Side by side, or the one that is there in the middle.
            var buttons = InLine(root, "Buttons", 0f, cy, ContentW, bh, 24f, TextAnchor.MiddleCenter);
            switchButton = Flat(buttons, "Switch", 0f, 0f, bw, bh, switchText, Look.Plain, fieldMode, "_SwitchMode", out _, 30f);
            claimButton = Flat(buttons, "TakeOver", 0f, 0f, bw, bh, "", Look.Main, fieldMode, "_Claim", out claimText, 30f);
            claimImage = claimButton.GetComponent<Image>();
            Wide(switchButton, bw);
            Wide(claimButton, bw);
            reason = Text(root, "Reason", 0f, cy + bh + 20f, ContentW, 50f, "", TextButton, AccentText, TextAlignmentOptions.Center);
            root.gameObject.SetActive(false);
            return root.gameObject;
        }
    }
}
