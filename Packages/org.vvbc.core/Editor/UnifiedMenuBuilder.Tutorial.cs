using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Editor
{
    // The tutorial's four control panels (docs/development/tutorial.md), with the Main Menu's own
    // elements. TutorialBuilder puts them into the prefab. Every page of a panel is one object; the
    // place's Behaviour chooses which is on.
    internal static partial class UnifiedMenuBuilder
    {
        internal const float TutorialW = 1280f, TutorialH = 800f;
        private const float TutPad = 36f, TutInner = TutorialW - 2f * TutPad, TutBody = 204f, TutBarY = TutorialH - TutPad - 104f;

        // One panel while it is built.
        internal sealed class TutorialPanel
        {
            internal UdonBehaviour Panel, Station;
            internal RectTransform Screen;
            private readonly List<GameObject> _pages = new List<GameObject>();
            private readonly List<Image> _slotFills = new List<Image>();
            private readonly List<TextMeshProUGUI> _slotTexts = new List<TextMeshProUGUI>();
            private readonly List<GameObject> _slotChecks = new List<GameObject>(), _now = new List<GameObject>(), _rings = new List<GameObject>(),
                _checks = new List<GameObject>(), _notes = new List<GameObject>();
            private readonly List<TextMeshProUGUI> _hints = new List<TextMeshProUGUI>();
            internal readonly List<GameObject> Vr = new List<GameObject>(), Desktop = new List<GameObject>();

            internal TutorialPanel(RectTransform screen, UdonBehaviour panel, UdonBehaviour station, string title, int steps, string saveKey, int againStep)
            {
                Screen = screen;
                Panel = panel;
                Station = station;
                Box(screen, "Background", 0f, 0f, TutorialW, TutorialH, Ground, 24f, true);
                Text(screen, "Title", TutPad, TutPad, 480f, 64f, title, 44f, TextColor);
                var buttons = new GameObject[steps];
                var chosen = new GameObject[steps];
                var checks = new GameObject[steps];
                var numbers = new GameObject[steps];
                const float w = 72f, h = 64f, gap = 10f;
                var line = InLine(screen, "Steps", TutorialW - TutPad - (steps * (w + gap) - gap), TutPad, steps * (w + gap) - gap, h, gap, TextAnchor.UpperRight);
                for (int i = 0; i < steps; i++)
                {
                    var step = Outline(line, "Step" + (i + 1), i * (w + gap), 0f, w, h, 14f, Ground);
                    Wide(step, w);
                    chosen[i] = Chosen(step.transform, w, h, 14f).gameObject;
                    numbers[i] = Text(step.transform, "Number", 0f, 0f, w, h, (i + 1).ToString(), 32f, TextColor, TextAlignmentOptions.Center).gameObject;
                    var check = IconImage(step.transform, "Check", (w - 36f) / 2f, (h - 36f) / 2f, 36f, CheckIcon);
                    check.color = GoodText;
                    checks[i] = check.gameObject;
                    // As before the first step: what a client shows until the panel started.
                    chosen[i].SetActive(i == 0);
                    check.gameObject.SetActive(false);
                    var button = step.gameObject.AddComponent<Button>();
                    Veil(button, w, h, 14f, Ground);
                    OnClick(button, panel, "_Step" + (i + 1));
                    buttons[i] = step.gameObject;
                }
                Set(panel, "saveKey", saveKey);
                Set(panel, "stepCount", steps);
                Set(panel, "againStep", againStep);
                Set(panel, "station", station);
                Set(panel, "stepButtons", buttons);
                Set(panel, "stepChosen", chosen);
                Set(panel, "stepChecks", checks);
                Set(panel, "stepNumbers", numbers);
                Set(panel, "slotColor", ChosenColor);
                Set(panel, "emptyColor", Ground);
                Set(panel, "slotInk", TextColor);
                Set(panel, "emptyInk", OffText);
            }

            internal int Index { get { return _pages.Count - 1; } }

            // A new page under the head, with its one sentence.
            internal RectTransform Page(string name, string ask, out TextMeshProUGUI asked, float askY = AskY)
            {
                var page = Area(Screen, name, 0f, 0f, TutorialW, TutorialH);
                _pages.Add(page.gameObject);
                for (int i = 0; i < TutorialPanelBehaviour.SlotCount; i++) { _slotFills.Add(null); _slotTexts.Add(null); _slotChecks.Add(null); }
                for (int i = 0; i < TutorialPanelBehaviour.TodoCount; i++) { _now.Add(null); _rings.Add(null); _checks.Add(null); _notes.Add(null); }
                _hints.Add(null);
                asked = Text(page, "Ask", TutPad, askY, TutInner, 60f, ask, 46f, TextColor);
                return page;
            }

            internal RectTransform Page(string name, string ask, float askY = AskY) { return Page(name, ask, out _, askY); }

            // The only button of a step: go on without doing it.
            internal void Bar(RectTransform page, string text, string eventName)
            {
                Flat(page, "Bar", TutPad, TutBarY, TutInner, 104f, text, Look.Plain, Panel, eventName, 34f);
            }

            // Again beside the way on.
            internal void DoneBar(RectTransform page, string next)
            {
                Flat(page, "Again", TutPad, TutBarY, 300f, 104f, "@tut.again", Look.Plain, Panel, "_Again", 34f);
                Flat(page, "Next", TutPad + 324f, TutBarY, TutInner - 324f, 104f, next, Look.Main, Panel, "_Next", TextMain);
            }

            // The three balls.
            internal void Slots(RectTransform page, float y, float h, float x = TutPad, float w = TutInner)
            {
                const float gap = 16f;
                int first = Index * TutorialPanelBehaviour.SlotCount, count = TutorialPanelBehaviour.SlotCount;
                float cell = (w - gap * (count - 1)) / count;
                for (int i = 0; i < count; i++)
                {
                    var frame = Outline(page, "Ball" + (i + 1), x + i * (cell + gap), y, cell, h, 16f, Ground);
                    _slotFills[first + i] = frame.transform.Find("Fill").GetComponent<Image>();
                    _slotTexts[first + i] = Text(frame.transform, "Value", 8f, 0f, cell - 16f, h, (i + 1).ToString(), 48f, OffText, TextAlignmentOptions.Center);
                    var check = IconImage(frame.transform, "Check", (cell - 60f) / 2f, (h - 60f) / 2f, 60f, CheckIcon);
                    check.color = GoodText;
                    check.gameObject.SetActive(false);
                    _slotChecks[first + i] = check.gameObject;
                }
            }

            // Why it does not work, in the gap under the sentence.
            internal void Hint(RectTransform page, float y)
            {
                _hints[Index] = Text(page, "Hint", TutPad, y, TutInner, 48f, "", 38f, AccentText);
            }

            private void Mark(RectTransform parent, int entry, float x, float y, float side)
            {
                int at = Index * TutorialPanelBehaviour.TodoCount + entry;
                var ring = PictureImage(parent, "Ring", x, y, side, side, "TutorialRing");
                ring.color = AccentColor;
                var check = IconImage(parent, "Check", x, y, side, CheckIcon);
                check.color = GoodText;
                check.gameObject.SetActive(false);
                _rings[at] = ring.gameObject;
                _checks[at] = check.gameObject;
            }

            // A row of a card with its mark, a note shown only while it is the one to do, and maybe a value.
            internal void TodoRow(Card card, int entry, string text, float h, string note = null, string value = null, float size = TextRow, bool opensMenu = false)
            {
                int at = Index * TutorialPanelBehaviour.TodoCount + entry;
                var row = card.Row("Todo" + (entry + 1), h);
                var now = Box(row, "Now", 2f, 2f, card.W - 4f, h - 4f, ButtonColor, CardRadius - 2f);
                now.color = new Color(ButtonColor.r, ButtonColor.g, ButtonColor.b, 0.6f);
                _now[at] = now.gameObject;
                Mark(row, entry, 22f, (h - 42f) / 2f, 42f);
                float w = card.W - 82f - 20f, nameW = value == null ? w : w * 0.5f;
                bool two = note != null || opensMenu;
                // Beside each other: the name in the middle of the row, or above its note.
                Text(row, "Name", 82f, two ? h / 2f - 44f : 0f, nameW, two ? 44f : h, text, size, TextColor);
                if (value != null) Text(row, "Value", 82f + nameW, 0f, w - nameW, h, value, size - 2f, SubText, TextAlignmentOptions.MidlineRight);
                if (!two) return;
                var notes = Area(row, "Note", 82f, h / 2f, w, 38f);
                _notes[at] = notes.gameObject;
                if (!opensMenu) { Text(notes, "Text", 0f, 0f, w, 38f, note, TextSub, SubText); return; }
                Vr.Add(Text(notes, "Vr", 0f, 0f, w, 38f, "@tut.flick", TextSub, SubText).gameObject);
                Desktop.Add(Text(notes, "Desktop", 0f, 0f, w, 38f, "@tut.tabKey", TextSub, SubText).gameObject);
            }

            // Pictures side by side, each with what it says; marked ones are the page's steps.
            internal float Pictures(RectTransform page, float y, bool marked, params (string picture, string text)[] parts)
            {
                float h = marked ? 340f : 276f;
                var frame = Outline(page, "How", TutPad, y, TutInner, h, CardRadius, CardColor);
                const float gap = 20f;
                float cell = (TutInner - 40f - gap * (parts.Length - 1)) / parts.Length;
                for (int i = 0; i < parts.Length; i++)
                {
                    var part = Area(frame.transform, "Part" + (i + 1), 20f + i * (cell + gap), 24f, cell, h - 48f);
                    Drawing(part, "Picture", cell / 2f, 0f, 150f, parts[i].picture);
                    var text = Text(part, "Text", 0f, 158f, cell, 76f, parts[i].text, TextRow, TextColor, TextAlignmentOptions.Center);
                    text.enableWordWrapping = true;
                    if (marked) Mark(part, i, (cell - 48f) / 2f, 244f, 48f);
                }
                return y + h;
            }

            internal void Finish()
            {
                Set(Panel, "pages", _pages.ToArray());
                Set(Panel, "slotFills", _slotFills.ToArray());
                Set(Panel, "slotTexts", _slotTexts.ToArray());
                Set(Panel, "slotChecks", _slotChecks.ToArray());
                Set(Panel, "todoNow", _now.ToArray());
                Set(Panel, "todoRings", _rings.ToArray());
                Set(Panel, "todoChecks", _checks.ToArray());
                Set(Panel, "todoNotes", _notes.ToArray());
                Set(Panel, "hints", _hints.ToArray());
                Set(Panel, "vrTexts", Vr.ToArray());
                Set(Panel, "desktopTexts", Desktop.ToArray());
                // What a client sees before its Behaviours start.
                for (int i = 1; i < _pages.Count; i++) _pages[i].SetActive(false);
            }
        }

        // ---- The clubhouse's guide ----

        internal const float GuideW = 1380f, GuideH = 900f;

        // The board in front of the way to the field: the language, where the tutorial is, and SKIP.
        internal static void BuildTutorialGuideBoard(RectTransform screen, UdonBehaviour guide)
        {
            const float pad = 56f, inner = GuideW - 2f * pad;
            Box(screen, "Background", 0f, 0f, GuideW, GuideH, Ground, 1f, true);
            // First, and in each language's own words: for a reader of none of the others.
            string[] names = { "Japanese", "English", "Korean" }, pictures = { "FlagJapan", "FlagUnitedStates", "FlagKorea" };
            const float langGap = 20f, langW = (inner - 2f * langGap) / 3f, langH = 112f;
            var marks = new GameObject[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                var part = Box(screen, names[i], pad + i * (langW + langGap), 40f, langW, langH, ButtonColor, ButtonRadius);
                var mark = Chosen(part.transform, langW, langH, ButtonRadius);
                PictureImage(part.transform, "Flag", 36f, (langH - 60f) / 2f, 90f, 60f, pictures[i]);
                Text(part.transform, "Label", 150f, 0f, langW - 166f, langH, "@tut.lang" + names[i], 46f, TextColor);
                var button = part.gameObject.AddComponent<Button>();
                Veil(button, langW, langH, ButtonRadius, ButtonColor);
                OnClick(button, guide, "_" + names[i]);
                marks[i] = mark.gameObject;
                // As before the saved choice is read: English.
                marks[i].SetActive(i == 1);
            }
            Set(guide, "languageMarks", marks);
            Text(screen, "Title", pad, 180f, inner, 92f, "@tut.guideTitle", 64f, TextColor);
            Text(screen, "Text", pad, 284f, inner, 60f, "@tut.guideText", 38f, SubText);
            var way = Box(screen, "Way", pad, 376f, inner, 224f, AccentColor, CardRadius);
            Text(way.transform, "Text", 48f, 0f, inner - 330f, 224f, "@tut.guideWay", 64f, OnAccentColor);
            IconImage(way.transform, "Arrow", inner - 232f, 22f, 180f, GuideArrow).color = OnAccentColor;
            Flat(screen, "Skip", pad, 640f, inner, 124f, "@tut.guideSkip", Look.Plain, guide, "_Skip", 46f);
            Text(screen, "Note", pad, 784f, inner, 60f, "@tut.guideNote", 32f, SubText, TextAlignmentOptions.Center);
        }

        private const string GuideArrow = Icons + "NextArrow.svg", RouteArrow = Icons + "Next.svg";

        // An arrow of the route on a canvas that lies on the floor, `degrees` from its right.
        internal static void RouteMark(Transform canvas, int index, Vector2 at, float degrees, float side)
        {
            var mark = IconImage(canvas, "Arrow" + index, 0f, 0f, side, RouteArrow);
            mark.color = AccentColor;
            var rect = mark.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = at;
            rect.localRotation = Quaternion.Euler(0f, 0f, degrees);
        }

        // ---- Parts ----

        // A rounded rectangle in a thin grey frame; "Fill" is its inside.
        private static Image Outline(Transform parent, string name, float x, float y, float w, float h, float radius, Color fill)
        {
            var frame = Box(parent, name, x, y, w, h, LineColor, radius);
            Box(frame.transform, "Fill", 2f, 2f, w - 4f, h - 4f, fill, radius - 2f);
            return frame;
        }

        // A picture h high about the centre x, as wide as it is drawn.
        private static Image Drawing(Transform parent, string name, float centre, float y, float h, string picture)
        {
            var size = Picture(picture).rect.size;
            float w = h * size.x / size.y;
            return PictureImage(parent, name, centre - w / 2f, y, w, h, picture);
        }

        private static readonly string[] TutCategories = { "category.home", "category.match", "category.prepare", "category.practice", "category.umpire", "category.settings" };
        private static readonly string[] TutTabs = { "page.glove", "page.pitchTypes", "page.perks", "page.bat", "page.throwing" };
        private static readonly float[] TutTabW = { 100f, 118f, 70f, 84f, 148f };

        // A part of the small menu; the one to press has a yellow frame.
        private static RectTransform Tiny(Transform parent, string name, float x, float y, float w, float h, string text, Color fill, bool press,
            Color ink, float size = TextMin, TextAlignmentOptions align = TextAlignmentOptions.Center)
        {
            var part = Box(parent, name, x, y, w, h, press ? AccentText : fill, 12f);
            if (press) Box(part.transform, "Fill", 4f, 4f, w - 8f, h - 8f, fill, 9f);
            float pad = align == TextAlignmentOptions.Center ? 6f : 14f;
            if (text != "")
            {
                var label = Text(part.transform, "Label", pad, 0f, w - 2f * pad, h, text, size, ink, align);
                // A picture of the menu, not a text to read by itself.
                label.fontSizeMin = 18f;
            }
            return part.rectTransform;
        }

        // The real menu, small: the category and the page to press. Returns the page's area.
        private static RectTransform SmallMenu(RectTransform page, int tab, out float w)
        {
            const float x = TutPad + 490f, h = 412f;
            float all = TutInner - 490f;
            var frame = Box(page, "SmallMenu", x, TutBody, all, h, OffText, CardRadius);
            Box(frame.transform, "Fill", 2f, 2f, all - 4f, h - 4f, TrackColor, CardRadius - 2f);
            for (int i = 0; i < TutCategories.Length; i++)
                Tiny(frame.transform, "Category" + (i + 1), 16f, 16f + i * 64f, 142f, 58f, "@" + TutCategories[i], i == 2 ? ChosenColor : CardColor, i == 2,
                    i == 2 ? TextColor : SubText, TextMin, TextAlignmentOptions.MidlineLeft);
            w = all - 16f - 142f - 12f - 16f;
            var host = Area(frame.transform, "Page", 170f, 16f, w, h - 32f);
            float wide = (w - 4f * 4f) / TutTabW.Sum(), at = 0f;
            for (int i = 0; i < TutTabs.Length; i++)
            {
                float tabW = TutTabW[i] * wide;
                Tiny(host, "Tab" + (i + 1), at, 0f, tabW, 58f, "@" + TutTabs[i], i == tab ? ChosenColor : CardColor, i == tab, i == tab ? TextColor : SubText);
                at += tabW + 4f;
            }
            return Area(host, "Body", 0f, 70f, w, h - 32f - 70f);
        }

        private static Card TodoCard(RectTransform page) { return Card.At(page, "Todo", TutPad, TutBody, 470f); }

        // A read-only row: what it is, and where it is changed.
        private static void LaterRow(Card card, string name, string text, string where, float h)
        {
            var row = card.Row(name, h);
            float w = card.W - 2f * RowPad;
            Text(row, "Name", RowPad, 0f, w * 0.46f - 12f, h, text, 34f, TextColor);
            Text(row, "Value", RowPad + w * 0.46f, 0f, w * 0.54f, h, where, TextRow, TextColor, TextAlignmentOptions.MidlineRight);
        }

        private static float Later(RectTransform page, float y, float h, params (string text, string where)[] rows)
        {
            Heading(page, "LaterTitle", TutPad, y, TutInner, "@tut.later");
            var card = Card.At(page, "Later", TutPad, y + HeadingH + 6f, TutInner);
            for (int i = 0; i < rows.Length; i++) LaterRow(card, "Row" + (i + 1), rows[i].text, rows[i].where, h);
            return card.End() - CardGap;
        }

        private static void Boost(RectTransform page, float y) { Text(page, "Boost", TutPad + RowPad, y, TutInner - RowPad, 44f, "@tut.boost", TextButton, SubText); }

        // ---- Fielding ----

        internal static void BuildTutorialFielding(TutorialPanel p)
        {
            FieldingMenu(p, true);
            FieldingMenu(p, false);

            var glove = p.Page("Glove", "@tut.f2");
            var todo = TodoCard(glove);
            p.TodoRow(todo, 0, "@tut.openMenu", 103f, null, null, TextRow, true);
            p.TodoRow(todo, 1, "@tut.pathGlove", 103f);
            p.TodoRow(todo, 2, "@tut.f2Position", 103f, "@tut.f2Hand");
            p.TodoRow(todo, 3, "@tut.f2Save", 103f, "@tut.f2Grab");
            todo.End();
            var body = SmallMenu(glove, 0, out float w);
            Tiny(body, "Row1", 0f, 0f, w, 70f, "", CardColor, false, TextColor);
            var press = Tiny(body, "Position", 0f, 82f, w, 76f, "@tut.f2Row", ButtonColor, true, TextColor, 30f, TextAlignmentOptions.MidlineLeft);
            IconImage(press, "Arrow", w - 48f, 23f, 30f, ChevronIcon).color = SubText;
            Tiny(body, "Row3", 0f, 170f, w, 48f, "", CardColor, false, TextColor);
            Tiny(body, "Row4", 0f, 230f, w * 0.7f, 48f, "", CardColor, false, TextColor);
            p.Bar(glove, "@tut.keep", "_Keep");

            var take = p.Page("Catch", "@tut.f3");
            var how = Outline(take, "How", TutPad, TutBody, TutInner, 264f, CardRadius, CardColor);
            Drawing(how.transform, "Picture", TutInner / 2f, 22f, 220f, "TutorialCatch");
            p.Slots(take, TutBody + 286f, 116f);
            p.Hint(take, HintY);
            p.Bar(take, "@tut.skip", "_Skip");

            // Free grip: the base; held: the player. Then the two for the setting that swaps them.
            Throwing(p, "Base", "@tut.f4", ("TutorialTake", "@tut.take"), ("TutorialAimBase", "@tut.aimBase"), ("TutorialThrow", "@tut.swing"));
            Throwing(p, "Player", "@tut.f5", ("TutorialGrip", "@tut.grip"), ("TutorialAimPlayer", "@tut.markPlayer"), ("TutorialThrow", "@tut.throwHeld"));
            Throwing(p, "BaseHeld", "@tut.f4Held", ("TutorialGrip", "@tut.grip"), ("TutorialAimBase", "@tut.markBase"), ("TutorialThrow", "@tut.throwHeld"));
            Throwing(p, "PlayerFree", "@tut.f5Free", ("TutorialTake", "@tut.take"), ("TutorialAimPlayer", "@tut.aimPlayer"), ("TutorialThrow", "@tut.swing"));

            var done = p.Page("Done", "@=TutorialFielding.Done", out var ask);
            p.Slots(done, TutBody - 8f, 96f);
            float y = Later(done, TutBody + 96f, 74f, ("@tut.glove", "@tut.laterGlove"), ("@tut.gripAim", "@tut.laterThrowing"));
            Boost(done, y + 8f);
            p.DoneBar(done, "@tut.nextBatting");
            var next = done.Find("Next/Label").GetComponent<TextMeshProUGUI>();
            // A desktop player goes on to the perks.
            p.Vr.Add(next.gameObject);
            var other = Text(done.Find("Next"), "LabelDesktop", 12f, 0f, TutInner - 324f - 24f, 104f, "@tut.nextPerks", TextMain, OnAccentColor, TextAlignmentOptions.Center);
            p.Desktop.Add(other.gameObject);
            Set(p.Station, "panel", p.Panel);
            Set(p.Station, "doneAsk", ask);
        }

        // The sentence under the head, and the hint between it and the cards.
        private const float AskY = 98f, HintY = 154f;

        private static void FieldingMenu(TutorialPanel p, bool vr)
        {
            var page = p.Page(vr ? "Menu" : "MenuDesktop", vr ? "@tut.f1" : "@tut.f1Desktop");
            var how = Outline(page, "How", TutPad, TutBody, TutInner, 236f, CardRadius, CardColor);
            if (vr) Drawing(how.transform, "Stick", 420f, 8f, 220f, "TutorialMenuStick");
            else
            {
                var key = Box(how.transform, "Key", 325f, 53f, 190f, 130f, AccentText, 22f);
                Box(key.transform, "Fill", 6f, 6f, 178f, 118f, CardColor, 17f);
                Text(key.transform, "Label", 6f, 0f, 178f, 130f, "Tab", 60f, TextColor, TextAlignmentOptions.Center);
            }
            IconImage(how.transform, "Then", TutInner / 2f - 28f, 90f, 56f, ChevronIcon).color = SubText;
            Drawing(how.transform, "Menu", 800f, 8f, 220f, "TutorialMenu");
            var todo = Card.At(page, "Todo", TutPad, TutBody + 256f, TutInner);
            p.TodoRow(todo, 0, "@tut.f1Open", 78f, null, vr ? "@tut.f1Where" : "@tut.f1Anywhere", 34f);
            p.TodoRow(todo, 1, "@tut.f1Close", 78f, null, null, 34f);
            todo.End();
            p.Bar(page, "@tut.skip", "_Skip");
        }

        private static void Throwing(TutorialPanel p, string name, string ask, params (string, string)[] parts)
        {
            var page = p.Page(name, ask);
            float y = p.Pictures(page, TutBody, false, parts);
            p.Slots(page, y + 20f, 116f);
            p.Hint(page, HintY);
            p.Bar(page, "@tut.skip", "_Skip");
        }

        // ---- Batting ----

        // What a desktop player finds at the two places that need VR.
        private static void DesktopPage(TutorialPanel p)
        {
            var page = p.Page("Desktop", "@tut.vrOnly");
            var card = Card.At(page, "Places", TutPad, TutBody, TutInner);
            void Place(string icon, string number, string name)
            {
                var row = card.Row("Place" + number, 152f);
                IconImage(row, "Icon", 48f, 40f, 72f, icon).color = AccentColor;
                Text(row, "Number", 148f, 0f, 60f, 152f, number, 52f, AccentText);
                Text(row, "Name", 208f, 0f, 800f, 152f, name, 44f, TextColor);
            }
            Place(MenuIconFolder + "Glove.svg", "1", "@tut.fielding");
            Place(MenuIconFolder + "CategoryPerks.svg", "4", "@tut.perks");
            card.End();
        }

        internal static void BuildTutorialBatting(TutorialPanel p)
        {
            var stepIn = p.Page("StepIn", "@tut.b1");
            p.Pictures(stepIn, TutBody, true, ("TutorialFeet", "@tut.b1Feet"), ("TutorialBat", "@tut.b1Switch"), ("TutorialHold", "@tut.b1Hold"));
            p.Bar(stepIn, "@tut.skip", "_Skip");

            var grip = p.Page("Grip", "@tut.b2");
            var now = new GameObject[2];
            var checks = new GameObject[2];
            GripCard(grip, 0, "TutorialFree", "@tut.free", "@tut.freeText", now, checks);
            GripCard(grip, 1, "TutorialLocked", "@tut.locked", "@tut.lockedText", now, checks);
            p.Bar(grip, "@tut.skip", "_Skip");

            var hit = p.Page("Hit", "@tut.b3");
            p.Hint(hit, TutBody - 16f);
            p.Slots(hit, TutBody + 48f, 230f);
            p.Bar(hit, "@tut.skip", "_Skip");

            var done = p.Page("Done", "@=TutorialBatting.Done", out var ask);
            p.Slots(done, TutBody, 130f);
            float y = Later(done, TutBody + 150f, 84f, ("@tut.batGrip", "@tut.batGripHow"));
            Boost(done, y + 14f);
            p.DoneBar(done, "@tut.nextPitching");
            DesktopPage(p);
            Set(p.Station, "panel", p.Panel);
            Set(p.Station, "doneAsk", ask);
            Set(p.Station, "gripNow", now);
            Set(p.Station, "gripChecks", checks);
        }

        // One of the two ways to hold the bat, lit while it is held so.
        private static void GripCard(RectTransform page, int index, string picture, string name, string text, GameObject[] now, GameObject[] checks)
        {
            const float w = (TutInner - 24f) / 2f, h = 412f;
            var card = Outline(page, index == 0 ? "Free" : "Locked", TutPad + index * (w + 24f), TutBody, w, h, CardRadius, CardColor);
            now[index] = Chosen(card.transform, w, h, CardRadius).gameObject;
            now[index].SetActive(false);
            Text(card.transform, "Name", 24f, 16f, w - 48f, 60f, name, 44f, TextColor, TextAlignmentOptions.Center);
            Drawing(card.transform, "Picture", w / 2f, 80f, 200f, picture);
            var says = Text(card.transform, "Text", 28f, 288f, w - 56f, 104f, text, TextRow, TextColor, TextAlignmentOptions.Center);
            says.enableWordWrapping = true;
            var check = IconImage(card.transform, "Check", w - 72f, 22f, 48f, CheckIcon);
            check.color = GoodText;
            check.gameObject.SetActive(false);
            checks[index] = check.gameObject;
        }

        // ---- Pitching ----

        internal static void BuildTutorialPitching(TutorialPanel p)
        {
            var plate = p.Page("Plate", "@tut.p1");
            float y = p.Pictures(plate, TutBody, false, ("TutorialPlateGrab", "@tut.p1Grab"), ("TutorialPlateMove", "@tut.p1Move"), ("TutorialPlateHold", "@tut.p1Hold"));
            var reset = Card.At(plate, "Reset", TutPad, y + 24f, TutInner);
            LaterRow(reset, "Reset", "@tut.p1Reset", "@tut.laterThrowing", 84f);
            reset.End();
            p.Bar(plate, "@tut.keep", "_Keep");

            var straight = p.Page("Straight", "@tut.p2");
            y = p.Pictures(straight, TutBody, false, ("TutorialTake", "@tut.take"), ("TutorialPlateThrow", "@tut.p2Swing"));
            p.Slots(straight, y + 20f, 116f);
            p.Hint(straight, HintY);
            p.Bar(straight, "@tut.skip", "_Skip");

            var slot = p.Page("Slot", "@tut.p3");
            var todo = TodoCard(slot);
            p.TodoRow(todo, 0, "@tut.p3Off", 103f, "@tut.p3OffWhy");
            p.TodoRow(todo, 1, "@tut.openMenu", 103f, null, null, TextRow, true);
            p.TodoRow(todo, 2, "@tut.pathPitchTypes", 103f);
            p.TodoRow(todo, 3, "@tut.p3Slot", 103f);
            todo.End();
            var body = SmallMenu(slot, 1, out float w);
            float half = (w - 10f) / 2f;
            SlotTile(body, 0, "1", "@pitch.FF", half, false);
            SlotTile(body, 1, "2", "@pitch.SL", half, true);
            string[] types = { "FC", "SL", "ST", "CU", "FS" };
            for (int i = 0; i < types.Length; i++)
                Tiny(body, "Type" + types[i], half + 10f, i * 62f, half, 56f, "@pitch." + types[i], ButtonColor, types[i] == "ST", TextColor, 25f, TextAlignmentOptions.MidlineLeft);
            p.Bar(slot, "@tut.keep", "_Keep");

            var typeTexts = new TextMeshProUGUI[2];
            var cells = new GameObject[9];
            var choose = p.Page("Choose", "@=TutorialPitching.Choose", out var chooseAsk);
            var steps = Card.At(choose, "Steps", TutPad, TutBody, TutInner - 444f);
            typeTexts[0] = ChooseRow(p, steps, 0, "TutorialStick", "@tut.p4Stick");
            var placeText = ChooseRow(p, steps, 1, "TutorialTrigger", "@tut.p4Trigger");
            steps.End();
            Zone(choose, cells);
            p.Bar(choose, "@tut.skip", "_Skip");

            var breaking = p.Page("Breaking", "@=TutorialPitching.Breaking", out var breakingAsk);
            const float palmW = 420f, leftW = TutInner - palmW - 24f;
            var told = Card.At(breaking, "Told", TutPad, TutBody, leftW);
            typeTexts[1] = ReadRow(told, "Type", "@tut.type", 64f, 0.25f);
            typeTexts[1].fontSizeMax = 34f;
            var palmText = ResultRow(told, "Palm", "@tut.p5Palm");
            var timingText = ResultRow(told, "Timing", "@tut.p5Timing");
            y = told.End();
            p.Slots(breaking, y, 88f, TutPad, leftW);
            Text(breaking, "Rule", TutPad + 8f, y + 92f, leftW - 8f, 40f, "@tut.p5Rule", TextSub, SubText);
            var assist = Text(breaking, "Assist", TutPad + 8f, y + 130f, leftW - 8f, 36f, "@tut.p5Assist", TextSub, SubText);
            assist.gameObject.SetActive(false);
            PalmCard(p, breaking, TutorialW - TutPad - palmW, palmW);
            p.Hint(breaking, HintY);
            p.Bar(breaking, "@tut.skip", "_Skip");

            var done = p.Page("Done", "@=TutorialPitching.Done", out var doneAsk);
            p.Slots(done, TutBody - 14f, 78f);
            y = Later(done, TutBody + 72f, 68f, ("@tut.type", "@tut.laterPitchTypes"), ("@tut.plate", "@tut.plateHow"), ("@tut.plateReset", "@tut.laterThrowing"));
            Boost(done, y + 4f);
            p.DoneBar(done, "@tut.nextPerks");
            DesktopPage(p);
            Set(p.Station, "panel", p.Panel);
            Set(p.Station, "chooseAsk", chooseAsk);
            Set(p.Station, "breakingAsk", breakingAsk);
            Set(p.Station, "doneAsk", doneAsk);
            Set(p.Station, "typeTexts", typeTexts);
            Set(p.Station, "placeText", placeText);
            Set(p.Station, "palmText", palmText);
            Set(p.Station, "timingText", timingText);
            Set(p.Station, "assistNote", assist.gameObject);
            Set(p.Station, "plainColor", TextColor);
            Set(p.Station, "goodColor", GoodText);
            Set(p.Station, "fixColor", AccentText);
            Set(p.Station, "zoneCells", cells);
        }

        // What one part of the release was like, with what comes of it: two lines.
        private static TextMeshProUGUI ResultRow(Card card, string name, string text)
        {
            const float h = 88f, nameW = 170f;
            var row = card.Row(name, h);
            Text(row, "Name", RowPad, 0f, nameW - 12f, h, text, 30f, SubText);
            var value = Text(row, "Value", RowPad + nameW, 0f, card.W - 2f * RowPad - nameW, h, "-", 32f, TextColor);
            value.enableWordWrapping = true;
            return value;
        }

        // The palm from above, the catcher at the top: the good range, the ideal, and the last pitch.
        private static void PalmCard(TutorialPanel p, RectTransform page, float x, float w)
        {
            const float h = TutBarY - TutBody - 16f, side = 236f, top = 98f;
            var card = Outline(page, "Palm", x, TutBody, w, h, CardRadius, CardColor);
            var ask = Text(card.transform, "Ask", 16f, 6f, w - 32f, 84f, "", 30f, TextColor, TextAlignmentOptions.Center);
            ask.enableWordWrapping = true;
            var above = Text(card.transform, "Above", 12f, top + 6f, 104f, 72f, "@tut.p5Above", TextMin, SubText, TextAlignmentOptions.TopLeft);
            above.enableWordWrapping = true;
            above.fontSizeMin = 18f;
            Text(card.transform, "Catcher", w - 112f, top, 100f, 36f, "@tut.p5Catcher", TextMin, SubText, TextAlignmentOptions.MidlineRight).fontSizeMin = 18f;

            var view = Turning(card.transform, "View", (w - side) / 2f, top, side);
            Image Layer(string name, string picture, Color color)
            {
                var rect = Turning(view, name, 0f, 0f, side);
                var image = rect.gameObject.AddComponent<Image>();
                image.sprite = Picture(picture);
                image.raycastTarget = false;
                image.color = color;
                return image;
            }
            var range = Layer("Range", "TutorialPalmRange", new Color(GoodText.r, GoodText.g, GoodText.b, 0.3f));
            range.type = Image.Type.Filled;
            range.fillMethod = Image.FillMethod.Radial360;
            range.fillOrigin = (int)Image.Origin360.Top;
            range.fillClockwise = true;
            var ideal = Turning(view, "Ideal", 0f, 0f, side);
            var hand = Layer("Hand", "TutorialPalmHand", Color.white);
            var arrow = Layer("Arrow", "TutorialPalmArrow", AccentColor);
            hand.transform.SetParent(ideal, false);
            arrow.transform.SetParent(ideal, false);
            var thrown = Layer("Thrown", "TutorialPalmArrow", AccentText);
            thrown.gameObject.SetActive(false);
            var guide = Text(card.transform, "Guide", 12f, top + side + 6f, w - 24f, h - top - side - 12f, "@tut.p5Guide", TextSub, SubText, TextAlignmentOptions.Center);
            guide.enableWordWrapping = true;
            Set(p.Station, "palmAsk", ask);
            Set(p.Station, "palmView", view);
            Set(p.Station, "palmRange", range);
            Set(p.Station, "palmIdeal", ideal);
            Set(p.Station, "palmThrown", thrown);
        }

        // A square that turns about its middle.
        private static RectTransform Turning(Transform parent, string name, float x, float y, float side)
        {
            var rect = Area(parent, name, x, y, side, side);
            var middle = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition += Vector2.Scale(middle - rect.pivot, rect.sizeDelta);
            rect.pivot = middle;
            return rect;
        }

        // The short verdict at the release plate, read only (no pointer): the Behaviour moves it there.
        internal static void BuildPitchVerdict(Transform root, UdonBehaviour station)
        {
            const float w = 720f, h = 92f, unit = 0.0007f;
            var go = new GameObject("Verdict", typeof(RectTransform));
            go.transform.SetParent(root, false);
            go.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(w, h);
            rect.localScale = Vector3.one * unit;
            Box(rect, "Background", 0f, 0f, w, h, Ground, 20f);
            var text = Text(rect, "Text", 16f, 0f, w - 32f, h, "", 46f, TextColor, TextAlignmentOptions.Center);
            Set(station, "verdict", rect);
            Set(station, "verdictText", text);
            go.SetActive(false);
        }

        // What points at a thing in the room: a word, an arrow that bobs over the canvas's centre and,
        // around it, a ring that spreads. Read only; its Animator moves it (TutorialBuilder.MarkMotion).
        internal const float MarkArrowTop = 126f, MarkArrowBob = 18f;

        internal static GameObject BuildMark(Transform root, string name, string text, float unit, bool ring, RuntimeAnimatorController motion)
        {
            const float w = 520f, h = 900f, label = 92f, arrowW = 110f, arrowH = 120f, side = 300f;
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(root, false);
            go.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(w, h);
            rect.localScale = Vector3.one * unit;
            Image Part(string part, float x, float y, float partW, float partH, string picture)
            {
                var image = PictureImage(rect, part, x, y, partW, partH, picture);
                image.color = AccentText;
                return image;
            }
            if (ring)
            {
                var around = (RectTransform)Part("Ring", (w - side) / 2f, (h - side) / 2f, side, side, "TutorialMarkRing").transform;
                around.anchoredPosition += Vector2.Scale(new Vector2(0.5f, 0.5f) - around.pivot, around.sizeDelta);
                around.pivot = new Vector2(0.5f, 0.5f);
            }
            Part("Arrow", (w - arrowW) / 2f, MarkArrowTop, arrowW, arrowH, "TutorialMarkArrow");
            Box(rect, "Background", 0f, 0f, w, label, Ground, 20f);
            Text(rect, "Text", 16f, 0f, w - 32f, label, text, 50f, TextColor, TextAlignmentOptions.Center);
            var animator = go.AddComponent<Animator>();
            animator.runtimeAnimatorController = motion;
            animator.applyRootMotion = false;
            // A canvas has no renderer to be culled by; the object is off unless it is needed.
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            go.SetActive(false);
            return go;
        }

        private static void SlotTile(RectTransform body, int index, string number, string text, float w, bool press)
        {
            var tile = Tiny(body, "Slot" + number, 0f, index * 72f, w, 64f, "", press ? ChosenColor : CardColor, press, TextColor);
            Text(tile, "Number", 14f, 0f, 26f, 64f, number, TextButton, AccentText);
            Text(tile, "Label", 42f, 0f, w - 52f, 64f, text, TextSub, TextColor).fontSizeMin = 18f;
        }

        // A control and what it has chosen, with its mark.
        private static TextMeshProUGUI ChooseRow(TutorialPanel p, Card card, int entry, string picture, string text)
        {
            const float h = 206f;
            p.TodoRow(card, entry, "", h);
            var row = card.Root.Find("Todo" + (entry + 1));
            Drawing(row, "Picture", 172f, 28f, 150f, picture);
            var says = Text(row, "Text", 270f, 24f, card.W - 300f, 96f, text, 34f, TextColor);
            says.enableWordWrapping = true;
            return Text(row, "Chosen", 270f, 124f, card.W - 300f, 52f, "-", 34f, AccentColor);
        }

        // The zone as the pitcher sees it.
        private static void Zone(RectTransform page, GameObject[] cells)
        {
            const float w = 420f, h = 412f, cell = 116f, gap = 8f;
            var frame = Outline(page, "Zone", TutorialW - TutPad - w, TutBody, w, h, CardRadius, CardColor);
            float left = (w - 3f * cell - 2f * gap) / 2f, top = (h - 3f * cell - 2f * gap) / 2f;
            for (int i = 0; i < 9; i++)
            {
                var box = Box(frame.transform, "Cell" + (i + 1), left + i % 3 * (cell + gap), top + i / 3 * (cell + gap), cell, cell, ButtonColor, 10f);
                cells[i] = Chosen(box.transform, cell, cell, 10f).gameObject;
                cells[i].SetActive(false);
                Text(box.transform, "Number", 0f, 0f, cell, cell, (i + 1).ToString(), 34f, TextColor, TextAlignmentOptions.Center);
            }
        }

        // ---- Perks ----

        private static readonly (string icon, string points)[] FielderWeak = { ("Control", "+5"), ("PitchSpeed", "+4"), ("Spin", "+3"), ("PitchRepertoire", "+3") };
        private static readonly (string icon, string points)[] PitcherWeak = { ("BattedBallSpeed", "+5"), ("MaxSpeed", "+5"), ("ContactRange", "+4") };

        internal static void BuildTutorialPerks(TutorialPanel p)
        {
            var how = p.Page("How", "@tut.k1");
            var card = Card.At(how, "Example", TutPad, TutBody, TutInner);
            var weakenOn = HowRow(p, card, "PitchSpeed", "@perk.PitchSpeed", "@tut.weaken", "+4", GoodText, "_HowWeaken");
            var strengthenOn = HowRow(p, card, "Homing", "@perk.Homing", "@tut.strengthen", "−3", TextColor, "_HowStrengthen");
            float y = card.End();
            var left = Card.At(how, "Left", TutPad, y, TutInner);
            var row = left.Row("Left", 124f);
            Text(row, "Name", RowPad, 0f, 400f, 124f, "@tut.left", 38f, TextColor);
            var leftText = Text(row, "Value", 440f, 0f, TutInner - 440f - RowPad, 124f, "0", 72f, GoodText, TextAlignmentOptions.MidlineRight);
            left.End();
            Flat(how, "Next", TutPad, TutBarY, TutInner, 104f, "@tut.next", Look.Main, p.Panel, "_Next", TextMain);

            var banned = new GameObject[2];
            Suggest(p, 0, "Homing", "@perk.Homing", "@tut.homingText", "@tut.k2Fielder", FielderWeak, "1", banned);
            Suggest(p, 1, "Control", "@perk.Control", "@tut.controlText", "@tut.k2Pitcher", PitcherWeak, "0", banned);

            var chooseViews = new GameObject[2];
            var weakenViews = new GameObject[2];
            var points = new TextMeshProUGUI[4];
            SetPerk(p, 0, "Homing", "@tut.k3Fielder", "@tut.k3HomingIII", FielderWeak, chooseViews, weakenViews, points);
            SetPerk(p, 1, "Control", "@tut.k3Pitcher", "@tut.k3ControlIII", PitcherWeak, chooseViews, weakenViews, points);

            var done = p.Page("Done", "@=TutorialPerks.Done", out var ask, 112f);
            Later(done, 176f, 76f, ("@tut.glove", "@tut.laterGlove"), ("@tut.batGrip", "@tut.batGripHow"), ("@tut.type", "@tut.laterPitchTypes"),
                ("@tut.perks", "@tut.laterPerks"), ("@tut.plateReset", "@tut.laterThrowing"));
            p.Bar(done, "@tut.again", "_Again");
            Set(p.Station, "panel", p.Panel);
            Set(p.Station, "doneAsk", ask);
            Set(p.Station, "weakenOn", weakenOn);
            Set(p.Station, "strengthenOn", strengthenOn);
            Set(p.Station, "leftText", leftText);
            Set(p.Station, "chooseViews", chooseViews);
            Set(p.Station, "weakenViews", weakenViews);
            Set(p.Station, "pointTexts", points);
            Set(p.Station, "bannedNotes", banned);
            Set(p.Station, "goodColor", GoodText);
            Set(p.Station, "badColor", BadText);
        }

        // A perk of the example with its switch; the whole row is the button. Returns the ON picture.
        private static GameObject HowRow(TutorialPanel p, Card card, string icon, string name, string action, string points, Color ink, string eventName)
        {
            const float h = 112f, sw = 160f, sh = 64f;
            var row = card.Row(icon, h);
            IconImage(row, "Icon", RowPad, (h - 56f) / 2f, 56f, MenuIconFolder + icon + ".svg");
            Text(row, "Name", RowPad + 76f, 0f, 420f, h, name, 38f, TextColor);
            float x = card.W - RowPad - sw;
            Text(row, "Action", x - 380f, 0f, 240f, h, action, TextRow, SubText, TextAlignmentOptions.MidlineRight);
            Text(row, "Points", x - 124f, 0f, 100f, h, points, 42f, ink, TextAlignmentOptions.MidlineRight);
            PictureImage(row, "Off", x, (h - sh) / 2f, sw, sh, "SwitchOff");
            var on = PictureImage(row, "On", x, (h - sh) / 2f, sw, sh, "SwitchOn").gameObject;
            on.SetActive(false);
            var button = row.gameObject.AddComponent<Button>();
            Veil(button, card.W, h, CardRadius, CardColor);
            OnClick(button, p.Station, eventName);
            return on;
        }

        private static void Suggest(TutorialPanel p, int role, string icon, string name, string text, string theory,
            (string icon, string points)[] weak, string left, GameObject[] banned)
        {
            var page = p.Page(role == 0 ? "SuggestFielder" : "SuggestPitcher", theory, 184f);
            var track = Box(page, "Role", TutPad, 112f, TutInner, 64f, TrackColor, 16f);
            string[] roles = { "@tut.fielder", "@tut.pitcher" }, events = { "_Fielder", "_Pitcher" };
            for (int i = 0; i < 2; i++)
            {
                float cell = (TutInner - 12f) / 2f;
                var choice = Area(track.transform, "Choice" + (i + 1), 4f + i * (cell + 4f), 4f, cell, 56f);
                if (i == role) Chosen(choice, cell, 56f, 12f);
                Text(choice, "Label", 6f, 0f, cell - 12f, 56f, roles[i], 34f, TextColor, TextAlignmentOptions.Center);
                var button = choice.gameObject.AddComponent<Button>();
                Veil(button, cell, 56f, 12f, TrackColor);
                OnClick(button, p.Station, events[i]);
            }
            const float y = 246f, bodyY = y + HeadingH + 6f, h = 344f, bigW = 500f, listX = TutPad + bigW + 24f, listW = TutInner - bigW - 24f;
            Heading(page, "SuggestedTitle", TutPad, y, bigW, "@tut.suggested");
            var big = Outline(page, "Suggested", TutPad, bodyY, bigW, h, CardRadius, CardColor);
            IconImage(big.transform, "Icon", (bigW - 88f) / 2f, 20f, 88f, MenuIconFolder + icon + ".svg").color = AccentColor;
            // Room for the taller lines of the fallback fonts: a label that is too low shows no name at all.
            var line = InLine(big.transform, "Name", 20f, 110f, bigW - 40f, 72f, 18f, TextAnchor.MiddleCenter);
            Text(line, "Perk", 0f, 0f, 300f, 72f, name, 42f, TextColor).enableAutoSizing = false;
            Text(line, "Stage", 0f, 0f, 60f, 72f, "@stage.three", 42f, AccentText).enableAutoSizing = false;
            var says = Text(big.transform, "Text", 20f, 182f, bigW - 40f, 72f, text, TextButton, SubText, TextAlignmentOptions.Center);
            says.enableWordWrapping = true;
            Text(big.transform, "Points", 20f, 258f, bigW - 40f, 46f, "−14", 42f, TextColor, TextAlignmentOptions.Center);
            banned[role] = Text(big.transform, "Banned", 20f, 302f, bigW - 40f, 36f, "@tut.banned", TextSub, AccentText, TextAlignmentOptions.Center).gameObject;
            banned[role].SetActive(false);

            Heading(page, "WeakenTitle", listX, y, listW, "@tut.weakenList");
            var list = Card.At(page, "Weaken", listX, bodyY, listW);
            float rowH = h / (weak.Length + 1);
            foreach (var one in weak)
            {
                var row = list.Row(one.icon, rowH);
                IconImage(row, "Icon", 24f, (rowH - 40f) / 2f, 40f, MenuIconFolder + one.icon + ".svg");
                bool noted = one.icon == "PitchRepertoire";
                Text(row, "Name", 80f, 0f, noted ? 170f : 400f, rowH, "@perk." + one.icon, TextRow, TextColor);
                if (noted) Text(row, "Note", 258f, 0f, listW - 258f - 116f, rowH, "@tut.oneType", TextSub, SubText);
                Text(row, "Points", listW - 104f, 0f, 80f, rowH, one.points, 36f, GoodText, TextAlignmentOptions.MidlineRight);
            }
            var rest = list.Row("Left", rowH);
            Text(rest, "Name", 24f, 0f, 400f, rowH, "@tut.left", TextRow, TextColor);
            Text(rest, "Points", listW - 104f, 0f, 80f, rowH, left, 38f, GoodText, TextAlignmentOptions.MidlineRight);
            list.End();
            Flat(page, "Next", TutPad, TutBarY, TutInner, 104f, "@tut.setInMenu", Look.Main, p.Panel, "_Next", TextMain);
        }

        private static void SetPerk(TutorialPanel p, int role, string icon, string ask, string choose, (string icon, string points)[] weak,
            GameObject[] chooseViews, GameObject[] weakenViews, TextMeshProUGUI[] points)
        {
            var page = p.Page(role == 0 ? "SetFielder" : "SetPitcher", ask);
            var todo = TodoCard(page);
            p.TodoRow(todo, 0, "@tut.openMenu", 103f, null, null, TextRow, true);
            p.TodoRow(todo, 1, "@tut.pathPerks", 103f);
            p.TodoRow(todo, 2, choose, 103f);
            p.TodoRow(todo, 3, "@tut.k3Weaken", 103f, "@tut.k3Until");
            todo.End();
            var body = SmallMenu(page, 2, out float w);
            var build = Box(body, "Builds", 0f, 0f, w - 224f, 60f, TrackColor, 12f);
            Tiny(build.transform, "Build1", 0f, 4f, 110f, 52f, "@perks.build1", ChosenColor, false, TextColor);
            for (int i = 1; i < 3; i++) Text(build.transform, "Build" + (i + 1), 120f + (i - 1) * 90f, 0f, 80f, 60f, (i + 1).ToString(), TextMin, SubText, TextAlignmentOptions.Center);
            points[role * 2] = Text(body, "Points", w - 218f, 0f, 96f, 60f, "0 / 0", TextSub, GoodText, TextAlignmentOptions.MidlineRight);
            points[role * 2 + 1] = Text(body, "Short", w - 116f, 0f, 116f, 60f, "", TextSub, BadText, TextAlignmentOptions.MidlineRight);
            points[role * 2 + 1].fontSizeMin = points[role * 2].fontSizeMin = 18f;

            var first = Area(body, "Choose", 0f, 70f, w, 240f);
            StageRow(first, 0f, icon, w, 3);
            for (int i = 1; i < 4; i++) Tiny(first, "Row" + i, 0f, i * 58f, w, 52f, "", CardColor, false, TextColor);
            var second = Area(body, "Weaken", 0f, 70f, w, 240f);
            for (int i = 0; i < weak.Length; i++) StageRow(second, i * 58f, weak[i].icon, w, 0);
            second.gameObject.SetActive(false);
            chooseViews[role] = first.gameObject;
            weakenViews[role] = second.gameObject;
            p.Hint(page, HintY);
            p.Bar(page, "@tut.skip", "_Skip");
        }

        // A perk's row in the small menu; press: which of ▼ I II III.
        private static void StageRow(RectTransform view, float y, string icon, float w, int press)
        {
            var row = Tiny(view, icon, 0f, y, w, 52f, "", CardColor, false, TextColor);
            IconImage(row, "Icon", 12f, 9f, 34f, MenuIconFolder + icon + ".svg");
            string[] stages = { "@stage.debuff", "@stage.one", "@stage.two", "@stage.three" };
            float x = w - 8f - 4f * 60f + 4f;
            Text(row, "Name", 58f, 0f, x - 66f, 52f, "@perk." + icon, 25f, TextColor).fontSizeMin = 18f;
            for (int i = 0; i < 4; i++) Tiny(row, "Stage" + i, x + i * 60f, 3f, 56f, 46f, stages[i], ButtonColor, i == press, TextColor, 25f);
        }
    }
}
