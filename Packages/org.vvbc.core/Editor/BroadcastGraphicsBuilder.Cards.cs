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
    // The lower third (docs/development/broadcast-camera.md#cards): the card with its four forms at the
    // bottom left, and the steal tag that stands on the score bug.
    internal static partial class BroadcastGraphicsBuilder
    {
        private const float CardX = 48f, CardWidth = BroadcastLowerThirdBehaviour.Width;
        private const float TabH = BroadcastLowerThirdBehaviour.TabHeight, MainH = BroadcastLowerThirdBehaviour.MainHeight;
        private const float SubH = BroadcastLowerThirdBehaviour.SubHeight, FlightH = BroadcastLowerThirdBehaviour.FlightHeight;
        private const float PitcherH = BroadcastLowerThirdBehaviour.PitcherHeight, CareerH = BroadcastLowerThirdBehaviour.CareerHeight;
        // The highest card, and so the largest picture on it.
        private const float PictureSide = MainH + PitcherH + CareerH;
        private const float TabWidth = 300f, TabRise = 37f;
        private const int MaxTiles = BroadcastStatsSourceBehaviour.MaxTiles;

        private static readonly Color Under = new Color32(0x1A, 0x2D, 0x3B, 0xFF);
        private static readonly Color Block = new Color32(0x1F, 0x36, 0x46, 0xFF);
        private static readonly Color Line = new Color32(0x33, 0x49, 0x5A, 0xFF);

        private static UdonBehaviour BuildLowerThird(RectTransform canvas, UdonBehaviour source, UdonBehaviour pitches, UdonBehaviour stats)
        {
            var root = Box(canvas, "LowerThird", 0f, 0f, BroadcastBuilder.GraphicsW, BroadcastBuilder.GraphicsH);
            var third = BroadcastBuilder.AddUdon(root.gameObject, "BroadcastLowerThirdBehaviour", BroadcastBuilder.BroadcastFolder);
            Set(third, "source", source);
            Set(third, "stats", stats);
            Set(third, "pitches", pitches);
            Set(third, "goldSprite", Sprite("V_gold"));
            Set(third, "plainSprite", Sprite("White"));

            // As high as the batter's card; the Behaviour sets the place and the shadow for the others.
            var card = Box(root, "Card", CardX, Bottom - TabH - MainH - SubH, CardWidth, TabH + MainH + SubH + FlightH);
            Set(third, "card", card);
            Set(third, "shadow", StretchedShadow(Box(card, "Bounds", 0f, TabH, CardWidth, MainH + SubH)));
            BuildTab(card, third);
            var pictureGold = BuildPicture(card, third);
            var main = Window(card, "Main", 0f, TabH, CardWidth, MainH);
            Set(third, "goldLines", new[] { pictureGold, BuildName(main, third) });
            var under = Window(card, "Under", 0f, TabH + MainH, CardWidth, PitcherH + CareerH);
            Set(third, "sides", new[] { main, under });
            BuildBatterPart(under, third);
            BuildOutPart(under, third);
            BuildHomeRunPart(under, third);
            BuildPitcherPart(under, third);
            BuildCareerPart(under, third);
            Set(third, "cardMotion", AddAnimator(card, CardMotion()));
            card.gameObject.SetActive(false);
            return third;
        }

        private static void BuildTab(RectTransform card, UdonBehaviour third)
        {
            var tab = Box(card, "Tab", 0f, 0f, TabWidth, TabRise);
            const float body = TabWidth - TabRise;
            Set(third, "tab", Plate(tab, "Plate", 0f, 0f, body, TabRise, "V_away").GetComponent<Image>());
            Set(third, "tabEnd", Plate(tab, "End", body, 0f, TabRise, TabRise, "End_away").GetComponent<Image>());
            Set(third, "tabSprites", Sprites("V_away", "V_home", "End_away", "End_home"));
            Set(third, "teamText", Name(tab, "Team", 24f, 0f, 248f, TabH, 24f));
        }

        // The player's picture at the card's left end; the Behaviour gives it the card's height. Returns its gold line.
        private static RectTransform BuildPicture(RectTransform card, UdonBehaviour third)
        {
            var part = Window(card, "Picture", 0f, TabH, PictureSide, PictureSide);
            Set(third, "picturePart", part.gameObject);
            Set(third, "picturePlate", Plate(part, "Plate", 0f, 0f, PictureSide, PictureSide, "V_away").GetComponent<Image>());
            Set(third, "picture", Picture(part, "Image", 0f, 0f, PictureSide));
            var gold = Plate(part, "Gold", 0f, 0f, CardWidth, 3f, "GoldLine");
            part.gameObject.SetActive(false);
            return gold;
        }

        // A player's picture: the Behaviours set the texture.
        private static RawImage Picture(RectTransform parent, string name, float x, float y, float side)
        {
            var image = Box(parent, name, x, y, side, side).gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            return image;
        }

        // Up to four values of the career, under the card's other parts.
        private static void BuildCareerPart(RectTransform under, UdonBehaviour third)
        {
            var part = Coloured(under, "Career", 0f, 0f, CardWidth, CareerH, new Color32(0x15, 0x26, 0x34, 0xFF));
            Set(third, "careerPart", part.gameObject);
            Label(part, "Label", 16f, 0f, 110f, CareerH, 22f, Mute, Left, "CAREER");
            const int count = BroadcastStatsSourceBehaviour.CareerValues;
            var captions = new TextMeshProUGUI[count];
            var values = new TextMeshProUGUI[count];
            for (int i = 0; i < count; i++)
            {
                float x = BroadcastLowerThirdBehaviour.CareerLeft + BroadcastLowerThirdBehaviour.CareerStep * i;
                captions[i] = Label(part, "Caption" + (i + 1), x, 0f, 90f, CareerH, 20f, Mute, Left, "");
                values[i] = Label(part, "Value" + (i + 1), x + 50f, 0f, 130f, CareerH, 28f, Text, Left, "");
            }
            Set(third, "careerCaptions", captions);
            Set(third, "careerValues", values);
            part.gameObject.SetActive(false);
        }

        private static RectTransform BuildName(RectTransform main, UdonBehaviour third)
        {
            Plate(main, "Plate", 0f, 0f, CardWidth, MainH, "V_ink");
            var chip = Plate(main, "Chip", 0f, 0f, 92f, MainH, "V_away_dk");
            Set(third, "chip", chip.GetComponent<Image>());
            Set(third, "chipSprites", Sprites("V_away_dk", "V_home_dk"));
            Set(third, "chipText", Label(chip, "Number", 0f, 2f, 92f, MainH - 3f, 72f, Text, Centre, ""));
            Set(third, "nameText", Name(main, "Name", 116f, 3f, 400f, MainH - 3f, 54f));
            Set(third, "positionText", Label(main, "Position", 500f, 3f, 180f, MainH - 3f, 28f, Gold, Right, ""));
            Set(third, "noteText", Label(main, "Note", 660f, 3f, 296f, MainH - 3f, 30f, Gold, Right, ""));
            var day = Coloured(main, "Day", 706f, 0f, 274f, MainH, Block);
            Label(day, "Today", 20f, 12f, 90f, 26f, 22f, Mute, Left, "TODAY");
            Set(third, "averageText", Label(day, "Average", 20f, 36f, 100f, 50f, 54f, Gold, Left, ""));
            Set(third, "firstTotalText", Label(day, "FirstTotal", 128f, 12f, 134f, 36f, 32f, Text, Right, ""));
            Set(third, "secondTotalText", Label(day, "SecondTotal", 128f, 48f, 134f, 36f, 32f, Text, Right, ""));
            Set(third, "day", day.gameObject);
            return Plate(main, "Gold", 0f, 0f, CardWidth, 3f, "GoldLine");
        }

        private static void BuildBatterPart(RectTransform under, UdonBehaviour third)
        {
            var part = Coloured(under, "Batter", 0f, 0f, CardWidth, SubH, Under);
            Set(third, "batterPart", part.gameObject);
            var plates = new Image[MaxTiles];
            var numbers = new TextMeshProUGUI[MaxTiles];
            var texts = new TextMeshProUGUI[MaxTiles];
            Tiles(part, 16f, 11f, 40f, plates, numbers, texts, 0);
            Set(third, "tilePlates", plates);
            Set(third, "tileNumbers", numbers);
            Set(third, "tileTexts", texts);
            Set(third, "firstAtBatText", Label(part, "FirstAtBat", 16f, 0f, 400f, SubH, 28f, Text, Left, ""));
        }

        // The plate appearances of a batter's day; BroadcastText.Tiles sets their places and widths.
        private static void Tiles(RectTransform parent, float x, float y, float h, Image[] plates, TextMeshProUGUI[] numbers, TextMeshProUGUI[] texts, int first)
        {
            const float size = 25f;
            var row = Box(parent, "Tiles", x, y, CardWidth, h);
            for (int i = 0; i < MaxTiles; i++)
            {
                var tile = Plate(row, "Tile" + (i + 1), 0f, 0f, 120f, h, "White");
                plates[first + i] = tile.GetComponent<Image>();
                numbers[first + i] = Label(tile, "Number", 9f, 0f, size, h, size * 0.8f, Mute, Left, "");
                texts[first + i] = Label(tile, "Result", BroadcastText.TilePad + size * 0.8f, 0f, 80f, h, size, Text, Left, "");
            }
        }

        private static void BuildOutPart(RectTransform under, UdonBehaviour third)
        {
            var part = Plate(under, "Out", 0f, 0f, CardWidth, SubH, "V_red");
            Set(third, "outPart", part.gameObject);
            Set(third, "outText", Label(part, "Result", 24f, 0f, 460f, SubH, 46f, Text, Left, "", true));
            Set(third, "outPitchText", Label(part, "Pitch", 496f, 0f, 460f, SubH, 30f, Text, Right, ""));
        }

        private static void BuildHomeRunPart(RectTransform under, UdonBehaviour third)
        {
            var part = Plate(under, "HomeRun", 0f, 0f, CardWidth, SubH, "V_gold");
            Set(third, "homeRunPart", part.gameObject);
            Set(third, "homeRunText", Label(part, "Result", 24f, 0f, 900f, SubH, 48f, Ink, Left, "", true));
            var flight = Window(part, "Flight", 0f, SubH, CardWidth, FlightH);
            Coloured(flight, "Plate", 0f, 0f, CardWidth, FlightH, Under);
            string[] names = { "DISTANCE", "EXIT VELO", "ANGLE" };
            var values = new TextMeshProUGUI[names.Length];
            const float cell = CardWidth / 3f;
            for (int i = 0; i < names.Length; i++)
            {
                if (i > 0) Coloured(flight, "Line" + i, cell * i, 11f, 1f, 20f, Line);
                Label(flight, names[i], 24f + cell * i, 1f, 120f, FlightH, 22f, Mute, Left, names[i]);
                values[i] = Label(flight, names[i] + "Value", 38f + cell * i + BroadcastRules.TextWidth(names[i]) * 22f, 0f, 150f, FlightH, 29f, Text, Left, "");
            }
            Set(third, "flightTexts", values);
        }

        private static void BuildPitcherPart(RectTransform under, UdonBehaviour third)
        {
            var part = Coloured(under, "Pitcher", 0f, 0f, CardWidth, PitcherH, Under);
            Set(third, "pitcherPart", part.gameObject);
            string[] names = { "PITCHES", "STRIKEOUTS", "WALKS", "HITS", "RUNS" };
            var values = new TextMeshProUGUI[names.Length];
            const float gold = 250f, cell = (CardWidth - gold) / 5f;
            for (int i = 0; i < names.Length; i++)
            {
                values[i] = Label(part, names[i] + "Value", cell * i, 4f, cell, 48f, 46f, Text, Centre, "");
                Label(part, names[i], cell * i, 52f, cell, 24f, 20f, Mute, Centre, names[i]);
            }
            Set(third, "pitcherTexts", values);
            var top = Plate(part, "Top", CardWidth - gold, 0f, gold, PitcherH, "V_gold");
            Label(top, "Label", 20f, 0f, 70f, PitcherH, 24f, Ink, Left, "TOP");
            Set(third, "topSpeedText", Label(top, "Speed", 88f, 0f, 90f, PitcherH, 56f, Ink, Right, ""));
            Label(top, "Unit", 186f, 8f, 56f, PitcherH - 8f, 24f, Ink, Left, "km/h");
        }

        // The name's line opens from the left, the number and the name slide in, the tab comes up from
        // behind it, then the lines under it open.
        private static AnimatorController CardMotion()
        {
            var rect = typeof(RectTransform);
            const string number = "Main/Chip/Number";
            // Where Label puts the two moving lines.
            float numberY = -(2f + (MainH - 3f) / 2f + 72f * 0.4f);
            return Bake("LowerThird", new[] { "In" }, new[] { 1.2f }, new[]
            {
                new Channel("Picture", rect, "m_SizeDelta.x", t => PictureSide * Out(Part(t, 0f, 0.4f))),
                new Channel("Main", rect, "m_SizeDelta.x", t => CardWidth * Out(Part(t, 0f, 0.4f))),
                new Channel(number, rect, "m_AnchoredPosition.y", t => numberY - 90f * (1f - Out(Part(t, 0.08f, 0.35f)))),
                new Channel("Main/Name", rect, "m_AnchoredPosition.x", t => 116f - 46f * (1f - Out(Part(t, 0.14f, 0.4f)))),
                new Channel("Tab", rect, "m_AnchoredPosition.y", t => -TabRise * (1f - Out(Part(t, 0.28f, 0.25f)))),
                // Behind the line it would show where the line is not open yet.
                new Channel("Tab", rect, "m_LocalScale.x", t => t >= 0.28f ? 1f : 0f),
                new Channel("Under", rect, "m_SizeDelta.x", t => CardWidth * Out(Part(t, 0.42f, 0.35f))),
                new Channel("Under/HomeRun/Flight", rect, "m_SizeDelta.x", t => CardWidth * Out(Part(t, 0.75f, 0.25f))),
                new Channel("Bounds/Shadow", typeof(Image), "m_Color.a", t => Part(t, 0.95f, 0.25f)),
            });
        }

        // ---- Steal tag ----

        // On the score bug's two lines, so it stands on what is left of the bug while they are folded.
        private static void BuildTag(RectTransform lines, UdonBehaviour third)
        {
            const float title = 72f, height = 122f;
            var tag = Box(lines, "StealTag", 0f, -height, BugWidth, height);
            // Open to the sides and the top for the shadow, closed towards the bug.
            var window = Window(tag, "Window", -ShadowMargin, -ShadowMargin, BugWidth + ShadowMargin * 2f, height + ShadowMargin);
            var body = Box(window, "Body", ShadowMargin, ShadowMargin, BugWidth, height);
            Shadow(body, 0f, 6f, BugWidth, height - 6f);
            var plate = Plate(body, "Title", 0f, 0f, BugWidth, title, "V_gold");
            Set(third, "tagPlate", plate.GetComponent<Image>());
            Set(third, "tagSprites", Sprites("V_gold", "V_red"));
            Set(third, "tagTitle", Label(plate, "Text", 20f, 0f, 420f, title, 56f, Ink, Left, "", true));
            var under = Coloured(body, "Runner", 0f, title, BugWidth, height - title, Block);
            Set(third, "tagName", Name(under, "Name", 20f, 0f, 280f, height - title, 32f));
            Set(third, "tagRight", Label(under, "Right", 294f, 0f, 150f, height - title, 28f, Gold, Right, ""));
            Set(third, "tag", tag.gameObject);
            var rect = typeof(RectTransform);
            const float width = BugWidth + ShadowMargin * 2f;
            Set(third, "tagMotion", AddAnimator(tag, Bake("StealTag", new[] { "In" }, new[] { 0.7f }, new[]
            {
                new Channel("Window", rect, "m_SizeDelta.x", t => width * Out(Part(t, 0f, 0.4f))),
                new Channel("Window/Body/Title/Text", rect, "m_AnchoredPosition.x", t => 20f - 46f * (1f - Out(Part(t, 0.14f, 0.4f)))),
                new Channel("Window/Body/Runner/Name", rect, "m_AnchoredPosition.x", t => 20f - 46f * (1f - Out(Part(t, 0.24f, 0.4f)))),
            })));
            tag.gameObject.SetActive(false);
        }

        // ---- Parts of cards and boards ----

        private static RectTransform Coloured(RectTransform parent, string name, float x, float y, float w, float h, Color color)
        {
            var rect = Plate(parent, name, x, y, w, h, "White");
            rect.GetComponent<Image>().color = color;
            return rect;
        }

        // A box that shows what is in it as far as a motion has opened it.
        private static RectTransform Window(RectTransform parent, string name, float x, float y, float w, float h)
        {
            var rect = Box(parent, name, x, y, w, h);
            rect.gameObject.AddComponent<RectMask2D>();
            return rect;
        }

        // The shadow of `bounds`, whatever size that is given.
        private static RectTransform StretchedShadow(RectTransform bounds)
        {
            var shadow = Shadow(bounds, 0f, 0f, bounds.sizeDelta.x, bounds.sizeDelta.y);
            shadow.anchorMin = Vector2.zero;
            shadow.anchorMax = Vector2.one;
            shadow.pivot = new Vector2(0.5f, 0.5f);
            shadow.anchoredPosition = Vector2.zero;
            shadow.sizeDelta = Vector2.one * (ShadowMargin * 2f);
            return bounds;
        }
    }
}
