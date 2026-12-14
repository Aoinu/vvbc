using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using TsukimiCode.UdonTools.Editor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Builds the content of the VVBC Main Menu (docs/development/menu.md, "Unified menu"): the
    // category column (Match, Practice, Player, Perks, Pitch, Config), the sub tabs and the pages
    // (Umpire, Roster; Practice Settings, Batting Pitcher, Knock; Fielding (Pitcher, Throwing, Glove,
    // Feedback), Batting; the five perk categories; Pitch Repertoire; Ball), all made of
    // black.kit.vrcui parts (nested prefab instances, never copied), plus the Behaviours that draw
    // them, on an always-active Logic object, and the field-mode overlays.
    //
    // Layout in design units of the 2060 x 1143 canvas (1.55 m x 0.86 m). Every vrcui part is
    // placed at PartScale: its own proportions, paddings and borders are kept and only scaled.
    internal static class UnifiedMenuBuilder
    {
        private const string VrcUi = "Packages/black.kit.vrcui/Runtime/Prefabs/";
        private const string MenuFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Menu/";
        private const string MatchFolder = "Packages/org.vvbc.core/Runtime/Match/";
        private const string RosterFolder = "Packages/org.vvbc.core/Runtime/Match/Roster/";
        private const string BallFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Ball/";
        private const string FieldingFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Ball/Fielding/";
        private const string PerkFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Ball/Perk/";
        // VVBC's own icons (white line art, tinted by the views): MenuIcons/<name>.svg.
        private const string MenuIconFolder = "Packages/org.vvbc.core/Runtime/Textures/MenuIcons/";

        // ---- Layout (design units) ----
        internal const float W = 2060f, H = 1143f;
        internal const float HeaderH = 88f;
        internal const float CategoryW = 272f, CategoryGap = 16f;
        internal const float ContentX = CategoryW + CategoryGap, ContentW = W - ContentX;
        internal const float TabH = 64f, PageY = HeaderH + TabH, PageH = H - PageY;
        internal const float PadX = 48f, PadY = 24f;
        internal const float InnerW = ContentW - 2f * PadX, InnerH = PageH - 2f * PadY;
        // A vrcui part is laid out at 1 / PartScale of its size and scaled up by PartScale.
        internal const float PartScale = 2.5f;

        internal const float FontSmall = 18f, FontNormal = 24f, FontLarge = 32f, FontHuge = 64f;
        private static readonly Color TextColor = new Color(0.93f, 0.95f, 0.96f, 1f);
        private static readonly Color MutedText = new Color(0.62f, 0.70f, 0.74f, 1f);
        private static readonly Color AccentText = new Color(1f, 0.83f, 0.43f, 1f);

        private static TMP_FontAsset _font;
        private static string _up = "▲", _down = "▼", _prev = "◀", _next = "▶";

        // Umpire page state while building.
        private static UdonBehaviour _console;
        private static readonly List<Button> DeadButtons = new List<Button>();
        private static readonly List<Button> OrderMoveButtons = new List<Button>();
        private static readonly List<Button> UmpireButtons = new List<Button>();

        internal static readonly string[] ProgramNames =
        {
            "UnifiedMenuNavigationBehaviour", "BattingInfoPageBehaviour",
        };

        internal static void CreatePrograms()
        {
            foreach (var name in ProgramNames) UmpireConsoleBuilder.EnsureProgram(name, MenuFolder);
            UmpireConsoleBuilder.EnsureProgram("UmpireConsoleBehaviour", MatchFolder);
            UmpireConsoleBuilder.EnsureProgram("UmpireConsoleButtonBehaviour", MatchFolder);
            UmpireConsoleBuilder.EnsureProgram("RosterPanelBehaviour", RosterFolder);
            UmpireConsoleBuilder.EnsureProgram("ManualPitchPanelBehaviour", BallFolder);
            UmpireConsoleBuilder.EnsureProgram("GloveLockerBehaviour", FieldingFolder);
            UmpireConsoleBuilder.EnsureProgram("FieldModeMenuBehaviour", MatchFolder);
            UmpireConsoleBuilder.EnsureProgram("PerkPageBehaviour", PerkFolder);
            UmpireConsoleBuilder.EnsureProgram("PitchRepertoirePageBehaviour", PerkFolder);
            foreach (var name in BallPrograms) UmpireConsoleBuilder.EnsureProgram(name, BallFolder);
            BattingResultPanelBuilder.CreatePrograms();
        }

        private static readonly string[] BallPrograms =
        {
            "PracticeEquipmentToggleBehaviour", "AutomaticKnockPanelBehaviour", "MenuLocationRouteBehaviour",
            "ManualPitchPlayerSettingsBehaviour", "BallVisibilitySettingsBehaviour", "FieldingPlayerSettingsBehaviour",
        };

        private static UdonBehaviour AddUdon(GameObject go, string className, string folder)
        {
            var program = UmpireConsoleBuilder.EnsureProgram(className, folder);
            var udon = go.AddComponent<UdonBehaviour>();
            udon.programSource = program;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            // Local only: the component's own default (Unknown) is run as Continuous.
            udon.SyncMethod = Networking.SyncType.None;
            return udon;
        }

        private static void Set(UdonBehaviour udon, string symbol, object value) => UmpireConsoleBuilder.Set(udon, symbol, value);

        // ---- Content ----

        // Builds everything below the header into `screen`; the Behaviours go on children of
        // `logicParent` (outside the hidden visual). Returns the navigation.
        internal static UdonBehaviour Build(RectTransform screen, Transform logicParent, UdonBehaviour mainMenu)
        {
            _font = ReadVrcUiFont();
            ChooseArrows();
            DeadButtons.Clear();
            OrderMoveButtons.Clear();
            UmpireButtons.Clear();

            var logic = new GameObject("Logic");
            logic.transform.SetParent(logicParent, false);
            UdonBehaviour Logic(string name, string className, string folder)
            {
                var go = new GameObject(name);
                go.transform.SetParent(logic.transform, false);
                return AddUdon(go, className, folder);
            }
            var navigation = Logic("Navigation", "UnifiedMenuNavigationBehaviour", MenuFolder);
            _console = Logic("UmpireConsole", "UmpireConsoleBehaviour", MatchFolder);
            var roster = Logic("RosterPanel", "RosterPanelBehaviour", RosterFolder);
            var pitch = Logic("ManualPitchPanel", "ManualPitchPanelBehaviour", BallFolder);
            var glove = Logic("GloveLocker", "GloveLockerBehaviour", FieldingFolder);
            var batting = Logic("BattingInfo", "BattingInfoPageBehaviour", MenuFolder);
            // Read by every batting result panel (set by Connect).
            var panelSettings = Logic(VVBC.Menu.BattingPanelSettingsBehaviour.SettingsName, BattingResultPanelBuilder.SettingsProgram, MenuFolder);
            var fieldMode = Logic("FieldModeMenu", "FieldModeMenuBehaviour", MatchFolder);
            var equipment = Logic("PracticeEquipment", "PracticeEquipmentToggleBehaviour", BallFolder);
            var knockPanel = Logic("KnockPanel", "AutomaticKnockPanelBehaviour", BallFolder);
            var locationRoute = Logic("LocationRoute", "MenuLocationRouteBehaviour", BallFolder);
            var pitcherSettings = Logic("PitcherSettings", "ManualPitchPlayerSettingsBehaviour", BallFolder);
            // Found by name (BallBehaviour.VisibilitySettingsName) by every ball and the roster glove equipment.
            var visibility = Logic("VVBCBallVisibility", "BallVisibilitySettingsBehaviour", BallFolder);
            // Found by name (UmpireCallEffectBehaviour.FieldingSettingsName) by the umpire's call effect.
            var fielding = Logic("VVBCFieldingSettings", "FieldingPlayerSettingsBehaviour", BallFolder);
            // One view per perk category (PerkCatalog's order: Batting .. Visual Aids).
            var perkViews = new UdonBehaviour[PerkCatalog.CategoryCount];
            for (int k = 0; k < perkViews.Length; k++)
            {
                perkViews[k] = Logic("Perks" + PerkCatalog.CategoryName(k).Replace(" ", ""), "PerkPageBehaviour", PerkFolder);
                Set(perkViews[k], "category", k);
            }
            var repertoire = Logic("PitchRepertoire", "PitchRepertoirePageBehaviour", PerkFolder);

            // Category column (left) and content host (right).
            var categories = Area(screen, "CategoryNavigation", 0f, HeaderH, CategoryW, H - HeaderH);
            Part("Atoms/Panels/Panel", categories, "Background", 0f, 0f, CategoryW, H - HeaderH).GetComponent<Image>().raycastTarget = false;
            var categoryGroup = categories.gameObject.AddComponent<ToggleGroup>();
            categoryGroup.allowSwitchOff = false;
            var host = Area(screen, "ContentHost", ContentX, HeaderH, ContentW, H - HeaderH);
            var tabs = Area(host, "TabNavigation", 0f, 0f, ContentW, TabH);
            var pageHost = Area(host, "PageHost", 0f, TabH, ContentW, PageH);
            Part("Atoms/Panels/PanelWithBorder", pageHost, "Background", 0f, 0f, ContentW, PageH).GetComponent<Image>().raycastTarget = false;

            const int pageCount = 14;
            var categoryToggles = new Toggle[6];
            var tabBars = new GameObject[6];
            var pageToggles = new Toggle[pageCount];
            var pages = new GameObject[pageCount];
            var views = new UdonBehaviour[pageCount];
            // Shown in this order; the ids are UnifiedMenuNavigationBehaviour's (Match 0, Player 1, Practice 2, Config 3, Perks 4, Pitch 5).
            int[] categoryIds = { 0, 2, 1, 4, 5, 3 };
            string[] categoryNames = { "Match", "Practice", "Player", "Perks", "Pitch", "Config" };
            string[][] pageNames = { new[] { "Umpire", "Roster" }, new[] { "Settings", "Batting Pitcher", "Knock" }, new[] { "Fielding", "Batting" },
                new[] { "Batting", "Pitching", "Running", "Fielding", "Visual Aids" }, new[] { "Repertoire" }, new[] { "Ball" } };
            int[][] pageIds = { new[] { 0, 1 }, new[] { 4, 5, 6 }, new[] { 2, 3 }, new[] { 8, 9, 10, 11, 12 }, new[] { 13 }, new[] { 7 } };
            for (int slot = 0; slot < categoryIds.Length; slot++)
            {
                int c = categoryIds[slot];
                categoryToggles[c] = CategoryItem(categories, "Category" + categoryNames[slot], 12f, 16f + slot * 104f, CategoryW - 24f, 92f,
                    categoryNames[slot], MenuIconFolder + "Category" + categoryNames[slot] + ".svg", categoryGroup, navigation, c == 0);
                var bar = Area(tabs, categoryNames[slot] + "Tabs", 0f, 0f, ContentW, TabH);
                var group = bar.gameObject.AddComponent<ToggleGroup>();
                group.allowSwitchOff = false;
                tabBars[c] = bar.gameObject;
                for (int i = 0; i < pageNames[slot].Length; i++)
                {
                    int page = pageIds[slot][i];
                    pageToggles[page] = TextTab(bar, "Tab" + pageNames[slot][i].Replace(" ", ""), i * 248f, 0f, 236f, TabH, pageNames[slot][i], group,
                        navigation, "_OnPageToggle", i == 0);
                }
                bar.gameObject.SetActive(c == 0);
            }

            pages[0] = BuildUmpirePage(pageHost);
            pages[1] = BuildRosterPage(pageHost, roster, mainMenu);
            pages[2] = BuildFieldingPage(pageHost, pitch, glove, fielding);
            pages[3] = BuildBattingPage(pageHost, batting, panelSettings);
            pages[4] = BuildPracticeSettingsPage(pageHost, fieldMode);
            pages[5] = BuildBattingPitcherPage(pageHost, equipment);
            pages[6] = BuildKnockPage(pageHost, knockPanel, equipment);
            pages[7] = BuildBallVisibilityPage(pageHost, visibility);
            for (int k = 0; k < perkViews.Length; k++)
            {
                pages[8 + k] = BuildPerkPage(pageHost, perkViews[k], k);
                views[8 + k] = perkViews[k];
            }
            pages[13] = BuildPitchRepertoirePage(pageHost, repertoire);
            views[13] = repertoire;
            for (int p = 1; p < pageCount; p++) pages[p].SetActive(false);
            views[0] = _console; views[1] = roster; views[2] = pitch; views[3] = batting;
            views[4] = fieldMode; views[5] = equipment; views[6] = knockPanel; views[7] = visibility;

            // Field-mode overlays: the Umpire page in practice mode, the batting pitcher and knock
            // tabs in match mode (each the last child of its page, so it covers and blocks it).
            var overlayRoots = new GameObject[3];
            var switches = new Button[3];
            var claims = new Button[3];
            var claimTexts = new TextMeshProUGUI[3];
            var reasons = new TextMeshProUGUI[3];
            overlayRoots[0] = Overlay(PageContent(pages[0]), fieldMode, "PRACTICE MODE", "SWITCH TO MATCH", out switches[0], out claims[0], out claimTexts[0], out reasons[0]);
            overlayRoots[1] = Overlay(PageContent(pages[5]), fieldMode, "MATCH MODE", "SWITCH TO PRACTICE", out switches[1], out claims[1], out claimTexts[1], out reasons[1]);
            overlayRoots[2] = Overlay(PageContent(pages[6]), fieldMode, "MATCH MODE", "SWITCH TO PRACTICE", out switches[2], out claims[2], out claimTexts[2], out reasons[2]);
            Set(fieldMode, "overlays", overlayRoots);
            Set(fieldMode, "overlayModes", new[] { MatchRules.FieldPractice, MatchRules.FieldMatch, MatchRules.FieldMatch });
            Set(fieldMode, "overlaySwitchButtons", switches);
            Set(fieldMode, "overlayClaimButtons", claims);
            Set(fieldMode, "overlayClaimTexts", claimTexts);
            Set(fieldMode, "overlayReasonTexts", reasons);
            Set(fieldMode, "console", _console);
            Set(fieldMode, "rosterPanel", roster);

            Set(navigation, "pages", pages);
            Set(navigation, "pageViews", views);
            // The Fielding page's other sections.
            Set(navigation, "extraViews", new[] { glove, fielding, panelSettings });
            Set(navigation, "extraViewPages", new[] { 2, 2, 3 });
            Set(navigation, "pageToggles", pageToggles);
            Set(navigation, "categoryToggles", categoryToggles);
            Set(navigation, "categoryTabBars", tabBars);
            Set(navigation, "clickObserver", pitch);
            Set(navigation, "locationRoute", locationRoute);
            Set(navigation, "modeRoute", fieldMode);
            return navigation;
        }

        // The page objects the builders return are the pages' Content areas.
        private static RectTransform PageContent(GameObject page) { return (RectTransform)page.transform; }

        // ---- Config pages ----

        // The local player's ball visibility settings (docs/development/ball-visibility.md): one row
        // per setting with a switch, and a distance slider under the aids that have a distance.
        private static GameObject BuildBallVisibilityPage(RectTransform host, UdonBehaviour visibility)
        {
            var page = Page(host, "BallVisibilityPage");
            Label(page, "Heading", 32f, 8f, InnerW - 64f, 44f, "BALL VISIBILITY", FontLarge, AccentText).alignment = TextAlignmentOptions.MidlineLeft;
            var explain = Label(page, "Explain", 32f, 54f, InnerW - 64f, 40f,
                "Your own view only. The aids are drawn on the main field's ball (not the bullpens'); a pitch shows no flight path and no enlargement.",
                FontSmall, MutedText);
            explain.alignment = TextAlignmentOptions.TopLeft;
            explain.enableWordWrapping = true;
            // Row heights: a switch only, one slider line, two slider lines.
            const float top = 104f, plainH = 110f, rowH = 158f, outlineH = 206f, gap = 10f;
            float y = top;
            var path = VisibilityRow(page, "Path", y, plainH, "FLIGHT PATH", "A line along the whole flight of the ball (not for a pitch).",
                visibility, "_PathToggled");
            y += plainH + gap;
            var enlarge = VisibilityRow(page, "Enlarge", y, rowH, "DISTANCE ENLARGEMENT",
                "Beyond the distance the ball is drawn larger, keeping its apparent size (up to 4x; not for a pitch).", visibility, "_EnlargeToggled");
            var enlargeSlider = SettingSlider(page, "EnlargeDistance", y + rowH - 56f, "DISTANCE", BallVisibilityMinEnlargeDistance,
                BallVisibilityMaxDistance, true, visibility, "_EnlargeDistanceChanged", out var enlargeText);
            y += rowH + gap;
            var marker = VisibilityRow(page, "Marker", y, rowH, "MARKER",
                "A ring around the ball beyond the distance, always facing you at the same size, shown through walls.", visibility, "_MarkerToggled");
            var markerSlider = SettingSlider(page, "MarkerDistance", y + rowH - 56f, "DISTANCE", 0f, BallVisibilityMaxDistance, true,
                visibility, "_MarkerDistanceChanged", out var markerText);
            y += rowH + gap;
            var outline = VisibilityRow(page, "Outline", y, outlineH, "OUTLINE",
                "A black outline of the same thickness on screen at every distance, beyond the distance.", visibility, "_OutlineToggled");
            var outlineSlider = SettingSlider(page, "OutlineDistance", y + outlineH - 104f, "DISTANCE", 0f, BallVisibilityMaxDistance, true,
                visibility, "_OutlineDistanceChanged", out var outlineText);
            var outlineWidthSlider = SettingSlider(page, "OutlineWidth", y + outlineH - 56f, "WIDTH", BallVisibilityMinOutlineWidth,
                BallVisibilityMaxOutlineWidth, false, visibility, "_OutlineWidthChanged", out var outlineWidthText);
            y += outlineH + gap;
            var unlit = VisibilityRow(page, "Unlit", y, plainH, "UNLIT BALL",
                "Every ball is drawn without lighting, at the same brightness under any roof or sky.", visibility, "_UnlitToggled");
            Set(visibility, "pathToggle", path);
            Set(visibility, "enlargeToggle", enlarge);
            Set(visibility, "markerToggle", marker);
            Set(visibility, "outlineToggle", outline);
            Set(visibility, "unlitToggle", unlit);
            Set(visibility, "enlargeDistanceSlider", enlargeSlider);
            Set(visibility, "markerDistanceSlider", markerSlider);
            Set(visibility, "outlineDistanceSlider", outlineSlider);
            Set(visibility, "enlargeDistanceText", enlargeText);
            Set(visibility, "markerDistanceText", markerText);
            Set(visibility, "outlineDistanceText", outlineText);
            Set(visibility, "outlineWidthSlider", outlineWidthSlider);
            Set(visibility, "outlineWidthText", outlineWidthText);
            var unlitMaterial = AssetDatabase.LoadAssetAtPath<Material>(BallUnlitMaterialPath);
            if (unlitMaterial == null) Debug.LogWarning("[VVBC] menu: no " + BallUnlitMaterialPath + " for the unlit ball");
            Set(visibility, "unlitBallMaterial", unlitMaterial);
            return page.gameObject;
        }

        private const string BallUnlitMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_BallUnlit.mat";
        // BallVisibilitySettingsBehaviour.MinEnlargeDistance / MaxDistance / Min- and MaxOutlineWidth (the slider ranges).
        private const float BallVisibilityMinEnlargeDistance = 5f, BallVisibilityMaxDistance = 60f;
        private const float BallVisibilityMinOutlineWidth = 0.01f, BallVisibilityMaxOutlineWidth = 0.2f;

        private static Toggle VisibilityRow(RectTransform page, string name, float y, float h, string title, string description,
            UdonBehaviour target, string eventName, float w = InnerW)
        {
            Part("Atoms/Panels/PanelWithBorder", page, name + "Panel", 0f, y, w, h).GetComponent<Image>().raycastTarget = false;
            Label(page, name + "Title", 32f, y + 12f, w - 300f, 44f, title, FontLarge, TextColor).alignment = TextAlignmentOptions.MidlineLeft;
            var text = Label(page, name + "Description", 32f, y + 58f, w - 300f, 40f, description, FontSmall, MutedText);
            text.alignment = TextAlignmentOptions.TopLeft;
            text.enableWordWrapping = true;
            var rect = Part("Atoms/Toggles/SlideSwitch", page, name + "Switch", w - 220f, y + (h - 72f) / 2f, 180f, 72f);
            var toggle = rect.GetComponent<Toggle>();
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            toggle.SetIsOnWithoutNotify(false);
            UnityEventTools.AddStringPersistentListener(toggle.onValueChanged, target.SendCustomEvent, eventName);
            return toggle;
        }

        // A setting slider line inside a row (top at rowY), with its label on the left and its value on the right.
        private static Slider SettingSlider(RectTransform page, string name, float rowY, string label, float low, float high, bool wholeNumbers,
            UdonBehaviour target, string eventName, out TextMeshProUGUI value)
        {
            const float labelW = 160f, valueW = 140f, sliderX = 32f + labelW + 16f;
            Label(page, name + "Label", 32f, rowY, labelW, 44f, label, FontSmall, MutedText).alignment = TextAlignmentOptions.MidlineLeft;
            float sliderW = InnerW - 300f - sliderX - valueW - 16f;
            var slider = Part("Atoms/Sliders/WideSlider", page, name + "Slider", sliderX, rowY + 4f, sliderW, 36f).GetComponent<Slider>();
            slider.minValue = low;
            slider.maxValue = high;
            slider.wholeNumbers = wholeNumbers;
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            UnityEventTools.AddStringPersistentListener(slider.onValueChanged, target.SendCustomEvent, eventName);
            value = Label(page, name + "Value", sliderX + sliderW + 16f, rowY, valueW, 44f, "-", FontNormal, TextColor);
            value.alignment = TextAlignmentOptions.MidlineRight;
            return slider;
        }

        // ---- Perk pages ----

        // One perk category (docs/development/player-perks.md, "Menu pages"): the selected count and
        // CLEAR ALL on top, one card per series on the left (icon, name, the selected stage's
        // effect, description, and a stage selector or an on/off switch), the category's
        // abilities and the last result on the right, and the Clear All confirmation over it.
        private const string StageTogglePart = "Molecules/ButtonTab/SelectButton";
        private const float PerkCardsW = 1100f, PerkTop = 80f, PerkCardH = 134f, PerkCardGap = 10f;
        private const float StageW = 92f, StageGap = 8f, StageH = 64f;

        private static GameObject BuildPerkPage(RectTransform host, UdonBehaviour view, int category)
        {
            var page = Page(host, "Perks" + PerkCatalog.CategoryName(category).Replace(" ", "") + "Page");
            var header = Label(page, "Header", 0f, 0f, InnerW - 300f, 64f, "", FontNormal, MutedText);
            header.alignment = TextAlignmentOptions.MidlineLeft;
            var clear = MenuButton(page, "ClearAll", InnerW - 260f, 0f, 260f, 64f, "CLEAR ALL", FontNormal, view, "_Clear", out _);

            int[] table = new int[PerkPageBehaviour.CardMax * PerkPageBehaviour.SlotCount];
            int cards = PerkPageBehaviour.FillCardPerks(category, table);
            var icons = new Image[cards];
            var badges = new TextMeshProUGUI[cards];
            var effects = new TextMeshProUGUI[cards];
            var descriptions = new TextMeshProUGUI[cards];
            var switches = new Toggle[cards];
            var stages = new Toggle[cards * PerkPageBehaviour.SlotCount];
            float stagesW = PerkPageBehaviour.SlotCount * StageW + (PerkPageBehaviour.SlotCount - 1) * StageGap;
            float stagesX = PerkCardsW - 24f - stagesW;
            float textX = 136f, textW = stagesX - textX - 24f;
            for (int card = 0; card < cards; card++)
            {
                float y = PerkTop + card * (PerkCardH + PerkCardGap);
                int first = table[card * PerkPageBehaviour.SlotCount + PerkPageBehaviour.SlotI];
                if (first == 0) first = table[card * PerkPageBehaviour.SlotCount + PerkPageBehaviour.SlotDebuff];
                string key = PerkPageBehaviour.IconName(first);
                Part("Atoms/Panels/PanelWithBorder", page, key + "Card", 0f, y, PerkCardsW, PerkCardH).GetComponent<Image>().raycastTarget = false;
                Part("Atoms/Panels/Panel", page, key + "IconBox", 18f, y + 17f, 100f, 100f).GetComponent<Image>().raycastTarget = false;
                icons[card] = IconImage(page, key + "Icon", 28f, y + 27f, 80f, MenuIconFolder + key + ".svg");
                badges[card] = Label(page, key + "Badge", 70f, y + 84f, 46f, 30f, "", FontSmall, AccentText);
                badges[card].alignment = TextAlignmentOptions.MidlineRight;
                badges[card].fontStyle = FontStyles.Bold;
                Label(page, key + "Title", textX, y + 10f, textW, 42f, PerkCatalog.SeriesName(first).ToUpperInvariant(), FontLarge, TextColor)
                    .alignment = TextAlignmentOptions.MidlineLeft;
                effects[card] = Label(page, key + "Effect", textX, y + 52f, textW, 32f, "", FontNormal, TextColor);
                effects[card].alignment = TextAlignmentOptions.MidlineLeft;
                AutoSize(effects[card]);
                descriptions[card] = Label(page, key + "Description", textX, y + 84f, textW, 44f, PerkCatalog.Description(first), FontSmall, MutedText);
                descriptions[card].alignment = TextAlignmentOptions.TopLeft;
                descriptions[card].enableWordWrapping = true;
                descriptions[card].overflowMode = TextOverflowModes.Ellipsis;

                if (PerkPageBehaviour.CardIsFlag(category, card))
                {
                    var rect = Part("Atoms/Toggles/SlideSwitch", page, key + "Switch", PerkCardsW - 24f - 180f, y + (PerkCardH - 72f) / 2f, 180f, 72f);
                    var toggle = rect.GetComponent<Toggle>();
                    toggle.navigation = new Navigation { mode = Navigation.Mode.None };
                    toggle.SetIsOnWithoutNotify(false);
                    UnityEventTools.AddStringPersistentListener(toggle.onValueChanged, view.SendCustomEvent, "_OnStageToggle");
                    switches[card] = toggle;
                    continue;
                }
                var row = Area(page, key + "Stages", stagesX, y + (PerkCardH - StageH) / 2f, stagesW, StageH);
                var group = row.gameObject.AddComponent<ToggleGroup>();
                group.allowSwitchOff = false;
                for (int slot = 0; slot < PerkPageBehaviour.SlotCount; slot++)
                {
                    if (slot != PerkPageBehaviour.SlotStandard && table[card * PerkPageBehaviour.SlotCount + slot] == 0) continue;
                    stages[card * PerkPageBehaviour.SlotCount + slot] = StageToggle(row, key + PerkPageBehaviour.StageLabel(slot), slot * (StageW + StageGap), 0f,
                        StageW, StageH, PerkPageBehaviour.StageLabel(slot), group, view, slot == PerkPageBehaviour.SlotStandard);
                }
            }

            float sideX = PerkCardsW + 24f, sideW = InnerW - sideX;
            float sideH = cards > 0 ? Mathf.Max(6 * (PerkCardH + PerkCardGap) - PerkCardGap, 300f) : 300f;
            Part("Atoms/Panels/PanelWithBorder", page, "AbilitiesPanel", sideX, PerkTop, sideW, sideH).GetComponent<Image>().raycastTarget = false;
            var stats = Label(page, "Abilities", sideX + 24f, PerkTop + 20f, sideW - 48f, sideH - 180f, "", FontSmall, TextColor);
            stats.alignment = TextAlignmentOptions.TopLeft;
            stats.enableWordWrapping = true;
            stats.lineSpacing = 12f;
            Part("Atoms/Panels/HorizontalLine", page, "StatusDivider", sideX + 24f, PerkTop + sideH - 150f, sideW - 48f, 4f);
            var status = Label(page, "Status", sideX + 24f, PerkTop + sideH - 136f, sideW - 48f, 116f, "", FontSmall, AccentText);
            status.alignment = TextAlignmentOptions.TopLeft;
            status.enableWordWrapping = true;

            var modal = ConfirmModal(page, view, "CLEAR ALL PERKS", "Remove every selected perk (all categories)?", "CLEAR", "CANCEL",
                "_ClearConfirmed", "_ClearCancelled");

            Set(view, "cardIcons", icons);
            Set(view, "cardBadges", badges);
            Set(view, "cardEffects", effects);
            Set(view, "cardDescriptions", descriptions);
            Set(view, "cardSwitches", switches);
            Set(view, "stageToggles", stages);
            Set(view, "headerText", header);
            Set(view, "statusText", status);
            Set(view, "statsText", stats);
            Set(view, "clearButton", clear);
            Set(view, "confirmModal", modal);
            Set(view, "debuffMark", _down);
            return page.gameObject;
        }

        // The local player's pitch type repertoire (docs/development/player-perks.md, "Pitch
        // Repertoire"): the stage's slots on the left (slot 1 the fixed 4-Seam, a REMOVE on every
        // other), one toggle per pitch type on the right, the header and the last result.
        private const float RepertoireSlotsW = 860f, RepertoireRowH = 96f, RepertoireRowGap = 10f;
        private const float RepertoireTypeW = 300f, RepertoireTypeH = 80f, RepertoireTypeGap = 16f;

        private static GameObject BuildPitchRepertoirePage(RectTransform host, UdonBehaviour view)
        {
            var page = Page(host, "PitchRepertoirePage");
            var header = Label(page, "Header", 0f, 0f, InnerW, 64f, "", FontNormal, MutedText);
            header.alignment = TextAlignmentOptions.MidlineLeft;

            int rows = PitchRepertoirePageBehaviour.RowCount;
            var rowObjects = new GameObject[rows];
            var typeTexts = new TextMeshProUGUI[rows];
            var removes = new Button[rows];
            for (int i = 0; i < rows; i++)
            {
                float y = PerkTop + i * (RepertoireRowH + RepertoireRowGap);
                var row = Area(page, "Slot" + (i + 1), 0f, y, RepertoireSlotsW, RepertoireRowH);
                Part("Atoms/Panels/PanelWithBorder", row, "Panel", 0f, 0f, RepertoireSlotsW, RepertoireRowH).GetComponent<Image>().raycastTarget = false;
                Label(row, "Number", 24f, 0f, 140f, RepertoireRowH, "SLOT " + (i + 1), FontNormal, MutedText).alignment = TextAlignmentOptions.MidlineLeft;
                typeTexts[i] = Label(row, "Type", 180f, 0f, RepertoireSlotsW - 180f - 260f, RepertoireRowH, "", FontLarge, TextColor);
                typeTexts[i].alignment = TextAlignmentOptions.MidlineLeft;
                if (i > 0)
                    removes[i] = MenuButton(row, "Remove", RepertoireSlotsW - 236f, 16f, 212f, RepertoireRowH - 32f, "REMOVE", FontNormal, view,
                        "_RemoveSlot" + (i + 1), out _);
                rowObjects[i] = row.gameObject;
            }

            float typesX = RepertoireSlotsW + 48f;
            Label(page, "TypesHeading", typesX, PerkTop, InnerW - typesX, 44f, "PITCH TYPES", FontNormal, AccentText).alignment = TextAlignmentOptions.MidlineLeft;
            var toggles = new Toggle[PitchRepertoire.TypeCount];
            for (int type = 0; type < toggles.Length; type++)
            {
                float x = typesX + (type % 2) * (RepertoireTypeW + RepertoireTypeGap);
                float y = PerkTop + 56f + (type / 2) * (RepertoireTypeH + RepertoireTypeGap);
                string name = PitchRepertoire.TypeName(type);
                var rect = Part(StageTogglePart, page, "Type" + name.Replace("-", "").Replace(" ", ""), x, y, RepertoireTypeW, RepertoireTypeH);
                var text = rect.GetComponentInChildren<TextMeshProUGUI>(true);
                if (text != null)
                {
                    text.text = name;
                    text.enableAutoSizing = false;
                    text.fontSize = FontNormal / PartScale;
                    text.enableWordWrapping = false;
                }
                toggles[type] = SetUpToggle(rect.GetComponent<Toggle>(), null, view, "_OnTypeToggle", false);
            }

            float noteY = PerkTop + 56f + 5 * (RepertoireTypeH + RepertoireTypeGap) + 8f;
            var note = Label(page, "Explain", typesX, noteY, InnerW - typesX, 120f,
                "Only these types can be pitched (bullpens and practice too), and a catcher leads only from them. The 4-Seam is always in; " +
                "the Pitch Repertoire perk (Perks > Pitching) sets the slots.", FontSmall, MutedText);
            note.alignment = TextAlignmentOptions.TopLeft;
            note.enableWordWrapping = true;
            var status = Label(page, "Status", typesX, noteY + 130f, InnerW - typesX, 116f, "", FontSmall, AccentText);
            status.alignment = TextAlignmentOptions.TopLeft;
            status.enableWordWrapping = true;

            Set(view, "slotRows", rowObjects);
            Set(view, "slotTypeTexts", typeTexts);
            Set(view, "slotRemoveButtons", removes);
            Set(view, "typeToggles", toggles);
            Set(view, "headerText", header);
            Set(view, "statusText", status);
            return page.gameObject;
        }

        // A stage of a perk card: a vrcui select toggle in the card's ToggleGroup.
        private static Toggle StageToggle(Transform parent, string name, float x, float y, float w, float h, string label,
            ToggleGroup group, UdonBehaviour view, bool on)
        {
            var rect = Part(StageTogglePart, parent, name, x, y, w, h);
            var toggle = rect.GetComponent<Toggle>();
            var text = rect.GetComponentInChildren<TextMeshProUGUI>(true);
            if (text != null)
            {
                text.text = label;
                // Auto sizing does not shrink inside the button's layout: DEBUFF gets a fixed
                // smaller size that fits the 92-unit button.
                text.enableAutoSizing = false;
                text.fontSize = (label.Length > 3 ? FontSmall * 0.9f : FontNormal) / PartScale;
                text.enableWordWrapping = false;
            }
            return SetUpToggle(toggle, group, view, "_OnStageToggle", on);
        }

        // A white icon (tinted by its view), square, preserving its aspect.
        private static Image IconImage(Transform parent, string name, float x, float y, float side, string iconPath)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, side, side, 1f);
            var image = go.GetComponent<Image>();
            image.sprite = LoadIcon(iconPath);
            image.preserveAspect = true;
            image.raycastTarget = false;
            image.color = TextColor;
            return image;
        }

        // vrcui's ConfirmModal over the whole page, hidden; OK, NO, the close button and a press
        // outside the pane send the two events.
        private static GameObject ConfirmModal(RectTransform page, UdonBehaviour view, string heading, string details, string ok, string cancel,
            string okEvent, string cancelEvent)
        {
            var rect = Part("Organisms/Modal/ConfirmModal", page, "ClearConfirm", 0f, 0f, InnerW, InnerH);
            rect.SetAsLastSibling();
            foreach (var label in rect.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (label.name == "Label" && label.transform.parent.name == "TitlePane") label.text = heading;
                else if (label.name == "Details") label.text = details;
                else if (label.name == "Label" && label.transform.parent.parent.name == "OK") label.text = ok;
                else if (label.name == "Label" && label.transform.parent.parent.name == "Cancel") label.text = cancel;
            }
            foreach (var button in rect.GetComponentsInChildren<Button>(true))
            {
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                OnClick(button, view, button.name == "OK" ? okEvent : cancelEvent);
            }
            rect.gameObject.SetActive(false);
            return rect.gameObject;
        }

        // ---- Practice pages ----

        private static readonly Color OverlayColor = new Color(0.04f, 0.06f, 0.08f, 0.86f);

        // A semi-transparent panel over the whole page that takes every click: the mode, the
        // switch to the other mode, CLAIM and why a switch is not possible.
        private static GameObject Overlay(RectTransform page, UdonBehaviour fieldMode, string message, string switchLabel,
            out Button switchButton, out Button claimButton, out TextMeshProUGUI claimText, out TextMeshProUGUI reason)
        {
            var root = Part("Atoms/Panels/Panel", page, "FieldModeOverlay", 0f, 0f, InnerW, InnerH);
            var image = root.GetComponent<Image>();
            image.color = OverlayColor;
            image.raycastTarget = true;
            root.SetAsLastSibling();
            float cy = InnerH / 2f;
            Label(root, "Message", 0f, (cy - 200f) / PartScale, InnerW / PartScale, 90f / PartScale, message, FontHuge / PartScale, AccentText);
            switchButton = MenuButton(root, "Switch", (InnerW / 2f - 420f) / PartScale, (cy - 60f) / PartScale, 400f / PartScale, 96f / PartScale,
                switchLabel, FontNormal / PartScale, fieldMode, "_SwitchMode", out _);
            claimButton = MenuButton(root, "Claim", (InnerW / 2f + 20f) / PartScale, (cy - 60f) / PartScale, 400f / PartScale, 96f / PartScale,
                "CLAIM", FontNormal / PartScale, fieldMode, "_Claim", out claimText);
            reason = Label(root, "Reason", 0f, (cy + 70f) / PartScale, InnerW / PartScale, 50f / PartScale, "", FontNormal / PartScale, MutedText);
            root.gameObject.SetActive(false);
            return root.gameObject;
        }

        private static GameObject BuildPracticeSettingsPage(RectTransform host, UdonBehaviour fieldMode)
        {
            var page = Page(host, "PracticeSettingsPage");
            var box = Part("Atoms/Panels/PanelWithBorder", page, "ModePanel", 0f, 0f, InnerW, 420f);
            box.GetComponent<Image>().raycastTarget = false;
            Label(page, "Heading", 32f, 16f, InnerW - 64f, 48f, "FIELD MODE", FontLarge, AccentText).alignment = TextAlignmentOptions.MidlineLeft;
            var explain = Label(page, "Explain", 32f, 68f, InnerW - 64f, 60f,
                "PRACTICE: the batting pitcher and the knock can be used. MATCH: the umpire console runs the game. Only the umpire switches.",
                FontSmall, MutedText);
            explain.alignment = TextAlignmentOptions.TopLeft;
            explain.enableWordWrapping = true;
            float bw = (InnerW - 64f - 24f) / 2f;
            var practice = MenuButton(page, "Practice", 32f, 140f, bw, 110f, "PRACTICE", FontLarge, fieldMode, "_SetPractice", out _);
            var match = MenuButton(page, "Match", 32f + bw + 24f, 140f, bw, 110f, "MATCH", FontLarge, fieldMode, "_SetMatch", out _);
            var practiceImage = Indicator(practice, "Fill");
            var matchImage = Indicator(match, "Fill");
            var reason = Label(page, "Reason", 32f, 270f, InnerW - 64f, 50f, "", FontNormal, MutedText);
            reason.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(reason);

            var umpireBox = Part("Atoms/Panels/PanelWithBorder", page, "UmpirePanel", 0f, 444f, InnerW, 160f);
            umpireBox.GetComponent<Image>().raycastTarget = false;
            var umpire = Label(page, "Umpire", 32f, 444f, InnerW - 520f, 160f, "UMPIRE: -", FontLarge, TextColor);
            umpire.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(umpire);
            var claim = MenuButton(page, "Claim", InnerW - 452f, 474f, 420f, 100f, "CLAIM", FontLarge, fieldMode, "_Claim", out var claimText);

            Set(fieldMode, "practiceButton", practice);
            Set(fieldMode, "practiceImage", practiceImage);
            Set(fieldMode, "matchButton", match);
            Set(fieldMode, "matchImage", matchImage);
            Set(fieldMode, "umpireText", umpire);
            Set(fieldMode, "claimButton", claim);
            Set(fieldMode, "claimText", claimText);
            Set(fieldMode, "reasonText", reason);

            // AI fielders (docs/development/ai-fielders.md#settings): one cell per team and role,
            // a press steps its duty through the console (IF EMPTY -> ALWAYS -> OFF).
            const float aiTop = 628f, aiLabelW = 176f, aiGap = 8f;
            var aiBox = Part("Atoms/Panels/PanelWithBorder", page, "AiPanel", 0f, aiTop, InnerW, InnerH - aiTop);
            aiBox.GetComponent<Image>().raycastTarget = false;
            Label(page, "AiHeading", 32f, aiTop + 12f, 420f, 48f, "AI FIELDERS", FontLarge, AccentText).alignment = TextAlignmentOptions.MidlineLeft;
            var aiExplain = Label(page, "AiExplain", 460f, aiTop + 12f, InnerW - 492f, 48f,
                "IF EMPTY: an AI fields while nobody is registered. ALWAYS: an AI fields, the player still bats. Only the umpire, while the ball is dead.",
                FontSmall, MutedText);
            aiExplain.alignment = TextAlignmentOptions.MidlineLeft;
            aiExplain.enableWordWrapping = true;
            float aiCellW = (InnerW - 64f - aiLabelW - aiGap * FieldModeMenuBehaviour.AiRoles) / FieldModeMenuBehaviour.AiRoles;
            float aiRowH = (InnerH - aiTop - 72f - 44f - 24f - aiGap) / 2f;
            string[] aiRoleNames = { "C", "1B", "2B", "3B", "SS", "LF", "CF", "RF" };
            string[] aiTeamNames = { "AWAY", "HOME" };
            var aiButtons = new Button[2 * FieldModeMenuBehaviour.AiRoles];
            var aiTexts = new TextMeshProUGUI[aiButtons.Length];
            var aiImages = new Image[aiButtons.Length];
            for (int c = 0; c < FieldModeMenuBehaviour.AiRoles; c++)
                Label(page, "AiRole" + c, 32f + aiLabelW + aiGap + c * (aiCellW + aiGap), aiTop + 72f, aiCellW, 40f, aiRoleNames[c], FontNormal, MutedText);
            for (int team = 0; team < 2; team++)
            {
                float y = aiTop + 72f + 44f + team * (aiRowH + aiGap);
                Label(page, "AiTeam" + team, 32f, y, aiLabelW, aiRowH, aiTeamNames[team], FontNormal, TextColor).alignment = TextAlignmentOptions.MidlineLeft;
                for (int c = 0; c < FieldModeMenuBehaviour.AiRoles; c++)
                {
                    int i = team * FieldModeMenuBehaviour.AiRoles + c;
                    aiButtons[i] = ConsoleButton(page, "Ai" + team + "_" + c, 32f + aiLabelW + aiGap + c * (aiCellW + aiGap), y, aiCellW, aiRowH, "-", FontNormal,
                        UmpireConsoleBehaviour.ActAiField, team * RosterRules.RoleCount + RosterRules.RoleC + c, out aiTexts[i], null);
                    aiImages[i] = Indicator(aiButtons[i], "Fill");
                }
            }
            Set(fieldMode, "aiButtons", aiButtons);
            Set(fieldMode, "aiTexts", aiTexts);
            Set(fieldMode, "aiImages", aiImages);
            return page.gameObject;
        }

        // The display ON / OFF switch at the top of the batting pitcher and knock tabs.
        private static Toggle DisplaySwitch(RectTransform page, string name, float x, float y, UdonBehaviour equipment, string eventName)
        {
            Label(page, name + "Label", x, y, 180f, 64f, "DISPLAY", FontNormal, MutedText).alignment = TextAlignmentOptions.MidlineLeft;
            var rect = Part("Atoms/Toggles/SlideSwitch", page, name, x + 190f, y + 8f, 120f, 48f);
            var toggle = rect.GetComponent<Toggle>();
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            toggle.SetIsOnWithoutNotify(false);
            UnityEventTools.AddStringPersistentListener(toggle.onValueChanged, equipment.SendCustomEvent, eventName);
            return toggle;
        }

        // The main field's batting pitcher: the display switch and the lane's own settings page
        // (PitchSettingsPage.prefab, nested; Connect points it at the main lane).
        private const string PitchSettingsPagePath = "Packages/org.vvbc.core/Runtime/Prefabs/PitchSettingsPage.prefab";

        private static GameObject BuildBattingPitcherPage(RectTransform host, UdonBehaviour equipment)
        {
            var page = Page(host, "BattingPitcherPage");
            var toggle = DisplaySwitch(page, "Display", 0f, 0f, equipment, "_PitcherToggled");
            var note = Label(page, "Note", 360f, 0f, InnerW - 360f, 64f, "Main field. Turning it on hides the knock.", FontSmall, MutedText);
            note.alignment = TextAlignmentOptions.MidlineLeft;
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(PitchSettingsPagePath);
            if (asset == null) throw new InvalidOperationException("PitchSettingsPage.prefab missing");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, page);
            go.name = "PitchSettingsPage";
            SetLayerRecursively(go, page.gameObject.layer);
            const float top = 80f;
            float scale = Mathf.Min(InnerW / 1280f, (InnerH - top) / 720f);
            float w = 1280f * scale, h = 720f * scale;
            var rect = (RectTransform)go.transform;
            Place(rect, (InnerW - w) / 2f, top, w, h, scale);
            Set(equipment, "pitcherToggle", toggle);
            return page.gameObject;
        }

        private static GameObject BuildKnockPage(RectTransform host, UdonBehaviour knock, UdonBehaviour equipment)
        {
            var page = Page(host, "KnockPage");
            var toggle = DisplaySwitch(page, "Display", 0f, 0f, equipment, "_KnockToggled");
            var owner = Label(page, "Owner", 360f, 0f, 760f, 64f, "", FontSmall, MutedText);
            owner.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(owner);
            var start = MenuButton(page, "Start", InnerW - 2f * 236f - 16f, 0f, 236f, 64f, "START", FontLarge, knock, "_Start", out _);
            var stop = MenuButton(page, "Stop", InnerW - 236f, 0f, 236f, 64f, "STOP", FontLarge, knock, "_Stop", out _);
            var startImage = Indicator(start, "Fill");
            var stopImage = Indicator(stop, "Fill");

            var statusBox = Part("Atoms/Panels/PanelWithBorder", page, "StatusPanel", 0f, 78f, InnerW, 70f);
            statusBox.GetComponent<Image>().raycastTarget = false;
            var status = Label(page, "Status", 24f, 78f, InnerW - 48f, 70f, "STOPPED", FontLarge, TextColor);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(status);

            // Presets: type, then position (the pair is loaded; nothing launches).
            var typeImages = new Image[KnockPresetTableBehaviour.TypeCount];
            string[] typeEvents = { "_Fly", "_Liner", "_Grounder" };
            for (int t = 0; t < typeImages.Length; t++)
                typeImages[t] = Indicator(MenuButton(page, "Type" + t, t * 208f, 162f, 200f, 56f, KnockMath.TypeName(t), FontNormal, knock, typeEvents[t], out _), "Fill");
            var preset = Label(page, "Preset", 3f * 208f + 16f, 162f, InnerW - 3f * 208f - 16f, 56f, "PRESET: CUSTOM", FontNormal, AccentText);
            preset.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(preset);
            var positionImages = new Image[KnockPresetTableBehaviour.PositionCount];
            float pw = (InnerW - 8f * 8f) / 9f;
            for (int p = 0; p < positionImages.Length; p++)
                positionImages[p] = Indicator(MenuButton(page, "Position" + p, p * (pw + 8f), 226f, pw, 56f, KnockMath.PositionName(p), FontNormal,
                    knock, "_Position" + p, out _), "Fill");

            // Parameters: minimum and maximum, each drawn uniformly between them.
            var sliders = new Slider[KnockMath.SettingCount];
            var values = new TextMeshProUGUI[KnockMath.SettingCount];
            string[] names = { "SPEED", "LAUNCH ANGLE", "DIRECTION", "SPIN RATE", "SPIN AXIS ROLL" };
            float[] lows = { 20f, -10f, -180f, 0f, -180f };
            float[] highs = { 200f, 85f, 180f, 3500f, 180f };
            const float nameW = 240f, sliderW = 470f, valueW = 170f, gap = 16f;
            float maxX = nameW + sliderW + valueW + 2f * gap + 24f;
            Label(page, "MinHeader", nameW + gap, 296f, sliderW + valueW + gap, 36f, "MIN", FontSmall, MutedText);
            Label(page, "MaxHeader", maxX, 296f, sliderW + valueW + gap, 36f, "MAX  (ROLL: 0 BACKSPIN, + CURVES RIGHT, MIN > MAX WRAPS THROUGH 180)", FontSmall, MutedText);
            for (int p = 0; p < KnockMath.ParameterCount; p++)
            {
                float y = 336f + p * 68f;
                var name = Label(page, "Name" + p, 0f, y, nameW, 60f, names[p], FontNormal, TextColor);
                name.alignment = TextAlignmentOptions.MidlineLeft;
                AutoSize(name);
                int min = KnockMath.MinIndex(p), max = KnockMath.MaxIndex(p);
                sliders[min] = KnockSlider(page, "Min" + p, nameW + gap, y, sliderW, lows[p], highs[p], knock);
                values[min] = ValueLabel(page, "MinValue" + p, nameW + gap + sliderW + gap, y, valueW);
                sliders[max] = KnockSlider(page, "Max" + p, maxX, y, sliderW, lows[p], highs[p], knock);
                values[max] = ValueLabel(page, "MaxValue" + p, maxX + sliderW + gap, y, valueW);
            }

            // Timing, two by two: each column half the page wide, so the right column's value stays on
            // the page (name, slider and value fill the column).
            string[] timing = { "HOLD", "AFTER CATCH", "AFTER BOUNCE", "TIMEOUT" };
            float[] tLow = { KnockMath.MinHoldSeconds, KnockMath.MinCatchResetSeconds, KnockMath.MinBounceResetSeconds, KnockMath.MinTimeoutSeconds };
            float[] tHigh = { KnockMath.MaxHoldSeconds, KnockMath.MaxCatchResetSeconds, KnockMath.MaxBounceResetSeconds, KnockMath.MaxTimeoutSeconds };
            const float columnGap = 32f;
            float columnW = (InnerW - columnGap) / 2f;
            float timingSliderW = columnW - nameW - valueW - 2f * gap;
            for (int i = 0; i < 4; i++)
            {
                float x = (i % 2) * (columnW + columnGap), y = 692f + (i / 2) * 64f;
                var name = Label(page, "TimingName" + i, x, y, nameW, 56f, timing[i], FontNormal, TextColor);
                name.alignment = TextAlignmentOptions.MidlineLeft;
                AutoSize(name);
                int setting = KnockMath.HoldSeconds + i;
                sliders[setting] = KnockSlider(page, "Timing" + i, x + nameW + gap, y - 2f, timingSliderW, tLow[i], tHigh[i], knock);
                values[setting] = ValueLabel(page, "TimingValue" + i, x + nameW + gap + timingSliderW + gap, y - 2f, valueW);
            }
            var shot = Label(page, "Shot", 0f, 832f, InnerW, 56f, "LAST SHOT: -", FontNormal, MutedText);
            shot.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(shot);

            Set(knock, "statusText", status);
            Set(knock, "ownerText", owner);
            Set(knock, "presetText", preset);
            Set(knock, "shotText", shot);
            Set(knock, "sliders", sliders);
            Set(knock, "valueTexts", values);
            Set(knock, "positionImages", positionImages);
            Set(knock, "typeImages", typeImages);
            Set(knock, "startButton", start);
            Set(knock, "stopButton", stop);
            Set(knock, "startImage", startImage);
            Set(knock, "stopImage", stopImage);
            Set(equipment, "knockToggle", toggle);
            return page.gameObject;
        }

        private static Slider KnockSlider(RectTransform page, string name, float x, float y, float w, float low, float high, UdonBehaviour knock)
        {
            var slider = Part("Atoms/Sliders/WideSlider", page, name, x, y + 12f, w, 36f).GetComponent<Slider>();
            slider.minValue = low;
            slider.maxValue = high;
            slider.wholeNumbers = false;
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            UnityEventTools.AddStringPersistentListener(slider.onValueChanged, knock.SendCustomEvent, "_SliderChanged");
            return slider;
        }

        private static TextMeshProUGUI ValueLabel(RectTransform page, string name, float x, float y, float w)
        {
            var value = Label(page, name, x, y, w, 60f, "-", FontNormal, TextColor);
            value.alignment = TextAlignmentOptions.MidlineRight;
            AutoSize(value);
            return value;
        }

        // ---- Umpire page (the umpire console's controls and data, in vrcui parts) ----
        //
        // Left: scoreboard on top, then the away order, the centre (PLAY / TIME, count, authority,
        // effects) and the home order. Right: the event log (ServerTime, Event, By, Target).

        private const float UmpireLeftW = 1100f, UmpireGap = 16f;
        private const float LogX = UmpireLeftW + UmpireGap, LogW = InnerW - LogX;
        private const float LogHeaderH = 36f, LogPad = 8f;
        // The console's log rows are the log's capacity (PlayEventLogSyncBehaviour.SetCapacity):
        // 28 rows (the deleted world console's), so the log keeps what it kept before.
        private const int LogRows = 28;
        private const float BoardH = 280f, OrdersY = BoardH + 12f, OrdersH = InnerH - OrdersY;
        private const float OrderW = 380f, CentreW = InnerW - LogW - UmpireGap - 2f * OrderW - 24f;

        private static GameObject BuildUmpirePage(RectTransform host)
        {
            var page = Page(host, "UmpirePage");
            BuildScoreboard(page);
            BuildOrders(page, 0, 0f);
            BuildCentre(page, OrderW + 12f);
            BuildOrders(page, 1, OrderW + 12f + CentreW + 12f);
            BuildLog(page);
            Set(_console, "deadButtons", DeadButtons.ToArray());
            Set(_console, "orderMoveButtons", OrderMoveButtons.ToArray());
            Set(_console, "umpireButtons", UmpireButtons.ToArray());
            return page.gameObject;
        }

        private static void BuildScoreboard(RectTransform parent)
        {
            var area = Area(parent, "Scoreboard", 0f, 0f, UmpireLeftW, BoardH);
            Part("Atoms/Panels/PanelWithBorder", area, "Background", 0f, 0f, UmpireLeftW, BoardH).GetComponent<Image>().raycastTarget = false;
            // Inning columns: nine shown (more in extra innings, up to 12) share the inning area;
            // the current inning's is wider and alone has the run ± buttons
            // (UmpireConsoleBehaviour.LayoutInnings moves them when the inning or the count changes).
            const float pad = 8f, teamW = 156f, runsW = 52f, statW = 86f, statButtonW = 40f, headerH = 32f, rowH = 76f;
            const float inningsW = UmpireLeftW - 2f * pad - teamW - runsW - 3f * statW;
            const float currentW = 120f, plusW = 44f;
            float cellW = UmpireConsoleBehaviour.NarrowColumnWidth(inningsW, currentW, UmpireConsoleBehaviour.BaseColumns);
            var headers = new TextMeshProUGUI[12];
            var cellTexts = new TextMeshProUGUI[24];
            var cellImages = new Image[24];
            var columns = new RectTransform[12];
            var cellRects = new RectTransform[24];
            var runButtons = new GameObject[12];
            var stats = new TextMeshProUGUI[6];
            var runs = new TextMeshProUGUI[2];
            var inputs = new TMP_InputField[2];
            float x0 = pad + teamW;
            float columnH = headerH + 2 * rowH;
            for (int c = 0; c < 12; c++)
            {
                float w = c == 0 ? currentW : cellW;
                float x = UmpireConsoleBehaviour.ColumnLeft(x0, cellW, currentW, c, 0);
                columns[c] = Area(area, "InningColumn" + (c + 1), x, pad, w, columnH);
                headers[c] = Label(columns[c], "Inning" + (c + 1), 0f, 0f, w, headerH, (c + 1).ToString(), FontSmall, MutedText);
                var header = (RectTransform)headers[c].transform;
                header.anchorMin = new Vector2(0f, 1f);
                header.anchorMax = new Vector2(1f, 1f);
                header.sizeDelta = new Vector2(0f, headerH);
                header.anchoredPosition = new Vector2(0f, -headerH / 2f);
                var group = Area(columns[c], "RunButtons", w - plusW - 1f, headerH, plusW, 2 * rowH);
                group.anchorMin = group.anchorMax = new Vector2(1f, 1f);
                group.anchoredPosition = new Vector2(-plusW / 2f - 1f, -(headerH + rowH));
                runButtons[c] = group.gameObject;
                group.gameObject.SetActive(c == 0);
                columns[c].gameObject.SetActive(c < UmpireConsoleBehaviour.BaseColumns);
            }
            float rx = x0 + inningsW;
            Label(area, "R", rx, pad, runsW, headerH, "R", FontSmall, MutedText);
            string[] statNames = { "H", "E", "BB" };
            for (int s = 0; s < 3; s++) Label(area, statNames[s], rx + runsW + s * statW, pad, statW, headerH, statNames[s], FontSmall, MutedText);
            for (int team = 0; team < 2; team++)
            {
                float y = pad + headerH + team * rowH;
                inputs[team] = InputBox(area, "TeamName" + team, pad, y + 4f, teamW - 8f, rowH - 8f, team);
                for (int c = 0; c < 12; c++)
                {
                    int index = team * 12 + c;
                    float w = c == 0 ? currentW : cellW;
                    float cy = headerH + team * rowH;
                    var cell = ConsoleButton(columns[c], "Cell" + index, 1f, cy + 2f, w - 2f - (c == 0 ? plusW : 0f), rowH - 4f, "", FontLarge,
                        UmpireConsoleBehaviour.ActSelectCell, index, out cellTexts[index], DeadButtons);
                    cellImages[index] = Indicator(cell, "Fill");
                    cellRects[index] = (RectTransform)cell.transform;
                    // Two digits in a narrow column: thin side margins, shrink if still too wide.
                    var cellText = cellTexts[index];
                    cellText.margin = new Vector4(1f, cellText.margin.y, 1f, cellText.margin.w);
                    cellText.enableAutoSizing = true;
                    cellText.fontSizeMax = cellText.fontSize;
                    cellText.fontSizeMin = cellText.fontSize * 0.5f;
                    var group = (RectTransform)runButtons[c].transform;
                    PlusMinus(group, "Plus" + index, 0f, team * rowH + 2f, plusW, rowH / 2f - 3f, "+",
                        UmpireConsoleBehaviour.ActRunsPlus, index);
                    PlusMinus(group, "Minus" + index, 0f, team * rowH + rowH / 2f + 1f, plusW, rowH / 2f - 3f, "-",
                        UmpireConsoleBehaviour.ActRunsMinus, index);
                }
                runs[team] = Label(area, "Runs" + team, rx, y, runsW, rowH, "", FontLarge, AccentText);
                for (int s = 0; s < 3; s++)
                {
                    float sx = rx + runsW + s * statW;
                    int at = team * 3 + s;
                    stats[at] = Label(area, "Stat" + at, sx, y, statW - statButtonW - 2f, rowH, "", FontLarge, TextColor);
                    PlusMinus(area, "StatPlus" + at, sx + statW - statButtonW - 1f, y + 2f, statButtonW, rowH / 2f - 3f, "+",
                        UmpireConsoleBehaviour.ActStatPlus, at);
                    PlusMinus(area, "StatMinus" + at, sx + statW - statButtonW - 1f, y + rowH / 2f + 1f, statButtonW, rowH / 2f - 3f, "-",
                        UmpireConsoleBehaviour.ActStatMinus, at);
                }
            }
            // The bases (diamond: 2B top, 3B left, 1B right), the status line and the reset.
            float by = pad + headerH + 2 * rowH + 6f;
            var baseIcons = new Image[3];
            Vector2[] at3 = { new Vector2(72f, 30f), new Vector2(42f, 2f), new Vector2(12f, 30f) };
            for (int b = 0; b < 3; b++)
            {
                var button = ConsoleButton(area, "Base" + (b + 1), at3[b].x, by + at3[b].y, 30f, 30f, "", FontSmall,
                    UmpireConsoleBehaviour.ActBaseIcon, b + 1, out _, DeadButtons);
                button.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                baseIcons[b] = Indicator(button, "Fill");
            }
            var status = Label(area, "Status", 130f, by, UmpireLeftW - 130f - 150f - 8f, BoardH - by - pad, "", FontSmall, MutedText);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            status.enableWordWrapping = true;
            var reset = ConsoleButton(area, "Reset", UmpireLeftW - 140f - pad, by + 6f, 140f, 52f, "RESET", FontNormal,
                UmpireConsoleBehaviour.ActResetMatch, 0, out var resetLabel, null);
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
            Set(_console, "baseIcons", baseIcons);
            Set(_console, "statusText", status);
            Set(_console, "resetButton", reset);
            Set(_console, "resetLabel", resetLabel);
        }

        private static readonly TextMeshProUGUI[] OrderNumbers = new TextMeshProUGUI[18];
        private static readonly Image[] OrderRows = new Image[18];
        private static readonly TextMeshProUGUI[] OrderNames = new TextMeshProUGUI[18];
        private static readonly Image[] RowBases = new Image[54];
        private static readonly TextMeshProUGUI[] HeaderTeams = new TextMeshProUGUI[2];
        private static readonly TextMeshProUGUI[] Pitchers = new TextMeshProUGUI[2];
        private static readonly TextMeshProUGUI[] PitchCounts = new TextMeshProUGUI[2];

        private static void BuildOrders(RectTransform parent, int team, float x)
        {
            var area = Area(parent, team == 0 ? "AwayOrder" : "HomeOrder", x, OrdersY, OrderW, OrdersH);
            Part("Atoms/Panels/PanelWithBorder", area, "Background", 0f, 0f, OrderW, OrdersH).GetComponent<Image>().raycastTarget = false;
            const float pad = 8f, headerH = 92f;
            float rowH = (OrdersH - headerH - 2f * pad) / 9f;
            float inner = OrderW - 2f * pad;
            HeaderTeams[team] = Label(area, "Team", pad + 4f, pad, inner - 8f, 34f, "", FontNormal, AccentText);
            HeaderTeams[team].alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(HeaderTeams[team]);
            Pitchers[team] = Label(area, "Pitcher", pad + 4f, pad + 40f, 196f, 46f, "", FontNormal, TextColor);
            Pitchers[team].alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(Pitchers[team]);
            PitchCounts[team] = Label(area, "PitchCount", pad + 204f, pad + 40f, 68f, 46f, "", FontLarge, TextColor);
            ConsoleButton(area, "PitchPlus", pad + 276f, pad + 40f, 42f, 46f, "+", FontNormal, UmpireConsoleBehaviour.ActPitchPlus, team, out _, DeadButtons);
            ConsoleButton(area, "PitchMinus", pad + 320f, pad + 40f, 42f, 46f, "-", FontNormal, UmpireConsoleBehaviour.ActPitchMinus, team, out _, DeadButtons);
            for (int row = 0; row < 9; row++)
            {
                int slot = team * 9 + row;
                float y = pad + headerH + row * rowH;
                var rowPanel = Part("Atoms/Panels/Panel", area, "Row" + row, pad, y + 1f, inner, rowH - 2f);
                OrderRows[slot] = rowPanel.GetComponent<Image>();
                OrderRows[slot].raycastTarget = false;
                ConsoleButton(area, "Number" + row, pad + 4f, y + 5f, 46f, rowH - 10f, (row + 1).ToString(), FontLarge,
                    UmpireConsoleBehaviour.ActOrderNumber, slot, out OrderNumbers[slot], DeadButtons);
                OrderNames[slot] = Label(area, "Name" + row, pad + 56f, y, 170f, rowH, "-", FontNormal, TextColor);
                OrderNames[slot].alignment = TextAlignmentOptions.MidlineLeft;
                AutoSize(OrderNames[slot]);
                ConsoleButton(area, "Up" + row, pad + 230f, y + 4f, 34f, rowH / 2f - 5f, _up, FontSmall, UmpireConsoleBehaviour.ActOrderUp, slot, out _, OrderMoveButtons);
                ConsoleButton(area, "Down" + row, pad + 230f, y + rowH / 2f + 1f, 34f, rowH / 2f - 5f, _down, FontSmall, UmpireConsoleBehaviour.ActOrderDown, slot, out _, OrderMoveButtons);
                // A small diamond: 1B right, 2B top, 3B left.
                float cy = y + rowH / 2f;
                Vector2[] at3 = { new Vector2(334f, cy - 10f), new Vector2(308f, cy - 26f), new Vector2(282f, cy - 10f) };
                for (int b = 0; b < 3; b++)
                {
                    var button = ConsoleButton(area, "Base" + row + "_" + (b + 1), at3[b].x, at3[b].y, 20f, 20f, "", FontSmall,
                        UmpireConsoleBehaviour.ActRowBase, slot * 3 + b, out _, DeadButtons);
                    button.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                    RowBases[slot * 3 + b] = Indicator(button, "Fill");
                }
            }
            if (team == 1)
            {
                Set(_console, "headerTeamTexts", HeaderTeams);
                Set(_console, "pitcherTexts", Pitchers);
                Set(_console, "pitchCountTexts", PitchCounts);
                Set(_console, "orderNumberTexts", OrderNumbers);
                Set(_console, "orderRowImages", OrderRows);
                Set(_console, "orderNameTexts", OrderNames);
                Set(_console, "rowBaseImages", RowBases);
            }
        }

        private static void BuildCentre(RectTransform parent, float x)
        {
            var area = Area(parent, "Centre", x, OrdersY, CentreW, OrdersH);
            Part("Atoms/Panels/PanelWithBorder", area, "Background", 0f, 0f, CentreW, OrdersH).GetComponent<Image>().raycastTarget = false;
            const float pad = 10f;
            float inner = CentreW - 2f * pad;
            var play = ConsoleButton(area, "PlayTime", pad, pad, inner, 140f, "PLAY", FontHuge, UmpireConsoleBehaviour.ActPlayTime, 0, out var playText, null);
            var playImage = Indicator(play, "Fill");
            ConsoleButton(area, "BallToPitcher", pad, 160f, inner, 56f, "BALL TO P", FontNormal, UmpireConsoleBehaviour.ActBallToPitcher, 0, out _, DeadButtons);
            var lamps = new Image[7];
            string[] rows = { "B", "S", "O" };
            int[] counts = { 3, 2, 2 };
            int lamp = 0;
            for (int r = 0; r < 3; r++)
            {
                float y = 228f + r * 48f;
                Label(area, rows[r], pad, y, 44f, 44f, rows[r], FontLarge, MutedText);
                for (int i = 0; i < counts[r]; i++)
                {
                    var button = ConsoleButton(area, rows[r] + i, 62f + i * 58f, y + 2f, 46f, 40f, "", FontSmall,
                        UmpireConsoleBehaviour.ActCountLamp, lamp, out _, DeadButtons);
                    lamps[lamp++] = Indicator(button, "Lamp");
                }
            }
            var umpire = Label(area, "Umpire", pad, 380f, inner, 36f, "UMPIRE: -", FontNormal, TextColor);
            AutoSize(umpire);
            var authority = ConsoleButton(area, "Authority", pad, 420f, inner, 56f, "CLAIM", FontNormal, UmpireConsoleBehaviour.ActAuthority, 0, out var authorityText, null);
            string[] effects = { "CHEER", "GROAN", "APPLAUSE", "FIREWORKS", "HOMER" };
            float half = (inner - 8f) / 2f;
            float effectH = (OrdersH - 488f - pad - 16f) / 3f;
            for (int e = 0; e < effects.Length; e++)
                ConsoleButton(area, "Effect" + (e + 1), pad + (e % 2) * (half + 8f), 488f + (e / 2) * (effectH + 8f), half, effectH, effects[e], FontSmall,
                    UmpireConsoleBehaviour.ActEffect, e + 1, out _, UmpireButtons);
            Set(_console, "playTimeText", playText);
            Set(_console, "playTimeImage", playImage);
            Set(_console, "playTimeButton", play);
            Set(_console, "lampImages", lamps);
            Set(_console, "umpireNameText", umpire);
            Set(_console, "authorityText", authorityText);
            Set(_console, "authorityButton", authority);
        }

        private static void BuildLog(RectTransform parent)
        {
            var area = Area(parent, "EventLog", LogX, 0f, LogW, InnerH);
            Part("Atoms/Panels/PanelWithBorder", area, "Background", 0f, 0f, LogW, InnerH).GetComponent<Image>().raycastTarget = false;
            float[] widths = { 0.25f, 0.15f, 0.30f, 0.30f };
            string[] heads = { "ServerTime", "Event", "By", "Target" };
            float inner = LogW - 2f * LogPad;
            int rows = LogRows;
            float rowH = (InnerH - LogHeaderH - 2f * LogPad) / rows;
            var cols = new TextMeshProUGUI[4][];
            for (int k = 0; k < 4; k++) cols[k] = new TextMeshProUGUI[rows];
            var line = Part("Atoms/Panels/HorizontalLine", area, "HeaderLine", LogPad, LogPad + LogHeaderH - 2f, inner, 3f);
            line.GetComponent<Image>().raycastTarget = false;
            float x = LogPad;
            for (int k = 0; k < 4; k++)
            {
                float w = inner * widths[k];
                var head = Label(area, "Head" + k, x, LogPad, w, LogHeaderH, heads[k], FontSmall, MutedText);
                head.alignment = TextAlignmentOptions.MidlineLeft;
                for (int r = 0; r < rows; r++)
                {
                    var cell = Label(area, "Log" + r + "_" + k, x, LogPad + LogHeaderH + r * rowH, w - 4f, rowH, "", FontSmall, TextColor);
                    cell.alignment = TextAlignmentOptions.MidlineLeft;
                    AutoSize(cell);
                    cols[k][r] = cell;
                }
                x += w;
            }
            Set(_console, "logTimes", cols[0]);
            Set(_console, "logEvents", cols[1]);
            Set(_console, "logActors", cols[2]);
            Set(_console, "logTargets", cols[3]);
        }

        // ---- Roster page: AWAY / HOME tabs, positions on the left, the batting order on the right ----

        private static readonly string[] RoleNames = { "P", "C", "1B", "2B", "3B", "SS", "LF", "CF", "RF", "DH" };
        // Where each role's buttons stand on the shown field (RosterFieldImage.ToImage: degrees
        // clockwise from centre field, fraction of the fence radius): near the fielding spots and
        // about evenly apart, never overlapping; the catcher on home plate, DH level with it in foul ground.
        private static readonly Vector2[] RoleSpots =
        {
            new Vector2(0f, 0.26f), new Vector2(0f, 0f), new Vector2(38f, 0.47f), new Vector2(15f, 0.64f),
            new Vector2(-38f, 0.47f), new Vector2(-15f, 0.64f), new Vector2(-30f, 0.86f), new Vector2(0f, 0.88f),
            new Vector2(30f, 0.86f), new Vector2(90f, 0.40f),
        };

        // Roster page layout (design units).
        private const float RosterTop = TabH + 16f, RosterFooterH = 56f;
        private const float RosterBodyH = InnerH - RosterTop - RosterFooterH - 12f;
        private const float RosterFieldW = 1080f, RosterColGap = 32f, RosterImagePad = 8f;
        internal const float RosterImageW = RosterFieldW - 2f * RosterImagePad, RosterImageH = RosterBodyH - 2f * RosterImagePad;

        private static GameObject BuildRosterPage(RectTransform host, UdonBehaviour roster, UdonBehaviour mainMenu)
        {
            var page = Page(host, "RosterPage");
            var group = Area(page, "TeamTabs", 0f, 0f, 520f, TabH).gameObject.AddComponent<ToggleGroup>();
            group.allowSwitchOff = false;
            var teamToggles = new Toggle[2];
            teamToggles[0] = TextTab((RectTransform)group.transform, "Away", 0f, 0f, 248f, TabH, "AWAY", group, roster, "_OnTeamToggle", true);
            teamToggles[1] = TextTab((RectTransform)group.transform, "Home", 260f, 0f, 248f, TabH, "HOME", group, roster, "_OnTeamToggle", false);
            // The tabs name the team; beside them only whether it bats first or second.
            var indicator = Part("Atoms/Panels/Panel", page, "TeamIndicator", 528f, 12f, 220f, TabH - 24f);
            var indicatorImage = indicator.GetComponent<Image>();
            indicatorImage.raycastTarget = false;
            var indicatorText = Label(indicator, "Label", 0f, 0f, 220f / PartScale, (TabH - 24f) / PartScale, "BATS FIRST", FontSmall / PartScale, TextColor);
            Stretch((RectTransform)indicatorText.transform);

            const float top = RosterTop, footerH = RosterFooterH, bodyH = RosterBodyH, fieldW = RosterFieldW;
            float colW = InnerW - RosterColGap - fieldW;

            // Positions: each role's tag, TP and Entry stand at its place on the field image.
            var field = Area(page, "FieldPanel", 0f, top, fieldW, bodyH);
            Part("Atoms/Panels/PanelWithBorder", field, "Background", 0f, 0f, fieldW, bodyH).GetComponent<Image>().raycastTarget = false;
            var fieldSprite = AssetDatabase.LoadAssetAtPath<Sprite>(RosterFieldImage.AssetPath);
            // Drawn for this layout: made again when it is missing or the space changed size.
            if (fieldSprite == null || Mathf.RoundToInt(fieldSprite.rect.width) != Mathf.RoundToInt(RosterImageW * 2f) ||
                Mathf.RoundToInt(fieldSprite.rect.height) != Mathf.RoundToInt(RosterImageH * 2f))
                fieldSprite = RosterFieldImage.Generate(RosterImageW, RosterImageH);
            var image = Area(field, "FieldImage", RosterImagePad, RosterImagePad, RosterImageW, RosterImageH).gameObject.AddComponent<Image>();
            image.sprite = fieldSprite;
            image.raycastTarget = false;
            Label(field, "Heading", 16f, 8f, 300f, 40f, "POSITIONS", FontNormal, MutedText).alignment = TextAlignmentOptions.MidlineLeft;
            const float tagW = 56f, tpW = 56f, topH = 40f, entryW = 150f, entryH = 48f, rowGap = 4f;
            const float groupW = entryW, groupH = topH + rowGap + entryH;
            var roleButtons = new Button[10];
            var roleImages = new Image[10];
            var roleTexts = new TextMeshProUGUI[10];
            for (int role = 0; role < 10; role++)
            {
                var at = RosterFieldImage.ToImage(RoleSpots[role].x, RoleSpots[role].y, RosterImageW, RosterImageH);
                float x = RosterImagePad + at.x - groupW / 2f;
                float y = RosterImagePad + at.y - groupH / 2f;
                float topX = x + (groupW - tagW - 6f - tpW) / 2f;
                var tag = Part("Atoms/Panels/Panel", field, "RoleTag" + role, topX, y, tagW, topH);
                tag.GetComponent<Image>().raycastTarget = false;
                var tagText = Label(tag, "Label", 0f, 0f, tagW / PartScale, topH / PartScale, RoleNames[role], FontNormal / PartScale, AccentText);
                Stretch((RectTransform)tagText.transform);
                var tp = MenuButton(field, "Teleport" + role, topX + tagW + 6f, y, tpW, topH, "", FontSmall, roster, "_Tp" + role, out _);
                ButtonIcon(tp, JoinIcon);
                roleButtons[role] = MenuButton(field, "Entry" + role, x, y + topH + rowGap, entryW, entryH, "Entry", FontNormal, roster, "_Role" + role, out roleTexts[role]);
                roleImages[role] = Indicator(roleButtons[role], "Fill");
                AutoSize(roleTexts[role]);
            }

            // Batting order.
            var order = Area(page, "BattingOrderPanel", fieldW + RosterColGap, top, colW, bodyH);
            Part("Atoms/Panels/PanelWithBorder", order, "Background", 0f, 0f, colW, bodyH).GetComponent<Image>().raycastTarget = false;
            Label(order, "Heading", 16f, 8f, colW - 32f, 40f, "BATTING ORDER", FontNormal, MutedText).alignment = TextAlignmentOptions.MidlineLeft;
            float orderRowH = (bodyH - 56f - 8f) / 9f;
            const float numberW = 48f, roleW = 72f, arrowW = 48f;
            float nameX = 16f + numberW + 8f;
            float nameW = colW - nameX - 8f - roleW - 8f - 2f * arrowW - 8f - 16f;
            var orderButtons = new Button[9];
            var orderImages = new Image[9];
            var orderNames = new TextMeshProUGUI[9];
            var orderRoles = new TextMeshProUGUI[9];
            var ups = new Button[9];
            var downs = new Button[9];
            for (int row = 0; row < 9; row++)
            {
                float y = 56f + row * orderRowH;
                Label(order, "Number" + row, 16f, y, numberW, orderRowH, (row + 1).ToString(), FontLarge, AccentText);
                orderButtons[row] = MenuButton(order, "Row" + row, nameX, y + 4f, nameW, orderRowH - 8f, "Entry", FontNormal, roster, "_Order" + row, out orderNames[row]);
                orderImages[row] = Indicator(orderButtons[row], "Fill");
                AutoSize(orderNames[row]);
                orderRoles[row] = Label(order, "Role" + row, nameX + nameW + 8f, y, roleW, orderRowH, "", FontNormal, TextColor);
                ups[row] = MenuButton(order, "Up" + row, colW - 16f - 2f * arrowW - 8f, y + 4f, arrowW, orderRowH - 8f, _up, FontSmall, roster, "_Up" + row, out _);
                downs[row] = MenuButton(order, "Down" + row, colW - 16f - arrowW, y + 4f, arrowW, orderRowH - 8f, _down, FontSmall, roster, "_Down" + row, out _);
            }

            var status = Label(page, "Status", 0f, InnerH - footerH, InnerW, footerH, "", FontNormal, TextColor);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(status);

            Set(roster, "teamToggles", teamToggles);
            Set(roster, "teamIndicatorText", indicatorText);
            Set(roster, "teamIndicatorImage", indicatorImage);
            Set(roster, "roleButtons", roleButtons);
            Set(roster, "roleButtonImages", roleImages);
            Set(roster, "roleNameTexts", roleTexts);
            Set(roster, "orderButtons", orderButtons);
            Set(roster, "orderButtonImages", orderImages);
            Set(roster, "orderNameTexts", orderNames);
            Set(roster, "orderRoleTexts", orderRoles);
            Set(roster, "orderUpButtons", ups);
            Set(roster, "orderDownButtons", downs);
            Set(roster, "statusText", status);
            Set(roster, "closeAfterTeleport", mainMenu);
            // Dark theme colours for the panel's state fills (text stays light).
            Set(roster, "emptyColor", new Color(0.16f, 0.25f, 0.27f, 1f));
            Set(roster, "mineColor", new Color(0.62f, 0.47f, 0.10f, 1f));
            Set(roster, "otherColor", new Color(0.20f, 0.24f, 0.28f, 1f));
            Set(roster, "operableColor", new Color(0.55f, 0.28f, 0.20f, 1f));
            Set(roster, "pendingColor", new Color(0.16f, 0.36f, 0.55f, 1f));
            Set(roster, "syncingColor", new Color(0.25f, 0.25f, 0.25f, 1f));
            Set(roster, "rowColor", new Color(0.16f, 0.25f, 0.27f, 1f));
            Set(roster, "rowAltColor", new Color(0.13f, 0.21f, 0.23f, 1f));
            return page.gameObject;
        }

        // ---- Fielding page: Glove, Pitcher and Throwing sections on one screen, and the glove's adjust panel over them ----

        private const float SectionW = InnerW;
        private const float SectionHeadingH = 56f, SectionGap = 32f, FieldingRowH = 120f;
        private const string TextLSlideSwitchPart = "Molecules/Toggle/TextLSlideSwitch";

        private static GameObject BuildFieldingPage(RectTransform host, UdonBehaviour pitch, UdonBehaviour glove, UdonBehaviour fielding)
        {
            var page = Page(host, "FieldingPage");
            float y = 0f;
            y = BuildGloveSection(Section(page, "Glove", "GLOVE", y), glove) + SectionGap;
            y = BuildPitchSection(Section(page, "Pitcher", "PITCHER", y), pitch) + SectionGap;
            y = BuildThrowingSection(Section(page, "Throwing", "THROWING", y), fielding);
            if (y > InnerH) throw new InvalidOperationException("The Fielding page needs " + y + " of " + InnerH + " design units.");
            BuildGloveAdjustPanel(page, glove);
            return page.gameObject;
        }

        // A section's own area, from y down to the end of its content (each builder returns where
        // its section ends); the heading is its first line.
        private static RectTransform Section(RectTransform content, string name, string heading, float y)
        {
            var section = Area(content, name + "Section", 0f, y, SectionW, 0f);
            section.anchoredPosition = new Vector2(SectionW / 2f, -y);
            section.pivot = new Vector2(0.5f, 1f);
            Label(section, "Heading", 0f, 0f, SectionW, SectionHeadingH - 8f, heading, FontLarge, AccentText).alignment = TextAlignmentOptions.MidlineLeft;
            return section;
        }

        // The section's end in the content: its top plus the height of what it holds.
        private static float SectionEnd(RectTransform section, float height)
        {
            section.sizeDelta = new Vector2(SectionW, height);
            return -section.anchoredPosition.y + height;
        }

        // Glove (GloveLockerBehaviour): the worn state on the left, Equip / Unequip and Adjust, and
        // a short hint when an action is not possible now.
        private static float BuildGloveSection(RectTransform section, UdonBehaviour glove)
        {
            const float top = SectionHeadingH, h = FieldingRowH, gap = 20f, stateW = 520f, buttonW = 360f;
            Part("Atoms/Panels/PanelWithBorder", section, "StatePanel", 0f, top, stateW, h).GetComponent<Image>().raycastTarget = false;
            var state = Label(section, "State", 24f, top + 8f, stateW - 48f, h - 16f, "Glove: —", FontNormal, TextColor);
            state.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(state);
            float x = stateW + gap;
            var equip = MenuButton(section, "Equip", x, top, buttonW, h, "Equip", FontLarge, glove, "ToggleEquip", out var equipText);
            x += buttonW + gap;
            var adjust = MenuButton(section, "Adjust", x, top, buttonW, h, "Adjust", FontLarge, glove, "BeginAdjust", out _);
            x += buttonW + gap;
            var hint = Label(section, "Hint", x, top, SectionW - x, h, "", FontSmall, MutedText);
            hint.alignment = TextAlignmentOptions.MidlineLeft;
            hint.enableWordWrapping = true;
            AutoSize(hint);
            Set(glove, "stateTmp", state);
            Set(glove, "equipTmp", equipText);
            Set(glove, "hintTmp", hint);
            Set(glove, "equipButton", equip);
            Set(glove, "adjustButton", adjust);
            return SectionEnd(section, top + h);
        }

        // Pitcher (ManualPitchPanelBehaviour): where the release plate stands, a short guide, and
        // Start / Stop Calibration.
        private static float BuildPitchSection(RectTransform section, UdonBehaviour pitch)
        {
            const float top = SectionHeadingH, h = FieldingRowH, gap = 20f, buttonW = 440f;
            float panelW = SectionW - buttonW - gap;
            Part("Atoms/Panels/PanelWithBorder", section, "ReleasePanel", 0f, top, panelW, h).GetComponent<Image>().raycastTarget = false;
            var release = Label(section, "Release", 24f, top + 8f, panelW - 48f, 56f, "Release plate: —", FontLarge, TextColor);
            release.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(release);
            var guide = Label(section, "Guide", 24f, top + 66f, panelW - 48f, 44f, "", FontSmall, MutedText);
            guide.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(guide);
            var button = MenuButton(section, "Calibrate", panelW + gap, top, buttonW, h, "Start Calibration", FontLarge, pitch, "ToggleCalibration", out var buttonText);
            Set(pitch, "releaseText", release);
            Set(pitch, "guideText", guide);
            Set(pitch, "calibrateButton", button);
            Set(pitch, "calibrateText", buttonText);
            return SectionEnd(section, top + h);
        }

        // Throwing (FieldingPlayerSettingsBehaviour): two vrcui TextLSlideSwitches, the setting's
        // value inside each (Off / On texts, coloured by the switch's own animation).
        private static float BuildThrowingSection(RectTransform section, UdonBehaviour fielding)
        {
            const float rowH = 110f, gap = 12f;
            float y = SectionHeadingH;
            var invert = TextSwitchRow(section, "InvertTarget", y, rowH, "GLOVE GRIP THROWS TO",
                "Holding the glove hand's grip aims the throw at the players or at the bases (VR).",
                "Players", "Bases", fielding, "_InvertTargetToggled");
            y += rowH + gap;
            var trigger = TextSwitchRow(section, "TriggerRelease", y, rowH, "RELEASE THE BALL WITH",
                "Trigger: letting the trigger (or the grip) go throws. Grip: only the grip (VR).",
                "Grip", "Trigger", fielding, "_TriggerReleaseToggled");
            y += rowH;
            Set(fielding, "invertTargetToggle", invert);
            Set(fielding, "triggerReleaseToggle", trigger);
            return SectionEnd(section, y);
        }

        // A setting row: its name and description on the left, a TextLSlideSwitch on the right
        // that shows the value inside it (offText while off, onText while on). The switch's own
        // label is left empty: the row's title names the setting.
        // vrcui moves the knob by animating its pivot around the body's centre, which reaches the
        // ends only in the body's own proportions (SwitchBodyW x SwitchBodyH), so the switch keeps
        // them and is enlarged as a whole; the values fit by auto-sizing (and wrapping) inside.
        private const float SwitchBodyW = 44f, SwitchBodyH = 21f, SwitchH = 96f;
        // vrcui's Off / On text areas reach under the knob (fine for "Off" / "On"); a longer value
        // keeps this clearance on the knob's side (body units: the knob's inner edge plus a gap),
        // and a smaller one at the body's rounded end.
        private const float SwitchKnobClearance = 5.5f, SwitchEndClearance = 2f;

        private static Toggle TextSwitchRow(RectTransform section, string name, float y, float h, string title, string description,
            string offText, string onText, UdonBehaviour target, string eventName)
        {
            const float scale = SwitchH / SwitchBodyH;
            Part("Atoms/Panels/PanelWithBorder", section, name + "Panel", 0f, y, SectionW, h).GetComponent<Image>().raycastTarget = false;
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(VrcUi + TextLSlideSwitchPart + ".prefab");
            if (asset == null) throw new InvalidOperationException("black.kit.vrcui part missing: " + TextLSlideSwitchPart);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, section);
            go.name = name + "Switch";
            SetLayerRecursively(go, section.gameObject.layer);
            var rect = (RectTransform)go.transform;
            float spacing = rect.Find("SlideBody").GetComponent<HorizontalLayoutGroup>().spacing;
            // The empty label takes no width: the row is exactly the spacing and the body.
            float switchW = (SwitchBodyW + spacing) * scale;
            Place(rect, SectionW - switchW - 32f, y + (h - SwitchH) / 2f, switchW, SwitchH, scale);
            Label(section, name + "Title", 32f, y + 12f, SectionW - switchW - 96f, 44f, title, FontLarge, TextColor).alignment = TextAlignmentOptions.MidlineLeft;
            var text = Label(section, name + "Description", 32f, y + 58f, SectionW - switchW - 96f, 40f, description, FontSmall, MutedText);
            text.alignment = TextAlignmentOptions.TopLeft;
            text.enableWordWrapping = true;
            var toggle = rect.GetComponent<Toggle>();
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            toggle.SetIsOnWithoutNotify(false);
            UnityEventTools.AddStringPersistentListener(toggle.onValueChanged, target.SendCustomEvent, eventName);
            var label = rect.Find("SlideBody/Label");
            var body = rect.Find("SlideBody/Body");
            var off = rect.Find("SlideBody/Body/SlideSwitchBody/Off");
            var on = rect.Find("SlideBody/Body/SlideSwitchBody/On");
            if (label == null || body == null || off == null || on == null)
                throw new InvalidOperationException("TextLSlideSwitch has no SlideBody/Label, Body or SlideSwitchBody/Off, On");
            label.GetComponent<TextMeshProUGUI>().text = "";
            SwitchText(off, offText, new Vector4(SwitchKnobClearance, 0f, SwitchEndClearance, 0f));
            SwitchText(on, onText, new Vector4(SwitchEndClearance, 0f, SwitchKnobClearance, 0f));
            return toggle;
        }

        private static void SwitchText(Transform t, string value, Vector4 margin)
        {
            var tmp = t.GetComponent<TextMeshProUGUI>();
            tmp.margin = margin;
            if (_font != null) tmp.font = _font;
            tmp.text = value;
            // The prefab's size is the largest; a longer value shrinks, and wraps to two lines.
            tmp.enableWordWrapping = true;
            tmp.fontSizeMax = tmp.fontSize;
            tmp.fontSizeMin = FontSmall / (SwitchH / SwitchBodyH);
            tmp.enableAutoSizing = true;
        }

        // The glove's adjust panel (GloveLockerBehaviour.adjustPanel): over the whole Fielding page,
        // inside the menu so the glove in the world stays visible; shown only while adjusting.
        private static void BuildGloveAdjustPanel(RectTransform page, UdonBehaviour glove)
        {
            var panel = Area(page, "GloveAdjustPanel", 0f, 0f, InnerW, InnerH);
            var back = Part("Atoms/Panels/PanelWithBorder", panel, "Background", 0f, 0f, InnerW, InnerH);
            back.GetComponent<Image>().raycastTarget = true; // presses do not reach the page below
            const float pad = 40f, labelW = 340f, bh = 120f, gap = 24f;
            Label(panel, "Heading", pad, 24f, InnerW - 2f * pad, 52f, "ADJUST GLOVE", FontLarge, AccentText).alignment = TextAlignmentOptions.MidlineLeft;
            var explain = Label(panel, "Explain", pad, 84f, InnerW - 2f * pad, 72f,
                "Grab the glove in the world with your throwing hand to set its position and angle, and release it where it fits. " +
                "A valid change saves by itself after a short wait with the glove released, or when the menu closes.",
                FontSmall, MutedText);
            explain.alignment = TextAlignmentOptions.TopLeft;
            explain.enableWordWrapping = true;

            float y = 190f;
            float x = pad + labelW;
            Label(panel, "HandLabel", pad, y, labelW, bh, "THROWING HAND", FontNormal, TextColor).alignment = TextAlignmentOptions.MidlineLeft;
            var left = MenuButton(panel, "LeftHand", x, y, 320f, bh, "Left", FontLarge, glove, "SetLeftHand", out _);
            var right = MenuButton(panel, "RightHand", x + 320f + gap, y, 320f, bh, "Right", FontLarge, glove, "SetRightHand", out _);

            y += bh + 40f;
            Label(panel, "SizeLabel", pad, y, labelW, bh, "SIZE", FontNormal, TextColor).alignment = TextAlignmentOptions.MidlineLeft;
            MenuButton(panel, "ScaleDown", x, y, 160f, bh, "-", FontHuge, glove, "ScaleDown", out _);
            var scale = Label(panel, "Scale", x + 160f + gap, y, 288f, bh, "100%", FontHuge, TextColor);
            MenuButton(panel, "ScaleUp", x + 160f + 288f + 2f * gap, y, 160f, bh, "+", FontHuge, glove, "ScaleUp", out _);

            y += bh + 40f;
            var status = Label(panel, "Status", pad, y, InnerW - 2f * pad, 64f, "", FontLarge, AccentText);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(status);

            const float buttonW = 400f;
            float by = InnerH - pad - bh;
            var cancel = MenuButton(panel, "Cancel", InnerW - pad - buttonW, by, buttonW, bh, "Cancel", FontLarge, glove, "CancelAdjust", out _);
            var save = MenuButton(panel, "Save", InnerW - pad - 2f * buttonW - gap, by, buttonW, bh, "Save", FontLarge, glove, "ConfirmAdjust", out _);

            Set(glove, "adjustPanel", panel.gameObject);
            Set(glove, "leftHandImage", Indicator(left, "Fill"));
            Set(glove, "rightHandImage", Indicator(right, "Fill"));
            Set(glove, "scaleTmp", scale);
            Set(glove, "adjustStatusTmp", status);
            Set(glove, "saveButton", save);
            Set(glove, "cancelButton", cancel);
            panel.gameObject.SetActive(false);
        }

        // ---- Batting Info page: the latest result, in three groups ----

        private static GameObject BuildBattingPage(RectTransform host, UdonBehaviour batting, UdonBehaviour panelSettings)
        {
            var page = Page(host, "BattingInfoPage");
            const float settingsW = 860f;
            var status = Label(page, "Status", 0f, 0f, InnerW - settingsW, 48f, "", FontNormal, MutedText);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            // The batting result panel settings (BattingPanelSettingsBehaviour), on the status line.
            Toggle PanelSwitch(string name, float x, string title, string eventName)
            {
                Label(page, name + "Title", x, 0f, 270f, 48f, title, FontSmall, TextColor).alignment = TextAlignmentOptions.MidlineRight;
                var rect = Part("Atoms/Toggles/SlideSwitch", page, name + "Switch", x + 285f, 0f, 120f, 48f);
                var toggle = rect.GetComponent<Toggle>();
                toggle.navigation = new Navigation { mode = Navigation.Mode.None };
                toggle.SetIsOnWithoutNotify(true);
                UnityEventTools.AddStringPersistentListener(toggle.onValueChanged, panelSettings.SendCustomEvent, eventName);
                return toggle;
            }
            Set(panelSettings, "panelToggle", PanelSwitch("ResultPanel", InnerW - settingsW, "RESULT PANEL", "_PanelToggled"));
            Set(panelSettings, "missToggle", PanelSwitch("ShowOnMiss", InnerW - settingsW / 2f, "SHOW ON MISS", "_MissToggled"));
            var values = new TextMeshProUGUI[VVBC.Menu.BattingInfoPageBehaviour.SlotCount];
            const float top = 64f, gap = 16f;
            float colW = (InnerW - 2f * gap) / 3f;
            float h = InnerH - top;
            void Group(int column, string heading, int[] slots, string[] names)
            {
                float x = column * (colW + gap);
                var box = Part("Atoms/Panels/PanelWithBorder", page, heading + "Panel", x, top, colW, h);
                box.GetComponent<Image>().raycastTarget = false;
                Label(page, heading + "Heading", x + 20f, top + 10f, colW - 40f, 40f, heading.ToUpperInvariant(), FontNormal, AccentText).alignment = TextAlignmentOptions.MidlineLeft;
                float rowH = Mathf.Min(70f, (h - 70f) / slots.Length);
                for (int i = 0; i < slots.Length; i++)
                {
                    float y = top + 62f + i * rowH;
                    var name = Label(page, heading + "Name" + i, x + 20f, y, colW * 0.45f, rowH, names[i], FontSmall, MutedText);
                    name.alignment = TextAlignmentOptions.MidlineLeft;
                    AutoSize(name);
                    var value = Label(page, heading + "Value" + i, x + 20f + colW * 0.45f, y, colW * 0.55f - 40f, rowH, "—", FontNormal, TextColor);
                    value.alignment = TextAlignmentOptions.MidlineRight;
                    AutoSize(value);
                    values[slots[i]] = value;
                }
            }
            Group(0, "Swing",
                new[] { 1, 2, 3, 4 },
                new[] { "Bat speed", "Peak speed", "Angular speed", "Peak angular" });
            Group(1, "Contact",
                new[] { 0, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14 },
                new[] { "Result", "Quality", "Swing type", "Impact point", "Normalized", "Timing (yaw)", "Contact time", "Closest (miss)", "Power raw", "Power cap", "Power final" });
            Group(2, "Ball",
                new[] { 15, 16, 17, 18 },
                new[] { "Exit speed", "Launch angle", "Direction (spray)", "Spin" });
            Set(batting, "valueTexts", values);
            Set(batting, "statusText", status);
            return page.gameObject;
        }

        // ---- Scene ----

        // Connects the open scene's Main Menu to the scene's match, roster, mounds, lanes, knock and
        // batting feedback, then retires the world UIs the menu replaces: the mound panels (removed,
        // or hidden inside another prefab instance) and the main field's batting pitcher panel and
        // SHOW / HIDE switch (the Practice category's Batting Pitcher tab). Nothing those UIs held
        // as state is lost: they held none.
        [MenuItem("VVBC/Menu/Connect Unified Menu In Open Scene")]
        internal static void ConnectInOpenScene()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
            GameObject menuRoot = null;
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/org.vvbc.core/Runtime/Prefabs/VVBCMainMenu.prefab");
            foreach (var root in scene.GetRootGameObjects())
                if (PrefabUtility.GetCorrespondingObjectFromSource(root) == asset) menuRoot = root;
            if (menuRoot == null) { Debug.LogWarning("[VVBC] no VVBCMainMenu in " + scene.name + " (VVBC > Menu > Place Menus In Open Scene)"); return; }

            UdonBehaviour InMenu(string program)
            {
                foreach (var u in menuRoot.GetComponentsInChildren<UdonBehaviour>(true))
                    if (u.programSource != null && u.programSource.name == program) return u;
                return null;
            }
            List<UdonBehaviour> Outside(string program)
            {
                var found = new List<UdonBehaviour>();
                foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                    if (u.gameObject.scene == scene && u.programSource != null && u.programSource.name == program &&
                        !u.transform.IsChildOf(menuRoot.transform)) found.Add(u);
                found.Sort((a, b) => string.CompareOrdinal(PathOf(a.transform), PathOf(b.transform)));
                return found;
            }
            UdonBehaviour First(string program) { var all = Outside(program); return all.Count > 0 ? all[0] : null; }
            void Link(UdonBehaviour target, string symbol, string program)
            {
                var value = First(program);
                if (target == null) return;
                if (value != null) SetInScene(target, symbol, value);
                else Debug.LogWarning("[VVBC] menu: no " + program + " in the scene for " + symbol);
            }

            // The scene keeps each Behaviour's whole variable table as one override, so a table
            // written by an earlier Connect would hide what a rebuilt prefab added or moved. Start
            // every connected Behaviour again from the prefab; the roster's per-team points are
            // scene references, so they are carried over.
            var console = InMenu("UmpireConsoleBehaviour");
            var roster = InMenu("RosterPanelBehaviour");
            var pitch = InMenu("ManualPitchPanelBehaviour");
            var fieldMode = InMenu("FieldModeMenuBehaviour");
            var equipment = InMenu("PracticeEquipmentToggleBehaviour");
            var knockPanel = InMenu("AutomaticKnockPanelBehaviour");
            var locationRoute = InMenu("MenuLocationRouteBehaviour");
            var pitcherSettings = InMenu("ManualPitchPlayerSettingsBehaviour");
            var pitchPage = InMenu("PitchSettingsBehaviour");
            var visibility = InMenu("BallVisibilitySettingsBehaviour");
            var summon = InMenu("MainMenuSummonBehaviour");
            Transform[] keptPoints = null, keptSpawns = null;
            if (roster != null)
            {
                roster.publicVariables.TryGetVariableValue("teamTeleportPoints", out keptPoints);
                roster.publicVariables.TryGetVariableValue("teamRespawnPoints", out keptSpawns);
            }
            foreach (var udon in new[] { console, roster, pitch, fieldMode, equipment, knockPanel, locationRoute, pitcherSettings, pitchPage, visibility, summon })
                if (udon != null && PrefabUtility.IsPartOfPrefabInstance(udon))
                    PrefabUtility.RevertObjectOverride(udon, InteractionMode.UserAction);

            Link(console, "match", "MatchControllerBehaviour");
            Link(console, "authority", "ProductionMatchOperatorAuthorityBehaviour");
            Link(console, "roster", "RosterManagerBehaviour");
            Link(console, "teamNames", "MatchTeamMetadataBehaviour");
            Link(console, "eventLog", "PlayEventLogSyncBehaviour");
            Link(console, "presentation", "MatchPresentationBehaviour");
            Link(console, "engine", "UmpireEngineBehaviour");

            Link(roster, "manager", "RosterManagerBehaviour");
            if (roster != null)
            {
                if (HasAny(keptPoints)) SetInScene(roster, "teamTeleportPoints", keptPoints);
                if (HasAny(keptSpawns)) SetInScene(roster, "teamRespawnPoints", keptSpawns);
            }

            Link(fieldMode, "match", "MatchControllerBehaviour");
            Link(fieldMode, "authority", "ProductionMatchOperatorAuthorityBehaviour");
            Link(fieldMode, "roster", "RosterManagerBehaviour");
            Link(equipment, "knockSet", "AutomaticKnockSetBehaviour");
            Link(knockPanel, "knock", "AutomaticKnockBehaviour");
            Link(knockPanel, "presets", "KnockPresetTableBehaviour");

            // Every mound: one page, one set of the player's settings, the summon's location route.
            var mounds = Outside("ManualPitchBehaviour");
            if (pitch != null) SetInScene(pitch, "mounds", mounds.ToArray());
            if (pitcherSettings != null) SetInScene(pitcherSettings, "mounds", mounds.ToArray());
            if (locationRoute != null) SetInScene(locationRoute, "mounds", mounds.ToArray());
            foreach (var mound in mounds) if (pitcherSettings != null) SetInScene(mound, "playerSettings", pitcherSettings);
            // The right stick selects the pitch type in pitcher mode (every mound) and in catcher mode.
            var stickUsers = new List<UdonBehaviour>(mounds);
            stickUsers.AddRange(Outside("CatcherLeadBehaviour"));
            if (summon != null) SetInScene(summon, "stickUsers", stickUsers.ToArray());
            var lanes = Outside("HomePlateSetBehaviour");
            if (locationRoute != null) SetInScene(locationRoute, "lanes", lanes.ToArray());

            // The main field's lane (the knock's): the menu's Batting Pitcher tab is its page.
            var knockSet = First("AutomaticKnockSetBehaviour");
            ConnectBallVisibility(visibility, First("AutomaticKnockBehaviour"));
            var mainLane = knockSet != null && knockSet.publicVariables.TryGetVariableValue("lane", out UdonBehaviour laneValue) ? laneValue : null;
            GameObject retiredPanel = null, retiredSwitch = null;
            if (mainLane != null && pitchPage != null)
            {
                mainLane.publicVariables.TryGetVariableValue("sharedPitcher", out UdonBehaviour sharedPitcher);
                mainLane.publicVariables.TryGetVariableValue("settingsPage", out UdonBehaviour oldPage);
                mainLane.publicVariables.TryGetVariableValue("visibilitySwitch", out UdonBehaviour oldSwitch);
                if (oldPage != null && oldPage != pitchPage && oldPage.transform.IsChildOf(mainLane.transform))
                {
                    var canvas = oldPage.GetComponentInParent<Canvas>(true);
                    retiredPanel = canvas != null ? canvas.gameObject : oldPage.gameObject;
                }
                if (oldSwitch != null) retiredSwitch = oldSwitch.gameObject;
                SetInScene(pitchPage, "pitcher", sharedPitcher);
                SetInScene(pitchPage, "lane", mainLane);
                SetInScene(mainLane, "settingsPage", pitchPage);
                SetInScene(mainLane, "settingsCanvas", null);
                SetInScene(mainLane, "settingsCollider", null);
                SetInScene(mainLane, "visibilitySwitch", null);
                // The lane starts Hidden (display OFF): its machine model starts inactive.
                if (sharedPitcher != null && sharedPitcher.publicVariables.TryGetVariableValue("animator", out Animator machine) &&
                    machine != null && machine.gameObject != sharedPitcher.gameObject && machine.gameObject.activeSelf)
                {
                    Undo.RecordObject(machine.gameObject, "Hide machine model");
                    machine.gameObject.SetActive(false);
                }
            }
            else Debug.LogWarning("[VVBC] menu: no main field lane (AutomaticKnockSet.lane) for the Batting Pitcher tab");

            var batting = InMenu("BattingInfoPageBehaviour");
            if (batting != null)
                foreach (var feedback in Outside("BattingFeedbackBehaviour")) SetInScene(feedback, "infoPage", batting);
            // Each feedback's batting result panel (its BattingFeedback prefab child) and the player's panel settings.
            var panelSettings = InMenu(BattingResultPanelBuilder.SettingsProgram);
            foreach (var feedback in Outside("BattingFeedbackBehaviour"))
            {
                UdonBehaviour panel = null;
                foreach (var u in feedback.GetComponentsInChildren<UdonBehaviour>(true))
                    if (u.programSource != null && u.programSource.name == BattingResultPanelBuilder.PanelProgram) panel = u;
                if (panel == null) { Debug.LogWarning("[VVBC] menu: no batting result panel under " + PathOf(feedback.transform)); continue; }
                SetInScene(feedback, "resultPanel", panel);
                SetInScene(panel, "feedback", feedback);
                if (panelSettings != null) SetInScene(panel, "settings", panelSettings);
            }

            // ---- Retire the world UIs ----
            int removed = 0, hidden = 0;
            void Remove(GameObject go)
            {
                if (go == null) return;
                if (PrefabUtility.IsPartOfPrefabInstance(go) && PrefabUtility.GetOutermostPrefabInstanceRoot(go) != go)
                {
                    // Inside another prefab instance: hide instead.
                    Undo.RecordObject(go, "Retire world UI");
                    go.SetActive(false);
                    hidden++;
                    return;
                }
                Undo.DestroyObjectImmediate(go);
                removed++;
            }
            if (retiredPanel != null) { Undo.RecordObject(retiredPanel, "Retire world UI"); retiredPanel.SetActive(false); hidden++; }
            if (retiredSwitch != null) { Undo.RecordObject(retiredSwitch, "Retire world UI"); retiredSwitch.SetActive(false); hidden++; }
            foreach (var old in Outside("ManualPitchPanelBehaviour")) Remove(old.gameObject);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] menu connected in " + scene.name + ": " + mounds.Count + " mounds, " + removed + " world UIs removed, " + hidden + " hidden");
        }

        // Writes a variable with the type the program declares (behaviour references included),
        // recorded as a scene / prefab instance change.
        private static bool HasAny(Transform[] items)
        {
            if (items == null) return false;
            foreach (var item in items) if (item != null) return true;
            return false;
        }

        // The ball visibility aids are drawn on the main field's ball only: the knock's Ball, which is
        // the main HomePlateSet's shared Ball. The knock's waiting ball follows the unlit setting.
        private static void ConnectBallVisibility(UdonBehaviour visibility, UdonBehaviour knock)
        {
            if (visibility == null) return;
            UdonBehaviour ball = null;
            GameObject displayBall = null;
            if (knock != null)
            {
                knock.publicVariables.TryGetVariableValue("ball", out ball);
                knock.publicVariables.TryGetVariableValue("displayBall", out displayBall);
            }
            if (ball != null) SetInScene(visibility, "mainFieldBall", ball);
            else Debug.LogWarning("[VVBC] menu: no main field Ball (AutomaticKnock.ball) for the ball visibility aids");
            var renderers = displayBall != null ? displayBall.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            SetInScene(visibility, "extraBallRenderers", renderers);
        }

        private static void SetInScene(UdonBehaviour udon, string symbol, object value)
        {
            Undo.RecordObject(udon, "Connect VVBC menu");
            Set(udon, symbol, value);
            UdonFields.MarkChanged(udon);
        }

        private static string PathOf(Transform t)
        {
            string path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        // ---- Elements (top-left design coordinates inside the parent) ----

        private static RectTransform Page(RectTransform host, string name)
        {
            var page = Area(host, name, 0f, 0f, ContentW, PageH);
            return Area(page, "Content", PadX, PadY, InnerW, InnerH);
        }

        internal static RectTransform Area(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            Place(rect, x, y, w, h, 1f);
            return rect;
        }

        private static void Place(RectTransform rect, float x, float y, float w, float h, float scale)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(w / scale, h / scale);
            rect.localScale = new Vector3(scale, scale, 1f);
            rect.anchoredPosition = new Vector2(x + w / 2f, -(y + h / 2f));
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }

        // A black.kit.vrcui part, nested, placed at PartScale.
        internal static RectTransform Part(string part, Transform parent, string name, float x, float y, float w, float h)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(VrcUi + part + ".prefab");
            if (asset == null) throw new InvalidOperationException("black.kit.vrcui part missing: " + part);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.name = name;
            SetLayerRecursively(go, parent.gameObject.layer);
            var rect = (RectTransform)go.transform;
            Place(rect, x, y, w, h, PartScale);
            FitCorners(go);
            return rect;
        }

        // vrcui's rounded sprites (Panel, PanelWithBorder: a 240 px slice border) take their corner
        // radius from pixelsPerUnitMultiplier, made for large parts; on a small part the corners
        // would meet and draw an oval. Each sliced image keeps its radius but at most CornerShare
        // of its shorter side, so a small part stays a rounded rectangle.
        private const float CornerShare = 0.3f;
        // The frame's line is this share of its corner radius (PanelWithBorder.svg: 12 of 38).
        private const float FrameLineShare = 12f / 38f;

        private static void FitCorners(GameObject go)
        {
            foreach (var image in go.GetComponentsInChildren<Image>(true))
            {
                if (image.type != Image.Type.Sliced || image.sprite == null || image.sprite.border.x <= 0f) continue;
                var size = image.rectTransform.rect.size;
                if (size.x <= 0f || size.y <= 0f) continue;
                float radius = CornerRadius(image);
                float fit = Mathf.Min(radius, CornerShare * Mathf.Min(size.x, size.y));
                if (fit < radius) SetCornerRadius(image, fit);
            }
        }

        private static float CornerRadius(Image image) { return image.sprite.border.x / image.pixelsPerUnitMultiplier; }
        private static void SetCornerRadius(Image image, float radius) { image.pixelsPerUnitMultiplier = image.sprite.border.x / radius; }

        internal static TextMeshProUGUI Label(Transform parent, string name, float x, float y, float w, float h, string text, float size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, w, h, 1f);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (_font != null) tmp.font = _font;
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static void AutoSize(TextMeshProUGUI text)
        {
            text.enableAutoSizing = true;
            text.fontSizeMax = text.fontSize;
            text.fontSizeMin = Mathf.Min(text.fontSize, 10f);
        }

        // A vrcui Button with its label set (the label is the part's own TextMeshPro).
        private static Button VrcButton(Transform parent, string name, float x, float y, float w, float h, string label, float size, out TextMeshProUGUI text)
        {
            var rect = Part("Atoms/Buttons/Button", parent, name, x, y, w, h);
            var button = rect.GetComponent<Button>();
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            text = rect.GetComponentInChildren<TextMeshProUGUI>(true);
            if (_font != null && text.font == null) text.font = _font;
            text.text = label;
            text.fontSize = size / PartScale;
            // A label longer than its button shrinks (to 60 %) before it is cut.
            text.enableAutoSizing = true;
            text.fontSizeMax = size / PartScale;
            text.fontSizeMin = size * 0.6f / PartScale;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.color = TextColor;
            return button;
        }

        // A button that sends one Udon event (its one onClick entry).
        private static Button MenuButton(Transform parent, string name, float x, float y, float w, float h, string label, float size,
            UdonBehaviour target, string eventName, out TextMeshProUGUI text)
        {
            var button = VrcButton(parent, name, x, y, w, h, label, size, out text);
            OnClick(button, target, eventName);
            return button;
        }

        // A console control: a vrcui Button with UmpireConsoleButtonBehaviour (action, index).
        private static Button ConsoleButton(Transform parent, string name, float x, float y, float w, float h, string label, float size,
            int action, int index, out TextMeshProUGUI text, List<Button> group)
        {
            var button = VrcButton(parent, name, x, y, w, h, label, size, out text);
            var relay = AddUdon(button.gameObject, "UmpireConsoleButtonBehaviour", MatchFolder);
            Set(relay, "console", _console);
            Set(relay, "action", action);
            Set(relay, "index", index);
            OnClick(button, relay, "_Press");
            if (group != null) group.Add(button);
            return button;
        }

        // A colour fill inside a button (a vrcui Panel under the label), for the states the
        // Behaviours draw as colours (cells, bases, lamps, rows).
        private static Image Indicator(Button button, string name)
        {
            var body = button.transform.Find("Body");
            Transform parent = body != null ? body : button.transform;
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(VrcUi + "Atoms/Panels/Panel.prefab");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.name = name;
            SetLayerRecursively(go, parent.gameObject.layer);
            // Inside the frame's line, with the frame's inner corner, so the fill follows its shape.
            var frame = parent.GetComponent<Image>();
            float frameRadius = frame != null && frame.sprite != null && frame.sprite.border.x > 0f ? CornerRadius(frame) : 6f;
            float line = frameRadius * FrameLineShare;
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(line, line);
            rect.offsetMax = new Vector2(-line, -line);
            rect.SetSiblingIndex(0);
            var image = go.GetComponent<Image>();
            image.raycastTarget = false;
            SetCornerRadius(image, Mathf.Max(0.5f, frameRadius - line));
            return image;
        }

        // VRC Icons (black.kit.launchpadicons): Join for a teleport.
        private const string JoinIcon = "Packages/black.kit.launchpadicons/Runtime/Join.svg";

        // An icon in place of a button's label: in the label's colour, square, centred in the body.
        private static Image ButtonIcon(Button button, string iconPath)
        {
            var sprite = AssetDatabase.LoadAllAssetsAtPath(iconPath).OfType<Sprite>().FirstOrDefault();
            if (sprite == null) throw new System.InvalidOperationException("No icon sprite at " + iconPath);
            var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
            var body = button.transform.Find("Body");
            Transform parent = body != null ? body : button.transform;
            var go = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            var box = ((RectTransform)parent).rect.size;
            if (box.x <= 0f || box.y <= 0f) box = ((RectTransform)button.transform).rect.size;
            float side = 0.7f * Mathf.Min(box.x, box.y);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(side, side);
            rect.anchoredPosition = Vector2.zero;
            var image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
            image.color = label != null ? label.color : TextColor;
            if (label != null) label.gameObject.SetActive(false);
            return image;
        }

        // A small ± button: the label keeps thin side margins so the sign stays readable.
        private static void PlusMinus(Transform parent, string name, float x, float y, float w, float h, string sign, int action, int index)
        {
            ConsoleButton(parent, name, x, y, w, h, sign, FontNormal, action, index, out var text, DeadButtons);
            text.margin = new Vector4(1f, 0f, 1f, 0f);
        }

        private static TMP_InputField InputBox(Transform parent, string name, float x, float y, float w, float h, int team)
        {
            var rect = Part("Atoms/Input/TmpInputText", parent, name, x, y, w, h);
            var input = rect.GetComponent<TMP_InputField>();
            input.characterLimit = 16;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.navigation = new Navigation { mode = Navigation.Mode.None };
            if (input.textComponent != null)
            {
                input.textComponent.fontSize = FontNormal / PartScale;
                input.textComponent.color = AccentText;
                input.textComponent.enableAutoSizing = true;
                input.textComponent.fontSizeMax = FontNormal / PartScale;
                input.textComponent.fontSizeMin = 4f;
                input.textComponent.alignment = TextAlignmentOptions.MidlineLeft;
            }
            if (input.placeholder is TextMeshProUGUI placeholder)
            {
                placeholder.text = team == 0 ? "AWAY" : "HOME";
                placeholder.fontSize = FontNormal / PartScale;
            }
            var relay = AddUdon(rect.gameObject, "UmpireConsoleButtonBehaviour", MatchFolder);
            Set(relay, "console", _console);
            Set(relay, "action", UmpireConsoleBehaviour.ActTeamName);
            Set(relay, "index", team);
            Set(relay, "input", input);
            UnityEventTools.AddStringPersistentListener(input.onEndEdit, relay.SendCustomEvent, "_Submit");
            return input;
        }

        // A category item with its icon (MenuIcons/Category<Name>.svg) in vrcui's IconContainer.
        private static Toggle CategoryItem(Transform parent, string name, float x, float y, float w, float h, string label,
            string iconPath, ToggleGroup group, UdonBehaviour navigation, bool on)
        {
            var rect = Part("Atoms/Nav/CategoryItem", parent, name, x, y, w, h);
            var toggle = rect.GetComponent<Toggle>();
            var text = rect.GetComponentInChildren<TextMeshProUGUI>(true);
            text.text = label;
            text.fontSize = FontLarge / PartScale;
            text.enableAutoSizing = false;
            var container = rect.Find("Container/IconContainer");
            var icon = container != null ? container.Find("Icon") : null;
            var image = icon != null ? icon.GetComponent<Image>() : null;
            if (image != null)
            {
                container.gameObject.SetActive(true);
                image.sprite = LoadIcon(iconPath);
                image.preserveAspect = true;
                image.raycastTarget = false;
            }
            else
            {
                if (container != null) container.gameObject.SetActive(false);
                // Without the icon the label would start on the item's edge.
                text.margin = new Vector4(28f / PartScale, 0f, 0f, 0f);
            }
            return SetUpToggle(toggle, group, navigation, "_OnCategoryToggle", on);
        }

        private static Sprite LoadIcon(string iconPath)
        {
            var sprite = AssetDatabase.LoadAllAssetsAtPath(iconPath).OfType<Sprite>().FirstOrDefault();
            if (sprite == null) throw new InvalidOperationException("No icon sprite at " + iconPath);
            return sprite;
        }

        private static Toggle TextTab(RectTransform parent, string name, float x, float y, float w, float h, string label,
            ToggleGroup group, UdonBehaviour target, string eventName, bool on)
        {
            var rect = Part("Atoms/Nav/TextTabItem", parent, name, x, y, w, h);
            var toggle = rect.GetComponent<Toggle>();
            var text = rect.GetComponentInChildren<TextMeshProUGUI>(true);
            text.text = label;
            text.fontSize = FontNormal / PartScale;
            text.enableAutoSizing = false;
            var notify = rect.Find("Notify");
            if (notify != null) notify.gameObject.SetActive(false);
            return SetUpToggle(toggle, group, target, eventName, on);
        }

        private static Toggle SetUpToggle(Toggle toggle, ToggleGroup group, UdonBehaviour target, string eventName, bool on)
        {
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            toggle.group = group;
            toggle.SetIsOnWithoutNotify(on);
            if (toggle.graphic != null) toggle.graphic.canvasRenderer.SetAlpha(on ? 1f : 0f);
            UnityEventTools.AddStringPersistentListener(toggle.onValueChanged, target.SendCustomEvent, eventName);
            return toggle;
        }

        // The vrcui Button ships with one empty persistent onClick entry: it is reused, so the
        // button calls exactly one Udon event.
        internal static void OnClick(Button button, UdonBehaviour target, string eventName)
        {
            var click = button.onClick;
            if (click.GetPersistentEventCount() > 0 && click.GetPersistentTarget(0) == null)
                UnityEventTools.RegisterStringPersistentListener(click, 0, target.SendCustomEvent, eventName);
            else
                UnityEventTools.AddStringPersistentListener(click, target.SendCustomEvent, eventName);
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform) SetLayerRecursively(child.gameObject, layer);
        }

        // The font of vrcui's own labels, so the whole menu reads the same.
        private static TMP_FontAsset ReadVrcUiFont()
        {
            var button = AssetDatabase.LoadAssetAtPath<GameObject>(VrcUi + "Atoms/Buttons/Button.prefab");
            var label = button != null ? button.GetComponentInChildren<TextMeshProUGUI>(true) : null;
            return label != null && label.font != null ? label.font : VVBCFonts.Default;
        }

        // Arrow glyphs only where the font has them.
        private static void ChooseArrows()
        {
            bool Has(char c) => _font != null && _font.HasCharacter(c, true);
            _up = Has('▲') ? "▲" : "Up";
            _down = Has('▼') ? "▼" : "Dn";
            _prev = Has('◀') ? "◀" : "<";
            _next = Has('▶') ? "▶" : ">";
        }
    }
}
