using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Editor
{
    // The Prepare category: Glove, Pitch types, Perks, Bat, Pitch & throw, Profile (docs/development/menu.md).
    internal static partial class UnifiedMenuBuilder
    {
        private const float HalfW = (InnerW - CardGap) / 2f, RightX = HalfW + CardGap;

        // ---- Glove (docs/development/glove-variants.md, fielding-system.md) ----

        private const int GloveSlots = 8; // GloveStylePageBehaviour.SlotCount

        private static GameObject BuildGlovePage(RectTransform host, UdonBehaviour glove, UdonBehaviour style)
        {
            var page = Page(host, "GlovePage");
            // Left: how it is worn (the header puts it on and takes it off), and the type.
            var card = Card.At(page, "Wear", 0f, 0f, HalfW);
            Set(glove, "adjustButton", PressRow(card, "Adjust", "@glove.fitting", glove, "BeginAdjust"));
            Set(glove, "catchVolumeToggle", SwitchRow(card, "CatchArea", "@glove.catchArea", glove, "_CatchVolumeToggled"));
            Set(style, "resetOffsetButton", PressRow(card, "ResetOffset", "@glove.resetOffset", style, "_ResetOffset", opens: false));
            float y = card.End();
            Text(page, "TypeHeading", RowPad, y, 180f, HeadingH, "@glove.type", TextSub, SubText);
            Set(style, "typeHintTmp", Text(page, "TypeHint", 220f, y, HalfW - 220f - RowPad, HeadingH, "", TextSub, AccentText, TextAlignmentOptions.MidlineRight));
            var types = GloveTiles(page, "Type", 0f, y + HeadingH + 6f, style, false, out var typeTexts, out var typeFills, out _);
            Set(style, "typeButtons", types);
            Set(style, "typeTexts", typeTexts);
            Set(style, "typeFills", typeFills);
            // Under the last of the types.
            Set(glove, "hintTmp", Paragraph(page, "Hint", RowPad, y + HeadingH + 6f + GloveSlots / 2 * 100f + 6f, HalfW - 2f * RowPad, 68f, "", TextSub, AccentText));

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

        // ---- Profile (docs/development/player-profile.md) ----

        // The hosts to put a picture on and the address to copy: names and addresses, the same in every language.
        private static readonly (string host, string address)[] PictureHosts =
        {
            ("Imgur", "i.imgur.com/\u2026.png"), ("ImgBB", "i.ibb.co/\u2026"), ("Postimages", "i.postimg.cc/\u2026"),
            ("Dropbox", "dl.dropboxusercontent.com/\u2026"), ("GitHub Pages", "\u2026.github.io/\u2026"),
        };

        private const float ProfileLeftW = 1040f, ProfileRightX = ProfileLeftW + CardGap, ProfileRightW = InnerW - ProfileRightX;
        private const float ProfilePad = 28f, ProfileColumnH = 848f;

        private static GameObject BuildProfilePage(RectTransform host, UdonBehaviour view)
        {
            var page = Page(host, "ProfilePage");
            const float leftW = ProfileLeftW, pad = ProfilePad;

            // The published picture.
            float y = Heading(page, "NowHeading", 0f, 0f, leftW, "@profile.now");
            var now = Card.At(page, "Now", 0f, y, leftW);
            var row = now.Row("Picture", 164f);
            Set(view, "ownEmpty", EmptyPicture(row, "None", 20f, 20f, 124f));
            Set(view, "ownImage", PictureView(row, "Picture", 20f, 20f, 124f));
            Set(view, "ownStateText", Text(row, "State", 172f, 28f, 510f, 48f, "", TextRow, TextColor));
            var note = Paragraph(row, "Note", 172f, 78f, 510f, 68f, "", TextMin, SubText);
            note.richText = false;
            note.lineSpacing = 0f;
            Set(view, "ownNoteText", note);
            Set(view, "removeButton", Flat(row, "Remove", leftW - pad - 300f, 50f, 300f, 64f, "", Look.Plain, view, "_Remove", out var removeText));
            Set(view, "removeText", removeText);

            // Another one.
            y = Heading(page, "ChangeHeading", 0f, now.End(), leftW, "@profile.change");
            var change = Card.At(page, "Change", 0f, y, leftW);
            row = change.Row("Address", 116f, pad);
            var url = UrlField(row, "Url", pad, 22f, 728f, 72f, "https://");
            UnityEventTools.AddStringPersistentListener(url.onEndEdit, view.SendCustomEvent, "_UrlEdited");
            Set(view, "urlInput", url);
            Flat(row, "HowTo", leftW - pad - 240f, 22f, 240f, 72f, "@profile.howTo", Look.Plain, view, "_HowTo");
            row = change.Row("Check", 120f, pad);
            Set(view, "stateBar", Box(row, "Bar", pad, 22f, 14f, 76f, LineColor, 4f));
            var state = Paragraph(row, "Text", 64f, 14f, leftW - 64f - pad, 92f, "", TextButton, TextColor);
            state.alignment = TextAlignmentOptions.MidlineLeft;
            state.lineSpacing = 0f;
            Set(view, "stateText", state);
            row = change.Row("Buttons", 120f, pad);
            Set(view, "useButton", Flat(row, "Use", pad, 22f, 584f, 76f, "@profile.use", Look.Main, view, "_Use"));
            Set(view, "cancelButton", Flat(row, "Cancel", pad + 600f, 22f, 384f, 76f, "@profile.cancel", Look.Plain, view, "_Cancel"));

            y = change.End() - 4f;
            string[] lines = { "@profile.everyone", "@profile.host", "@profile.kept" };
            for (int i = 0; i < lines.Length; i++)
                Text(page, "Line" + i, RowPad, y + i * 44f, leftW - RowPad, 44f, lines[i], TextSub, i == 0 ? TextColor : SubText);

            BuildPicturePreview(page, view);
            BuildPictureHelp(page, view);
            return page.gameObject;
        }

        // How it will look: large, on the stadium screen, and the smallest on the broadcast. The number and the
        // position are samples, in colours of the first team colours.
        private static void BuildPicturePreview(RectTransform page, UdonBehaviour view)
        {
            const float w = ProfileRightW, pad = ProfilePad, plateW = w - 2f * pad, plateH = 139f, rowH = 68f, large = 430f;
            var column = Area(page, "Preview", ProfileRightX, 0f, w, InnerH);
            var card = Card.At(column, "Card", 0f, Heading(column, "Heading", 0f, 0f, w, "@profile.preview"), w);
            card.End(ProfileColumnH);
            var root = card.Root;
            var images = new RawImage[3];
            var empties = new GameObject[3];
            Color team = Hex("#F97704"), ink = Hex("#091315"), gold = Hex("#FFD36E");

            empties[0] = EmptyPicture(root, "None", (w - large) / 2f, 28f, large);
            images[0] = PictureView(root, "Large", (w - large) / 2f, 28f, large);
            Text(root, "Stadium", pad, 470f, plateW, HeadingH, "@profile.stadium", TextMin, SubText, TextAlignmentOptions.Center);
            var plate = Flush(root, "Plate", pad, 524f, plateW, plateH, ink);
            empties[1] = Flush(plate, "Number", 0f, 0f, plateH, plateH, team).gameObject;
            Sample(empties[1].transform, "Text", 0f, 0f, plateH, plateH, "4", 100f, ink, TextAlignmentOptions.Center);
            images[1] = PictureView(plate, "Picture", 0f, 0f, plateH);
            Flush(plate, "Stripe", plateH, 0f, 4f, plateH, team);
            Sample(plate, "Position", plateH + 27f, 18f, 300f, 36f, "FIRST BASE", TextMin, team, TextAlignmentOptions.MidlineLeft);
            var name = Sample(plate, "PlayerName", plateH + 27f, 56f, plateW - plateH - 40f, 62f, "", 44f, Color.white, TextAlignmentOptions.MidlineLeft);
            Set(view, "previewName", name);

            Text(root, "Broadcast", pad, 684f, plateW, HeadingH, "@profile.broadcast", TextMin, SubText, TextAlignmentOptions.Center);
            var row = Flush(root, "Row", pad, 738f, plateW, rowH, Hex("#111E2A"));
            Sample(row, "Number", 0f, 0f, rowH, rowH, "4", 46f, Color.white, TextAlignmentOptions.Center);
            empties[2] = Flush(row, "None", rowH, 0f, rowH, rowH, team).gameObject;
            images[2] = PictureView(row, "Picture", rowH, 0f, rowH);
            Sample(row, "Position", 158f, 0f, 90f, rowH, "1B", 34f, gold, TextAlignmentOptions.MidlineLeft);
            Set(view, "previewImages", images);
            Set(view, "previewEmpties", empties);
            Set(view, "previewColumn", column.gameObject);
        }

        // A plain rectangle, as the screens outside the menu have them.
        private static Transform Flush(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            var box = Box(parent, name, x, y, w, h, color, 1f);
            box.sprite = null;
            box.type = Image.Type.Simple;
            return box.transform;
        }

        // A text in the letters of the stadium screen and the broadcast.
        private static TextMeshProUGUI Sample(Transform parent, string name, float x, float y, float w, float h, string text, float size, Color color,
            TextAlignmentOptions align)
        {
            var label = Text(parent, name, x, y, w, h, text, size, color, align);
            label.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(BackScreenMovieBuilder.TextFontPath);
            label.richText = false;
            return label;
        }

        // How to get an address, in the place of the preview.
        private static void BuildPictureHelp(RectTransform page, UdonBehaviour view)
        {
            const float w = ProfileRightW, pad = ProfilePad, inW = w - 2f * pad;
            var column = Area(page, "HowToPanel", ProfileRightX, 0f, w, InnerH);
            var card = Card.At(column, "Card", 0f, Heading(column, "Heading", 0f, 0f, w, "@profile.howTo"), w);
            TextMeshProUGUI Lines(RectTransform row, string name, float y, float h, string text, Color color)
            {
                var lines = Paragraph(row, name, pad, y, inW, h, text, TextMin, color);
                lines.lineSpacing = 0f;
                return lines;
            }
            var steps = card.Row("Steps", 266f);
            for (int i = 0; i < 3; i++) Lines(steps, "Step" + i, 22f + i * 80f, 72f, "@profile.step" + (i + 1), TextColor);
            var hosts = card.Row("Hosts", 288f, pad);
            Text(hosts, "Heading", pad, 14f, inW, HeadingH, "@profile.hosts", TextMin, SubText);
            for (int i = 0; i < PictureHosts.Length; i++)
            {
                float y = 60f + i * 44f;
                Text(hosts, "Host" + i, pad, y, 176f, HeadingH, PictureHosts[i].host, TextMin, TextColor);
                Text(hosts, "Address" + i, pad + 180f, y, inW - 180f, HeadingH, PictureHosts[i].address, TextMin, AccentText);
            }
            var notes = card.Row("Notes", 294f, pad);
            Lines(notes, "Page", 16f, 72f, "@profile.notPage", SubText);
            Lines(notes, "Discord", 94f, 72f, "@profile.discord", SubText);
            Lines(notes, "Vr", 172f, 104f, "@profile.vr", SubText);
            card.End(ProfileColumnH);
            Set(view, "howToPanel", column.gameObject);
            column.gameObject.SetActive(false);
        }

        private static RawImage PictureView(Transform parent, string name, float x, float y, float side)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, side, side, 1f);
            var image = go.GetComponent<RawImage>();
            image.raycastTarget = false;
            image.enabled = false;
            return image;
        }

        // Where a picture goes while there is none.
        private static GameObject EmptyPicture(Transform parent, string name, float x, float y, float side)
        {
            var box = Box(parent, name, x, y, side, side, ButtonColor, 4f);
            Text(box.transform, "Dash", 0f, 0f, side, side, "-", TextMain, SubText, TextAlignmentOptions.Center);
            return box.gameObject;
        }

        // ---- Pitch types (docs/development/player-perks.md, "Pitch page") ----

        // PitchType ids 0..9 and their keys in MenuTexts.tsv ("pitch.").
        internal static readonly string[] PitchKeys = { "FF", "FT", "SI", "FC", "SL", "ST", "CU", "FS", "CH", "KN" };

        private static GameObject BuildPitchTypesPage(RectTransform host, UdonBehaviour view, UdonBehaviour navigation)
        {
            var page = Page(host, "PitchTypesPage");
            const float leftW = 800f, rightX = 840f, rightW = InnerW - rightX, slotH = 108f, gap = 14f, frame = 3f;

            // Left: the slots in order.
            Text(page, "Title", RowPad, 0f, 500f, 46f, "@pitches.title", TextSub, SubText);
            Set(view, "countText", Text(page, "Count", leftW - 200f - RowPad, 0f, 200f, 46f, "", TextRow, TextColor, TextAlignmentOptions.MidlineRight));
            const int slots = PitchRepertoire.MaxSlots;
            var slotButtons = new Button[slots];
            var slotFills = new Image[slots];
            var slotFrames = new Image[slots];
            var numbers = new TextMeshProUGUI[slots];
            var names = new TextMeshProUGUI[slots];
            var locks = new GameObject[slots];
            var removes = new GameObject[slots];
            for (int i = 0; i < slots; i++)
            {
                float y = 59f + i * (slotH + gap);
                var slot = Area(page, "Slot" + (i + 1), 0f, y, leftW, slotH);
                slotFrames[i] = Box(slot, "Frame", 0f, 0f, leftW, slotH, LineColor, CardRadius);
                slotFills[i] = Box(slot, "Fill", frame, frame, leftW - 2f * frame, slotH - 2f * frame, CardColor, CardRadius - frame);
                numbers[i] = Text(slot, "Number", RowPad, 0f, 44f, slotH, (i + 1).ToString(), TextRow, AccentText);
                var locked = IconImage(slot, "Lock", 84f, (slotH - 32f) / 2f, 32f, LockIcon);
                locked.color = SubText;
                locks[i] = locked.gameObject;
                locked.gameObject.SetActive(false);
                const float removeW = 130f, removeH = 68f;
                names[i] = Text(slot, "Name", 138f, 0f, leftW - 138f - removeW - 36f, slotH, "", TextRow, TextColor);
                slotButtons[i] = slot.gameObject.AddComponent<Button>();
                Veil(slotButtons[i], leftW, slotH, CardRadius, Ground);
                if (i == 0)
                {
                    // The first slot always holds the four-seam.
                    slotButtons[i].interactable = false;
                    var colors = slotButtons[i].colors;
                    colors.disabledColor = Color.clear;
                    slotButtons[i].colors = colors;
                    Text(slot, "Fixed", leftW - 18f - removeW, 0f, removeW, slotH, "@pitches.fixed", TextButton, SubText, TextAlignmentOptions.Center);
                    continue;
                }
                OnClick(slotButtons[i], view, "_Slot" + (i + 1));
                removes[i] = Flat(slot, "Remove", leftW - 18f - removeW, (slotH - removeH) / 2f, removeW, removeH, "@pitches.remove", Look.Plain, view, "_Remove" + (i + 1)).gameObject;
                removes[i].SetActive(false);
            }
            Set(view, "slotButtons", slotButtons);
            Set(view, "slotFills", slotFills);
            Set(view, "slotFrames", slotFrames);
            Set(view, "slotNumbers", numbers);
            Set(view, "slotNames", names);
            Set(view, "slotLocks", locks);
            Set(view, "removeButtons", removes);

            // Right: every type, with the slot it is in.
            Text(page, "TypesTitle", rightX + RowPad, 0f, rightW - 2f * RowPad, 46f, "@home.pitches", TextSub, SubText);
            const float badge = 44f, hole = 36f;
            float typeW = (rightW - gap) / 2f;
            const int types = PitchRepertoire.TypeCount;
            var typeButtons = new Button[types];
            var typeFills = new Image[types];
            var typeFrames = new Image[types];
            var badges = new Image[types];
            var holes = new Image[types];
            var typeNumbers = new TextMeshProUGUI[types];
            for (int t = 0; t < types; t++)
            {
                var type = Area(page, "Type" + PitchKeys[t], rightX + (t % 2) * (typeW + gap), 59f + (t / 2) * (slotH + gap), typeW, slotH);
                typeFrames[t] = Box(type, "Frame", 0f, 0f, typeW, slotH, ButtonColor, CardRadius);
                typeFills[t] = Box(type, "Fill", frame, frame, typeW - 2f * frame, slotH - 2f * frame, ButtonColor, CardRadius - frame);
                Text(type, "Name", RowPad, 0f, typeW - 2f * RowPad - badge - 8f, slotH, "@pitch." + PitchKeys[t], TextRow, TextColor);
                float badgeX = typeW - 24f - badge, badgeY = (slotH - badge) / 2f;
                badges[t] = Box(type, "Badge", badgeX, badgeY, badge, badge, Color.clear, badge / 2f);
                holes[t] = Box(type, "BadgeHole", badgeX + (badge - hole) / 2f, badgeY + (badge - hole) / 2f, hole, hole, Color.clear, hole / 2f);
                typeNumbers[t] = Text(type, "BadgeNumber", badgeX, badgeY, badge, badge, "", TextSub, OnAccentColor, TextAlignmentOptions.Center);
                typeButtons[t] = type.gameObject.AddComponent<Button>();
                Veil(typeButtons[t], typeW, slotH, CardRadius, Ground);
                OnClick(typeButtons[t], view, "_Type" + t);
            }
            Set(view, "typeButtons", typeButtons);
            Set(view, "typeFills", typeFills);
            Set(view, "typeFrames", typeFrames);
            Set(view, "typeBadges", badges);
            Set(view, "typeBadgeHoles", holes);
            Set(view, "typeNumbers", typeNumbers);

            Set(view, "statusText", Paragraph(page, "Status", RowPad, 59f + slots * (slotH + gap) + 4f, leftW - 2f * RowPad, 90f, "", TextButton, AccentText));
            var more = Card.At(page, "More", rightX, 59f + (types + 1) / 2 * (slotH + gap), rightW);
            PressRow(more, "ToPerks", "@pitches.locked", navigation, "_SelectPerks", out var perk, out _, slotH, icon: LockIcon, nameShare: 0.6f);
            perk.text = "@pitches.lockedPerk";
            more.End();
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
            // The stages end at the right edge, whichever the series has.
            int last = PerkCards.SlotCount - 1;
            while (table[index * PerkCards.SlotCount + last] == 0) last--;
            float x = card.W - 24f - stagesW + (PerkCards.SlotCount - 1 - last) * (stageW + StageGap);
            RowName(row, "@perk." + key, x - 106f - 12f, 106f);
            for (int slot = 0; slot < PerkCards.SlotCount; slot++)
            {
                int at = index * PerkCards.SlotCount + slot;
                if (table[at] == 0 && (slot != PerkCards.SlotStandard || group == null)) continue;
                // The rules have no button for the standard stage: a weaker one closes up to the rest.
                int place = group == null && slot < PerkCards.SlotStandard ? slot + 1 : slot;
                var button = Box(row, "Stage" + slot, x + place * (stageW + StageGap), (h - StageH) / 2f, stageW, StageH, ButtonColor, ButtonRadius);
                var chosen = Chosen(button.transform, stageW, StageH, ButtonRadius);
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

        private static GameObject BuildPerksPage(RectTransform host, UdonBehaviour view, Sprite[] cardSprites)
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
            // The upgrade slots end the heading's line: their name, one mark each, and the number.
            const float markSide = 24f, markGap = 8f, countW = 84f, slotsNameW = 140f;
            float marksX = rightX + rightW - 12f - countW - 12f - PerkRules.SlotLimit * (markSide + markGap) + markGap;
            Text(page, "SlotsName", marksX - 14f - slotsNameW, bodyY + 14f, slotsNameW, HeadingH, "@perks.slots", TextSub, SubText, TextAlignmentOptions.MidlineRight);
            var marks = new Image[PerkRules.SlotLimit];
            for (int i = 0; i < marks.Length; i++)
                marks[i] = Box(page, "Slot" + (i + 1), marksX + i * (markSide + markGap), bodyY + 14f + (HeadingH - markSide) / 2f, markSide, markSide, LineColor, 5f);
            var slots = Text(page, "Slots", rightX + rightW - 12f - countW, bodyY + 14f, countW, HeadingH, "", TextRow, GoodText, TextAlignmentOptions.MidlineRight);
            slots.fontStyle = FontStyles.Bold;
            Set(view, "slotMarks", marks);
            Set(view, "slotsText", slots);
            float listH = InnerH - clearH - CardGap - listY;
            var list = Card.At(page, "Chosen", rightX, listY, rightW);
            list.End(listH);
            const int rows = 24;
            var content = ScrollArea(list.Root, "List", 0f, 8f, rightW - 12f, listH - 16f, rows * rowH, out _);
            float rowW = rightW - 12f - ScrollbarGap - ScrollbarW;
            var rowObjects = new GameObject[rows];
            var slotUsers = new Image[rows];
            var icons = new Image[rows];
            var stages = new TextMeshProUGUI[rows];
            var names = new TextMeshProUGUI[rows];
            var effects = new TextMeshProUGUI[rows];
            var costs = new TextMeshProUGUI[rows];
            for (int i = 0; i < rows; i++)
            {
                var row = Area(content, "Perk" + (i + 1), 0f, i * rowH, rowW, rowH);
                slotUsers[i] = Box(row, "SlotMark", 5f, (rowH - 14f) / 2f, 14f, 14f, Color.clear, 3f);
                icons[i] = IconImage(row, "Icon", 24f, (rowH - 36f) / 2f, 36f, MenuIconFolder + "Bunt.svg");
                stages[i] = Text(row, "Stage", 64f, 0f, 44f, rowH, "", TextSub, GoodText, TextAlignmentOptions.Center);
                names[i] = Text(row, "Name", 112f, 0f, 176f, rowH, "", TextButton, TextColor);
                effects[i] = Text(row, "Effect", 292f, 0f, rowW - 292f - 88f, rowH, "", TextSub, GoodText, TextAlignmentOptions.MidlineRight);
                costs[i] = Text(row, "Points", rowW - 78f, 0f, 72f, rowH, "", TextSub, SubText, TextAlignmentOptions.MidlineRight);
                rowObjects[i] = row.gameObject;
                rowObjects[i].SetActive(false);
            }
            Set(view, "chosenRows", rowObjects);
            Set(view, "chosenSlotMarks", slotUsers);
            Set(view, "chosenIcons", icons);
            Set(view, "chosenStages", stages);
            Set(view, "cardSprites", cardSprites);
            Set(view, "chosenNames", names);
            Set(view, "chosenEffects", effects);
            Set(view, "chosenPoints", costs);
            Set(view, "chosenContent", content);
            Set(view, "chosenPitch", rowH);
            Box(page, "ClearFrame", rightX, InnerH - clearH, rightW, clearH, LineColor, CardRadius);
            Set(view, "clearButton", SegmentButton(page, "Clear", rightX + 2f, InnerH - clearH + 2f, rightW - 4f, clearH - 4f, "", view, "_Clear", out var clearFill, out var clearText));
            Set(view, "clearFill", clearFill);
            Set(view, "clearText", clearText);
            Set(view, "buffColor", GoodText);
            Set(view, "debuffColor", BadText);
            Set(view, "badColor", BadText);
            Set(view, "slotsFullColor", AccentText);
            Set(view, "slotFreeColor", LineColor);
            Set(view, "offColor", OffText);
            Set(view, "clearColor", CardColor);
            Set(view, "clearAgainColor", AccentText);
            Set(view, "clearTextColor", BadText);
            return page.gameObject;
        }

        // ---- Bat ----
        //
        // The place of the bat's settings in the menu. Nothing behind them exists yet: every part is
        // off and the headings say so.

        private static GameObject BuildBatPage(RectTransform host)
        {
            var page = Page(host, "BatPage");
            float Part(string name, float x, float y, string heading)
            {
                Text(page, name + "Soon", x + HalfW - 260f, y, 260f - RowPad, HeadingH, "@bat.soon", TextSub, OffText, TextAlignmentOptions.MidlineRight);
                return Heading(page, name + "Heading", x, y, HalfW - 260f, heading);
            }
            void OffRow(Card into, string name, string text, float h, string value)
            {
                var row = into.Row(name, h);
                RowName(row, text, 520f).color = OffText;
                if (value != null) RowValue(row, into.W, 560f, text: value).color = OffText;
            }
            void OffSwitch(Card into, string name, string text, float h, bool on)
            {
                var row = into.Row(name, h);
                RowName(row, text, HalfW - 2f * RowPad - 150f).color = OffText;
                const float w = 122f, sh = 56f, knob = 40f;
                var track = Box(row, "Switch", HalfW - RowPad - w, (h - sh) / 2f, w, sh, TrackColor, sh / 2f);
                Box(track.transform, "Knob", on ? w - knob - 8f : 8f, 8f, knob, knob, OffText, knob / 2f);
            }

            // Left: the lock and the sweet spot.
            float below = Part("Lock", 0f, 0f, "@bat.lock");
            var card = Card.At(page, "Lock", 0f, below, HalfW);
            OffSwitch(card, "CanLock", "@bat.canLock", 104f, true);
            OffRow(card, "LeftHand", "@bat.leftHand", 92f, "—");
            OffRow(card, "RightHand", "@bat.rightHand", 92f, "—");
            OffRow(card, "ResetLock", "@bat.resetLock", 92f, null);
            below = Part("Spot", 0f, card.End(), "@bat.sweetSpot");
            card = Card.At(page, "Spot", 0f, below, HalfW);
            const float batW = 700f, batH = batW / 6f;
            var picture = card.Row("Picture", 30f + batH + 20f);
            var bat = PictureImage(picture, "Bat", (HalfW - batW) / 2f, 30f, batW, batH, "BatShape").rectTransform;
            // Where the bat's sweet spot is now: 742 of the picture's 900.
            Box(bat, "Line", batW * 742f / 900f - 3f, 12f, 6f, batH - 24f, OffText, 3f);
            Box(bat, "Spot", batW * 742f / 900f - 12f, batH / 2f - 12f, 24f, 24f, OffText, 12f);
            var fromTip = card.Row("FromTip", 108f);
            const float stepW = 96f, stepH = 68f, valueW = 210f, stepX = HalfW - RowPad - 2f * stepW - valueW;
            RowName(fromTip, "@bat.fromTip", stepX - RowPad - 12f).color = OffText;
            Off(Flat(fromTip, "Down", stepX, (108f - stepH) / 2f, stepW, stepH, "−", Look.Plain, null, null, TextMain));
            Text(fromTip, "Value", stepX + stepW, 0f, valueW, 108f, "13.5 cm", 34f, OffText, TextAlignmentOptions.Center);
            Off(Flat(fromTip, "Up", stepX + stepW + valueW, (108f - stepH) / 2f, stepW, stepH, "+", Look.Plain, null, null, TextMain));
            OffRow(card, "ResetSpot", "@bat.resetSpot", 92f, null);
            card.End();

            // Right: the shape and the look.
            const float gap = 12f, shapeH = 132f, lookH = 88f, tileW = (HalfW - gap) / 2f;
            below = Part("Shape", RightX, 0f, "@bat.shape");
            string[] shapes = { "Standard", "Thin", "Thick", "Short" }, shapeTexts = { "@bat.standard", "@bat.thin", "@bat.thick", "@bat.short" };
            float[] thickness = { 1f, 0.72f, 1.3f, 1f }, length = { 1f, 1f, 1f, 0.88f };
            for (int i = 0; i < shapes.Length; i++)
            {
                var tile = Box(page, "Shape" + shapes[i], RightX + (i % 2) * (tileW + gap), below + (i / 2) * (shapeH + gap), tileW, shapeH, OffFill, ButtonRadius).rectTransform;
                float w = 300f * length[i], h = 50f * thickness[i];
                PictureImage(tile, "Picture", (tileW - w) / 2f, 44f - h / 2f, w, h, "BatShape");
                Text(tile, "Name", 12f, 78f, tileW - 24f, 44f, shapeTexts[i], TextButton, OffText, TextAlignmentOptions.Center);
            }
            below = Part("Look", RightX, below + 2f * shapeH + gap + CardGap, "@bat.look");
            string[] looks = { "Wood", "Black", "Red", "Silver" }, lookTexts = { "@bat.wood", "@bat.black", "@bat.red", "@bat.silver" };
            for (int i = 0; i < looks.Length; i++)
            {
                var tile = Box(page, "Look" + looks[i], RightX + (i % 2) * (tileW + gap), below + (i / 2) * (lookH + gap), tileW, lookH, OffFill, ButtonRadius).rectTransform;
                Box(tile, "Colour", 14f, 14f, 60f, 60f, LineColor, 10f);
                Text(tile, "Name", 94f, 0f, tileW - 106f, lookH, lookTexts[i], TextButton, OffText);
            }
            card = Card.At(page, "Picture", RightX, below + 2f * lookH + gap + CardGap, HalfW);
            OffSwitch(card, "Use", "@bat.usePicture", 96f, false);
            OffRow(card, "Address", "@bat.pictureUrl", 96f, "—");
            card.End();
            return page.gameObject;
        }

        private static readonly Color OffFill = Hex("#22272D");

        private static void Off(Button button) { button.interactable = false; }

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
            PressRow(card, "Reset", "@throwing.resetRelease", pitch, "ResetReleasePlate", h, opens: false, ink: BadText);
            Set(pitch, "rubberText", Text(page, "NoFeet", 300f, 0f, InnerW - 300f - RowPad, HeadingH, "", TextSub, AccentText, TextAlignmentOptions.MidlineRight));
            y = card.End();
            Set(pitch, "settings", pitcherSettings);
            // The restored setting arrives after the page was drawn first.
            Set(pitcherSettings, "changeListener", pitch);

            y = Heading(page, "ThrowingHeading", 0f, y, InnerW, "@throwing.throwing");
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
