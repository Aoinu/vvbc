using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Editor
{
    // The wide displays (docs/development/broadcast-camera.md#boards): home-run band, score, the two
    // pages of a break, the line-ups, the final score, and the wipe with the stadium's name.
    internal static partial class BroadcastGraphicsBuilder
    {
        private const string GhostMaterialPath = "Packages/org.vvbc.core/Runtime/Fonts/BarlowSemiCondensed/BarlowSemiCondensed-Bold SDF Ghosts.mat";
        private const string NumbersMaterialPath = "Packages/org.vvbc.core/Runtime/Fonts/BarlowSemiCondensed/BarlowSemiCondensed-Bold SDF Numbers.mat";
        private const float Wide = BroadcastBuilder.GraphicsW, BandY = 940f, BandHeight = 104f;
        private const float BoardX = 48f, BoardWidth = 1824f;
        private const int Innings = BroadcastStatsSourceBehaviour.LineInnings;

        private static readonly Color OnTeam = new Color32(0xEC, 0xF0, 0xF4, 0xFF);
        private static readonly Color GoldPlain = new Color32(0xE9, 0xB2, 0x3C, 0xFF);

        // The labels of both line scores (BroadcastBoardsBehaviour.lineNames and the others).
        private sealed class LineScoreParts
        {
            internal readonly TextMeshProUGUI[] Names = new TextMeshProUGUI[4], Heads = new TextMeshProUGUI[2 * Innings],
                Cells = new TextMeshProUGUI[4 * Innings], Totals = new TextMeshProUGUI[12];
            internal readonly RectTransform[] Current = new RectTransform[2];
        }

        private static UdonBehaviour BuildBoards(RectTransform canvas, UdonBehaviour source, UdonBehaviour stats)
        {
            var root = Box(canvas, "Boards", 0f, 0f, Wide, BroadcastBuilder.GraphicsH);
            var boards = BroadcastBuilder.AddUdon(root.gameObject, "BroadcastBoardsBehaviour", BroadcastBuilder.BroadcastFolder);
            Set(boards, "source", source);
            Set(boards, "stats", stats);
            Set(boards, "goldSprite", Sprite("V_gold"));
            Set(boards, "plainSprite", Sprite("White"));
            Set(boards, "chipSprites", Sprites("V_away_dk", "V_home_dk"));
            Set(boards, "titleSprites", Sprites("H_away_title", "H_home_title"));
            Set(boards, "titleEndSprites", Sprites("SlantDark_away", "SlantDark_home"));

            var all = new GameObject[BroadcastBoardsBehaviour.Count];
            var motions = new Animator[all.Length];
            var seconds = new float[all.Length];
            var line = new LineScoreParts();
            Action<int, string, Func<RectTransform, AnimatorController>, float> add = (i, name, build, length) =>
            {
                var board = Box(root, name, 0f, 0f, Wide, BroadcastBuilder.GraphicsH);
                motions[i] = AddAnimator(board, build(board));
                seconds[i] = length;
                all[i] = board.gameObject;
                board.gameObject.SetActive(false);
            };
            add(BroadcastBoardsBehaviour.HomeRun, "HomeRun", board => BuildHomeRunBand(board, boards), HomeRunSeconds);
            add(BroadcastBoardsBehaviour.Score, "Score", board => BuildScore(board, boards), 0.9f);
            add(BroadcastBoardsBehaviour.Break, "Break", board => BuildBreak(board, boards, line), 1f);
            add(BroadcastBoardsBehaviour.DueUp, "DueUp", board => BuildDueUp(board, boards), 1f);
            add(BroadcastBoardsBehaviour.Lineups, "Lineups", board => BuildLineups(board, boards), 1f);
            add(BroadcastBoardsBehaviour.Final, "Final", board => BuildFinal(board, boards, line), 1.2f);
            Set(boards, "boards", all);
            Set(boards, "motions", motions);
            Set(boards, "motionSeconds", seconds);
            Set(boards, "lineNames", line.Names);
            Set(boards, "lineHeads", line.Heads);
            Set(boards, "lineCells", line.Cells);
            Set(boards, "lineTotals", line.Totals);
            Set(boards, "lineCurrent", line.Current);
            Set(boards, "lineNameWidth", LineName);
            Set(boards, "lineColumnWidth", LineColumn);
            return boards;
        }

        // ---- Home run ----

        private const float HomeRunSeconds = 6f;

        // The word stands left of the score bug, its ghosts drift past on both sides of it.
        private static AnimatorController BuildHomeRunBand(RectTransform board, UdonBehaviour boards)
        {
            const float wordX = 426f, wordWidth = 560f, step = 620f, speed = 150f;
            var window = Window(board, "Window", 0f, BandY, Wide, BandHeight);
            var band = Plate(window, "Band", 0f, 0f, Wide, BandHeight, "H_away_homerun");
            Set(boards, "homeRunBand", band.GetComponent<Image>());
            Set(boards, "homeRunSprites", Sprites("H_away_homerun", "H_home_homerun"));
            var sides = new[] { ("GhostsLeft", 0f, 440f), ("GhostsRight", 972f, Wide - 972f) };
            foreach (var (name, x, w) in sides)
            {
                var side = Window(window, name, x, 0f, w, BandHeight);
                var ghosts = Box(side, "Words", 0f, 0f, Wide, BandHeight);
                for (int i = -1; i <= 3; i++)
                    Label(ghosts, "Ghost" + (i + 2), wordX + i * step - x, 0f, wordWidth, BandHeight, 112f, new Color(1f, 1f, 1f, 0.07f), Centre, Slanted("HOME RUN"), true)
                        .fontSharedMaterial = GhostMaterial();
            }
            var word = Label(window, "Word", wordX, 0f, wordWidth, BandHeight, 112f, Color.white, Centre, Slanted("HOME RUN"), true);
            word.fontSharedMaterial = NumbersMaterial();
            Plate(window, "GoldTop", 0f, 0f, Wide, 5f, "GoldLine");
            Plate(window, "GoldBottom", 0f, BandHeight - 5f, Wide, 5f, "GoldLine");

            var rect = typeof(RectTransform);
            Func<float, float> grow = t => 1.35f - 0.35f * Out(Part(t, 0.22f, 0.35f));
            // It slows down to its end instead of stopping dead.
            Func<float, float> drift = t => -speed * (t - t * t / (2f * HomeRunSeconds));
            return Bake("HomeRun", new[] { "In" }, new[] { HomeRunSeconds }, new[]
            {
                new Channel("Window", rect, "m_SizeDelta.x", t => Wide * Out(Part(t, 0f, 0.45f))),
                new Channel("Window/Word", rect, "m_LocalScale.x", grow),
                new Channel("Window/Word", rect, "m_LocalScale.y", grow),
                new Channel("Window/GhostsLeft/Words", rect, "m_AnchoredPosition.x", drift),
                new Channel("Window/GhostsRight/Words", rect, "m_AnchoredPosition.x", drift),
            });
        }

        // The design's 8 degrees, as BroadcastLowerThirdBehaviour sets them.
        private static string Slanted(string text) => "<i angle=14>" + text + "</i>";

        // ---- Score ----

        private static AnimatorController BuildScore(RectTransform board, UdonBehaviour boards)
        {
            var body = Centred(board, "Window", BandY, Wide, BandHeight);
            body.gameObject.AddComponent<RectMask2D>();
            var band = Centred(body, "Band", 0f, Wide, BandHeight);
            var sides = new Image[2];
            var names = new TextMeshProUGUI[2];
            var runs = new TextMeshProUGUI[2];
            var plus = new GameObject[2];
            var plusTexts = new TextMeshProUGUI[2];
            for (int i = 0; i < 2; i++)
            {
                var side = Plate(band, i == 0 ? "Away" : "Home", i * Wide / 2f, 0f, Wide / 2f, BandHeight, i == 0 ? "H_away_off" : "H_home_off");
                sides[i] = side.GetComponent<Image>();
                names[i] = TeamName(side, i == 0 ? 96f : 330f, 0f, 534f, BandHeight, 64f, i == 0 ? Right : Left);
            }
            Plate(band, "GoldTop", 0f, 0f, Wide, 4f, "GoldLine");
            Plate(band, "GoldBottom", 0f, BandHeight - 4f, Wide, 4f, "GoldLine");

            var chip = Box(board, "Inning", Wide / 2f, BandY + BandHeight / 2f, 140f, 54f);
            chip.pivot = new Vector2(0.5f, 0.5f);
            Coloured(chip, "Edge", 0f, 0f, 140f, 54f, Gold);
            Coloured(chip, "Plate", 2f, 2f, 136f, 50f, Ink);
            var halves = new[] { Triangle(chip, "Top", 30f, 16f, 24f, true), Triangle(chip, "Bottom", 30f, 16f, 24f, false) };
            Set(boards, "scoreHalves", halves);
            Set(boards, "scoreInning", Label(chip, "Number", 66f, -1f, 60f, 54f, 46f, Text, Left, ""));

            // Higher than the band, so not in its window.
            for (int i = 0; i < 2; i++)
            {
                var group = Box(board, i == 0 ? "AwayRuns" : "HomeRuns", i == 0 ? 672f : 1058f, BandY - 36f, 190f, 136f);
                Faded(group);
                var spot = Box(group, "Spot", 95f, 68f, 190f, 136f);
                spot.pivot = new Vector2(0.5f, 0.5f);
                runs[i] = Label(spot, "Number", 0f, 0f, 190f, 136f, 170f, Text, Centre, "");
                runs[i].fontSharedMaterial = NumbersMaterial();
                var plate = Window(board, i == 0 ? "AwayPlus" : "HomePlus", i == 0 ? 598f : 1222f, BandY - 40f, 100f, 41f);
                Plate(plate, "Plate", 0f, 0f, 100f, 41f, "V_gold");
                plusTexts[i] = Label(plate, "Number", 0f, 0f, 100f, 40f, 36f, Ink, Centre, "");
                plus[i] = plate.gameObject;
            }
            Set(boards, "scoreSides", sides);
            Set(boards, "scoreSprites", Sprites("H_away_scored", "H_away_off", "H_home_scored", "H_home_off"));
            Set(boards, "scoreNames", names);
            Set(boards, "scoreRuns", runs);
            Set(boards, "plusPlates", plus);
            Set(boards, "plusTexts", plusTexts);

            var rect = typeof(RectTransform);
            var one = Still(1f);
            Func<float, float> number = t => Out(Part(t, 0.45f, 0.35f));
            Func<float, float> land = t => { float m = Part(t, 0f, 0.35f); return m > 0f ? 1.45f - 0.45f * Back(m) : 1.45f; };
            Func<float, float> open = t => -(BandY - 40f) - 41f * (1f - Out(Part(t, 0.15f, 0.25f)));
            var plusY = Still(-(BandY - 40f));
            var channels = new List<Channel>
            {
                new Channel("Window", rect, "m_SizeDelta.x", t => Wide * Out(Part(t, 0f, 0.5f)), Still(Wide), Still(Wide)),
                new Channel("Inning", rect, "m_LocalScale.y", t => Out(Part(t, 0.42f, 0.25f)), one, one),
            };
            for (int i = 0; i < 2; i++)
            {
                string runsPath = i == 0 ? "AwayRuns" : "HomeRuns", plusPath = i == 0 ? "AwayPlus" : "HomePlus";
                float stand = -(BandY - 36f);
                // States: In, CountAway, CountHome.
                Func<float, float> away = i == 0 ? land : one, home = i == 1 ? land : one;
                channels.Add(new Channel(runsPath, rect, "m_AnchoredPosition.y", t => stand - 60f * (1f - number(t)), Still(stand), Still(stand)));
                channels.Add(new Channel(runsPath, typeof(CanvasGroup), "m_Alpha", number, one, one));
                channels.Add(new Channel(runsPath + "/Spot", rect, "m_LocalScale.x", one, away, home));
                channels.Add(new Channel(runsPath + "/Spot", rect, "m_LocalScale.y", one, away, home));
                // Up from behind the band.
                channels.Add(new Channel(plusPath, rect, "m_AnchoredPosition.y", plusY, i == 0 ? open : plusY, i == 1 ? open : plusY));
                channels.Add(new Channel(plusPath, rect, "m_SizeDelta.y", Still(41f), i == 0 ? PlusHeight : Still(41f), i == 1 ? PlusHeight : Still(41f)));
            }
            return Bake("Score", new[] { "In", "CountAway", "CountHome" }, new[] { 0.9f, BroadcastBoardsBehaviour.CountSeconds, BroadcastBoardsBehaviour.CountSeconds }, channels);
        }

        private static float PlusHeight(float t) => 41f * Out(Part(t, 0.15f, 0.25f));

        // ---- Line score ----

        private const float LineName = 440f, LineTotal = 84f, LineHead = 38f, LineColumn = (BoardWidth - LineName - LineTotal * 3f - 6f) / Innings;

        // `which`: 0 = the break's, 1 = the final score's.
        private static void LineScore(RectTransform board, LineScoreParts parts, int which, float y, float rowHeight)
        {
            float height = LineHead + rowHeight * 2f;
            var shadow = Shadow(board, BoardX, y, BoardWidth, height);
            shadow.name = "LineShadow";
            var window = Window(board, "Line", BoardX, y, BoardWidth, height);
            Plate(window, "Plate", 0f, 0f, BoardWidth, height, "V_ink2");
            Coloured(window, "Head", 0f, 0f, BoardWidth, LineHead, Under);
            parts.Current[which] = Coloured(window, "Current", -2000f, 0f, LineColumn, height, new Color32(0x25, 0x4E, 0x60, 0xFF));
            Coloured(window, "Line", LineName, LineHead + rowHeight, BoardWidth - LineName, 1f, Line);
            for (int i = 0; i < Innings; i++)
            {
                float x = LineName + LineColumn * i;
                parts.Heads[which * Innings + i] = Label(window, "Inning" + (i + 1), x, 0f, LineColumn, LineHead, 25f, Mute, Centre, "");
                for (int side = 0; side < 2; side++)
                    parts.Cells[(which * 2 + side) * Innings + i] = Label(window, (side == 0 ? "Away" : "Home") + (i + 1), x, LineHead + rowHeight * side, LineColumn, rowHeight, 42f, Text, Centre, "");
            }
            float totals = BoardWidth - LineTotal * 3f;
            Coloured(window, "Gold", totals - 6f, 0f, 6f, height, Gold);
            string[] heads = { "R", "H", "E" };
            for (int k = 0; k < 3; k++)
            {
                float x = totals + LineTotal * k;
                Label(window, heads[k], x, 0f, LineTotal, LineHead, 25f, k == 0 ? Gold : Mute, Centre, heads[k]);
                for (int side = 0; side < 2; side++)
                    parts.Totals[(which * 2 + side) * 3 + k] = Label(window, (side == 0 ? "Away" : "Home") + heads[k], x, LineHead + rowHeight * side, LineTotal, rowHeight, k == 0 ? 50f : 42f, k == 0 ? Gold : Text, Centre, "");
            }
            for (int side = 0; side < 2; side++)
            {
                var plate = Plate(window, side == 0 ? "AwayName" : "HomeName", 0f, LineHead + rowHeight * side, LineName, rowHeight, side == 0 ? "V_away" : "V_home");
                parts.Names[which * 2 + side] = Name(plate, "Name", 24f, 0f, LineName - 40f, rowHeight, 34f);
            }
        }

        private static Channel[] LineOpens(float from)
        {
            return new[]
            {
                new Channel("Line", typeof(RectTransform), "m_SizeDelta.x", t => BoardWidth * Out(Part(t, from, 0.5f))),
                new Channel("LineShadow", typeof(Image), "m_Color.a", t => Part(t, from + 0.4f, 0.1f)),
            };
        }

        // ---- Break ----

        private static AnimatorController BuildBreak(RectTransform board, UdonBehaviour boards, LineScoreParts line)
        {
            const float y = 774f, height = 60f, title = 554f, left = 608f, step = 300f, width = 294f;
            var head = Window(board, "Title", BoardX, y, title, height);
            Set(boards, "breakTitlePlate", Plate(head, "Plate", 0f, 0f, title, height, "H_away_title").GetComponent<Image>());
            Set(boards, "breakTitle", Label(head, "Text", 24f, 0f, 510f, height, 42f, Text, Left, ""));
            string[] names = { "RUNS", "HITS", "LEFT ON BASE" };
            var plates = new GameObject[names.Length];
            var values = new TextMeshProUGUI[names.Length];
            var channels = new List<Channel> { new Channel("Title", typeof(RectTransform), "m_SizeDelta.x", t => title * Out(Part(t, 0f, 0.35f))) };
            for (int i = 0; i < names.Length; i++)
            {
                var window = Window(board, names[i], left + step * i, y, width, height);
                var plate = i == 0 ? Plate(window, "Plate", 0f, 0f, width, height, "V_gold") : Coloured(window, "Plate", 0f, 0f, width, height, Block);
                values[i] = Label(plate, "Number", 20f, 0f, 60f, height, 50f, i == 0 ? Ink : Text, Left, "");
                Label(plate, "Label", 84f, 0f, 200f, height, 28f, i == 0 ? Ink : Mute, Left, names[i]);
                plates[i] = window.gameObject;
                float from = 0.12f + 0.08f * i;
                channels.Add(new Channel(names[i], typeof(RectTransform), "m_SizeDelta.x", t => width * Out(Part(t, from, 0.35f))));
            }
            Set(boards, "summaryPlates", plates);
            Set(boards, "summaryTexts", values);
            LineScore(board, line, 0, 846f, 80f);
            channels.AddRange(LineOpens(0.35f));
            return Bake("Break", new[] { "In" }, new[] { 1f }, channels);
        }

        // ---- Due up ----

        private static AnimatorController BuildDueUp(RectTransform board, UdonBehaviour boards)
        {
            const float y = 742f, head = 64f, headWidth = 860f, cardWidth = 600f, cardHeight = 238f, upper = BroadcastBoardsBehaviour.DuePicture, chip = BroadcastBoardsBehaviour.DueChip;
            const int count = BroadcastStatsSourceBehaviour.DueUpCount;
            var rect = typeof(RectTransform);
            var window = Window(board, "Title", BoardX, y, headWidth, head);
            Set(boards, "dueTitlePlate", Plate(window, "Plate", 0f, 0f, headWidth - head, head, "H_away_title").GetComponent<Image>());
            Set(boards, "dueTitleEnd", Plate(window, "End", headWidth - head, 0f, head, head, "SlantDark_away").GetComponent<Image>());
            Label(window, "Text", 24f, 0f, 200f, head, 50f, Text, Left, "DUE UP");
            Set(boards, "dueSubtitle", TeamName(window, 230f, 0f, 540f, head, 28f, Left));
            var channels = new List<Channel> { new Channel("Title", rect, "m_SizeDelta.x", t => headWidth * Out(Part(t, 0f, 0.35f))) };

            var cards = new GameObject[count];
            var chips = new Image[count];
            TextMeshProUGUI[] orders = new TextMeshProUGUI[count], names = new TextMeshProUGUI[count], positions = new TextMeshProUGUI[count],
                averages = new TextMeshProUGUI[count], totals = new TextMeshProUGUI[count], labels = new TextMeshProUGUI[count], firsts = new TextMeshProUGUI[count],
                careerLabels = new TextMeshProUGUI[count], careers = new TextMeshProUGUI[count];
            var pictures = new RawImage[count];
            var plates = new Image[count * MaxTiles];
            var numbers = new TextMeshProUGUI[plates.Length];
            var texts = new TextMeshProUGUI[plates.Length];
            for (int i = 0; i < count; i++)
            {
                string name = "Card" + (i + 1);
                var card = Box(board, name, BoardX + 612f * i, y + head, cardWidth, cardHeight);
                Faded(card);
                Shadow(card, 0f, 0f, cardWidth, cardHeight);
                Plate(card, "Plate", 0f, 0f, cardWidth, upper, "V_ink");
                var number = Plate(card, "Chip", 0f, 0f, chip, upper, "V_away_dk");
                chips[i] = number.GetComponent<Image>();
                pictures[i] = Picture(number, "Picture", 0f, 0f, upper);
                pictures[i].enabled = false;
                orders[i] = Label(number, "Number", 0f, 0f, chip, upper, 88f, Text, Centre, "");
                names[i] = Name(card, "Name", 116f, 14f, 330f, 62f, 48f);
                positions[i] = Label(card, "Position", 116f, 78f, 250f, 40f, 28f, Gold, Left, "");
                averages[i] = Label(card, "Average", 450f, 14f, 130f, 62f, 60f, Gold, Right, "");
                totals[i] = Label(card, "Totals", 370f, 78f, 210f, 40f, 26f, Text, Right, "");
                var lower = Coloured(card, "Day", 0f, upper, cardWidth, cardHeight - upper, Under);
                labels[i] = Label(lower, "Today", 16f, 6f, 100f, 30f, 20f, Mute, Left, "");
                careerLabels[i] = Label(lower, "CareerLabel", 270f, 6f, 80f, 30f, 20f, Mute, Left, "");
                careers[i] = Label(lower, "Career", 374f, 6f, 210f, 30f, 26f, Text, Right, "");
                Tiles(lower, 16f, 42f, 46f, plates, numbers, texts, i * MaxTiles);
                firsts[i] = Label(lower, "FirstAtBat", 16f, 42f, 400f, 46f, 28f, Text, Left, "");
                cards[i] = card.gameObject;
                float from = 0.2f + 0.12f * i, stand = -(y + head);
                channels.Add(new Channel(name, rect, "m_AnchoredPosition.y", t => stand - 60f * (1f - Out(Part(t, from, 0.4f)))));
                channels.Add(new Channel(name, typeof(CanvasGroup), "m_Alpha", t => Part(t, from, 0.2f)));
            }
            Set(boards, "dueCards", cards);
            Set(boards, "dueChips", chips);
            Set(boards, "dueOrders", orders);
            Set(boards, "dueNames", names);
            Set(boards, "duePositions", positions);
            Set(boards, "dueAverages", averages);
            Set(boards, "dueTotals", totals);
            Set(boards, "dueLabels", labels);
            Set(boards, "dueFirsts", firsts);
            Set(boards, "duePictures", pictures);
            Set(boards, "dueCareerLabels", careerLabels);
            Set(boards, "dueCareers", careers);
            Set(boards, "tilePlates", plates);
            Set(boards, "tileNumbers", numbers);
            Set(boards, "tileTexts", texts);
            return Bake("DueUp", new[] { "In" }, new[] { 1f }, channels);
        }

        // ---- Line-ups ----

        private static AnimatorController BuildLineups(RectTransform board, UdonBehaviour boards)
        {
            const float width = 888f, height = 794f, head = 96f, row = 68f, top = 178f;
            const int batters = BroadcastStatsSourceBehaviour.LineupRows;
            var rect = typeof(RectTransform);
            var title = Window(board, "Title", BoardX - 10f, 74f, 1200f, 98f);
            Label(title, "Text", 10f, 10f, 1100f, 78f, 76f, Text, Left, "STARTING LINEUPS").fontSharedMaterial = NumbersMaterial();
            var channels = new List<Channel> { new Channel("Title", rect, "m_SizeDelta.x", t => 1200f * Out(Part(t, 0f, 0.4f))) };
            var teams = new TextMeshProUGUI[2];
            var names = new TextMeshProUGUI[BroadcastStatsSourceBehaviour.LineupCount];
            var pictures = new RawImage[names.Length];
            var careers = new TextMeshProUGUI[names.Length];
            var positions = new TextMeshProUGUI[2 * batters];
            for (int side = 0; side < 2; side++)
            {
                string name = side == 0 ? "Away" : "Home";
                float x = side == 0 ? 48f : 984f;
                Shadow(board, x, top, width, height).name = name + "Shadow";
                var panel = Window(board, name, x, top, width, height);
                Plate(panel, "Plate", 0f, 0f, width, height, "V_ink2");
                var header = Plate(panel, "Team", 0f, 0f, width, head, side == 0 ? "H_away_title" : "H_home_title");
                teams[side] = Name(header, "Name", 32f, 0f, 640f, head, 56f);
                Label(header, "Side", 690f, 0f, 166f, head, 30f, OnTeam, Right, side == 0 ? "AWAY" : "HOME");
                for (int i = 0; i < batters; i++)
                {
                    // Every second line a little lighter (0.045 white in the design, mixed in linear light here).
                    var batter = i % 2 == 1 ? Coloured(panel, "Batter" + (i + 1), 0f, head + row * i, width, row, new Color(1f, 1f, 1f, 0.012f))
                        : Box(panel, "Batter" + (i + 1), 0f, head + row * i, width, row);
                    Label(batter, "Number", 24f, 0f, 60f, row, 46f, Text, Centre, (i + 1).ToString());
                    positions[side * batters + i] = Label(batter, "Position", 180f, 0f, 90f, row, 34f, Gold, Left, "");
                    Player(batter, side * batters + i, 0f, row, 284f, 42f);
                }
                var last = Coloured(panel, "Pitcher", 0f, head + row * batters, width, height - head - row * batters, Block);
                Plate(last, "Gold", 0f, 0f, width, 2f, "GoldLine");
                Label(last, "Label", 24f, 2f, 60f, 84f, 46f, Gold, Centre, "P");
                Player(last, BroadcastStatsSourceBehaviour.LineupPitcher + side, 2f, 84f, 196f, 46f);
                // The picture on the team's colour, the name, and a value of the career at the line's end.
                void Player(RectTransform line, int at, float lineTop, float lineHeight, float nameX, float nameSize)
                {
                    Plate(line, "PicturePlate", 92f, lineTop, lineHeight, lineHeight, side == 0 ? "V_away" : "V_home");
                    pictures[at] = Picture(line, "Picture", 92f, lineTop, lineHeight);
                    pictures[at].enabled = false;
                    names[at] = Name(line, "Name", nameX, lineTop, 864f - nameX, lineHeight, nameSize);
                    careers[at] = Label(line, "Career", 726f, lineTop, 134f, lineHeight, 38f, Text, Right, "");
                }
                float from = 0.15f + 0.15f * side;
                channels.Add(new Channel(name, rect, "m_SizeDelta.y", t => height * Out(Part(t, from, 0.5f))));
                channels.Add(new Channel(name + "Shadow", typeof(Image), "m_Color.a", t => Part(t, from + 0.4f, 0.1f)));
            }
            Set(boards, "lineupTeams", teams);
            Set(boards, "lineupPictures", pictures);
            Set(boards, "lineupCareers", careers);
            Set(boards, "lineupNames", names);
            Set(boards, "lineupPositions", positions);
            return Bake("Lineups", new[] { "In" }, new[] { 1f }, channels);
        }

        // ---- Final score ----

        private static AnimatorController BuildFinal(RectTransform board, UdonBehaviour boards, LineScoreParts line)
        {
            const float y = 674f, height = 196f, half = BoardWidth / 2f, tab = 49f, tabWidth = 180f;
            var rect = typeof(RectTransform);
            Shadow(board, BoardX, y, BoardWidth, height).name = "ScoreShadow";
            // The tab stands behind the board's upper edge and comes up from there.
            var wins = new GameObject[2];
            for (int side = 0; side < 2; side++)
            {
                var win = Box(board, side == 0 ? "AwayWin" : "HomeWin", side == 0 ? BoardX : BoardX + BoardWidth - tabWidth, y - tab + 1f, tabWidth, tab);
                Plate(win, "Plate", side == 0 ? 0f : tab, 0f, tabWidth - tab, tab, "V_gold");
                var end = Plate(win, "End", side == 0 ? tabWidth - tab / 2f : tab / 2f, tab / 2f, tab, tab, "End_gold");
                end.pivot = new Vector2(0.5f, 0.5f);
                if (side == 1) end.localScale = new Vector3(-1f, 1f, 1f);
                Label(win, "Text", side == 0 ? 0f : 40f, 0f, 140f, tab, 40f, Ink, Centre, "WIN");
                wins[side] = win.gameObject;
            }
            var window = Centred(board, "Score", y, BoardWidth, height);
            window.gameObject.AddComponent<RectMask2D>();
            var band = Centred(window, "Band", 0f, BoardWidth, height);
            var sides = new Image[2];
            var names = new TextMeshProUGUI[2];
            var runs = new TextMeshProUGUI[2];
            for (int side = 0; side < 2; side++)
            {
                var plate = Plate(band, side == 0 ? "Away" : "Home", half * side, 0f, half, height, side == 0 ? "H_away_off" : "H_home_off");
                sides[side] = plate.GetComponent<Image>();
                names[side] = TeamName(plate, side == 0 ? 40f : 300f, 0f, 572f, height, 66f, side == 0 ? Right : Left);
                runs[side] = Label(plate, "Runs", side == 0 ? 640f : 72f, -4f, 200f, height, 190f, Text, Centre, "");
                runs[side].fontSharedMaterial = NumbersMaterial();
            }
            Plate(band, "Gold", 0f, 0f, BoardWidth, 5f, "GoldLine");
            var final = Box(board, "FinalPlate", Wide / 2f, y + 66f + 32f, 176f, 64f);
            final.pivot = new Vector2(0.5f, 0.5f);
            Coloured(final, "Edge", 0f, 0f, 176f, 64f, Gold);
            Coloured(final, "Plate", 2f, 2f, 172f, 60f, Ink);
            Label(final, "Text", 0f, -1f, 176f, 64f, 46f, Gold, Centre, "FINAL");
            Set(boards, "finalSides", sides);
            Set(boards, "finalSprites", Sprites("H_away_won", "H_away_off", "H_home_won", "H_home_off"));
            Set(boards, "finalNames", names);
            Set(boards, "finalRuns", runs);
            Set(boards, "winPlates", wins);
            LineScore(board, line, 1, y + height + 16f, 60f);

            Func<float, float> rise = t => -(y - tab + 1f) - tab * (1f - Out(Part(t, 0.6f, 0.25f)));
            Func<float, float> shown = t => t >= 0.6f ? 1f : 0f;
            var channels = new List<Channel>
            {
                new Channel("Score", rect, "m_SizeDelta.x", t => BoardWidth * Out(Part(t, 0f, 0.5f))),
                new Channel("ScoreShadow", typeof(Image), "m_Color.a", t => Part(t, 0.45f, 0.1f)),
                new Channel("FinalPlate", rect, "m_LocalScale.y", t => Out(Part(t, 0.42f, 0.25f))),
                new Channel("AwayWin", rect, "m_AnchoredPosition.y", rise),
                new Channel("AwayWin", rect, "m_LocalScale.x", shown),
                new Channel("HomeWin", rect, "m_AnchoredPosition.y", rise),
                new Channel("HomeWin", rect, "m_LocalScale.x", shown),
            };
            channels.AddRange(LineOpens(0.5f));
            return Bake("Final", new[] { "In" }, new[] { 1.2f }, channels);
        }

        // ---- Wipe ----

        // Slanted bands with the stadium's name, over everything. They cover the whole picture from
        // BroadcastDirectorBehaviour.WipeCoverSeconds on until 0.18 s later.
        // They stand out over the picture's upper and lower edge: the soft ends of the slants stay outside.
        private const float WipeOver = 6f;
        private const float WipeHeight = BroadcastBuilder.GraphicsH + WipeOver * 2f;

        private static void BuildWipe(RectTransform canvas, UdonBehaviour boards)
        {
            const float skew = 260f, away = 2650f, near = 150f;
            var wipe = Box(canvas, "Wipe", 0f, 0f, Wide, BroadcastBuilder.GraphicsH);
            var bands = Box(wipe, "Bands", 0f, 0f, Wide, BroadcastBuilder.GraphicsH);
            Action<string, float, float, string, string, Color, Color> band = (name, x, w, sprite, slant, first, last) =>
            {
                var box = Box(bands, name, x, -WipeOver, w, WipeHeight);
                // One pixel over each other: no joint shows.
                SlantEnd(box, "First", skew / 2f, -1f, 1f, slant, first);
                SlantEnd(box, "Last", w - skew / 2f, 1f, -1f, slant, last);
                Plate(box, "Plate", skew - 1f, 0f, w - skew * 2f + 2f, WipeHeight, sprite).GetComponent<Image>().color = sprite == "White" ? first : Color.white;
            };
            var inkFirst = (Color)new Color32(0x12, 0x21, 0x2D, 0xFF);
            band("Away", -420f, 700f, "Solid_away", "Slant_away", Color.white, Color.white);
            band("Home", 1620f, 720f, "Solid_home", "Slant_home", Color.white, Color.white);
            // The gold stands out 40 pixels on both sides of the ink.
            band("Gold", 20f, 1880f, "White", "Slant", GoldPlain, GoldPlain);
            band("Ink", 60f, 1800f, "H_ink2", "Slant", inkFirst, Ink);
            Label(bands, "Stadium", 420f, 400f, 1080f, 110f, 104f, Text, Centre, "INTERNATIONAL");
            Label(bands, "Dome", 420f, 520f, 1080f, 180f, 200f, Gold, Centre, "DOME");
            const float covered = BroadcastDirectorBehaviour.WipeCoverSeconds - 0.03f, open = covered + 0.21f, length = BroadcastBoardsBehaviour.WipeSeconds;
            Func<float, float> run = t => t < covered ? Mathf.Lerp(-away, -near, Mathf.Sin(t / covered * Mathf.PI / 2f))
                : t < open ? Mathf.Lerp(-near, near, (t - covered) / (open - covered)) : Mathf.Lerp(near, away, 1f - Mathf.Cos(Part(t, open, length - open) * Mathf.PI / 2f));
            Set(boards, "wipeMotion", AddAnimator(wipe, Bake("Wipe", new[] { "In" }, new[] { length }, new[]
            {
                new Channel("Bands", typeof(RectTransform), "m_AnchoredPosition.x", run),
            })));
            Set(boards, "wipe", wipe.gameObject);
            wipe.gameObject.SetActive(false);
        }

        // Half of a slanted end: the triangle stands on the band's side, turned over by the scales.
        private static void SlantEnd(RectTransform band, string name, float x, float scaleX, float scaleY, string sprite, Color color)
        {
            var end = Plate(band, name, x, WipeHeight / 2f, 260f, WipeHeight, sprite);
            end.GetComponent<Image>().color = color;
            end.pivot = new Vector2(0.5f, 0.5f);
            end.localScale = new Vector3(scaleX, scaleY, 1f);
        }

        // ---- Parts ----

        // Hangs on the parent's upper edge by its own middle, so a window opens from its middle and what
        // is in it stays where it is.
        private static RectTransform Centred(RectTransform parent, string name, float y, float w, float h)
        {
            var rect = Box(parent, name, 0f, y, w, h);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -y);
            return rect;
        }

        private static void Faded(RectTransform target)
        {
            var group = target.gameObject.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
        }

        // A name that does not stand at the left of its box.
        private static TextMeshProUGUI TeamName(RectTransform parent, float x, float y, float w, float h, float size, TextAlignmentOptions alignment)
        {
            var label = Name(parent, "Name", x, y, w, h, size);
            if (alignment == Left) return label;
            label.alignment = alignment;
            var rect = label.rectTransform;
            rect.pivot = new Vector2(1f, 0.5f);
            rect.anchoredPosition += new Vector2(w, 0f);
            return label;
        }

        private static GameObject Triangle(RectTransform parent, string name, float x, float y, float side, bool up)
        {
            // Two right triangles, 0.78 as high as wide.
            var box = Box(parent, name, x, y, side, side * 0.78f);
            for (int i = 0; i < 2; i++)
            {
                var part = Plate(box, i == 0 ? "First" : "Second", side * (0.25f + 0.5f * i), side * 0.39f, side / 2f, side * 0.78f, "Slant");
                part.GetComponent<Image>().color = Gold;
                part.pivot = new Vector2(0.5f, 0.5f);
                part.localScale = new Vector3(i == 0 ? -1f : 1f, up ? 1f : -1f, 1f);
            }
            return box.gameObject;
        }

        // The ghosts fade out over 140 pixels towards the edges of their window. TextMeshPro takes this from
        // its material (twice the length), not from the softness of the RectMask2D.
        private static Material GhostMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(GhostMaterialPath);
            if (material != null) return material;
            material = new Material(_font.material);
            material.SetFloat(ShaderUtilities.ID_MaskSoftnessX, 280f);
            AssetDatabase.CreateAsset(material, GhostMaterialPath);
            return material;
        }

        // Large numbers and words that stand on the picture or on a light plate: a soft ink edge under them.
        private static Material NumbersMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(NumbersMaterialPath);
            if (material != null) return material;
            material = new Material(_font.material);
            material.EnableKeyword(ShaderUtilities.Keyword_Underlay);
            material.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(Ink.r, Ink.g, Ink.b, 0.85f));
            material.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0f);
            material.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -0.5f);
            material.SetFloat(ShaderUtilities.ID_UnderlayDilate, 0.35f);
            material.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0.2f);
            AssetDatabase.CreateAsset(material, NumbersMaterialPath);
            return material;
        }
    }
}
