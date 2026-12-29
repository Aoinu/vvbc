using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Editor
{
    // The menu's own plain parts (docs/development/menu.md, "Look"): cards of rows in a thin grey
    // frame, segments, checked rows, flat buttons and the bar at the bottom of a page. Texts that
    // begin with "@" are keys of MenuTexts.tsv (MenuTextTable resolves them after the build).
    internal static partial class UnifiedMenuBuilder
    {
        private static Color Hex(string hex) { ColorUtility.TryParseHtmlString(hex, out var c); return c; }

        internal static readonly Color Ground = Hex("#1C222A"), CardColor = Hex("#252A30"), LineColor = Hex("#3A4149");
        internal static readonly Color ButtonColor = Hex("#284045"), ChosenColor = Hex("#17636F"), TrackColor = Hex("#161A21");
        internal static readonly Color AccentColor = Hex("#2BABC2"), OnAccentColor = Hex("#08181C"), DangerColor = Hex("#A33434");
        internal static readonly Color SliderColor = Hex("#1F7D88"), SubText = Hex("#A9B7BF"), BadText = Hex("#FF8F84"), GoodText = Hex("#58CF93"), OffText = Hex("#7F8C94");

        // Text sizes: rows and buttons, headings above a card, the smallest (auto sizing stops there).
        internal const float TextRow = 32f, TextButton = 28f, TextSub = 26f, TextMin = 24f, TextMain = 40f;
        internal const float RowH = 96f, RowTight = 80f, BarH = 104f, CardGap = 24f, HeadingH = 40f;
        private const float RowPad = 32f, CardRadius = 20f, ButtonRadius = 14f;
        // The practice pages have the page's one main action at the bottom.
        internal const float BarY = InnerH - BarH;

        private const string PanelSprite = "Packages/black.kit.vrcui/Runtime/Images/Panel.svg";
        private const string Icons = "Packages/black.kit.launchpadicons/Runtime/";
        private const string ChevronIcon = Icons + "NextThin.svg", BackIcon = Icons + "PreviousThin.svg", CheckIcon = Icons + "Check.svg";

        // A rounded rectangle.
        internal static Image Box(Transform parent, string name, float x, float y, float w, float h, Color color, float radius, bool raycast = false)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, w, h, 1f);
            var image = go.GetComponent<Image>();
            image.sprite = LoadIcon(PanelSprite);
            image.type = Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = raycast;
            SetCornerRadius(image, Mathf.Min(radius, Mathf.Min(w, h) * 0.5f));
            return image;
        }

        internal static TextMeshProUGUI Text(Transform parent, string name, float x, float y, float w, float h, string text, float size, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            var tmp = Label(parent, name, x, y, w, h, text, size, color);
            tmp.alignment = align;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMax = size;
            tmp.fontSizeMin = Mathf.Min(size, TextMin);
            return tmp;
        }

        // A text over several lines.
        internal static TextMeshProUGUI Paragraph(Transform parent, string name, float x, float y, float w, float h, string text, float size, Color color)
        {
            var tmp = Text(parent, name, x, y, w, h, text, size, color, TextAlignmentOptions.TopLeft);
            tmp.enableWordWrapping = true;
            tmp.lineSpacing = 12f;
            return tmp;
        }

        // The hover, press and off look of a pressed part, drawn over it: a light veil, or for a part
        // that is off a veil in the ground's colour that dims its texts and icons.
        private static void Veil(Selectable part, float w, float h, float radius, Color ground, float scale = 1f)
        {
            var veil = Box(part.transform, "Veil", 0f, 0f, w, h, Color.white, radius, true);
            veil.transform.SetAsLastSibling();
            var colors = ColorBlock.defaultColorBlock;
            colors.normalColor = new Color(1f, 1f, 1f, 0f);
            colors.selectedColor = colors.normalColor;
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.025f);
            colors.pressedColor = new Color(1f, 1f, 1f, 0.055f);
            colors.disabledColor = new Color(ground.r, ground.g, ground.b, 0.62f);
            colors.fadeDuration = 0.05f;
            part.transition = Selectable.Transition.ColorTint;
            part.targetGraphic = veil;
            part.colors = colors;
            part.navigation = new Navigation { mode = Navigation.Mode.None };
        }

        // A bright button needs more of the ground over it to look off.
        private static void DimWell(Selectable part)
        {
            var colors = part.colors;
            colors.disabledColor = new Color(Ground.r, Ground.g, Ground.b, 0.9f);
            part.colors = colors;
        }

        // ---- Buttons ----

        internal enum Look { Plain, Main, Danger, Quiet }

        internal static Button Flat(Transform parent, string name, float x, float y, float w, float h, string text, Look look,
            UdonBehaviour target, string eventName, out TextMeshProUGUI label, float size = TextButton, string icon = null)
        {
            Color fill = look == Look.Main ? AccentColor : look == Look.Danger ? DangerColor : look == Look.Quiet ? CardColor : ButtonColor;
            Color ink = look == Look.Main ? OnAccentColor : TextColor;
            var body = Box(parent, name, x, y, w, h, fill, ButtonRadius);
            float iconSide = icon != null ? Mathf.Round(size * 1.2f) : 0f;
            if (icon != null && string.IsNullOrEmpty(text)) IconImage(body.transform, "Icon", (w - iconSide) / 2f, (h - iconSide) / 2f, iconSide, icon).color = ink;
            else if (icon != null) IconImage(body.transform, "Icon", 24f, (h - iconSide) / 2f, iconSide, icon).color = ink;
            float left = icon != null ? 32f + iconSide : 12f;
            label = Text(body.transform, "Label", left, 0f, w - left - 12f, h, text, size, ink, TextAlignmentOptions.Center);
            var button = body.gameObject.AddComponent<Button>();
            Veil(button, w, h, ButtonRadius, Ground);
            if (look == Look.Main) DimWell(button);
            if (target != null) OnClick(button, target, eventName);
            return button;
        }

        internal static Button Flat(Transform parent, string name, float x, float y, float w, float h, string text, Look look,
            UdonBehaviour target, string eventName, float size = TextButton, string icon = null)
        {
            return Flat(parent, name, x, y, w, h, text, look, target, eventName, out _, size, icon);
        }

        // ---- Cards ----

        // Rows in a thin grey frame, from the top down. End() gives the frame its height.
        internal sealed class Card
        {
            internal RectTransform Root;
            internal float W, H;
            internal int Rows;
            internal RectTransform Frame { get { return _frame.rectTransform; } }
            internal RectTransform Fill { get { return _fill.rectTransform; } }
            private Image _frame, _fill;
            private float _x, _y;

            internal static Card At(Transform parent, string name, float x, float y, float w)
            {
                var card = new Card { W = w, _x = x, _y = y };
                card.Root = Area(parent, name, x, y, w, 10f);
                card._frame = Box(card.Root, "Frame", 0f, 0f, w, 10f, LineColor, CardRadius);
                card._fill = Box(card.Root, "Fill", 2f, 2f, w - 4f, 6f, CardColor, CardRadius - 2f);
                return card;
            }

            // A new row, with a line above it except for the first.
            internal RectTransform Row(string name, float h, float lineFrom = RowPad)
            {
                float line = H;
                var row = Area(Root, name, 0f, H, W, h);
                if (Rows > 0) Line(row, lineFrom, W - lineFrom - 2f);
                Rows++;
                H = line + h;
                return row;
            }

            private static void Line(RectTransform row, float x, float w)
            {
                var go = new GameObject("Line", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                go.layer = row.gameObject.layer;
                go.transform.SetParent(row, false);
                Place((RectTransform)go.transform, x, -1f, w, 2f, 1f);
                var image = go.GetComponent<Image>();
                image.color = LineColor;
                image.raycastTarget = false;
            }

            // The y below the card and its gap.
            internal float End(float minH = 0f)
            {
                H = Mathf.Max(H, minH);
                // The rows keep their places from the top: the root grows about its own centre.
                var held = new List<Transform>();
                foreach (Transform child in Root) if (child != _frame.transform && child != _fill.transform) held.Add(child);
                Place(Root, _x, _y, W, H, 1f);
                Place(_frame.rectTransform, 0f, 0f, W, H, 1f);
                Place(_fill.rectTransform, 2f, 2f, W - 4f, H - 4f, 1f);
                SetCornerRadius(_frame, Mathf.Min(CardRadius, H * 0.5f));
                SetCornerRadius(_fill, Mathf.Min(CardRadius - 2f, H * 0.5f - 2f));
                return _y + H + CardGap;
            }
        }

        // A small heading above a card. The y below it.
        internal static float Heading(Transform parent, string name, float x, float y, float w, string text)
        {
            Text(parent, name, x + RowPad, y, w - RowPad, HeadingH, text, TextSub, SubText);
            return y + HeadingH + 6f;
        }

        internal static TextMeshProUGUI RowName(RectTransform row, string text, float w, float x = RowPad, float size = TextRow)
        {
            return Text(row, "Name", x, 0f, w, row.sizeDelta.y, text, size, TextColor);
        }

        internal static TextMeshProUGUI RowValue(RectTransform row, float rowW, float left, float right = RowPad, string text = "")
        {
            return Text(row, "Value", left, 0f, rowW - left - right, row.sizeDelta.y, text, 30f, SubText, TextAlignmentOptions.MidlineRight);
        }

        // A row that is only read: a name and a value.
        internal static TextMeshProUGUI ReadRow(Card card, string name, string text, float h = RowTight, float nameShare = 0.5f)
        {
            var row = card.Row(name, h);
            float nameW = (card.W - 2f * RowPad) * nameShare;
            RowName(row, text, nameW);
            var value = RowValue(row, card.W, RowPad + nameW + 12f);
            value.color = TextColor;
            return value;
        }

        // A row that is one button: pressed anywhere, with an optional icon, value and the quiet arrow
        // of a row that opens a page.
        internal static Button PressRow(Card card, string name, string text, UdonBehaviour target, string eventName, out TextMeshProUGUI value,
            out TextMeshProUGUI label, float h = RowH, bool opens = true, string icon = null, Color? ink = null, float nameShare = 0.5f)
        {
            var row = card.Row(name, h, icon != null ? 104f : RowPad);
            float x = RowPad;
            if (icon != null)
            {
                IconImage(row, "Icon", RowPad, (h - 40f) / 2f, 40f, icon).color = AccentColor;
                x = 104f;
            }
            float right = opens ? RowPad + 44f : RowPad;
            float nameW = (card.W - x - right) * nameShare;
            label = RowName(row, text, nameW, x);
            if (ink.HasValue) label.color = ink.Value;
            value = RowValue(row, card.W, x + nameW + 12f, right);
            if (opens) IconImage(row, "Arrow", card.W - RowPad - 26f, (h - 26f) / 2f, 26f, ChevronIcon).color = SubText;
            var button = row.gameObject.AddComponent<Button>();
            Veil(button, card.W, h, CardRadius, CardColor);
            if (target != null) OnClick(button, target, eventName);
            return button;
        }

        internal static Button PressRow(Card card, string name, string text, UdonBehaviour target, string eventName, float h = RowH,
            bool opens = true, string icon = null, Color? ink = null)
        {
            return PressRow(card, name, text, target, eventName, out _, out _, h, opens, icon, ink, 1f);
        }

        // An on / off row: the switch at the right, pressed anywhere on the row.
        internal static Toggle SwitchRow(Card card, string name, string text, UdonBehaviour target, string eventName, float h = RowH, float indent = 0f)
        {
            var row = card.Row(name, h);
            const float w = 160f, sh = 64f;
            RowName(row, text, card.W - 2f * RowPad - w - 16f - indent, RowPad + indent);
            // The ON picture covers the OFF one.
            float x = card.W - RowPad - w, y = (h - sh) / 2f;
            PictureImage(row, "Off", x, y, w, sh, "SwitchOff");
            var toggle = row.gameObject.AddComponent<Toggle>();
            toggle.graphic = PictureImage(row, "On", x, y, w, sh, "SwitchOn");
            Veil(toggle, card.W, h, CardRadius, CardColor);
            return SetUpToggle(toggle, null, target, eventName, false);
        }

        // A row of a list of which one is chosen, with a check mark.
        internal static Toggle CheckRow(Card card, string name, string text, ToggleGroup group, UdonBehaviour target, string eventName, bool on,
            out TextMeshProUGUI label, float h = RowH, float size = TextRow, float textX = RowPad)
        {
            var row = card.Row(name, h);
            label = RowName(row, text, card.W - textX - RowPad - 50f, textX, size);
            var check = IconImage(row, "Check", card.W - RowPad - 34f, (h - 34f) / 2f, 34f, CheckIcon);
            check.color = AccentColor;
            var toggle = row.gameObject.AddComponent<Toggle>();
            toggle.graphic = check;
            Veil(toggle, card.W, h, CardRadius, CardColor);
            return SetUpToggle(toggle, group, target, eventName, on);
        }

        internal static ToggleGroup Group(Transform at)
        {
            var group = at.gameObject.AddComponent<ToggleGroup>();
            group.allowSwitchOff = false;
            return group;
        }

        internal static Slider SliderRow(Card card, string name, string text, float low, float high, bool whole, UdonBehaviour target, string eventName,
            out TextMeshProUGUI value, float labelW = 360f, float h = RowTight, float indent = 0f, float valueW = 150f)
        {
            var row = card.Row(name, h, RowPad + indent);
            RowName(row, text, labelW - indent, RowPad + indent, indent > 0f ? TextButton : TextRow);
            return SliderIn(row, "Slider", RowPad + labelW + 16f, card.W - 2f * RowPad - labelW - 16f, h, low, high, whole, target, eventName, out value, valueW);
        }

        internal static Slider SliderIn(RectTransform row, string name, float x, float w, float h, float low, float high, bool whole,
            UdonBehaviour target, string eventName, out TextMeshProUGUI value, float valueW = 150f)
        {
            const float knob = 44f, line = 24f, half = knob / 2f;
            float sliderW = w - valueW - 16f;
            var rect = Area(row, name, x, 0f, sliderW, h);
            Box(rect, "Track", 0f, (h - line) / 2f, sliderW, line, TrackColor, line / 2f, true);
            // The track takes presses over the row's whole height.
            rect.Find("Track").GetComponent<Image>().raycastPadding = new Vector4(0f, 1f, 0f, 1f) * -(h - line) / 2f;
            // Both follow the value over the way of the knob's centre.
            var way = Area(rect, "Way", half, (h - knob) / 2f, sliderW - knob, knob);
            var fill = Box(way, "Fill", 0f, 0f, knob, line, SliderColor, line / 2f).rectTransform;
            fill.sizeDelta = new Vector2(half, line - knob);
            fill.anchoredPosition = new Vector2(-half / 2f, 0f);
            var handle = Box(way, "Knob", 0f, 0f, knob, knob, AccentColor, half, true);
            handle.rectTransform.sizeDelta = new Vector2(knob, 0f);
            handle.rectTransform.anchoredPosition = Vector2.zero;
            var slider = rect.gameObject.AddComponent<Slider>();
            slider.fillRect = fill;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.minValue = low;
            slider.maxValue = high;
            slider.wholeNumbers = whole;
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            UnityEventTools.AddStringPersistentListener(slider.onValueChanged, target.SendCustomEvent, eventName);
            value = Text(row, name + "Value", x + w - valueW, 0f, valueW, h, "-", TextButton, TextColor, TextAlignmentOptions.MidlineRight);
            return slider;
        }

        // Side by side choices of which one is chosen.
        internal static Toggle[] Segments(Transform parent, string name, float x, float y, float w, float h, string[] texts, UdonBehaviour target,
            string[] events, int on, float size = TextButton)
        {
            var track = Box(parent, name, x, y, w, h, TrackColor, 16f);
            var group = Group(track.transform);
            var toggles = new Toggle[texts.Length];
            float cell = (w - 8f - 4f * (texts.Length - 1)) / texts.Length;
            for (int i = 0; i < texts.Length; i++)
            {
                var rect = Area(track.transform, "Choice" + (i + 1), 4f + i * (cell + 4f), 4f, cell, h - 8f);
                var fill = Chosen(rect, cell, h - 8f, 12f);
                Text(rect, "Label", 6f, 0f, cell - 12f, h - 8f, texts[i], size, TextColor, TextAlignmentOptions.Center);
                var toggle = rect.gameObject.AddComponent<Toggle>();
                toggle.graphic = fill;
                Veil(toggle, cell, h - 8f, 12f, TrackColor);
                toggles[i] = SetUpToggle(toggle, group, target, events.Length > 1 ? events[i] : events[0], i == on);
            }
            return toggles;
        }

        internal static Toggle[] SegmentRow(Card card, string name, string text, string[] texts, UdonBehaviour target, string eventName, int on,
            float w = 520f, float h = RowH)
        {
            var row = card.Row(name, h);
            RowName(row, text, card.W - 2f * RowPad - w - 16f);
            return Segments(row, "Choices", card.W - RowPad - w, (h - 68f) / 2f, w, 68f, texts, target, new[] { eventName }, on);
        }

        // Two side by side buttons drawn as segments, for a view that colours its buttons itself.
        internal static Button SegmentButton(Transform parent, string name, float x, float y, float w, float h, string text, UdonBehaviour target,
            string eventName, out Image fill, out TextMeshProUGUI label, float size = TextButton)
        {
            var button = Flat(parent, name, x, y, w, h, text, Look.Plain, target, eventName, out label, size);
            fill = button.GetComponent<Image>();
            return button;
        }

        // − value +
        internal static TextMeshProUGUI StepperRow(Card card, string name, string text, UdonBehaviour target, string down, string up,
            out Button downButton, out Button upButton, float h = RowH, float valueW = 210f)
        {
            var row = card.Row(name, h);
            const float bw = 96f, bh = 68f;
            float x = card.W - RowPad - 2f * bw - valueW;
            RowName(row, text, x - RowPad - 12f);
            downButton = Flat(row, "Down", x, (h - bh) / 2f, bw, bh, "−", Look.Plain, target, down, TextMain);
            var value = Text(row, "Value", x + bw, 0f, valueW, h, "", 34f, TextColor, TextAlignmentOptions.Center);
            upButton = Flat(row, "Up", x + bw + valueW, (h - bh) / 2f, bw, bh, "+", Look.Plain, target, up, TextMain);
            return value;
        }

        // The arrow and title of a page opened from another; pressed to go back. The y below it.
        internal static float BackTitle(Transform parent, string text, UdonBehaviour target, string eventName, out TextMeshProUGUI title, float w = 900f)
        {
            var rect = Area(parent, "Back", 0f, 0f, w, 64f);
            IconImage(rect, "Arrow", 20f, 18f, 28f, BackIcon).color = AccentColor;
            title = Text(rect, "Title", 64f, 0f, w - 76f, 64f, text, 34f, TextColor);
            var button = rect.gameObject.AddComponent<Button>();
            Veil(button, w, 64f, 16f, Ground);
            OnClick(button, target, eventName);
            return 64f + 12f;
        }

        // A page whose body and drawer (opened by a row) take turns; both fill the page.
        internal static RectTransform Sheet(RectTransform page, string name, bool on)
        {
            var sheet = Area(page, name, 0f, 0f, InnerW, InnerH);
            sheet.gameObject.SetActive(on);
            return sheet;
        }
    }
}
