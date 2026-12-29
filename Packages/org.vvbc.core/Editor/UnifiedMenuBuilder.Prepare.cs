using TMPro;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Editor
{
    // The Prepare category: Glove, Pitch types, Perks, Pitch & throw (docs/development/menu.md).
    internal static partial class UnifiedMenuBuilder
    {
        private const float HalfW = (InnerW - CardGap) / 2f, RightX = HalfW + CardGap;

        // ---- Glove (docs/development/glove-variants.md, fielding-system.md) ----

        private const int GloveSlots = 8; // GloveStylePageBehaviour.SlotCount

        private static GameObject BuildGlovePage(RectTransform host, UdonBehaviour glove, UdonBehaviour style)
        {
            var page = Page(host, "GlovePage");
            // Left: wearing it, and the type.
            var card = Card.At(page, "Wear", 0f, 0f, HalfW);
            Set(glove, "equipToggle", SwitchRow(card, "Equip", "@glove.wear", glove, "ToggleEquip"));
            Set(glove, "adjustButton", PressRow(card, "Adjust", "@glove.fitting", glove, "BeginAdjust"));
            Set(glove, "catchVolumeToggle", SwitchRow(card, "CatchArea", "@glove.catchArea", glove, "_CatchVolumeToggled"));
            Set(style, "resetOffsetButton", PressRow(card, "ResetOffset", "@glove.resetOffset", style, "_ResetOffset", opens: false));
            float y = card.End() - CardGap + 6f;
            Set(glove, "hintTmp", Paragraph(page, "Hint", RowPad, y, HalfW - 2f * RowPad, 68f, "", TextSub, AccentText));
            y += 68f + 6f;
            Text(page, "TypeHeading", RowPad, y, 180f, HeadingH, "@glove.type", TextSub, SubText);
            Set(style, "typeHintTmp", Text(page, "TypeHint", 220f, y, HalfW - 220f - RowPad, HeadingH, "", TextSub, AccentText, TextAlignmentOptions.MidlineRight));
            var types = GloveTiles(page, "Type", 0f, y + HeadingH + 6f, style, false, out var typeTexts, out var typeFills, out _);
            Set(style, "typeButtons", types);
            Set(style, "typeTexts", typeTexts);
            Set(style, "typeFills", typeFills);

            // Right: the look, from the presets or a picture.
            card = Card.At(page, "Picture", RightX, 0f, HalfW);
            Set(style, "customToggle", SwitchRow(card, "Use", "@glove.usePicture", style, "_CustomToggled"));
            var row = card.Row("Address", 188f);
            var url = UrlField(row, "Url", RowPad, 22f, HalfW - 2f * RowPad, 72f, "https://");
            UnityEventTools.AddStringPersistentListener(url.onEndEdit, style.SendCustomEvent, "_UrlEntered");
            Set(style, "urlField", url);
            Set(style, "customStatusTmp", Paragraph(row, "Status", RowPad, 104f, HalfW - 2f * RowPad, 74f, "", TextSub, SubText));
            y = card.End();
            var look = Area(page, "LookHeading", RightX, y, HalfW, HeadingH);
            Text(look, "Text", RowPad, 0f, HalfW - 2f * RowPad, HeadingH, "@glove.look", TextSub, SubText);
            var skins = GloveTiles(page, "Skin", RightX, y + HeadingH + 6f, style, true, out var skinTexts, out var skinFills, out var previews);
            Set(style, "skinHeading", look.gameObject);
            Set(style, "skinButtons", skins);
            Set(style, "skinTexts", skinTexts);
            Set(style, "skinFills", skinFills);
            Set(style, "skinPreviews", previews);
            Set(style, "normalColor", ButtonColor);
            Set(style, "selectedColor", ChosenColor);

            BuildGloveAdjustPanel(page, glove);
            return page.gameObject;
        }

        // The slots of a choice of gloves, two in a row; the view hides the ones it has nothing for.
        private static Button[] GloveTiles(RectTransform page, string name, float x, float y, UdonBehaviour view, bool pictures,
            out TextMeshProUGUI[] texts, out Image[] fills, out RawImage[] previews)
        {
            const float gap = 12f, h = 88f;
            float w = (HalfW - gap) / 2f;
            var buttons = new Button[GloveSlots];
            texts = new TextMeshProUGUI[GloveSlots];
            fills = new Image[GloveSlots];
            previews = new RawImage[GloveSlots];
            for (int i = 0; i < GloveSlots; i++)
            {
                buttons[i] = SegmentButton(page, name + i, x + (i % 2) * (w + gap), y + (i / 2) * (h + gap), w, h, "", view, "_" + name + i, out fills[i], out texts[i]);
                if (!pictures) continue;
                var go = new GameObject("Preview", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
                go.layer = page.gameObject.layer;
                go.transform.SetParent(buttons[i].transform, false);
                Place((RectTransform)go.transform, 14f, 14f, h - 28f, h - 28f, 1f);
                previews[i] = go.GetComponent<RawImage>();
                previews[i].raycastTarget = false;
                Place(texts[i].rectTransform, h - 4f, 0f, w - h - 8f, h, 1f);
            }
            return buttons;
        }

        // Fitting the glove (GloveLockerBehaviour.adjustPanel): over the whole page while adjusting,
        // inside the menu so the glove in the world stays visible.
        private static void BuildGloveAdjustPanel(RectTransform page, UdonBehaviour glove)
        {
            var panel = Area(page, "GloveAdjustPanel", -PadX, -PadY, ContentW, PageH);
            var ground = Box(panel, "Ground", 0f, 0f, ContentW, PageH, Ground, 1f, true); // presses do not reach the page below
            ground.sprite = null;
            var inner = Area(panel, "Inner", PadX, PadY, InnerW, InnerH);
            Text(inner, "Title", RowPad, 0f, InnerW - 2f * RowPad, 64f, "@glove.fitting", 34f, TextColor);
            var status = Paragraph(inner, "Status", RowPad, 96f, InnerW - 2f * RowPad, 150f, "", TextMain, AccentText);
            status.alignment = TextAlignmentOptions.Center;
            var card = Card.At(inner, "Fitting", 0f, 270f, InnerW);
            const float handW = 250f, bh = 76f;
            var row = card.Row("Hand", 128f);
            RowName(row, "@glove.hand", 700f);
            float x = InnerW - RowPad - 2f * handW - 12f;
            var left = SegmentButton(row, "LeftHand", x, (128f - bh) / 2f, handW, bh, "@glove.left", glove, "SetLeftHand", out var leftFill, out _, TextRow);
            var right = SegmentButton(row, "RightHand", x + handW + 12f, (128f - bh) / 2f, handW, bh, "@glove.right", glove, "SetRightHand", out var rightFill, out _, TextRow);
            Set(glove, "scaleTmp", StepperRow(card, "Size", "@glove.size", glove, "ScaleDown", "ScaleUp", out var down, out var up, 128f));
            card.End();
            const float mainW = 620f, sideW = 300f;
            var cancel = Flat(inner, "Cancel", 0f, BarY, sideW, BarH, "@glove.cancel", Look.Plain, glove, "CancelAdjust", TextRow);
            var save = Flat(inner, "Save", InnerW - mainW, BarY, mainW, BarH, "", Look.Main, glove, "ConfirmAdjust", out var saveText, TextMain);

            Set(glove, "adjustPanel", panel.gameObject);
            Set(glove, "leftHandImage", leftFill);
            Set(glove, "rightHandImage", rightFill);
            Set(glove, "leftHandButton", left);
            Set(glove, "rightHandButton", right);
            Set(glove, "normalColor", ButtonColor);
            Set(glove, "selectedColor", ChosenColor);
            Set(glove, "scaleDownButton", down);
            Set(glove, "scaleUpButton", up);
            Set(glove, "adjustStatusTmp", status);
            Set(glove, "saveButton", save);
            Set(glove, "saveTmp", saveText);
            Set(glove, "cancelButton", cancel);
            panel.gameObject.SetActive(false);
        }

        // A one-line VRChat URL input (VRCUrlInputField: a URL cannot be set from text in Udon).
        private static VRC.SDK3.Components.VRCUrlInputField UrlField(RectTransform parent, string name, float x, float y, float w, float h, string placeholder)
        {
            var image = Box(parent, name, x, y, w, h, TrackColor, ButtonRadius, true);
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            UnityEngine.UI.Text TextChild(string childName, string value, Color color)
            {
                var child = new GameObject(childName, typeof(RectTransform), typeof(CanvasRenderer), typeof(UnityEngine.UI.Text));
                child.layer = image.gameObject.layer;
                child.transform.SetParent(image.transform, false);
                var rect = (RectTransform)child.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = new Vector2(22f, 4f);
                rect.offsetMax = new Vector2(-22f, -4f);
                var text = child.GetComponent<UnityEngine.UI.Text>();
                text.font = font;
                text.fontSize = (int)TextButton;
                text.color = color;
                text.alignment = TextAnchor.MiddleLeft;
                text.supportRichText = false;
                text.horizontalOverflow = HorizontalWrapMode.Overflow;
                text.text = value;
                return text;
            }
            var placeholderText = TextChild("Placeholder", placeholder, OffText);
            var valueText = TextChild("Text", "", TextColor);
            var field = image.gameObject.AddComponent<VRC.SDK3.Components.VRCUrlInputField>();
            field.targetGraphic = image;
            field.textComponent = valueText;
            field.placeholder = placeholderText;
            field.lineType = VRC.SDK3.Components.VRCUrlInputField.LineType.SingleLine;
            field.navigation = new Navigation { mode = Navigation.Mode.None };
            return field;
        }

        // ---- Pitch types (docs/development/player-perks.md, "Pitch page") ----

        // PitchType ids 0..9 and their keys in MenuTexts.tsv ("pitch.").
        internal static readonly string[] PitchKeys = { "FF", "FT", "SI", "FC", "SL", "ST", "CU", "FS", "CH", "KN" };

        private static GameObject BuildPitchTypesPage(RectTransform host, UdonBehaviour view, UdonBehaviour navigation)
        {
            var page = Page(host, "PitchTypesPage");
            Text(page, "Title", RowPad, 0f, 700f, 64f, "@pitches.title", 34f, TextColor);
            Set(view, "countText", Text(page, "Count", InnerW - 300f - RowPad, 0f, 300f, 64f, "", TextMain, TextColor, TextAlignmentOptions.MidlineRight));
            const float rowH = 116f, badge = 56f;
            var toggles = new Toggle[PitchRepertoire.TypeCount];
            var badges = new Image[toggles.Length];
            var numbers = new TextMeshProUGUI[toggles.Length];
            float y = 0f;
            for (int column = 0; column < 2; column++)
            {
                var card = Card.At(page, "Types" + (column + 1), column * RightX, 76f, HalfW);
                for (int type = column * 5; type < (column + 1) * 5; type++)
                {
                    var row = card.Row(PitchKeys[type], rowH);
                    RowName(row, "@pitch." + PitchKeys[type], HalfW - 2f * RowPad - badge - 12f);
                    badges[type] = Box(row, "Badge", HalfW - RowPad - badge, (rowH - badge) / 2f, badge, badge, Color.clear, badge / 2f);
                    numbers[type] = Text(row, "Number", HalfW - RowPad - badge, (rowH - badge) / 2f, badge, badge, "", TextButton, OnAccentColor, TextAlignmentOptions.Center);
                    var toggle = row.gameObject.AddComponent<Toggle>();
                    Veil(toggle, HalfW, rowH, CardRadius, CardColor);
                    toggles[type] = SetUpToggle(toggle, null, view, "_OnTypeToggle", false);
                }
                y = card.End();
            }
            var status = Text(page, "Status", RowPad, y - CardGap + 6f, InnerW - 2f * RowPad, 44f, "", TextButton, AccentText);
            var more = Card.At(page, "More", 0f, y + 38f, InnerW);
            PressRow(more, "ToPerks", "@pitches.more", navigation, "_SelectPerks", out var perk, out _);
            perk.text = "@page.perks";
            more.End();
            Set(view, "typeToggles", toggles);
            Set(view, "typeBadges", badges);
            Set(view, "typeNumbers", numbers);
            Set(view, "statusText", status);
            Set(view, "usedColor", AccentColor);
            Set(view, "lockedColor", OffText);
            return page.gameObject;
        }

        // ---- Perks (docs/development/perk-build.md) ----

        // The first perk of each card (PerkCards.AllCards order), for its icon and name key.
        private static int[] CardPerks(out int[] table, out int[] categories, out int cards)
        {
            table = new int[PerkCards.PageCardMax * PerkCards.SlotCount];
            categories = new int[PerkCards.PageCardMax];
            cards = PerkCards.AllCards(table, categories);
            var firsts = new int[cards];
            for (int card = 0; card < cards; card++)
            {
                int first = table[card * PerkCards.SlotCount + PerkCards.SlotI];
                firsts[card] = first != 0 ? first : table[card * PerkCards.SlotCount + PerkCards.SlotDebuff];
            }
            return firsts;
        }

        private const float StageH = 76f, StageGap = 8f;

        // One series: its icon, its name and a button per stage (`toggle` and `label` get card x SlotCount + slot).
        private static void PerkRow(Card card, int index, int first, int[] table, float h, float stageW, ToggleGroup group, UdonBehaviour view,
            Toggle[] toggles, TextMeshProUGUI[] labels, Image[] fills)
        {
            string key = PerkPageBehaviour.IconName(first);
            var row = card.Row(key, h, 106f);
            const float side = 50f;
            IconImage(row, "Icon", RowPad, (h - side) / 2f, side, MenuIconFolder + key + ".svg").color = TextColor;
            float stagesW = PerkCards.SlotCount * stageW + (PerkCards.SlotCount - 1) * StageGap;
            float x = card.W - 24f - stagesW;
            RowName(row, "@perk." + key, x - 106f - 12f, 106f);
            for (int slot = 0; slot < PerkCards.SlotCount; slot++)
            {
                int at = index * PerkCards.SlotCount + slot;
                if (table[at] == 0 && (slot != PerkCards.SlotStandard || group == null)) continue;
                var button = Box(row, "Stage" + slot, x + slot * (stageW + StageGap), (h - StageH) / 2f, stageW, StageH, ButtonColor, ButtonRadius);
                var chosen = Box(button.transform, "Chosen", 0f, 0f, stageW, StageH, ChosenColor, ButtonRadius);
                var label = Text(button.transform, "Label", 4f, 0f, stageW - 8f, StageH, "", TextButton, TextColor, TextAlignmentOptions.Center);
                label.lineSpacing = -18f;
                var toggle = button.gameObject.AddComponent<Toggle>();
                if (group != null) toggle.graphic = chosen;
                else chosen.gameObject.SetActive(false);
                Veil(toggle, stageW, StageH, ButtonRadius, CardColor);
                toggles[at] = SetUpToggle(toggle, group, view, "_OnStageToggle", group != null && slot == PerkCards.SlotStandard);
                labels[at] = label;
                if (fills != null) fills[at] = button;
            }
        }

        private static GameObject BuildPerksPage(RectTransform host, UdonBehaviour view)
        {
            var page = Page(host, "PerksPage");
            const float leftW = 1070f, topH = 72f, bodyY = topH + 24f;
            Set(view, "buildToggles", Segments(page, "Builds", 0f, 0f, 640f, topH, new[] { "@perks.build1", "@perks.build2", "@perks.build3" },
                view, new[] { "_OnBuildToggle" }, 0));
            const float pointsW = 230f, shortW = 190f;
            var points = Text(page, "Points", InnerW - pointsW, 0f, pointsW, topH, "", 46f, GoodText, TextAlignmentOptions.MidlineRight);
            points.fontStyle = FontStyles.Bold;
            Set(view, "pointsText", points);
            Set(view, "shortText", Text(page, "Short", InnerW - pointsW - shortW, 0f, shortW, topH, "", 34f, BadText, TextAlignmentOptions.MidlineRight));
            var status = Paragraph(page, "Status", 664f, 0f, InnerW - pointsW - shortW - 664f - 12f, topH, "", TextSub, AccentText);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            Set(view, "statusText", status);

            Set(view, "sectionToggles", Segments(page, "Categories", 0f, bodyY, leftW, topH,
                new[] { "@perks.batting", "@perks.pitching", "@perks.running", "@perks.fielding", "@perks.visual" }, view, new[] { "_OnSectionToggle" }, 0));
            var firsts = CardPerks(out var table, out var categories, out int cards);
            var toggles = new Toggle[cards * PerkCards.SlotCount];
            var labels = new TextMeshProUGUI[toggles.Length];
            var sections = new GameObject[PerkCatalog.CategoryCount];
            for (int k = 0; k < sections.Length; k++)
            {
                var card = Card.At(page, PerkCatalog.CategoryName(k).Replace(" ", ""), 0f, bodyY + topH + 16f, leftW);
                for (int c = 0; c < cards; c++)
                    if (categories[c] == k)
                        PerkRow(card, c, firsts[c], table, 108f, 108f, Group(Area(card.Root, "Group" + c, 0f, 0f, 1f, 1f)), view, toggles, labels, null);
                card.End();
                sections[k] = card.Root.gameObject;
                sections[k].SetActive(k == 0);
            }
            Set(view, "sections", sections);
            Set(view, "stageToggles", toggles);
            Set(view, "stageLabels", labels);

            const float rightX = leftW + CardGap, rowH = 66f, clearH = 92f;
            float rightW = InnerW - rightX;
            float listY = Heading(page, "ChosenHeading", rightX, bodyY + 14f, rightW, "@perks.chosen");
            float listH = InnerH - clearH - CardGap - listY;
            var list = Card.At(page, "Chosen", rightX, listY, rightW);
            list.End(listH);
            const int rows = 24;
            var content = ScrollArea(list.Root, "List", 0f, 8f, rightW - 12f, listH - 16f, rows * rowH, out _);
            float rowW = rightW - 12f - ScrollbarGap - ScrollbarW;
            var rowObjects = new GameObject[rows];
            var names = new TextMeshProUGUI[rows];
            var effects = new TextMeshProUGUI[rows];
            var costs = new TextMeshProUGUI[rows];
            for (int i = 0; i < rows; i++)
            {
                var row = Area(content, "Perk" + (i + 1), 0f, i * rowH, rowW, rowH);
                names[i] = Text(row, "Name", 28f, 0f, 226f, rowH, "", TextButton, TextColor);
                effects[i] = Text(row, "Effect", 258f, 0f, rowW - 258f - 84f, rowH, "", TextSub, GoodText, TextAlignmentOptions.MidlineRight);
                costs[i] = Text(row, "Points", rowW - 78f, 0f, 72f, rowH, "", TextSub, SubText, TextAlignmentOptions.MidlineRight);
                rowObjects[i] = row.gameObject;
                rowObjects[i].SetActive(false);
            }
            Set(view, "chosenRows", rowObjects);
            Set(view, "chosenNames", names);
            Set(view, "chosenEffects", effects);
            Set(view, "chosenPoints", costs);
            Set(view, "chosenContent", content);
            Set(view, "chosenPitch", rowH);
            Set(view, "clearButton", SegmentButton(page, "Clear", rightX, InnerH - clearH, rightW, clearH, "", view, "_Clear", out var clearFill, out var clearText));
            Set(view, "clearFill", clearFill);
            Set(view, "clearText", clearText);
            Set(view, "buffColor", GoodText);
            Set(view, "debuffColor", AccentText);
            Set(view, "badColor", BadText);
            Set(view, "offColor", OffText);
            Set(view, "clearColor", DangerColor);
            Set(view, "clearAgainColor", AccentText);
            Set(view, "clearTextColor", TextColor);
            return page.gameObject;
        }

        // ---- Pitch & throw ----

        // ManualPitchPlayerSettingsBehaviour.SettingsName: found by name by every mound.
        private static GameObject BuildThrowingPage(RectTransform host, UdonBehaviour pitch, UdonBehaviour pitcherSettings, UdonBehaviour fielding)
        {
            var page = Page(host, "ThrowingPage");
            const float h = 112f;
            float y = Heading(page, "PitchingHeading", 0f, 0f, InnerW, "@throwing.pitching");
            var card = Card.At(page, "Pitching", 0f, y, InnerW);
            Set(pitch, "rubberToggles", SegmentRow(card, "PitchFrom", "@throwing.pitchFrom", new[] { "@throwing.mound", "@throwing.plate" },
                pitch, "_RubberContactToggled", 0, h: h));
            var row = card.Row("Release", h);
            RowName(row, "@throwing.release", 420f);
            var release = Text(row, "Value", 470f, 10f, InnerW - 470f - RowPad, 48f, "", 30f, TextColor, TextAlignmentOptions.MidlineRight);
            Set(pitch, "releaseText", release);
            Set(pitch, "guideText", Text(row, "Guide", 470f, 58f, InnerW - 470f - RowPad, 42f, "", TextSub, SubText, TextAlignmentOptions.MidlineRight));
            PressRow(card, "Reset", "@throwing.resetRelease", pitch, "ResetReleasePlate", h, opens: false);
            y = card.End() - CardGap + 6f;
            Set(pitch, "rubberText", Text(page, "NoFeet", RowPad, y, InnerW - 2f * RowPad, 44f, "", TextSub, AccentText));
            Set(pitch, "settings", pitcherSettings);
            // The restored setting arrives after the page was drawn first.
            Set(pitcherSettings, "changeListener", pitch);

            y = Heading(page, "ThrowingHeading", 0f, y + 56f, InnerW, "@throwing.throwing");
            card = Card.At(page, "Throwing", 0f, y, InnerW);
            Set(fielding, "targetToggles", SegmentRow(card, "Aim", "@throwing.aim", new[] { "@throwing.teammates", "@throwing.bases" },
                fielding, "_InvertTargetToggled", 0, h: h));
            Set(fielding, "releaseToggles", SegmentRow(card, "LetGo", "@throwing.letGo", new[] { "@throwing.gripOnly", "@throwing.trigger" },
                fielding, "_TriggerReleaseToggled", 1, h: h));
            card.End();
            return page.gameObject;
        }
    }
}
