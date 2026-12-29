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
    // category column (Match, Practice, Player, Perks, Pitch, Config, Debug), the sub tabs and the pages
    // (Umpire, Roster; Practice Settings, Batting Pitcher, Knock; Fielding (Pitcher, Throwing, Glove,
    // Feedback), Batting; the five perk categories; Pitch Repertoire; Ball, Stadium; FPS), all made of
    // black.kit.vrcui parts (nested prefab instances, never copied), plus the Behaviours that draw
    // them, on an always-active Logic object, and the field-mode overlays.
    //
    // Layout in design units of the 2060 x 1143 canvas (1.55 m x 0.86 m). Every vrcui part is
    // placed at PartScale: its own proportions, paddings and borders are kept and only scaled.
    internal static partial class UnifiedMenuBuilder
    {
        private const string VrcUi = "Packages/black.kit.vrcui/Runtime/Prefabs/";
        private const string MenuFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Menu/";
        private const string MatchFolder = "Packages/org.vvbc.core/Runtime/Match/";
        internal const string RosterFolder = "Packages/org.vvbc.core/Runtime/Match/Roster/";
        private const string BallFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Ball/";
        private const string FieldingFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Ball/Fielding/";
        private const string PerkFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Ball/Perk/";
        private const string WorldFolder = "Packages/org.vvbc.core/Runtime/World/";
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
        internal static readonly Color AccentText = new Color(1f, 0.83f, 0.43f, 1f);

        private static TMP_FontAsset _font;
        private static string _up = "▲", _down = "▼", _prev = "◀", _next = "▶";

        // Umpire page state while building.
        private static UdonBehaviour _console;
        private static UdonBehaviour _teamColors;
        private static readonly List<Button> DeadButtons = new List<Button>();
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
            UmpireConsoleBuilder.EnsureProgram("GloveStylePageBehaviour", FieldingFolder);
            UmpireConsoleBuilder.EnsureProgram("GloveDisplaySettingsBehaviour", FieldingFolder);
            UmpireConsoleBuilder.EnsureProgram("FieldModeMenuBehaviour", MatchFolder);
            UmpireConsoleBuilder.EnsureProgram("CrowdSoundSettingsBehaviour", MatchFolder);
            UmpireConsoleBuilder.EnsureProgram("StadiumSettingsBehaviour", WorldFolder);
            UmpireConsoleBuilder.EnsureProgram("PerkPageBehaviour", PerkFolder);
            UmpireConsoleBuilder.EnsureProgram("PitchRepertoirePageBehaviour", PerkFolder);
            UmpireConsoleBuilder.EnsureProgram("PerkBuildPageBehaviour", PerkFolder);
            UmpireConsoleBuilder.EnsureProgram("PerkPlayersPageBehaviour", PerkFolder);
            UmpireConsoleBuilder.EnsureProgram("PerkRulesPageBehaviour", PerkFolder);
            foreach (var name in BallPrograms) UmpireConsoleBuilder.EnsureProgram(name, BallFolder);
            BattingResultPanelBuilder.CreatePrograms();
            PlayerFpsBuilder.CreatePrograms();
            PlayRecordBuilder.CreatePrograms();
        }

        private static readonly string[] BallPrograms =
        {
            "PracticeEquipmentToggleBehaviour", "AutomaticKnockPanelBehaviour", "MenuLocationRouteBehaviour",
            "ManualPitchPlayerSettingsBehaviour", "BallVisibilitySettingsBehaviour", "FieldingPlayerSettingsBehaviour",
        };

        internal static UdonBehaviour AddUdon(GameObject go, string className, string folder)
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

        internal static void Set(UdonBehaviour udon, string symbol, object value) => UmpireConsoleBuilder.Set(udon, symbol, value);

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
            _teamColors = Logic("TeamColorPanel", nameof(TeamColorPanelBehaviour), MatchFolder);
            Set(_console, "teamColors", _teamColors);
            var roster = Logic("RosterPanel", "RosterPanelBehaviour", RosterFolder);
            var pitch = Logic("ManualPitchPanel", "ManualPitchPanelBehaviour", BallFolder);
            var glove = Logic("GloveLocker", "GloveLockerBehaviour", FieldingFolder);
            // Player / Glove (glove-variants.md); the display settings are found by name by every glove and AI body.
            var gloveStyle = Logic("GloveStyle", "GloveStylePageBehaviour", FieldingFolder);
            var gloveDisplay = Logic(GloveDisplaySettingsName, "GloveDisplaySettingsBehaviour", FieldingFolder);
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
            // Found by name (CrowdBehaviour.SettingsName) by the crowd.
            var sound = Logic(SoundSettingsName, "CrowdSoundSettingsBehaviour", MatchFolder);
            // Config / Stadium: switches the scene's stadium objects (set by Connect).
            var stadium = Logic("StadiumSettings", "StadiumSettingsBehaviour", WorldFolder);
            // The Perks category's three tabs (perk-build.md 6.0) and Match / Perk Rules.
            var perks = Logic("Perks", "PerkPageBehaviour", PerkFolder);
            var perkBuild = Logic("PerkBuild", "PerkBuildPageBehaviour", PerkFolder);
            var perkPlayers = Logic("PerkPlayers", "PerkPlayersPageBehaviour", PerkFolder);
            var perkRules = Logic("PerkRules", "PerkRulesPageBehaviour", PerkFolder);
            var repertoire = Logic("PitchRepertoire", "PitchRepertoirePageBehaviour", PerkFolder);

            // Debug / FPS (docs/development/fps-page.md).
            var fps = Logic("Fps", "FpsPageBehaviour", PlayerFpsBuilder.ProfilingFolder);
            // Debug / Record (docs/development/play-record.md).
            var record = Logic("Record", "RecordPageBehaviour", PlayRecordBuilder.RuntimeFolder);

            // Category column (left) and content host (right).
            var categories = Area(screen, "CategoryNavigation", 0f, HeaderH, CategoryW, H - HeaderH);
            Part("Atoms/Panels/Panel", categories, "Background", 0f, 0f, CategoryW, H - HeaderH).GetComponent<Image>().raycastTarget = false;
            var categoryGroup = categories.gameObject.AddComponent<ToggleGroup>();
            categoryGroup.allowSwitchOff = false;
            var host = Area(screen, "ContentHost", ContentX, HeaderH, ContentW, H - HeaderH);
            var tabs = Area(host, "TabNavigation", 0f, 0f, ContentW, TabH);
            var pageHost = Area(host, "PageHost", 0f, TabH, ContentW, PageH);
            Part("Atoms/Panels/PanelWithBorder", pageHost, "Background", 0f, 0f, ContentW, PageH).GetComponent<Image>().raycastTarget = false;

            const int pageCount = VVBC.Menu.UnifiedMenuNavigationBehaviour.PageCount;
            var categoryToggles = new Toggle[VVBC.Menu.UnifiedMenuNavigationBehaviour.CategoryCount];
            var tabBars = new GameObject[VVBC.Menu.UnifiedMenuNavigationBehaviour.CategoryCount];
            var pageToggles = new Toggle[pageCount];
            var pages = new GameObject[pageCount];
            var views = new UdonBehaviour[pageCount];
            // Shown in this order; the ids are UnifiedMenuNavigationBehaviour's (Match 0, Player 1, Practice 2, Config 3, Perks 4, Pitch 5, Debug 6).
            int[] categoryIds = { 0, 2, 1, 4, 5, 3, VVBC.Menu.UnifiedMenuNavigationBehaviour.CategoryDebug };
            string[] categoryNames = { "Match", "Practice", "Player", "Perks", "Pitch", "Config", "Debug" };
            string[][] pageNames = { new[] { "Umpire", "Roster", "Perk Rules" }, new[] { "Settings", "Batting Pitcher", "Knock" }, new[] { "Fielding", "Batting", "Glove" },
                new[] { "Build", "Perks", "Players" }, new[] { "Repertoire" }, new[] { "Ball", "Glove", "Sound", "Stadium" }, new[] { "FPS", "Record" } };
            int[][] pageIds = { new[] { 0, 1, VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerkRules }, new[] { 4, 5, 6 }, new[] { 2, 3, VVBC.Menu.UnifiedMenuNavigationBehaviour.PageGloveStyle },
                new[] { VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerkBuild, VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerks, VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerkPlayers },
                new[] { VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePitchRepertoire },
                new[] { 7, VVBC.Menu.UnifiedMenuNavigationBehaviour.PageGloveDisplay, VVBC.Menu.UnifiedMenuNavigationBehaviour.PageSound, VVBC.Menu.UnifiedMenuNavigationBehaviour.PageStadium },
                new[] { VVBC.Menu.UnifiedMenuNavigationBehaviour.PageFps, VVBC.Menu.UnifiedMenuNavigationBehaviour.PageRecord } };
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
                    pageToggles[page] = PageTab(bar, i, pageNames[slot][i], group, navigation);
                }
                bar.gameObject.SetActive(c == 0);
            }

            pages[0] = BuildUmpirePage(pageHost);
            pages[1] = BuildRosterPage(pageHost, roster, mainMenu);
            pages[2] = BuildFieldingPage(pageHost, pitch, pitcherSettings, glove, fielding);
            pages[3] = BuildBattingPage(pageHost, batting, panelSettings);
            pages[4] = BuildPracticeSettingsPage(pageHost, fieldMode);
            pages[5] = BuildBattingPitcherPage(pageHost, equipment);
            pages[6] = BuildKnockPage(pageHost, knockPanel, equipment);
            pages[7] = BuildBallVisibilityPage(pageHost, visibility);
            var cardSprites = CardSprites();
            pages[VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerks] = BuildPerkPage(pageHost, perks);
            views[VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerks] = perks;
            pages[VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerkBuild] = BuildPerkBuildPage(pageHost, perkBuild, navigation, perks, cardSprites);
            views[VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerkBuild] = perkBuild;
            pages[VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerkPlayers] = BuildPerkPlayersPage(pageHost, perkPlayers, cardSprites);
            views[VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerkPlayers] = perkPlayers;
            pages[VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerkRules] = BuildPerkRulesPage(pageHost, perkRules);
            views[VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerkRules] = perkRules;
            pages[VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePitchRepertoire] = BuildPitchRepertoirePage(pageHost, repertoire);
            views[VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePitchRepertoire] = repertoire;
            pages[VVBC.Menu.UnifiedMenuNavigationBehaviour.PageGloveStyle] = BuildGloveStylePage(pageHost, gloveStyle);
            views[VVBC.Menu.UnifiedMenuNavigationBehaviour.PageGloveStyle] = gloveStyle;
            pages[VVBC.Menu.UnifiedMenuNavigationBehaviour.PageGloveDisplay] = BuildGloveDisplayPage(pageHost, gloveDisplay);
            views[VVBC.Menu.UnifiedMenuNavigationBehaviour.PageGloveDisplay] = gloveDisplay;
            pages[VVBC.Menu.UnifiedMenuNavigationBehaviour.PageSound] = BuildSoundPage(pageHost, sound);
            views[VVBC.Menu.UnifiedMenuNavigationBehaviour.PageSound] = sound;
            pages[VVBC.Menu.UnifiedMenuNavigationBehaviour.PageStadium] = BuildStadiumPage(pageHost, stadium);
            views[VVBC.Menu.UnifiedMenuNavigationBehaviour.PageStadium] = stadium;
            pages[VVBC.Menu.UnifiedMenuNavigationBehaviour.PageFps] = BuildFpsPage(pageHost, fps);
            views[VVBC.Menu.UnifiedMenuNavigationBehaviour.PageFps] = fps;
            pages[VVBC.Menu.UnifiedMenuNavigationBehaviour.PageRecord] = BuildRecordPage(pageHost, record);
            views[VVBC.Menu.UnifiedMenuNavigationBehaviour.PageRecord] = record;
            for (int p = 1; p < pageCount; p++) if (pages[p] != null) pages[p].SetActive(false);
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

        // The i-th sub tab of a category's tab bar.
        private static Toggle PageTab(RectTransform bar, int i, string name, ToggleGroup group, UdonBehaviour navigation)
        {
            return TextTab(bar, "Tab" + name.Replace(" ", ""), i * 248f, 0f, 236f, TabH, name, group, navigation, "_OnPageToggle", i == 0);
        }

        // The page objects the builders return are the pages' Content areas.
        private static RectTransform PageContent(GameObject page) { return (RectTransform)page.transform; }

        // ---- Config pages ----

        private const string ScrollbarPart = "Atoms/Sliders/VScrollbar";
        private const float ScrollbarW = 36f, ScrollbarGap = 8f;

        // A vertical scroll view (ScrollRect, a masked viewport that takes drags, a vrcui
        // scrollbar on the right). Returns the content: top-left design coordinates, `contentH`
        // high, growing down when its height changes.
        private static RectTransform ScrollArea(RectTransform parent, string name, float x, float y, float w, float h, float contentH, out ScrollRect scroll)
        {
            var view = Area(parent, name, x, y, w, h);
            float viewportW = w - ScrollbarGap - ScrollbarW;
            var viewport = Area(view, "Viewport", 0f, 0f, viewportW, h);
            var hit = viewport.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            hit.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Area(viewport, "Content", 0f, 0f, viewportW, contentH);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = new Vector2(viewportW / 2f, 0f);
            scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true;
            scroll.scrollSensitivity = 40f;
            var bar = Part(ScrollbarPart, view, "Scrollbar", w - ScrollbarW, 0f, ScrollbarW, h);
            var scrollbar = bar.GetComponent<Scrollbar>();
            if (scrollbar != null)
            {
                scrollbar.navigation = new Navigation { mode = Navigation.Mode.None };
                scrollbar.direction = Scrollbar.Direction.BottomToTop;
                scroll.verticalScrollbar = scrollbar;
                scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            }
            return content;
        }

        // The icon of every card (PerkCards.AllCards order).
        private static Sprite[] CardSprites()
        {
            int[] table = new int[PerkCards.PageCardMax * PerkCards.SlotCount];
            int cards = PerkCards.AllCards(table, null);
            var sprites = new Sprite[cards];
            for (int card = 0; card < cards; card++)
            {
                int first = table[card * PerkCards.SlotCount + PerkCards.SlotI];
                if (first == 0) first = table[card * PerkCards.SlotCount + PerkCards.SlotDebuff];
                sprites[card] = LoadIcon(MenuIconFolder + PerkPageBehaviour.IconName(first) + ".svg");
            }
            return sprites;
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

        // ---- Roster page: POSITIONS / BATTING ORDER tabs, Away (bats first) on the left and Home on the right ----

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

        // Roster page layout (design units): two team panels side by side, each with the field
        // (POSITIONS) or the nine rows (BATTING ORDER).
        private const float RosterTop = TabH + 16f;
        internal const float RosterFooterH = 56f;
        internal const float RosterBodyH = InnerH - RosterTop - RosterFooterH - 12f;
        internal const float RosterColGap = 32f, RosterPanelW = (InnerW - RosterColGap) / 2f;
        private const float RosterImagePad = 8f;
        // The field fits the panel's width (the foul poles span about 1.19 fence radii), so its
        // height is set by the width, with a few units to spare; it stands at the panel's bottom and
        // the team heading sits in the corner above the fan.
        internal const float RosterImageW = RosterPanelW - 2f * RosterImagePad, RosterImageH = 736f;
        private const float RosterImageY = RosterBodyH - RosterImagePad - RosterImageH;

        // The buttons and labels of the teams built, by team then role or row (RosterPanelBehaviour).
        internal sealed class RosterParts
        {
            internal readonly Button[] Roles, Teleports, Orders, Ups, Downs;
            internal readonly Image[] RoleImages, OrderImages;
            internal readonly TextMeshProUGUI[] RoleTexts, OrderNames, OrderRoles;

            internal RosterParts(int teams)
            {
                int roles = teams * RosterRules.RoleCount, rows = teams * RosterRules.OrderCount;
                Roles = new Button[roles];
                Teleports = new Button[roles];
                RoleImages = new Image[roles];
                RoleTexts = new TextMeshProUGUI[roles];
                Orders = new Button[rows];
                Ups = new Button[rows];
                Downs = new Button[rows];
                OrderImages = new Image[rows];
                OrderNames = new TextMeshProUGUI[rows];
                OrderRoles = new TextMeshProUGUI[rows];
            }

            internal void Assign(UdonBehaviour roster)
            {
                Set(roster, "roleButtons", Roles);
                Set(roster, "roleButtonImages", RoleImages);
                Set(roster, "roleNameTexts", RoleTexts);
                Set(roster, "orderButtons", Orders);
                Set(roster, "orderButtonImages", OrderImages);
                Set(roster, "orderNameTexts", OrderNames);
                Set(roster, "orderRoleTexts", OrderRoles);
                Set(roster, "orderUpButtons", Ups);
                Set(roster, "orderDownButtons", Downs);
            }
        }

        // One team's field (RosterPanelW x RosterBodyH): each role's tag, TP and Entry stand at its place
        // on it. `team` is the team's place in the arrays (0 on a wall panel, which shows one team).
        // Entry is 170 x 52 with 1-unit label margins top and bottom: room for the taller lines
        // of VRChat's fallback fonts (Japanese names), which a shorter label drops altogether.
        internal static void BuildRosterField(Transform parent, string name, float panelX, float panelY, UdonBehaviour roster, int team, RosterParts parts)
        {
            var fieldSprite = AssetDatabase.LoadAssetAtPath<Sprite>(RosterFieldImage.AssetPath);
            // Drawn for this layout: made again when it is missing or the space changed size.
            if (fieldSprite == null || Mathf.RoundToInt(fieldSprite.rect.width) != Mathf.RoundToInt(RosterImageW * 2f) ||
                Mathf.RoundToInt(fieldSprite.rect.height) != Mathf.RoundToInt(RosterImageH * 2f))
                fieldSprite = RosterFieldImage.Generate(RosterImageW, RosterImageH);
            const float tagW = 56f, tpW = 56f, topH = 40f, entryW = 170f, entryH = 52f, rowGap = 4f;
            const float groupW = entryW, groupH = topH + rowGap + entryH;
            var field = Area(parent, name, panelX, panelY, RosterPanelW, RosterBodyH);
            Part("Atoms/Panels/PanelWithBorder", field, "Background", 0f, 0f, RosterPanelW, RosterBodyH).GetComponent<Image>().raycastTarget = false;
            var image = Area(field, "FieldImage", RosterImagePad, RosterImageY, RosterImageW, RosterImageH).gameObject.AddComponent<Image>();
            image.sprite = fieldSprite;
            image.raycastTarget = false;
            for (int role = 0; role < RosterRules.RoleCount; role++)
            {
                int slot = team * RosterRules.RoleCount + role;
                var at = RosterFieldImage.ToImage(RoleSpots[role].x, RoleSpots[role].y, RosterImageW, RosterImageH);
                float x = RosterImagePad + at.x - groupW / 2f;
                float y = RosterImageY + at.y - groupH / 2f;
                float topX = x + (groupW - tagW - 6f - tpW) / 2f;
                var tag = Part("Atoms/Panels/Panel", field, "RoleTag" + role, topX, y, tagW, topH);
                tag.GetComponent<Image>().raycastTarget = false;
                var tagText = Label(tag, "Label", 0f, 0f, tagW / PartScale, topH / PartScale, RoleNames[role], TextButton / PartScale, AccentText);
                Stretch((RectTransform)tagText.transform);
                parts.Teleports[slot] = MenuButton(field, "Teleport" + role, topX + tagW + 6f, y, tpW, topH, "", FontSmall, roster, "_Tp" + slot, out _);
                ButtonIcon(parts.Teleports[slot], JoinIcon);
                parts.Roles[slot] = MenuButton(field, "Entry" + role, x, y + topH + rowGap, entryW, entryH, "@RosterPanel.Entry", TextButton, roster, "_Role" + slot, out parts.RoleTexts[slot]);
                parts.RoleImages[slot] = Indicator(parts.Roles[slot], "Fill");
                AutoSize(parts.RoleTexts[slot]);
                var margin = parts.RoleTexts[slot].margin;
                parts.RoleTexts[slot].margin = new Vector4(margin.x, 1f, margin.z, 1f);
            }
        }

        // One team's nine batting rows under a 56-unit heading space.
        internal static RectTransform BuildRosterOrder(Transform parent, string name, float panelX, float panelY, float panelW, float bodyH, UdonBehaviour roster, int team, RosterParts parts)
        {
            float orderRowH = (bodyH - 56f - 8f) / RosterRules.OrderCount;
            const float numberW = 48f, roleW = 72f, arrowW = 48f;
            float nameX = 16f + numberW + 8f;
            float nameW = panelW - nameX - 8f - roleW - 8f - 2f * arrowW - 8f - 16f;
            var order = Area(parent, name, panelX, panelY, panelW, bodyH);
            Part("Atoms/Panels/PanelWithBorder", order, "Background", 0f, 0f, panelW, bodyH).GetComponent<Image>().raycastTarget = false;
            for (int row = 0; row < RosterRules.OrderCount; row++)
            {
                int slot = team * RosterRules.OrderCount + row;
                float y = 56f + row * orderRowH;
                Label(order, "Number" + row, 16f, y, numberW, orderRowH, (row + 1).ToString(), FontLarge, AccentText);
                parts.Orders[slot] = MenuButton(order, "Row" + row, nameX, y + 4f, nameW, orderRowH - 8f, "@RosterPanel.Open", TextButton, roster, "_Order" + slot, out parts.OrderNames[slot]);
                parts.OrderImages[slot] = Indicator(parts.Orders[slot], "Fill");
                AutoSize(parts.OrderNames[slot]);
                parts.OrderRoles[slot] = Label(order, "Role" + row, nameX + nameW + 8f, y, roleW, orderRowH, "", TextButton, TextColor);
                parts.Ups[slot] = MenuButton(order, "Up" + row, panelW - 16f - 2f * arrowW - 8f, y + 4f, arrowW, orderRowH - 8f, _up, FontSmall, roster, "_Up" + slot, out _);
                parts.Downs[slot] = MenuButton(order, "Down" + row, panelW - 16f - arrowW, y + 4f, arrowW, orderRowH - 8f, _down, FontSmall, roster, "_Down" + slot, out _);
            }
            return order;
        }

        // A team's heading in its panel's top-left corner: a team-coloured chip and the text.
        internal static TextMeshProUGUI RosterHeading(Transform parent, string name, float panelX, float panelY, string text, out Image chip)
        {
            chip = Part("Atoms/Panels/Panel", parent, name + "Chip", panelX + 16f, panelY + 14f, 12f, 28f).GetComponent<Image>();
            chip.raycastTarget = false;
            var heading = Label(parent, name + "Heading", panelX + 36f, panelY + 8f, 420f, 40f, text, TextButton, TextColor);
            heading.alignment = TextAlignmentOptions.MidlineLeft;
            return heading;
        }

        internal static TextMeshProUGUI RosterStatus(Transform parent, float x, float y, float w)
        {
            var status = Label(parent, "Status", x, y, w, RosterFooterH, "", TextButton, TextColor);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            AutoSize(status);
            return status;
        }

        // The font and the arrow glyphs the elements are built with.
        internal static void UseVrcUiFont()
        {
            _font = ReadVrcUiFont();
            ChooseArrows();
        }

        internal static void RosterColours(UdonBehaviour roster)
        {
            // Dark theme colours for the panel's state fills (text stays light).
            Set(roster, "emptyColor", new Color(0.16f, 0.25f, 0.27f, 1f));
            Set(roster, "mineColor", new Color(0.62f, 0.47f, 0.10f, 1f));
            Set(roster, "otherColor", new Color(0.20f, 0.24f, 0.28f, 1f));
            Set(roster, "operableColor", new Color(0.55f, 0.28f, 0.20f, 1f));
            Set(roster, "pendingColor", new Color(0.16f, 0.36f, 0.55f, 1f));
            Set(roster, "syncingColor", new Color(0.25f, 0.25f, 0.25f, 1f));
            Set(roster, "rowColor", new Color(0.16f, 0.25f, 0.27f, 1f));
            Set(roster, "rowAltColor", new Color(0.13f, 0.21f, 0.23f, 1f));
        }

        private static GameObject BuildRosterPage(RectTransform host, UdonBehaviour roster, UdonBehaviour mainMenu)
        {
            var page = Page(host, "RosterPage");
            var group = Area(page, "Tabs", 0f, 0f, 520f, TabH).gameObject.AddComponent<ToggleGroup>();
            group.allowSwitchOff = false;
            var tabToggles = new Toggle[2];
            tabToggles[0] = TextTab((RectTransform)group.transform, "Positions", 0f, 0f, 248f, TabH, "@roster.positions", group, roster, "_OnTabToggle", true);
            tabToggles[1] = TextTab((RectTransform)group.transform, "Order", 260f, 0f, 248f, TabH, "@roster.order", group, roster, "_OnTabToggle", false);
            var tabRoots = new GameObject[2];
            var positionsTab = Area(page, "PositionsTab", 0f, RosterTop, InnerW, RosterBodyH);
            var orderTab = Area(page, "OrderTab", 0f, RosterTop, InnerW, RosterBodyH);
            tabRoots[0] = positionsTab.gameObject;
            tabRoots[1] = orderTab.gameObject;

            const float bodyH = RosterBodyH, panelW = RosterPanelW;
            var parts = new RosterParts(2);
            string[] teamNames = { "Away", "Home" };
            for (int team = 0; team < 2; team++)
            {
                float panelX = team * (panelW + RosterColGap);
                BuildRosterField(positionsTab, teamNames[team] + "Field", panelX, 0f, roster, team, parts);
                BuildRosterOrder(orderTab, teamNames[team] + "Order", panelX, 0f, panelW, bodyH, roster, team, parts);
            }
            orderTab.gameObject.SetActive(false);

            // Team headings over both tabs, in each panel's top-left corner: a team-coloured chip
            // and "AWAY  ·  BATS FIRST" (the panel draws the texts and colours).
            var headerTexts = new TextMeshProUGUI[2];
            var headerImages = new Image[2];
            for (int team = 0; team < 2; team++)
            {
                float panelX = team * (panelW + RosterColGap);
                headerTexts[team] = RosterHeading(page, teamNames[team], panelX, RosterTop, "", out headerImages[team]);
            }

            var status = RosterStatus(page, 0f, InnerH - RosterFooterH, InnerW);

            Set(roster, "tabToggles", tabToggles);
            Set(roster, "tabRoots", tabRoots);
            Set(roster, "teamHeaderTexts", headerTexts);
            Set(roster, "teamHeaderImages", headerImages);
            parts.Assign(roster);
            Set(roster, "statusText", status);
            Set(roster, "closeAfterTeleport", mainMenu);
            RosterColours(roster);
            return page.gameObject;
        }

        // ---- Fielding page: Glove, Pitcher and Throwing sections on one screen, and the glove's adjust panel over them ----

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
            var stadium = InMenu("StadiumSettingsBehaviour");
            var summon = InMenu("MainMenuSummonBehaviour");
            var teamColors = InMenu(nameof(TeamColorPanelBehaviour));
            Transform[] keptPoints = null, keptSpawns = null;
            if (roster != null)
            {
                roster.publicVariables.TryGetVariableValue("teamTeleportPoints", out keptPoints);
                roster.publicVariables.TryGetVariableValue("teamRespawnPoints", out keptSpawns);
            }
            foreach (var udon in new[] { console, roster, pitch, fieldMode, equipment, knockPanel, locationRoute, pitcherSettings, pitchPage, visibility, stadium, summon, teamColors })
                if (udon != null && PrefabUtility.IsPartOfPrefabInstance(udon))
                    PrefabUtility.RevertObjectOverride(udon, InteractionMode.UserAction);

            Link(console, "match", "MatchControllerBehaviour");
            Link(console, "authority", "ProductionMatchOperatorAuthorityBehaviour");
            Link(console, "roster", "RosterManagerBehaviour");
            Link(console, "teamNames", "MatchTeamMetadataBehaviour");
            Link(teamColors, "teamNames", "MatchTeamMetadataBehaviour");
            Link(console, "eventLog", "PlayEventLogSyncBehaviour");
            Link(console, "presentation", "MatchPresentationBehaviour");
            Link(console, "engine", "UmpireEngineBehaviour");

            Link(roster, "manager", "RosterManagerBehaviour");
            // Optional (docs/development/dugout-voice.md): only a scene with dugout voice zones has it.
            if (First("DugoutVoiceBehaviour") != null) Link(roster, "teleportListener", "DugoutVoiceBehaviour");
            if (roster != null)
            {
                if (HasAny(keptPoints)) SetInScene(roster, "teamTeleportPoints", keptPoints);
                if (HasAny(keptSpawns)) SetInScene(roster, "teamRespawnPoints", keptSpawns);
            }

            Link(fieldMode, "match", "MatchControllerBehaviour");
            Link(fieldMode, "authority", "ProductionMatchOperatorAuthorityBehaviour");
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
            // Local practice lanes (docs/development/local-practice-lane.md): their batter boxes route the menu too.
            if (locationRoute != null) SetInScene(locationRoute, "localLanes", Outside("LocalLaneBehaviour").ToArray());
            var batting = InMenu("BattingInfoPageBehaviour");
            var panelSettings = InMenu(BattingResultPanelBuilder.SettingsProgram);
            // A local lane instantiates its mound at Start and lists it in these itself; it also gives
            // its batting feedback the info page and the panel settings.
            foreach (var localLane in Outside("LocalLaneBehaviour"))
            {
                if (PrefabUtility.IsPartOfPrefabInstance(localLane))
                    PrefabUtility.RevertObjectOverride(localLane, InteractionMode.UserAction);
                if (pitch != null) SetInScene(localLane, "pitchPanel", pitch);
                if (pitcherSettings != null) SetInScene(localLane, "pitcherSettings", pitcherSettings);
                if (locationRoute != null) SetInScene(localLane, "locationRoute", locationRoute);
                if (summon != null) SetInScene(localLane, "menuSummon", summon);
                if (batting != null) SetInScene(localLane, "battingInfoPage", batting);
                if (panelSettings != null) SetInScene(localLane, "battingPanelSettings", panelSettings);
            }

            // The main field's lane (the knock's): the menu's Batting Pitcher tab is its page.
            var knockSet = First("AutomaticKnockSetBehaviour");
            ConnectBallVisibility(visibility, First("AutomaticKnockBehaviour"));
            ConnectStadium(stadium, scene.GetRootGameObjects().FirstOrDefault(r => r.name == "BallparkStadium"));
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

            if (batting != null)
                foreach (var feedback in Outside("BattingFeedbackBehaviour")) SetInScene(feedback, "infoPage", batting);
            // Each feedback's batting result panel (its BattingFeedback prefab child) and the player's panel settings.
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

        // The ballpark's models and each model's crowds (BallparkStadium.prefab), in the order of
        // StadiumSettingsBehaviour's ids.
        private static void ConnectStadium(UdonBehaviour settings, GameObject stadium)
        {
            if (settings == null) return;
            if (stadium == null) { Debug.LogWarning("[VVBC] menu: no BallparkStadium in the scene for the Stadium page"); return; }
            string[] modelNames = { "High", "Low" }, crowdNames = { "Crowd_Moving", "Crowd_Still", "Crowd_None" };
            GameObject Find(string path)
            {
                var found = stadium.transform.Find(path);
                if (found == null) Debug.LogWarning("[VVBC] menu: no " + path + " in " + stadium.name + " for the Stadium page");
                return found != null ? found.gameObject : null;
            }
            SetInScene(settings, "models", modelNames.Select(Find).ToArray());
            SetInScene(settings, "crowds", modelNames.SelectMany(m => crowdNames.Select(c => Find(m + "/" + c))).ToArray());
        }

        internal static void SetInScene(UdonBehaviour udon, string symbol, object value)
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
        private const string LockIcon = "Packages/black.kit.launchpadicons/Runtime/Lock.svg";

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


        private static TMP_InputField InputBox(Transform parent, string name, float x, float y, float w, float h, int team)
        {
            var rect = Part("Atoms/Input/TmpInputText", parent, name, x, y, w, h);
            var input = rect.GetComponent<TMP_InputField>();
            input.characterLimit = 16;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.navigation = new Navigation { mode = Navigation.Mode.None };
            if (input.textComponent != null)
            {
                input.textComponent.fontSize = TextButton / PartScale;
                input.textComponent.color = AccentText;
                input.textComponent.enableAutoSizing = true;
                input.textComponent.fontSizeMax = TextButton / PartScale;
                input.textComponent.fontSizeMin = 4f;
                input.textComponent.alignment = TextAlignmentOptions.MidlineLeft;
            }
            if (input.placeholder is TextMeshProUGUI placeholder)
            {
                placeholder.text = team == 0 ? "AWAY" : "HOME";
                placeholder.fontSize = TextButton / PartScale;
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
