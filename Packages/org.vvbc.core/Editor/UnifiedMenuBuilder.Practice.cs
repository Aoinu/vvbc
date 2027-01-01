using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // The Practice category: Batting, Pitching, Fielding with its details, and the batting result
    // (docs/development/menu.md). The machine's controls are the same ones on a bullpen's own panel.
    internal static partial class UnifiedMenuBuilder
    {
        private const float VrOnlyW = 420f, BarGap = 20f, PlaceW = 230f;

        // ---- What the three practices share ----

        // PracticeStartBehaviour's parts, filled in by the pages.
        private sealed class PracticeParts
        {
            internal readonly Button[] PlaceButtons = new Button[4], Mains = new Button[3];
            internal readonly Image[] PlaceImages = new Image[4], MainImages = new Image[3];
            internal readonly TextMeshProUGUI[] BullpenTexts = new TextMeshProUGUI[2], Notes = new TextMeshProUGUI[3];
            internal readonly TextMeshProUGUI[] MainTexts = new TextMeshProUGUI[3];
            internal readonly GameObject[] Pins = new GameObject[2];

            internal void Assign(UdonBehaviour view)
            {
                Set(view, "placeButtons", PlaceButtons);
                Set(view, "placeImages", PlaceImages);
                Set(view, "bullpenTexts", BullpenTexts);
                Set(view, "noteTexts", Notes);
                Set(view, "herePins", Pins);
                Set(view, "mainButtons", Mains);
                Set(view, "mainImages", MainImages);
                Set(view, "mainTexts", MainTexts);
            }
        }

        private static readonly string[] PracticeNames = { "Batting", "Pitching", "Fielding" };

        // Two or more side by side buttons on a track, coloured by their view.
        private static void Choices(RectTransform row, float x, float cell, float h, string[] names, string[] texts, UdonBehaviour view, string[] events,
            out Button[] buttons, out Image[] fills, out TextMeshProUGUI[] labels)
        {
            const float trackH = 72f;
            var track = Box(row, "Choices", x, (h - trackH) / 2f, names.Length * cell + (names.Length + 1) * 4f, trackH, TrackColor, 16f);
            buttons = new Button[names.Length];
            fills = new Image[names.Length];
            labels = new TextMeshProUGUI[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                buttons[i] = SegmentButton(track.transform, names[i], 4f + i * (cell + 4f), 4f, cell, trackH - 8f, texts[i], view, events[i], out fills[i], out labels[i]);
                fills[i].color = i == 0 ? ChosenColor : TrackColor;
            }
        }

        // The place of a practice: the bullpen or the main field, and what is known about it.
        private static RectTransform PlaceRow(Card card, int kind, float h, UdonBehaviour start, PracticeParts parts)
        {
            var row = card.Row("Place", h);
            const float x = 170f;
            RowName(row, "@practice.place", x - RowPad - 12f);
            Choices(row, x, PlaceW, h, new[] { "Bullpen", "Field" }, new[] { "", "@practice.field" }, start, new[] { "_PlaceBullpen", "_PlaceField" },
                out var buttons, out var fills, out var labels);
            for (int i = 0; i < 2; i++)
            {
                parts.PlaceButtons[kind * 2 + i] = buttons[i];
                parts.PlaceImages[kind * 2 + i] = fills[i];
            }
            parts.BullpenTexts[kind] = labels[0];
            const float noteX = x + 2f * PlaceW + 12f + 16f;
            var line = InLine(row, "Here", noteX, 0f, card.W - RowPad - noteX, h, 10f, TextAnchor.MiddleRight);
            var pin = IconImage(line, "Pin", 0f, 0f, 32f, Icons + "Pin.svg");
            pin.color = AccentColor;
            Wide(pin, 32f);
            pin.gameObject.SetActive(false);
            parts.Pins[kind] = pin.gameObject;
            parts.Notes[kind] = Label(line, "Note", 0f, 0f, 300f, h, "", TextButton, SubText);
            return row;
        }

        // The bar at the bottom of a practice page: start or stop.
        private static RectTransform StartBar(RectTransform page, int kind, UdonBehaviour start, PracticeParts parts)
        {
            var bar = InLine(page, "Bar", 0f, BarY, InnerW, BarH, BarGap, TextAnchor.MiddleLeft);
            string name = PracticeNames[kind];
            parts.Mains[kind] = Flat(bar, "Main", 0f, 0f, InnerW, BarH, "@=PracticeStart.Start", Look.Main, start, "_Main" + name, out parts.MainTexts[kind], TextMain);
            parts.MainImages[kind] = parts.Mains[kind].GetComponent<Image>();
            Wide(parts.Mains[kind], 400f, 1f);
            // It takes the room the others leave.
            FollowWidth(parts.MainTexts[kind], 12f, 12f);
            FollowWidth(parts.Mains[kind].targetGraphic, 0f, 0f);
            return bar;
        }

        // ---- Batting: the machine (docs/development/batting-pitcher.md) ----

        private static GameObject BuildBattingPage(RectTransform host, UdonBehaviour machine, UdonBehaviour start, PracticeParts parts)
        {
            var page = Page(host, "BattingPage");
            BuildMachine(page, machine, true, out var controls, out var top, out var speedRow);
            var phase = Text(PlaceRow(top, 0, 98f, start, parts), "Phase", 660f, 0f, top.W - RowPad - 660f, 98f, "", TextButton, AccentText, TextAlignmentOptions.MidlineRight);
            speedRow();
            Set(machine, "phaseText", phase);
            Set(machine, "phaseOnlyRunning", true);
            StartBar(controls, 0, start, parts);
            return page.gameObject;
        }

        // The machine's controls on a sheet of InnerW x InnerH without its bottom bar, and its details
        // on another. `top` is the card at the top right: its first row is the caller's, then `speedRow` adds the speed.
        // `forms`: with the pitching forms, for a page that can show a pitcher that has some.
        private static void BuildMachine(RectTransform page, UdonBehaviour machine, bool forms, out RectTransform controls, out Card top, out Action speedRow)
        {
            const float listW = 600f, rightX = listW + CardGap, rightW = InnerW - rightX, gap = 16f;
            var sheet = Sheet(page, "Controls", true);
            controls = sheet;

            // Left: the pitches it throws.
            const int items = PitchPlaylist.MaxItems;
            const float rowH = 64f, tool = 60f, mapSide = 46f, statusW = 60f;
            float listY = Heading(sheet, "PitchesHeading", 0f, 0f, listW, "@machine.pitches") + 4f;
            var frame = Box(sheet, "PitchesFrame", 0f, listY, listW, (items + 1) * rowH, LineColor, CardRadius);
            TopPivot(frame.rectTransform);
            var fill = Box(frame.transform, "Fill", 0f, 0f, 10f, 10f, CardColor, CardRadius - 2f);
            Stretch(fill.rectTransform);
            fill.rectTransform.offsetMin = new Vector2(2f, 2f);
            fill.rectTransform.offsetMax = new Vector2(-2f, -2f);
            Set(machine, "listFrame", frame.rectTransform);
            var list = Area(sheet, "Pitches", 0f, listY, listW, (items + 1) * rowH);
            var rows = new GameObject[items];
            var rowImages = new Image[items];
            var numbers = new TextMeshProUGUI[items];
            var types = new TextMeshProUGUI[items];
            var maps = new RectTransform[items];
            var courses = new Image[items * PitchPlaylist.CourseCount];
            var statuses = new TextMeshProUGUI[items];
            var tools = new GameObject[items];
            var ups = new Button[items];
            var downs = new Button[items];
            const float mapW = statusW + 8f + mapSide, mapX = listW - 24f - mapW, mapChosenX = listW - 3f * tool - 6f - mapW;
            for (int i = 0; i < items; i++)
            {
                var row = Area(list, "Pitch" + (i + 1), 0f, i * rowH, listW, rowH);
                rows[i] = row.gameObject;
                rowImages[i] = Box(row, "Fill", 2f, i == 0 ? 2f : 1f, listW - 4f, rowH - (i == 0 ? 3f : 2f), CardColor, i == 0 ? CardRadius - 2f : 1f);
                if (i > 0) Plain(row, "Line", RowPad, -1f, listW - 2f * RowPad, 2f, LineColor);
                numbers[i] = Text(row, "Number", 24f, 0f, 38f, rowH, "", TextButton, SubText);
                types[i] = Text(row, "Type", 68f, 0f, mapChosenX + statusW - 68f, rowH, "", TextButton, TextColor);
                var pick = row.gameObject.AddComponent<Button>();
                Veil(pick, listW, rowH, 1f, CardColor);
                OnClick(pick, machine, "_Row" + i);
                maps[i] = Area(row, "Map", mapX, 0f, mapW, rowH);
                statuses[i] = Text(maps[i], "Status", 0f, 0f, statusW, rowH, "", TextButton, AccentText, TextAlignmentOptions.MidlineRight);
                CourseMap(maps[i], statusW + 8f, (rowH - mapSide) / 2f, mapSide, courses, i * PitchPlaylist.CourseCount);
                var buttons = Area(row, "Tools", listW - 3f * tool - 4f, 0f, 3f * tool, rowH);
                ups[i] = ToolButton(buttons, "Up", 0f, tool, rowH, Icons + "UpTri.svg", machine, "_Up" + i);
                downs[i] = ToolButton(buttons, "Down", tool, tool, rowH, Icons + "DownTri.svg", machine, "_Down" + i);
                ToolButton(buttons, "Remove", 2f * tool, tool, rowH, Icons + "Cross.svg", machine, "_Delete" + i);
                tools[i] = buttons.gameObject;
            }
            var add = Area(list, "AddPitch", 0f, items * rowH, listW, rowH);
            Plain(add, "Line", RowPad, -1f, listW - 2f * RowPad, 2f, LineColor);
            IconImage(add, "Icon", RowPad, (rowH - 38f) / 2f, 38f, Icons + "Plus.svg").color = AccentColor;
            Text(add, "Label", 96f, 0f, listW - 96f - RowPad, rowH, "@machine.add", TextButton, AccentColor);
            var addButton = add.gameObject.AddComponent<Button>();
            Veil(addButton, listW, rowH, 1f, CardColor);
            OnClick(addButton, machine, "_AddPitch");
            var message = Paragraph(sheet, "Message", RowPad, listY + (items + 1) * rowH + 6f, listW - 2f * RowPad, 72f, "", TextSub, AccentText);
            Set(machine, "rows", rows);
            Set(machine, "rowImages", rowImages);
            Set(machine, "rowNumberTexts", numbers);
            Set(machine, "rowTypeTexts", types);
            Set(machine, "rowMaps", maps);
            // The centres of the maps, as anchored positions.
            Set(machine, "rowMapX", mapX + mapW / 2f);
            Set(machine, "rowMapChosenX", mapChosenX + mapW / 2f);
            Set(machine, "rowCourseImages", courses);
            Set(machine, "rowStatusTexts", statuses);
            Set(machine, "rowTools", tools);
            Set(machine, "rowUpButtons", ups);
            Set(machine, "rowDownButtons", downs);
            Set(machine, "rowPitch", rowH);
            Set(machine, "addButton", addButton);
            Set(machine, "messageText", message);

            // Right: the place (the caller's row) and the speed, then the chosen pitch.
            var first = Card.At(sheet, "Machine", rightX, 0f, rightW);
            top = first;
            const float topH = 98f + 90f;
            speedRow = () =>
            {
                const float h = 90f, stepW = 84f, stepH = 64f, valueEnd = 910f;
                var row = first.Row("Speed", h);
                RowName(row, "@machine.speed", 130f);
                Flat(row, "Down", 166f, (h - stepH) / 2f, stepW, stepH, "−", Look.Plain, machine, "_SpeedDown", TextMain);
                Set(machine, "speedSlider", SliderIn(row, "Slider", 276f, valueEnd - 276f, h, BattingPitcherBehaviour.MinSpeedKmh, BattingPitcherBehaviour.MaxSpeedKmh, true,
                    machine, "_SpeedChanged", out var speed));
                Set(machine, "speedText", speed);
                Flat(row, "Up", rightW - RowPad - stepW, (h - stepH) / 2f, stepW, stepH, "+", Look.Plain, machine, "_SpeedUp", TextMain);
                first.End();
            };

            const float pitchY = topH + gap, pitchH = 478f, partsY = 67f;
            var pitch = Card.At(sheet, "Pitch", rightX, pitchY, rightW);
            pitch.End(pitchH);
            Text(pitch.Root, "TypeHeading", 28f, 16f, 400f, 46f, "@machine.type", TextSub, SubText);
            const float typeW = 253f, typeH = 69f, courseX = 575f;
            var typeImages = new Image[PitchKeys.Length];
            for (int t = 0; t < typeImages.Length; t++)
                SegmentButton(pitch.Root, "Type" + PitchKeys[t], 28f + (t % 2) * (typeW + 10f), partsY + (t / 2) * (typeH + 10f), typeW, typeH, "@pitch." + PitchKeys[t],
                    machine, "_Type" + t, out typeImages[t], out _);
            Set(machine, "typeImages", typeImages);
            Text(pitch.Root, "CourseHeading", courseX, 16f, 160f, 46f, "@machine.zone", TextSub, SubText);
            Text(pitch.Root, "CourseNote", courseX + 160f, 16f, 288f, 46f, "@practice.zoneNote", TextSub, SubText, TextAlignmentOptions.MidlineRight);
            BuildCourses(pitch.Root, courseX, partsY, machine);

            var more = Card.At(sheet, "More", rightX, pitchY + pitchH + gap, rightW);
            PressRow(more, "ToDetails", "@practice.details", machine, "_ShowDetails", out var details, out _, RowTight, nameShare: 0.19f);
            more.End();
            Set(machine, "detailsText", details);

            // The details.
            var second = Sheet(page, "Details", false);
            float y = BackTitle(second, "@practice.details", machine, "_ShowControls", out _);
            y = Heading(second, "AllHeading", 0f, y, InnerW, "@practice.allPitches");
            const float labelW = 270f, choiceW = 260f;
            int formLines = forms ? (PitchingForms.All.Length + FormsPerLine - 1) / FormsPerLine : 0;
            float h1 = forms ? (460f - (formLines - 1) * FormLineH) / 5f : 108f;
            var all = Card.At(second, "All", 0f, y, InnerW);
            if (forms) FormRow(all, machine, choiceW, h1, formLines);
            Set(machine, "spinSlider", SliderRow(all, "Spin", "@machine.spin", BattingPitcherBehaviour.MinSpinRpm, BattingPitcherBehaviour.MaxSpinRpm, false,
                machine, "_SpinChanged", out var spin, labelW, h1));
            Set(machine, "spinText", spin);
            var order = all.Row("Order", h1);
            RowName(order, "@machine.order", 500f);
            const float choicesX = InnerW - RowPad - 2f * choiceW - 12f;
            Choices(order, choicesX, choiceW, h1, new[] { "Random", "InOrder" }, new[] { "@machine.random", "@machine.inOrder" }, machine,
                new[] { "_SetRandom", "_SetSequence" }, out _, out var orderFills, out _);
            Set(machine, "randomImage", orderFills[0]);
            Set(machine, "sequenceImage", orderFills[1]);
            var next = all.Row("Next", h1);
            RowName(next, "@machine.next", 500f);
            Choices(next, choicesX, choiceW, h1, new[] { "AfterCatch", "OnTimer" }, new[] { "@machine.afterCatch", "@machine.onTimer" }, machine,
                new[] { "_SetOnEvent", "_SetOnTimer" }, out _, out var nextFills, out _);
            Set(machine, "onEventImage", nextFills[0]);
            Set(machine, "onTimerImage", nextFills[1]);
            Set(machine, "resetSlider", SliderRow(all, "Wait", "@machine.wait", BattingPitcherBehaviour.MinResetSeconds, BattingPitcherBehaviour.MaxResetSeconds, false,
                machine, "_ResetChanged", out var wait, labelW, h1));
            Set(machine, "resetText", wait);
            y = all.End() - CardGap + 14f;
            Set(machine, "pitchTitleText", Text(second, "PitchHeading", RowPad, y, InnerW - 2f * RowPad, HeadingH, "", TextSub, SubText));
            y += HeadingH + 6f;

            // One card per parameter: the view hides the ones the pitch type does not use.
            const int parameters = PitchType.MaxParameters;
            const float parameterH = 92f;
            var parameterRows = new GameObject[parameters];
            var sliders = new Slider[parameters];
            var names = new TextMeshProUGUI[parameters];
            var lows = new TextMeshProUGUI[parameters];
            var highs = new TextMeshProUGUI[parameters];
            var values = new TextMeshProUGUI[parameters];
            for (int i = 0; i < parameters; i++)
            {
                var card = Card.At(second, "Parameter" + (i + 1), 0f, y + i * (parameterH + 8f), InnerW);
                var row = card.Row("Row", parameterH);
                names[i] = RowName(row, "", labelW);
                lows[i] = Text(row, "Low", 318f, 0f, 130f, parameterH, "", TextSub, SubText);
                sliders[i] = SliderIn(row, "Slider", 456f, 860f + 16f + 10f, parameterH, 0f, 1f, false, machine, "_ParameterChanged", out var unused, 10f);
                Object.DestroyImmediate(unused.gameObject);
                highs[i] = Text(row, "High", 1330f, 0f, 150f, parameterH, "", TextSub, SubText);
                values[i] = Text(row, "Value", 1490f, 0f, InnerW - RowPad - 1490f, parameterH, "", TextButton, TextColor, TextAlignmentOptions.MidlineRight);
                card.End();
                parameterRows[i] = card.Root.gameObject;
            }
            var none = Card.At(second, "NoParameters", 0f, y, InnerW);
            RowName(none.Row("Row", parameterH), "@machine.noShape", InnerW - 2f * RowPad).color = SubText;
            none.End();
            none.Root.gameObject.SetActive(false);
            Set(machine, "parameterRows", parameterRows);
            Set(machine, "parameterSliders", sliders);
            Set(machine, "parameterNameTexts", names);
            Set(machine, "parameterLowTexts", lows);
            Set(machine, "parameterHighTexts", highs);
            Set(machine, "parameterValueTexts", values);
            Set(machine, "noParameterHint", none.Root.gameObject);
            Set(machine, "controlsPage", sheet.gameObject);
            Set(machine, "detailsPage", second.gameObject);
        }

        private const int FormsPerLine = 5;
        private const float FormLineH = 76f;

        // The pitching forms (PitchingForms.All), or a word in their place for a machine without any.
        private static void FormRow(Card card, UdonBehaviour machine, float cell, float h, int lines)
        {
            var row = card.Row("Form", h + (lines - 1) * FormLineH);
            RowName(row, "@machine.form", 270f);
            var choices = Area(row, "Forms", 0f, 0f, card.W, row.sizeDelta.y);
            var forms = PitchingForms.All;
            // The view finds a form's name by its number.
            if (!MenuTextTable.KeysFrom("pitchForm.").SequenceEqual(forms.Select(f => "pitchForm." + f.Key)))
                throw new InvalidOperationException("MenuTexts.tsv: the pitchForm. rows must be those of PitchingForms.All, in its order.");
            var images = new List<Image>();
            int across = Mathf.Min(forms.Length, FormsPerLine);
            float x = card.W - RowPad - across * cell - (across + 1) * 4f;
            for (int line = 0; line < lines; line++)
            {
                int first = line * FormsPerLine, count = Mathf.Min(FormsPerLine, forms.Length - first);
                var some = forms.Skip(first).Take(count).ToArray();
                Choices(Area(choices, "Line" + (line + 1), 0f, line * FormLineH, card.W, h), x, cell, h, some.Select(f => f.State.Replace(" ", "")).ToArray(),
                    some.Select(f => "@pitchForm." + f.Key).ToArray(), machine, Enumerable.Range(first, count).Select(i => "_Form" + i).ToArray(), out _, out var fills, out _);
                images.AddRange(fills);
            }
            var note = RowValue(row, card.W, x, RowPad, "@machine.noForm");
            note.gameObject.SetActive(false);
            Set(machine, "formChoices", choices.gameObject);
            Set(machine, "formImages", images.ToArray());
            Set(machine, "formNote", note.gameObject);
        }

        // Grows downwards when its height changes.
        private static void TopPivot(RectTransform rect)
        {
            float top = rect.anchoredPosition.y + rect.sizeDelta.y / 2f;
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, top);
        }

        private static Button ToolButton(RectTransform parent, string name, float x, float w, float h, string icon, UdonBehaviour target, string eventName)
        {
            var rect = Area(parent, name, x, 0f, w, h);
            IconImage(rect, "Icon", (w - 28f) / 2f, (h - 28f) / 2f, 28f, icon).color = Color.white;
            var button = rect.gameObject.AddComponent<Button>();
            Veil(button, w, h, 12f, ChosenColor);
            OnClick(button, target, eventName);
            return button;
        }

        // The 5 x 5 courses, small, with the strike zone inside a line.
        private static void CourseMap(RectTransform parent, float x, float y, float side, Image[] into, int first)
        {
            const float cell = 7f, zoneGap = 2f;
            float gap = (side - PitchPlaylist.CourseSide * cell - 2f * zoneGap) / (PitchPlaylist.CourseSide - 1);
            for (int i = 0; i < PitchPlaylist.CourseCount; i++)
            {
                int column = i % PitchPlaylist.CourseSide, row = i / PitchPlaylist.CourseSide;
                into[first + i] = Plain(parent, "Course" + (i + 1), x + CourseAt(column, cell + gap, zoneGap), y + CourseAt(row, cell + gap, zoneGap), cell, cell, LineColor);
            }
        }

        // The columns (and rows) outside the zone stand a little apart from it.
        private static float CourseAt(int index, float pitch, float zoneGap)
        {
            return index * pitch + (index > 0 ? zoneGap : 0f) + (index == PitchPlaylist.CourseSide - 1 ? zoneGap : 0f);
        }

        // A rectangle of one colour, without a sprite.
        private static Image Plain(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            var image = Area(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        // The batter's view of the courses: the strike zone in a white frame, balls around it.
        private static void BuildCourses(RectTransform card, float x, float y, UdonBehaviour machine)
        {
            const float cellW = 84f, cellH = 70f, pitchX = 89f, pitchY = 76f, zoneGap = 4f;
            var grid = Area(card, "Courses", x, y, 448f, 382f);
            var images = new Image[PitchPlaylist.CourseCount];
            for (int i = 0; i < images.Length; i++)
            {
                int column = i % PitchPlaylist.CourseSide, row = i / PitchPlaylist.CourseSide;
                float cx = CourseAt(column, pitchX, zoneGap), cy = CourseAt(row, pitchY, zoneGap);
                bool zone = PitchSettingsBehaviour.InZone(i);
                if (!zone) Box(grid, "Edge" + (i + 1), cx, cy, cellW, cellH, LineColor, 12f);
                float inset = zone ? 0f : 2f;
                SegmentButton(grid, "Course" + (i + 1), cx + inset, cy + inset, cellW - 2f * inset, cellH - 2f * inset, "", machine, "_Course" + i, out images[i], out var label);
                Object.DestroyImmediate(label.gameObject);
            }
            const float zx = 86f, zy = 73f, zw = 279f, zh = 240f, line = 4f;
            Plain(grid, "ZoneTop", zx, zy, zw, line, Color.white);
            Plain(grid, "ZoneBottom", zx, zy + zh - line, zw, line, Color.white);
            Plain(grid, "ZoneLeft", zx, zy, line, zh, Color.white);
            Plain(grid, "ZoneRight", zx + zw - line, zy, line, zh, Color.white);
            Set(machine, "courseImages", images);
        }

        // ---- A bullpen's own panel (docs/development/local-practice-lane.md) ----

        private const string PitchSettingsPagePath = "Packages/org.vvbc.core/Runtime/Prefabs/PitchSettingsPage.prefab";

        // Draws PitchSettingsPage.prefab again with the menu's machine controls. Its root and its
        // Behaviour stay the ones the panel and the lanes point at.
        [MenuItem("VVBC/Menu/Build Pitch Settings Page")]
        internal static void BuildPitchSettingsPage()
        {
            UseVrcUiFont();
            var root = PrefabUtility.LoadPrefabContents(PitchSettingsPagePath);
            try
            {
                for (int i = root.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(root.transform.GetChild(i).gameObject);
                foreach (var old in root.GetComponents<HorizontalOrVerticalLayoutGroup>()) Object.DestroyImmediate(old);
                var machine = root.GetComponent<UdonBehaviour>();
                UmpireConsoleBuilder.EnsureProgram("PitchSettingsBehaviour", BallFolder);
                foreach (var symbol in new List<string>(machine.publicVariables.VariableSymbols)) machine.publicVariables.RemoveVariable(symbol);
                var background = root.GetComponent<Image>();
                background.sprite = LoadIcon(PanelSprite);
                background.type = Image.Type.Sliced;
                background.color = Ground;
                background.raycastTarget = true;
                SetCornerRadius(background, 24f);
                const float w = 1280f, h = 720f, scale = 0.735f;
                var page = Area(root.transform, "Content", 0f, 0f, InnerW, InnerH);
                Place(page, (w - InnerW * scale) / 2f, (h - InnerH * scale) / 2f, InnerW * scale, InnerH * scale, scale);
                BuildMachine(page, machine, false, out var controls, out var top, out var speedRow);
                var row = top.Row("State", 98f);
                Set(machine, "phaseText", Text(row, "Phase", RowPad, 0f, top.W - 2f * RowPad, 98f, "", TextRow, AccentText));
                speedRow();
                var run = Flat(controls, "StartStop", 0f, BarY, InnerW, BarH, "@=PitchSettings.Start", Look.Main, machine, "_ToggleRunning", out var runText, TextMain);
                Set(machine, "startStopImage", run.GetComponent<Image>());
                Set(machine, "startStopText", runText);
                var logic = new GameObject("Logic");
                logic.transform.SetParent(root.transform, false);
                SetLayerRecursively(root, root.layer);
                MenuTextTable.Apply(root, logic.transform);
                UploadReadiness.ApplySuperSampledUi(root);
                PrefabUtility.SaveAsPrefabAsset(root, PitchSettingsPagePath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // The names on a lane's switches and the texts of the three languages (after a change of the table).
        [MenuItem("VVBC/Menu/Set Practice Lane Texts")]
        internal static void SetPracticeLaneTexts()
        {
            MenuTextTable.CreatePrograms();
            var root = PrefabUtility.LoadPrefabContents(HomePlateConnections.LocalLanePrefab);
            try
            {
                foreach (var name in new[] { "BattingSwitch", "PitchingSwitch" })
                {
                    var button = root.transform.Find("Controls/" + name);
                    Set(button.GetComponent<UdonBehaviour>(), "nameText", button.Find("Title").GetComponent<TMPro.TextMeshPro>());
                }
                var old = root.transform.Find("Texts");
                if (old != null) Object.DestroyImmediate(old.gameObject);
                MenuTextTable.Apply(root, root.transform);
                PrefabUtility.SaveAsPrefabAsset(root, HomePlateConnections.LocalLanePrefab);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // ---- Pitching (docs/development/manual-pitching.md) ----

        private static GameObject BuildPitchingPage(RectTransform host, UdonBehaviour pitch, UdonBehaviour start, UdonBehaviour navigation, PracticeParts parts)
        {
            var page = Page(host, "PitchingPage");
            var card = Card.At(page, "Pitching", 0f, 0f, InnerW);
            PlaceRow(card, 1, 98f, start, parts);
            PressRow(card, "PitchTypes", "@practice.pitchTypes", navigation, "_SelectPitchTypes", out var types, out _, 86f, nameShare: 0.35f);
            PressRow(card, "Release", "@throwing.release", navigation, "_SelectThrowing", out var release, out _, 86f, nameShare: 0.35f);
            Set(pitch, "pitchListText", types);
            Set(pitch, "practiceReleaseText", release);
            float y = Heading(page, "ControlsHeading", 0f, card.End(), InnerW, "@practice.controls");
            const float h = 432f;
            card = Card.At(page, "Controls", 0f, y, InnerW);
            card.End(h);
            string[] names = { "PitchType", "Course", "Throw" }, titles = { "@machine.type", "@machine.zone", "@practice.pitch" };
            string[] hows = { "@practice.typeHow", "@practice.courseHow", "@practice.pitchHow" };
            string[] pictures = { "ControllerPitchType", "ControllerCourse", "ControllerThrow" };
            Vector2[] sizes = { new Vector2(215f, 284f), new Vector2(393f, 210f), new Vector2(470f, 290f) };
            const float cellW = InnerW / 3f;
            for (int i = 0; i < names.Length; i++)
            {
                var cell = Area(card.Root, names[i], i * cellW, 0f, cellW, h);
                if (i > 0) Plain(cell, "Line", -1f, 28f, 2f, h - 56f, LineColor);
                PictureImage(cell, "Picture", (cellW - sizes[i].x) / 2f, 18f + (290f - sizes[i].y) / 2f, sizes[i].x, sizes[i].y, pictures[i]);
                Text(cell, "Title", 24f, 314f, cellW - 48f, 48f, titles[i], 36f, TextColor, TextAlignmentOptions.Center);
                Text(cell, "How", 24f, 366f, cellW - 48f, 44f, hows[i], TextButton, SubText, TextAlignmentOptions.Center);
            }

            var bar = StartBar(page, 1, start, parts);
            var vr = Area(bar, "VrOnly", 0f, 0f, VrOnlyW, BarH);
            Wide(vr, VrOnlyW);
            IconImage(vr, "Icon", RowPad, (BarH - 40f) / 2f, 40f, LockIcon).color = SubText;
            Text(vr, "Text", 88f, 0f, VrOnlyW - 88f, BarH, "@practice.vrOnly", TextRow, SubText);
            var call = Flat(bar, "CallBall", 0f, 0f, 360f, BarH, "@practice.callBall", Look.Plain, start, "_CallBall", TextRow, Icons + "Return.svg");
            Wide(call, 360f);
            parts.Mains[1].transform.SetAsLastSibling();
            vr.gameObject.SetActive(false);
            Set(start, "vrOnly", vr.gameObject);
            Set(start, "callButton", call);
            return page.gameObject;
        }

        // ---- Fielding: the knock (docs/development/automatic-knock.md) ----

        private static GameObject BuildKnockPage(RectTransform host, UdonBehaviour knock, UdonBehaviour start, UdonBehaviour navigation, PracticeParts parts)
        {
            var page = Page(host, "KnockPage");
            const float mapW = 806f, mapH = 776f, fieldW = 794f, fieldH = 725f, buttonW = 130f, buttonH = 68f;
            Box(page, "MapFrame", 0f, 0f, mapW, mapH, LineColor, CardRadius);
            var map = Box(page, "Map", 2f, 2f, mapW - 4f, mapH - 4f, TrackColor, CardRadius - 2f).transform;
            var field = Area(map, "Field", (mapW - 4f - fieldW) / 2f, 32f, fieldW, fieldH);
            var picture = field.gameObject.AddComponent<Image>();
            picture.sprite = RosterField();
            picture.raycastTarget = false;
            var positions = new Image[KnockPresetTableBehaviour.PositionCount];
            for (int p = 0; p < positions.Length; p++)
            {
                var at = RosterFieldImage.ToImage(RoleSpots[p].x, RoleSpots[p].y, fieldW, fieldH);
                // The home plate's button would leave the frame.
                float x = at.x - buttonW / 2f, y = Mathf.Min(at.y - buttonH / 2f, fieldH - buttonH);
                var edge = Box(field, RoleNames[p], x, y, buttonW, buttonH, ButtonColor, ButtonRadius);
                SegmentButton(edge.transform, "Button", 4f, 4f, buttonW - 8f, buttonH - 8f, KnockMath.PositionName(p), knock, "_Position" + p, out positions[p], out var label);
                label.color = AccentText;
                positions[p].color = Ground;
            }

            const float rightX = mapW + CardGap, rightW = InnerW - rightX, rowH = 98f;
            var card = Card.At(page, "Shot", rightX, 0f, rightW);
            var row = card.Row("Kind", rowH);
            const float cell = 172f, choicesX = rightW - RowPad - 3f * cell - 16f;
            RowName(row, "@practice.ball", choicesX - RowPad - 12f);
            Choices(row, choicesX, cell, rowH, new[] { "Fly", "Liner", "Grounder" },
                new[] { "@practiceBall.1", "@practiceBall.2", "@practiceBall.3" }, knock,
                new[] { "_Fly", "_Liner", "_Grounder" }, out _, out var kinds, out _);
            PressRow(card, "ToDetails", "@practice.fieldingDetails", navigation, "_SelectKnockDetails", rowH);
            float below = card.End();
            var running = Card.At(page, "Running", rightX, below, rightW);
            Set(knock, "statusText", ReadRow(running, "Next", "@practice.next", rowH, 0.35f));
            Set(knock, "shotText", ReadRow(running, "Last", "@practice.lastBall", rowH, 0.35f));
            running.End();
            running.Root.gameObject.SetActive(false);
            Set(knock, "runningRoot", running.Root.gameObject);
            parts.Notes[2] = Text(page, "Note", rightX + RowPad, below + 2f * rowH + CardGap, rightW - 2f * RowPad, 48f, "", TextButton, AccentText);
            Set(knock, "positionImages", positions);
            Set(knock, "typeImages", kinds);
            StartBar(page, 2, start, parts);
            return page.gameObject;
        }

        private static GameObject BuildKnockDetailsPage(RectTransform host, UdonBehaviour knock, UdonBehaviour navigation)
        {
            var page = Page(host, "KnockDetailsPage");
            float y = BackTitle(page, "", navigation, "_Back", out var title);
            Set(knock, "titleText", title);
            var changed = Text(page, "Changed", InnerW - 300f, 0f, 300f, 64f, "@practice.changed", TextButton, AccentText, TextAlignmentOptions.MidlineRight);
            changed.gameObject.SetActive(false);
            Set(knock, "changedMark", changed.gameObject);

            var sliders = new Slider[KnockMath.SettingCount];
            var values = new TextMeshProUGUI[KnockMath.SettingCount];
            string[] names = { "Speed", "Angle", "Direction", "Spin", "Roll" };
            string[] texts = { "@practice.speed", "@practice.angle", "@practice.direction", "@practice.spin", "@practice.roll" };
            float[] lows = { 20f, -10f, -180f, 0f, -180f }, highs = { 200f, 85f, 180f, 3500f, 180f };
            const float rowH = 90f, minX = 288f, maxX = 977f, valueW = 144f, bothW = InnerW - RowPad - maxX;
            var card = Card.At(page, "Ranges", 0f, y + 8f, InnerW);
            var head = card.Row("Head", 62f);
            Text(head, "Min", minX, 0f, 300f, 62f, "@practice.min", TextSub, SubText);
            Text(head, "Max", maxX, 0f, 300f, 62f, "@practice.max", TextSub, SubText);
            for (int p = 0; p < KnockMath.ParameterCount; p++)
            {
                var row = card.Row(names[p], rowH);
                RowName(row, texts[p], minX - RowPad - 16f);
                int min = KnockMath.MinIndex(p), max = KnockMath.MaxIndex(p);
                sliders[min] = SliderIn(row, "Min", minX, bothW, rowH, lows[p], highs[p], false, knock, "_SliderChanged", out values[min], valueW);
                sliders[max] = SliderIn(row, "Max", maxX, bothW, rowH, lows[p], highs[p], false, knock, "_SliderChanged", out values[max], valueW);
            }
            y = card.End();

            string[] timing = { "UntilHit", "AfterCatch", "AfterBounce", "GiveUp" };
            string[] timingTexts = { "@practice.untilHit", "@practice.afterCatch", "@practice.afterBounce", "@practice.giveUp" };
            float[] shortest = { KnockMath.MinHoldSeconds, KnockMath.MinCatchResetSeconds, KnockMath.MinBounceResetSeconds, KnockMath.MinTimeoutSeconds };
            float[] longest = { KnockMath.MaxHoldSeconds, KnockMath.MaxCatchResetSeconds, KnockMath.MaxBounceResetSeconds, KnockMath.MaxTimeoutSeconds };
            float bottom = y;
            for (int column = 0; column < 2; column++)
            {
                card = Card.At(page, "Timing" + (column + 1), column * RightX, y, HalfW);
                for (int i = column * 2; i < column * 2 + 2; i++)
                    sliders[KnockMath.HoldSeconds + i] = SliderRow(card, timing[i], timingTexts[i], shortest[i], longest[i], false, knock, "_SliderChanged",
                        out values[KnockMath.HoldSeconds + i], 219f, rowH, valueW: 110f);
                bottom = card.End();
            }
            card = Card.At(page, "Reset", 0f, bottom, InnerW);
            Set(knock, "resetButton", PressRow(card, "ResetValues", "@practice.reset", knock, "_ResetValues", 88f, opens: false, ink: BadText));
            card.End();
            Set(knock, "sliders", sliders);
            Set(knock, "valueTexts", values);
            return page.gameObject;
        }

        // ---- Batting result (docs/development/batting-result-panel.md) ----

        private static GameObject BuildBattingInfoPage(RectTransform host, UdonBehaviour batting)
        {
            var page = Page(host, "BattingInfoPage");
            var values = new TextMeshProUGUI[VVBC.Menu.BattingInfoPageBehaviour.SlotCount];
            float Section(string name, string heading, float x, float y, int[] slots, string[] keys)
            {
                y = Heading(page, name + "Heading", x, y, HalfW, heading);
                var card = Card.At(page, name, x, y, HalfW);
                for (int i = 0; i < slots.Length; i++) values[slots[i]] = ReadRow(card, "Value" + slots[i], "@result." + keys[i], 90f);
                return card.End();
            }
            float below = Section("Ball", "@result.ball", 0f, 0f, new[] { 15, 16, 17, 18 }, new[] { "exitSpeed", "launchAngle", "direction", "spin" });
            Section("Swing", "@result.swing", 0f, below, new[] { 1, 3 }, new[] { "batSpeed", "turnSpeed" });
            Section("Contact", "@result.contact", RightX, 0f, new[] { 5, 9, 7, 14 }, new[] { "quality", "timing", "offCentre", "power" });
            Set(batting, "valueTexts", values);
            return page.gameObject;
        }
    }
}
