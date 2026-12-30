using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Editor
{
    // The bar over every page (docs/development/menu.md, "Header"): the glove, PLAY or TIME with the
    // umpire's two buttons, the languages and Close.
    internal static partial class UnifiedMenuBuilder
    {
        private const string PictureFolder = "Packages/org.vvbc.core/Runtime/Textures/MenuPictures/";

        // A picture of MenuPictures, imported as a sprite (with a slice border for a frame).
        private static Sprite Picture(string name, float border = 0f)
        {
            string path = PictureFolder + name + ".png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new System.InvalidOperationException("No picture at " + path);
            if (importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Single || importer.spriteBorder.x != border)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteGenerateFallbackPhysicsShape = false;
                settings.spriteBorder = Vector4.one * border;
                importer.SetTextureSettings(settings);
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = border <= 0f;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static Image PictureImage(Transform parent, string name, float x, float y, float w, float h, string picture)
        {
            var rect = Area(parent, name, x, y, w, h);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = Picture(picture);
            image.raycastTarget = false;
            return image;
        }

        // What a chosen part looks like: filled, in an accent frame.
        private static Image Chosen(Transform parent, float w, float h, float radius)
        {
            var image = Box(parent, "Chosen", 0f, 0f, w, h, Color.white, radius);
            image.sprite = Picture("Chosen", 72f);
            // The picture's line is a fifth of its corner radius.
            SetCornerRadius(image, Mathf.Min(radius, Mathf.Min(w, h) * 0.5f));
            return image;
        }

        // Children side by side, each as wide as it asks to be.
        private static RectTransform InLine(Transform parent, string name, float x, float y, float w, float h, float gap, TextAnchor align)
        {
            var rect = Area(parent, name, x, y, w, h);
            var line = rect.gameObject.AddComponent<HorizontalLayoutGroup>();
            line.spacing = gap;
            line.childAlignment = align;
            line.childControlWidth = true;
            line.childControlHeight = false;
            line.childForceExpandWidth = false;
            line.childForceExpandHeight = false;
            return rect;
        }

        private static void Wide(Component part, float w, float flexible = -1f)
        {
            var element = part.gameObject.AddComponent<LayoutElement>();
            element.preferredWidth = w;
            element.minWidth = w;
            element.flexibleWidth = flexible;
        }

        private static void BuildHeader(RectTransform screen, UdonBehaviour mainMenu, UdonBehaviour glove, UdonBehaviour fieldMode, UdonBehaviour language)
        {
            const float pad = 24f, h = 64f, y = (HeaderH - h) / 2f;
            var header = Area(screen, "Header", 0f, 0f, W, HeaderH);
            var line = Box(screen, "Divider", 0f, HeaderH, W, 3f, new Color(0f, 0f, 0f, 0.5f), 1f);
            line.sprite = null;
            Text(header, "Title", pad, 0f, 190f, HeaderH, "@menu.title", TextMain, TextColor);

            // The glove: pressed anywhere from its icon to its switch.
            const float gloveX = 234f, trackX = 416f - gloveX, trackW = 160f, knob = 48f;
            var gloveArea = Area(header, "Glove", gloveX, y, trackX + trackW, h);
            var gloveIcon = IconImage(gloveArea, "Icon", 0f, 12f, 40f, MenuIconFolder + "CatchRadius.svg");
            var gloveName = Text(gloveArea, "Name", 56f, 0f, trackX - 56f - 12f, h, "@page.glove", TextButton, TextColor);
            var track = Box(gloveArea, "Track", trackX, 0f, trackW, h, ChosenColor, h / 2f);
            var knobImage = Box(track.transform, "Knob", (trackW - knob) / 2f, (h - knob) / 2f, knob, knob, AccentColor, knob / 2f);
            var trackText = Text(track.transform, "Label", (trackW - 90f) / 2f, 0f, 90f, h, "ON", TextButton, TextColor, TextAlignmentOptions.Center);
            foreach (var centred in new[] { knobImage.rectTransform, trackText.rectTransform })
            {
                centred.anchorMin = centred.anchorMax = new Vector2(0.5f, 0.5f);
                centred.anchoredPosition = Vector2.zero;
            }
            var gloveButton = gloveArea.gameObject.AddComponent<Button>();
            Veil(gloveButton, trackX + trackW, h, h / 2f, Ground);
            // The view greys its own parts while the roster decides.
            var gloveColors = gloveButton.colors;
            gloveColors.disabledColor = Color.clear;
            gloveButton.colors = gloveColors;
            OnClick(gloveButton, glove, "ToggleEquip");
            Set(glove, "equipButton", gloveButton);
            Set(glove, "equipTrack", track);
            Set(glove, "equipKnob", knobImage);
            Set(glove, "equipText", trackText);
            Set(glove, "equipLabels", new Graphic[] { gloveIcon, gloveName });

            // PLAY or TIME now; the umpire's buttons beside it.
            var state = InLine(header, "State", 590f, y, 906f, h, 14f, TextAnchor.MiddleCenter);
            var lamp = Box(state, "Lamp", 0f, 0f, 22f, 22f, GoodText, 11f);
            Wide(lamp, 22f);
            var practiceIcon = IconImage(state, "Practice", 0f, 0f, 34f, MenuIconFolder + "CategoryPractice.svg");
            practiceIcon.color = SubText;
            Wide(practiceIcon, 34f);
            practiceIcon.gameObject.SetActive(false);
            var stateText = Label(state, "Text", 0f, 0f, 200f, h, "", TextRow, TextColor);
            const float callW = 170f, callGap = 10f;
            var calls = Area(state, "Calls", 0f, 0f, 14f + 2f * callW + callGap, h);
            Wide(calls, 14f + 2f * callW + callGap);
            Set(fieldMode, "playButton", Flat(calls, "Play", 14f, 0f, callW, h, "PLAY", Look.Main, fieldMode, "_Play", out _, TextRow));
            var time = Flat(calls, "Time", 14f + callW + callGap, 0f, callW, h, "TIME", Look.Main, fieldMode, "_Time", out var timeText, TextRow);
            time.GetComponent<Image>().color = AccentText;
            timeText.color = OnAccentColor;
            Set(fieldMode, "timeButton", time);
            Set(fieldMode, "stateText", stateText);
            Set(fieldMode, "stateLamp", lamp);
            Set(fieldMode, "practiceIcon", practiceIcon.gameObject);
            Set(fieldMode, "callButtons", calls.gameObject);

            // The languages: MenuLanguageBehaviour's flags, in its order.
            const float flagW = 90f, flagGap = 4f, flagsW = 3f * flagW + 2f * flagGap + 8f;
            var flagsTrack = Box(header, "Languages", 1510f, (HeaderH - 72f) / 2f, flagsW, 72f, TrackColor, 16f);
            var group = Group(flagsTrack.transform);
            string[] names = { "Japanese", "English", "Korean" }, pictures = { "FlagJapan", "FlagUnitedStates", "FlagKorea" };
            var toggles = new Toggle[names.Length];
            var flags = new Graphic[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                var rect = Area(flagsTrack.transform, names[i], 4f + i * (flagW + flagGap), 4f, flagW, h);
                var chosen = Chosen(rect, flagW, h, 12f);
                flags[i] = PictureImage(rect, "Flag", (flagW - 66f) / 2f, (h - 44f) / 2f, 66f, 44f, pictures[i]);
                toggles[i] = rect.gameObject.AddComponent<Toggle>();
                toggles[i].graphic = chosen;
                Veil(toggles[i], flagW, h, 12f, TrackColor);
                SetUpToggle(toggles[i], group, language, "_ChoiceToggled", i == 1);
            }
            Set(language, "choiceToggles", toggles);
            Set(language, "flags", flags);

            // Close, with the key that opens and closes the menu.
            const float closeW = 220f, keyH = 40f;
            var close = Flat(header, "Close", W - pad - closeW, y, closeW, h, "@menu.close", Look.Plain, mainMenu, "_Close", out var closeText);
            Place(closeText.rectTransform, 12f, 0f, 112f, h, 1f);
            GameObject Key(string name, float w)
            {
                var key = Area(close.transform, name, closeW - 16f - w, (h - keyH) / 2f, w, keyH);
                key.SetSiblingIndex(1);
                Box(key, "Frame", 0f, 0f, w, keyH, OffText, 10f);
                Box(key, "Fill", 2f, 2f, w - 4f, keyH - 4f, ButtonColor, 8f);
                return key.gameObject;
            }
            var stick = Key("Stick", 52f);
            IconImage(stick.transform, "Icon", 12f, 6f, 28f, MenuIconFolder + "Stick.svg");
            var tab = Key("Tab", 72f);
            Text(tab.transform, "Text", 4f, 0f, 64f, keyH, "Tab", TextMin, TextColor, TextAlignmentOptions.Center);
            stick.SetActive(false);
            Set(mainMenu, "vrKey", stick);
            Set(mainMenu, "desktopKey", tab);
        }
    }
}
