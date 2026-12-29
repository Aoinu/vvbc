using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Editor
{
    // The Umpire category: Umpire, Match settings, Perk rules (docs/development/menu.md,
    // umpire-console.md), and the overlay of a page that belongs to the other field mode.
    internal static partial class UnifiedMenuBuilder
    {
        private const string ReturnIcon = Icons + "Return.svg", ExpandIcon = Icons + "Down.svg";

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
        private static readonly List<Image> Stripes = new List<Image>();

        // ---- Umpire (docs/development/umpire-console.md) ----

        private const float BoardH = 172f, BoardW = 1204f, NoteH = 56f, RowBarH = 96f, PartGap = 12f;
        private const float OrdersY = BoardH + NoteH + 2f * PartGap, OrdersH = InnerH - OrdersY - RowBarH - PartGap;
        private const float OrderW = 392f, CentreW = 420f, ColGap = 16f;

        private static GameObject BuildUmpirePage(RectTransform host)
        {
            var page = Page(host, "UmpirePage");
            DeadButtons.Clear();
            UmpireButtons.Clear();
            BuildScoreboard(page);
            BuildPick(page);
            BuildNotes(page);
            BuildOrders(page);
            BuildCentre(page, OrderW + ColGap);
            BuildLog(page, 2f * (OrderW + ColGap) + CentreW + ColGap);
            BuildRowActions(page);
            Set(_console, "deadButtons", DeadButtons.ToArray());
            Set(_console, "umpireButtons", UmpireButtons.ToArray());
            Set(_console, "plainColor", ButtonColor);
            Set(_console, "pickedColor", ChosenColor);
            Set(_console, "cellColor", Ground);
            Set(_console, "playColor", AccentColor);
            Set(_console, "timeColor", AccentText);
            Set(_console, "runnerColor", AccentColor);
            Set(_console, "noteColor", AccentText);
            Set(_console, "textColor", TextColor);
            Set(_console, "subColor", SubText);
            Set(_console, "onAccentColor", OnAccentColor);
            return page.gameObject;
        }

        private static RectTransform Panel(Transform parent, string name, float x, float y, float w, float h)
        {
            var card = Card.At(parent, name, x, y, w);
            card.End(h);
            return card.Root;
        }

        private static void BuildScoreboard(RectTransform page)
        {
            var area = Panel(page, "Scoreboard", 0f, 0f, BoardW, BoardH);
            const float top = 10f, headH = 34f, rowH = 58f, cellH = 52f, teamX = 14f, teamW = 186f, statW = 84f;
            const float inningsX = teamX + teamW + 6f, inningsW = 612f, totalX = inningsX + inningsW + 12f;
            const int shown = UmpireConsoleBehaviour.BaseColumns, innings = UmpireConsoleBehaviour.Innings;
            var headers = new TextMeshProUGUI[innings];
            var columns = new RectTransform[innings];
            var cellTexts = new TextMeshProUGUI[2 * innings];
            var cellImages = new Image[2 * innings];
            float w = inningsW / shown;
            for (int c = 0; c < innings; c++)
            {
                var column = columns[c] = Area(area, "Inning" + (c + 1), inningsX + c * w, top, w, headH + 2f * rowH);
                headers[c] = Text(column, "Number", 0f, 0f, w, headH, (c + 1).ToString(), TextSub, SubText, TextAlignmentOptions.Center);
                FollowWidth(headers[c], 0f, 0f);
                for (int team = 0; team < 2; team++)
                {
                    int at = team * innings + c;
                    var cell = ConsoleButton(column, "Cell" + team, 3f, headH + team * rowH, w - 6f, cellH, "", UmpireConsoleBehaviour.ActPick, at,
                        DeadButtons, out cellTexts[at], TextRow);
                    cellImages[at] = cell.GetComponent<Image>();
                    FollowWidth(cell, 3f, 3f);
                    FollowWidth(cellTexts[at], 0f, 0f);
                    FollowWidth(cell.targetGraphic, 0f, 0f);
                }
                column.gameObject.SetActive(c < shown);
            }
            string[] totals = { "R", "H", "E", "BB" };
            for (int s = 0; s < totals.Length; s++)
                Text(area, totals[s], totalX + s * statW, top, statW - 6f, headH, totals[s], TextButton, s == 0 ? TextColor : SubText, TextAlignmentOptions.Center);
            var runs = new TextMeshProUGUI[2];
            var statTexts = new TextMeshProUGUI[6];
            var statImages = new Image[6];
            var inputs = new TMP_InputField[2];
            for (int team = 0; team < 2; team++)
            {
                float y = top + headH + team * rowH;
                Swatches.Add(Box(area, "TeamColor" + team, teamX + 6f, y + 13f, 26f, 26f, Color.white, 6f));
                inputs[team] = InputBox(area, "TeamName" + team, teamX + 42f, y, teamW - 42f, cellH, team);
                runs[team] = Text(area, "Runs" + team, totalX, y, statW - 6f, cellH, "", 38f, TextColor, TextAlignmentOptions.Center);
                for (int s = 0; s < 3; s++)
                {
                    int at = team * 3 + s;
                    statImages[at] = ConsoleButton(area, "Stat" + at, totalX + (s + 1) * statW, y, statW - 6f, cellH, "", UmpireConsoleBehaviour.ActPick,
                        UmpireConsoleBehaviour.PickStats + at, DeadButtons, out statTexts[at], TextRow).GetComponent<Image>();
                }
            }
            Set(_console, "inningHeaders", headers);
            Set(_console, "inningColumns", columns);
            Set(_console, "inningColumnsLeft", inningsX);
            Set(_console, "inningAreaWidth", inningsW);
            Set(_console, "cellTexts", cellTexts);
            Set(_console, "cellImages", cellImages);
            Set(_console, "runsTotals", runs);
            Set(_console, "statTexts", statTexts);
            Set(_console, "statImages", statImages);
            Set(_console, "teamNameInputs", inputs);
        }

        // The number picked on the board, and what corrects it.
        private static void BuildPick(RectTransform page)
        {
            const float x = BoardW + ColGap, w = InnerW - x, pad = 22f, bw = 126f, bh = 76f, by = BoardH - pad - bh;
            var area = Panel(page, "Correct", x, 0f, w, BoardH);
            Set(_console, "pickNameText", Text(area, "Name", pad, 10f, w - 2f * pad - 212f, 56f, "", 30f, TextColor));
            var half = ConsoleButton(area, "GoToHalf", w - pad - 204f, 12f, 204f, 52f, "@umpire.thisInning", UmpireConsoleBehaviour.ActPickHalf, 0, DeadButtons, out _, TextSub);
            half.gameObject.SetActive(false);
            Set(_console, "pickHalfButton", half.gameObject);
            ConsoleButton(area, "Minus", pad, by, bw, bh, "−", UmpireConsoleBehaviour.ActPickMinus, 0, DeadButtons, out _, TextMain);
            Set(_console, "pickValueText", Text(area, "Value", pad + bw, by, w - 2f * (pad + bw), bh, "", 46f, TextColor, TextAlignmentOptions.Center));
            ConsoleButton(area, "Plus", w - pad - bw, by, bw, bh, "+", UmpireConsoleBehaviour.ActPickPlus, 0, DeadButtons, out _, TextMain);
        }

        // What the umpire has to know, who that is, and the reset or taking over (one shows).
        private static void BuildNotes(RectTransform page)
        {
            const float y = BoardH + PartGap, bw = 420f, nameW = 360f;
            Set(_console, "statusText", Text(page, "Status", 16f, y, InnerW - 16f - bw - nameW - 40f, NoteH, "", TextButton, AccentText));
            Set(_console, "umpireNameText", Text(page, "UmpireName", InnerW - bw - 20f - nameW, y, nameW, NoteH, "", TextButton, SubText, TextAlignmentOptions.MidlineRight));
            var reset = ConsoleButton(page, "Reset", InnerW - bw, y, bw, NoteH, "", UmpireConsoleBehaviour.ActResetMatch, 0, null, out var resetText);
            var claim = ConsoleButton(page, "TakeOver", InnerW - bw, y, bw, NoteH, "", UmpireConsoleBehaviour.ActAuthority, 0, null, out var claimText);
            reset.gameObject.SetActive(false);
            Set(_console, "resetButton", reset);
            Set(_console, "resetImage", reset.GetComponent<Image>());
            Set(_console, "resetLabel", resetText);
            Set(_console, "authorityButton", claim);
            Set(_console, "authorityImage", claim.GetComponent<Image>());
            Set(_console, "authorityText", claimText);
        }

        private static void BuildOrders(RectTransform page)
        {
            const int rows = UmpireConsoleBehaviour.Rows;
            const float headH = 50f, tagW = 84f, tagH = 36f, roleW = 48f;
            float pitch = (OrdersH - headH - 4f) / rows, rowH = pitch - 4f;
            var teams = new TextMeshProUGUI[2];
            var counts = new TextMeshProUGUI[2];
            var countImages = new Image[2];
            var images = new Image[2 * rows];
            var names = new TextMeshProUGUI[2 * rows];
            var roles = new TextMeshProUGUI[2 * rows];
            var tagImages = new Image[2 * rows];
            var tagTexts = new TextMeshProUGUI[2 * rows];
            for (int team = 0; team < 2; team++)
            {
                var area = Area(page, team == 0 ? "AwayOrder" : "HomeOrder", team * (OrderW + CentreW + 2f * ColGap), OrdersY, OrderW, OrdersH);
                Swatches.Add(Box(area, "TeamColor", 4f, 12f, 26f, 26f, Color.white, 6f));
                teams[team] = Text(area, "Team", 42f, 0f, 156f, headH, "", TextButton, TextColor);
                countImages[team] = ConsoleButton(area, "PitchCount", OrderW - 186f, 0f, 186f, headH, "", UmpireConsoleBehaviour.ActPick,
                    UmpireConsoleBehaviour.PickPitches + team, DeadButtons, out counts[team], TextSub).GetComponent<Image>();
                for (int r = 0; r < rows; r++)
                {
                    int slot = team * rows + r;
                    var row = ConsoleButton(area, "Row" + (r + 1), 0f, headH + 6f + r * pitch, OrderW, rowH, "", UmpireConsoleBehaviour.ActPickRow, slot, UmpireButtons, out names[slot]);
                    images[slot] = row.GetComponent<Image>();
                    Place(names[slot].rectTransform, 50f, 0f, OrderW - 50f - tagW - roleW - 32f, rowH, 1f);
                    names[slot].alignment = TextAlignmentOptions.MidlineLeft;
                    Text(row.transform, "Number", 12f, 0f, 34f, rowH, (r + 1).ToString(), TextButton, AccentText);
                    tagImages[slot] = Box(row.transform, "Tag", OrderW - tagW - roleW - 20f, (rowH - tagH) / 2f, tagW, tagH, Color.clear, 8f);
                    tagTexts[slot] = Text(tagImages[slot].transform, "Label", 4f, 0f, tagW - 8f, tagH, "", TextMin, OnAccentColor, TextAlignmentOptions.Center);
                    roles[slot] = Text(row.transform, "Position", OrderW - roleW - 12f, 0f, roleW, rowH, "", TextSub, SubText, TextAlignmentOptions.MidlineRight);
                    row.targetGraphic.transform.SetAsLastSibling();
                }
            }
            Set(_console, "headerTeamTexts", teams);
            Set(_console, "pitchCountTexts", counts);
            Set(_console, "pitchCountImages", countImages);
            Set(_console, "orderRowImages", images);
            Set(_console, "orderNameTexts", names);
            Set(_console, "orderRoleTexts", roles);
            Set(_console, "orderTagImages", tagImages);
            Set(_console, "orderTagTexts", tagTexts);
        }

        private static void BuildCentre(RectTransform page, float x)
        {
            var area = Area(page, "Centre", x, OrdersY, CentreW, OrdersH);
            var play = ConsoleButton(area, "PlayTime", 0f, 0f, CentreW, 124f, "", UmpireConsoleBehaviour.ActPlayTime, 0, null, out var playText, 58f, null, Look.Main);
            Set(_console, "playTimeButton", play);
            Set(_console, "playTimeText", playText);
            Set(_console, "playTimeImage", play.GetComponent<Image>());
            ConsoleButton(area, "BallToPitcher", 0f, 136f, CentreW, 76f, "@umpire.toPitcher", UmpireConsoleBehaviour.ActBallToPitcher, 0, DeadButtons, out _, 30f, ReturnIcon);

            var lamps = new Image[UmpireConsoleBehaviour.Lamps];
            string[] counts = { "B", "S", "O" };
            int[] sizes = { 3, 2, 2 };
            var at = new[] { new Vector2(0f, 224f), new Vector2(0f, 288f), new Vector2(220f, 288f) };
            const float lampW = 74f, lampH = 56f, dot = 34f;
            int lamp = 0;
            for (int k = 0; k < counts.Length; k++)
            {
                Text(area, counts[k], at[k].x, at[k].y, 36f, lampH, counts[k], 34f, TextColor);
                for (int i = 0; i < sizes[k]; i++, lamp++)
                {
                    var button = ConsoleButton(area, counts[k] + (i + 1), at[k].x + 40f + i * (lampW + 8f), at[k].y, lampW, lampH, "",
                        UmpireConsoleBehaviour.ActCountLamp, lamp, DeadButtons, out _);
                    lamps[lamp] = Box(button.transform, "Lamp", (lampW - dot) / 2f, (lampH - dot) / 2f, dot, dot, LineColor, dot / 2f);
                    button.targetGraphic.transform.SetAsLastSibling();
                }
            }
            Set(_console, "lampImages", lamps);

            var bases = new Image[3];
            const float baseW = (CentreW - 16f) / 3f;
            for (int b = 0; b < 3; b++)
            {
                var button = ConsoleButton(area, "Base" + (b + 1), b * (baseW + 8f), 352f, baseW, lampH, "@umpire.base" + (b + 1),
                    UmpireConsoleBehaviour.ActBaseIcon, b + 1, DeadButtons, out var label);
                Place(label.rectTransform, 50f, 0f, baseW - 56f, lampH, 1f);
                bases[b] = Box(button.transform, "Bag", 20f, 17f, 22f, 22f, LineColor, 3f);
                bases[b].transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                button.targetGraphic.transform.SetAsLastSibling();
            }
            Set(_console, "baseIcons", bases);

            float y = OrdersH - 152f;
            Text(area, "Effects", 4f, y, CentreW - 8f, 32f, "@umpire.effects", TextSub, SubText);
            string[] effects = { "cheer", "groan", "applause", "fireworks", "homeRun" };
            float third = (CentreW - 16f) / 3f, half = (CentreW - 8f) / 2f;
            for (int e = 0; e < effects.Length; e++)
            {
                bool first = e < 3;
                ConsoleButton(area, "Effect" + (e + 1), first ? e * (third + 8f) : (e - 3) * (half + 8f), y + (first ? 38f : 98f), first ? third : half, 52f,
                    "@umpire." + effects[e], UmpireConsoleBehaviour.ActEffect, e + 1, UmpireButtons, out _, TextSub);
            }
        }

        private static void BuildLog(RectTransform page, float x)
        {
            const int rows = 28; // UmpireConsoleBehaviour.logCapacity
            const float headH = 50f, rowH = 42f, timeW = 82f, eventW = 118f;
            float w = InnerW - x;
            var area = Panel(page, "EventLog", x, OrdersY, w, OrdersH);
            Text(area, "Heading", 20f, 4f, w - 40f, headH, "@umpire.log", TextButton, SubText);
            var content = ScrollArea(area, "Rows", 16f, headH + 6f, w - 24f, OrdersH - headH - 18f, rows * rowH, out _);
            float rowW = w - 24f - ScrollbarGap - ScrollbarW;
            var times = new TextMeshProUGUI[rows];
            var events = new TextMeshProUGUI[rows];
            var actors = new TextMeshProUGUI[rows];
            for (int r = 0; r < rows; r++)
            {
                times[r] = Text(content, "Time" + r, 0f, r * rowH, timeW - 6f, rowH, "", TextMin, SubText);
                events[r] = Text(content, "Event" + r, timeW, r * rowH, eventW - 6f, rowH, "", TextMin, TextColor);
                actors[r] = Text(content, "Who" + r, timeW + eventW, r * rowH, rowW - timeW - eventW, rowH, "", TextMin, TextColor);
            }
            Set(_console, "logTimes", times);
            Set(_console, "logEvents", events);
            Set(_console, "logActors", actors);
        }

        // What can be done with the batting row picked.
        private static void BuildRowActions(RectTransform page)
        {
            var area = Panel(page, "RowActions", 0f, InnerH - RowBarH, InnerW, RowBarH);
            const float nameW = 300f, left = 24f + nameW + 12f, gap = 10f, h = RowBarH - 20f;
            Set(_console, "rowNameText", Text(area, "Name", 24f, 0f, nameW, RowBarH, "", 30f, TextColor));
            string[] texts = { "@umpire.batter", "@umpire.base1", "@umpire.base2", "@umpire.base3", "@umpire.offBase", "@umpire.up", "@umpire.down" };
            float w = (InnerW - left - 16f - gap * (texts.Length - 1)) / texts.Length;
            var buttons = new Button[texts.Length];
            for (int i = 0; i < texts.Length; i++)
                buttons[i] = ConsoleButton(area, "Do" + i, left + i * (w + gap), 10f, w, h, texts[i], UmpireConsoleBehaviour.ActRow, i, null, out _);
            Set(_console, "rowButtons", buttons);
        }

        // ---- Match settings ----

        private static GameObject BuildMatchSettingsPage(RectTransform host, UdonBehaviour fieldMode, UdonBehaviour record)
        {
            var page = Page(host, "MatchSettingsPage");
            const float rightW = 700f, leftW = InnerW - rightW - CardGap, rowH = 84f;

            var card = Card.At(page, "Mode", 0f, 0f, leftW);
            var row = card.Row("Mode", 100f);
            const float modeW = 480f, half = (modeW - 12f) / 2f;
            RowName(row, "@matchSettings.mode", leftW - 2f * RowPad - modeW - 16f);
            var track = Box(row, "Choices", leftW - RowPad - modeW, 16f, modeW, 68f, TrackColor, 16f);
            var practice = SegmentButton(track.transform, "Practice", 4f, 4f, half, 60f, "@matchSettings.practice", fieldMode, "_SetPractice", out var practiceFill, out _);
            var match = SegmentButton(track.transform, "Match", 8f + half, 4f, half, 60f, "@matchSettings.match", fieldMode, "_SetMatch", out var matchFill, out _);
            Set(fieldMode, "practiceButton", practice);
            Set(fieldMode, "practiceImage", practiceFill);
            Set(fieldMode, "matchButton", match);
            Set(fieldMode, "matchImage", matchFill);
            Set(fieldMode, "normalColor", TrackColor);
            Set(fieldMode, "selectedColor", ChosenColor);
            float y = Heading(page, "ColorsHeading", 0f, card.End(), leftW, "@matchSettings.colors");
            y = BuildTeamColors(page, y, leftW, rowH, out var colors, out var swapRow);

            // The play record (docs/development/play-record.md).
            var collect = Card.At(page, "Record", 0f, y, leftW);
            Set(record, "collectButton", PressRow(collect, "Collect", "@matchSettings.collect", record, "_CollectPressed", out var reason, out _, rowH, false, null, AccentColor));
            Set(record, "reasonText", reason);
            y = collect.End() - 12f;
            var told = Area(page, "RecordTold", RowPad, y, leftW - 2f * RowPad, 150f);
            Set(record, "statusText", Paragraph(told, "Status", 0f, 0f, leftW - 2f * RowPad, 74f, "", TextMin, SubText));
            Set(record, "warningText", Paragraph(told, "Warning", 0f, 76f, leftW - 2f * RowPad, 74f, "", TextMin, AccentText));
            Set(_teamColors, "below", new[] { swapRow, collect.Root, told });
            Set(_teamColors, "frames", new[] { colors.Root, colors.Frame, colors.Fill });

            // Everyone but the umpire can take over; the reason nothing can be changed stands beside it.
            var claim = Flat(page, "TakeOver", 0f, BarY + 8f, 460f, BarH - 16f, "", Look.Main, fieldMode, "_Claim", out var claimText, 30f);
            Set(fieldMode, "claimButton", claim);
            Set(fieldMode, "claimImage", claim.GetComponent<Image>());
            Set(fieldMode, "claimText", claimText);
            Set(fieldMode, "claimColor", AccentColor);
            Set(fieldMode, "claimAgainColor", AccentText);
            Set(fieldMode, "textColor", TextColor);
            Set(fieldMode, "quietColor", SubText);
            Set(fieldMode, "teamColors", _teamColors);
            Set(fieldMode, "reasonText", Text(page, "Reason", InnerW - rightW, InnerH - 90f, rightW, 74f, "", TextButton, AccentText, TextAlignmentOptions.Center));

            BuildAiTable(page, fieldMode, InnerW - rightW, rightW);
            return page.gameObject;
        }

        // One cell per team and role: a press steps its duty (docs/development/ai-fielders.md#settings).
        private static void BuildAiTable(RectTransform page, UdonBehaviour fieldMode, float x, float w)
        {
            const float headH = 60f, rowH = 84f, cellW = 210f, cellH = 64f;
            var card = Card.At(page, "AiFielders", x, 0f, w);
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
            card.End();
            Set(fieldMode, "aiButtons", buttons);
            Set(fieldMode, "aiTexts", texts);
        }

        // Both teams' rows, the patterns one of them opens, and the swap (docs/development/team-colors.md).
        private static float BuildTeamColors(RectTransform page, float y, float w, float rowH, out Card card, out RectTransform swapRow)
        {
            card = Card.At(page, "TeamColors", 0f, y, w);
            var rows = new Button[2];
            var texts = new TextMeshProUGUI[2];
            var arrows = new RectTransform[2];
            string[] teams = { "Away", "Home" };
            for (int team = 0; team < 2; team++)
            {
                var row = card.Row(teams[team], rowH);
                RowName(row, teams[team], 260f);
                float x = w - RowPad - 26f;
                var arrow = IconImage(row, "Arrow", x, (rowH - 26f) / 2f, 26f, ExpandIcon);
                arrow.color = SubText;
                arrows[team] = arrow.rectTransform;
                x -= 20f + 76f;
                // The first two swatches: the rows of the panel (TeamColorPanelBehaviour).
                Swatches.Insert(team, TwoColors(row, "Colors", x, (rowH - 44f) / 2f, 76f, 44f, 10f, out var stripe));
                Stripes.Insert(team, stripe);
                texts[team] = RowValue(row, w, 320f, w - x + 20f);
                rows[team] = row.gameObject.AddComponent<Button>();
                Veil(rows[team], w, rowH, CardRadius, CardColor);
                Relay(rows[team], UmpireConsoleBehaviour.ActTeamColor, team);
            }

            const int count = TeamColorRules.PatternCount, perRow = 6;
            const float pad = 28f, gap = 10f, ch = 72f, ring = 6f;
            float listH = 16f + count / perRow * (ch + gap) + 6f;
            var list = Area(card.Root, "Patterns", 0f, card.H, w, listH);
            float cw = (w - 2f * pad - (perRow - 1) * gap) / perRow;
            var choices = new Button[count];
            var marks = new GameObject[count];
            var fills = new Image[count];
            var stripes = new Image[count];
            for (int i = 0; i < count; i++)
            {
                var cell = Area(list, "Pattern" + i, pad + i % perRow * (cw + gap), 16f + i / perRow * (ch + gap), cw, ch);
                marks[i] = Box(cell, "Mark", 0f, 0f, cw, ch, AccentColor, 16f).gameObject;
                Box(marks[i].transform, "Inside", 3f, 3f, cw - 6f, ch - 6f, CardColor, 13f);
                marks[i].SetActive(false);
                fills[i] = TwoColors(cell, "Colors", ring, ring, cw - 2f * ring, ch - 2f * ring, 10f, out stripes[i]);
                fills[i].color = TeamColorBuilder.ColorOf(i, TeamColorRules.RoleSurface);
                stripes[i].color = TeamColorBuilder.ColorOf(i, TeamColorRules.RoleAccent);
                choices[i] = cell.gameObject.AddComponent<Button>();
                Veil(choices[i], cw, ch, 16f, CardColor);
                Relay(choices[i], UmpireConsoleBehaviour.ActPickColor, i);
            }
            list.gameObject.SetActive(false);

            var swap = PressRow(card, "Swap", "@matchSettings.swap", null, null, out _, out _, 76f, false, null, AccentColor);
            swapRow = (RectTransform)swap.transform;
            Relay(swap, UmpireConsoleBehaviour.ActSwapColors, 0);

            Set(_teamColors, "rows", rows);
            Set(_teamColors, "rowTexts", texts);
            Set(_teamColors, "arrows", arrows);
            Set(_teamColors, "swapButton", swap);
            Set(_teamColors, "list", list.gameObject);
            Set(_teamColors, "listHeight", listH);
            Set(_teamColors, "choices", choices);
            Set(_teamColors, "marks", marks);
            Set(_teamColors, "fills", fills);
            Set(_teamColors, "fillStripes", stripes);
            return card.End();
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
            for (int i = 0; i < Swatches.Count; i++)
            {
                int pattern = i % 2 == RosterRules.TeamHome ? TeamColorRules.DefaultHome : TeamColorRules.DefaultAway;
                Swatches[i].color = TeamColorBuilder.ColorOf(pattern, TeamColorRules.RoleSurface);
                if (i < Stripes.Count) Stripes[i].color = TeamColorBuilder.ColorOf(pattern, TeamColorRules.RoleAccent);
            }
            Set(_teamColors, "swatches", Swatches.ToArray());
            Set(_teamColors, "stripes", Stripes.ToArray());
            Swatches.Clear();
            Stripes.Clear();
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
            var root = Box(page, "FieldModeOverlay", -PadX, 0f, ContentW, InnerH + PadY, new Color(Ground.r, Ground.g, Ground.b, 0.94f), 1f, true).rectTransform;
            root.SetAsLastSibling();
            const float bw = 460f, bh = 96f;
            float cx = ContentW / 2f, cy = InnerH / 2f - 60f;
            Text(root, "Message", 0f, cy - 130f, ContentW, 70f, message, 44f, TextColor, TextAlignmentOptions.Center);
            switchButton = Flat(root, "Switch", cx - bw - 12f, cy, bw, bh, switchText, Look.Plain, fieldMode, "_SwitchMode", out _, 30f);
            claimButton = Flat(root, "TakeOver", cx + 12f, cy, bw, bh, "", Look.Main, fieldMode, "_Claim", out claimText, 30f);
            claimImage = claimButton.GetComponent<Image>();
            reason = Text(root, "Reason", 0f, cy + bh + 20f, ContentW, 50f, "", TextButton, AccentText, TextAlignmentOptions.Center);
            root.gameObject.SetActive(false);
            return root.gameObject;
        }
    }
}
