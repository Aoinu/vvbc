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
using Nav = VVBC.Menu.UnifiedMenuNavigationBehaviour;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Builds the content of the VVBC Main Menu (docs/development/menu.md, "Unified menu"): the header,
    // the category column (Home, Match, Prepare, Practice, Umpire, Settings), the sub tabs and the pages,
    // plus the Behaviours that draw them, on an always-active Logic object, and the field-mode overlays.
    // This file holds the frame, the roster page and the scene's connections; the pages are in
    // UnifiedMenuBuilder.<Category>.cs, their elements in UnifiedMenuBuilder.Parts.cs, and every text
    // is a key of MenuTexts.tsv.
    //
    // Layout in design units of the 2060 x 1143 canvas (1.55 m x 0.86 m). Every vrcui part is
    // placed at PartScale: its own proportions, paddings and borders are kept and only scaled.
    internal static partial class UnifiedMenuBuilder
    {
        private const string VrcUi = "Packages/black.kit.vrcui/Runtime/Prefabs/";
        private const string MenuFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Menu/";
        private const string RuntimeFolder = "Packages/org.vvbc.core/Runtime/";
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

        internal const float FontSmall = 18f, FontLarge = 32f;
        internal static readonly Color TextColor = new Color(0.93f, 0.95f, 0.96f, 1f);
        internal static readonly Color AccentText = new Color(1f, 0.83f, 0.43f, 1f);

        private static TMP_FontAsset _font;
        private const string ArrowUp = "▲", ArrowDown = "▼";

        // Umpire page state while building.
        private static UdonBehaviour _console;
        private static UdonBehaviour _teamColors;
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
            UmpireConsoleBuilder.EnsureProgram(nameof(TeamColorPanelBehaviour), MatchFolder);
            UmpireConsoleBuilder.EnsureProgram("TeamProfilePanelBehaviour", MatchFolder);
            UmpireConsoleBuilder.EnsureProgram("HomePageBehaviour", RuntimeFolder);
            UmpireConsoleBuilder.EnsureProgram("ProfilePageBehaviour", RuntimeFolder);
            PlayerPictureBuilder.CreatePrograms();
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
            UmpireConsoleBuilder.EnsureProgram("PerkPlayersPageBehaviour", PerkFolder);
            UmpireConsoleBuilder.EnsureProgram("PerkRulesPageBehaviour", PerkFolder);
            foreach (var name in BallPrograms) UmpireConsoleBuilder.EnsureProgram(name, BallFolder);
            MenuTextTable.CreatePrograms();
            BattingResultPanelBuilder.CreatePrograms();
            PlayerFpsBuilder.CreatePrograms();
            PlayRecordBuilder.CreatePrograms();
        }

        private static readonly string[] BallPrograms =
        {
            "PracticeStartBehaviour", "PitchSettingsBehaviour", "AutomaticKnockPanelBehaviour",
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

        // Builds everything into `screen`; the Behaviours go on children of `logicParent` (outside the
        // hidden visual). Returns the navigation. MenuBuilder resolves the text keys afterwards.
        internal static UdonBehaviour Build(RectTransform screen, Transform logicParent, UdonBehaviour mainMenu)
        {
            UseVrcUiFont();
            ClearTeamColors();

            var logic = new GameObject("Logic");
            logic.transform.SetParent(logicParent, false);
            UdonBehaviour Logic(string name, string className, string folder)
            {
                var go = new GameObject(name);
                go.transform.SetParent(logic.transform, false);
                return AddUdon(go, className, folder);
            }
            var navigation = Logic("Navigation", "UnifiedMenuNavigationBehaviour", MenuFolder);
            // Found by name (MenuLanguageBehaviour.SettingsName) by every set of texts in the world.
            var language = Logic(VVBC.Menu.MenuLanguageBehaviour.SettingsName, "MenuLanguageBehaviour", MenuFolder);
            var home = Logic("Home", "HomePageBehaviour", RuntimeFolder);
            _console = Logic("UmpireConsole", "UmpireConsoleBehaviour", MatchFolder);
            _teamColors = Logic("TeamColorPanel", nameof(TeamColorPanelBehaviour), MatchFolder);
            Set(_console, "teamColors", _teamColors);
            var teamProfile = Logic("TeamProfilePanel", "TeamProfilePanelBehaviour", MatchFolder);
            var roster = Logic("RosterPanel", "RosterPanelBehaviour", RosterFolder);
            var pitch = Logic("ManualPitchPanel", "ManualPitchPanelBehaviour", BallFolder);
            var glove = Logic("GloveLocker", "GloveLockerBehaviour", FieldingFolder);
            // Prepare / Glove (glove-variants.md); the display settings are found by name by every glove and AI body.
            var gloveStyle = Logic("GloveStyle", "GloveStylePageBehaviour", FieldingFolder);
            var gloveDisplay = Logic(GloveDisplaySettingsName, "GloveDisplaySettingsBehaviour", FieldingFolder);
            var batting = Logic("BattingInfo", "BattingInfoPageBehaviour", MenuFolder);
            // Read by every batting result panel (set by Connect).
            var panelSettings = Logic(VVBC.Menu.BattingPanelSettingsBehaviour.SettingsName, BattingResultPanelBuilder.SettingsProgram, MenuFolder);
            var fieldMode = Logic("FieldModeMenu", "FieldModeMenuBehaviour", MatchFolder);
            // The Practice pages: where a practice runs, what starts it, and the machine's and the knock's controls.
            var practice = Logic("PracticeStart", "PracticeStartBehaviour", BallFolder);
            var machine = Logic("PitchSettings", "PitchSettingsBehaviour", BallFolder);
            var knock = Logic("KnockPanel", "AutomaticKnockPanelBehaviour", BallFolder);
            var pitcherSettings = Logic("PitcherSettings", "ManualPitchPlayerSettingsBehaviour", BallFolder);
            // Found by name (BallBehaviour.VisibilitySettingsName) by every ball and the roster glove equipment.
            var visibility = Logic("VVBCBallVisibility", "BallVisibilitySettingsBehaviour", BallFolder);
            // Found by name (UmpireCallEffectBehaviour.FieldingSettingsName) by the umpire's call effect.
            var fielding = Logic("VVBCFieldingSettings", "FieldingPlayerSettingsBehaviour", BallFolder);
            // Found by name (CrowdBehaviour.SettingsName) by the crowd.
            var sound = Logic(SoundSettingsName, "CrowdSoundSettingsBehaviour", MatchFolder);
            // Switches the scene's stadium objects (set by Connect).
            var stadium = Logic("StadiumSettings", "StadiumSettingsBehaviour", WorldFolder);
            var perks = Logic("Perks", "PerkPageBehaviour", PerkFolder);
            var perkPlayers = Logic("PerkPlayers", "PerkPlayersPageBehaviour", PerkFolder);
            var perkRules = Logic("PerkRules", "PerkRulesPageBehaviour", PerkFolder);
            var repertoire = Logic("PitchRepertoire", "PitchRepertoirePageBehaviour", PerkFolder);
            var fps = Logic("Fps", "FpsPageBehaviour", PlayerFpsBuilder.ProfilingFolder);
            var profile = Logic("Profile", "ProfilePageBehaviour", RuntimeFolder);
            // Found by name by every player's picture address, by the lower screen and the broadcast (player-profile.md).
            var pictures = Logic(PlayerPicturesBehaviour.ObjectName, nameof(PlayerPicturesBehaviour), RuntimeFolder);
            var queue = Logic(ImageQueueBehaviour.ObjectName, nameof(ImageQueueBehaviour), RuntimeFolder);
            Set(pictures, "queue", queue);
            Set(profile, "pictures", pictures);
            var record = Logic("Record", "RecordPageBehaviour", PlayRecordBuilder.RuntimeFolder);

            // Category column (left) and content host (right), on the menu's one background.
            var categories = Area(screen, "CategoryNavigation", 0f, HeaderH, CategoryW, H - HeaderH);
            var categoryGroup = Group(categories);
            var host = Area(screen, "ContentHost", ContentX, HeaderH, ContentW, H - HeaderH);
            var tabs = Area(host, "TabNavigation", 0f, 0f, ContentW, TabH);
            var pageHost = Area(host, "PageHost", 0f, TabH, ContentW, PageH);

            var pageToggles = new Toggle[Nav.TabCount];
            var pages = new GameObject[Nav.PageCount];
            var views = new UdonBehaviour[Nav.PageCount];
            // By UnifiedMenuNavigationBehaviour's category ids, shown in that order.
            string[] categoryNames = { "Home", "Match", "Prepare", "Practice", "Umpire", "Settings" };
            string[] icons = { MenuIconFolder + "CategoryHome.svg", MenuIconFolder + "CategoryMatch.svg", MenuIconFolder + "CatchRadius.svg",
                MenuIconFolder + "CategoryPractice.svg", Icons + "Shield.svg", MenuIconFolder + "CategoryConfig.svg" };
            (int page, string key)[][] tabPages =
            {
                new (int, string)[0],
                new[] { (Nav.PageRoster, "roster"), (Nav.PagePerkPlayers, "perkPlayers") },
                new[] { (Nav.PageGlove, "glove"), (Nav.PagePitchTypes, "pitchTypes"), (Nav.PagePerks, "perks"), (Nav.PageBat, "bat"), (Nav.PageThrowing, "throwing"),
                    (Nav.PageProfile, "profile") },
                new[] { (Nav.PageBatting, "batting"), (Nav.PagePitching, "pitching"), (Nav.PageKnock, "fielding"), (Nav.PageBattingInfo, "battingResult") },
                new[] { (Nav.PageUmpire, "umpire"), (Nav.PageMatchSettings, "matchSettings"), (Nav.PagePerkRules, "perkRules") },
                new[] { (Nav.PageBall, "ball"), (Nav.PageSound, "sound"), (Nav.PageStadium, "stadium"), (Nav.PageDisplay, "display"), (Nav.PageFps, "fps"),
                    (Nav.PageLicences, "licences") },
            };
            var categoryToggles = new Toggle[categoryNames.Length];
            var tabBars = new GameObject[categoryNames.Length];
            for (int c = 0; c < categoryNames.Length; c++)
            {
                string name = categoryNames[c];
                categoryToggles[c] = CategoryItem(categories, "Category" + name, 12f, 16f + c * 104f, CategoryW - 24f, 92f,
                    "@category." + name.ToLowerInvariant(), icons[c], categoryGroup, navigation, c == Nav.CategoryHome);
                var bar = Area(tabs, name + "Tabs", 0f, 0f, ContentW, TabH);
                tabBars[c] = bar.gameObject;
                bar.gameObject.SetActive(c == Nav.CategoryHome);
                if (tabPages[c].Length == 0) continue;
                var group = Group(bar);
                for (int i = 0; i < tabPages[c].Length; i++)
                {
                    var (page, key) = tabPages[c][i];
                    pageToggles[page] = TextTab(bar, "Tab" + char.ToUpperInvariant(key[0]) + key.Substring(1), i * 248f, 0f, 236f, TabH, "@page." + key,
                        group, navigation, "_OnPageToggle", i == 0);
                }
            }

            void Add(int page, GameObject root, UdonBehaviour view)
            {
                pages[page] = root;
                views[page] = view;
                root.SetActive(page == Nav.PageHome);
            }
            var placeTexts = new List<TextMeshProUGUI>();
            var start = new PracticeParts();
            var cardSprites = CardSprites();
            Add(Nav.PageHome, BuildHomePage(pageHost, home, navigation, placeTexts), home);
            Add(Nav.PageRoster, BuildRosterPage(pageHost, roster, mainMenu), roster);
            Add(Nav.PagePerkPlayers, BuildPerkPlayersPage(pageHost, perkPlayers, cardSprites), perkPlayers);
            Add(Nav.PageGlove, BuildGlovePage(pageHost, glove, gloveStyle), gloveStyle);
            Add(Nav.PagePitchTypes, BuildPitchTypesPage(pageHost, repertoire, navigation), repertoire);
            Add(Nav.PagePerks, BuildPerksPage(pageHost, perks, cardSprites), perks);
            Add(Nav.PageBat, BuildBatPage(pageHost), null);
            Add(Nav.PageThrowing, BuildThrowingPage(pageHost, pitch, pitcherSettings, fielding), pitch);
            Add(Nav.PageProfile, BuildProfilePage(pageHost, profile), profile);
            Add(Nav.PageBatting, BuildBattingPage(pageHost, machine, practice, start), machine);
            Add(Nav.PagePitching, BuildPitchingPage(pageHost, pitch, practice, navigation, start), practice);
            Add(Nav.PageKnock, BuildKnockPage(pageHost, knock, practice, navigation, start), knock);
            Add(Nav.PageKnockDetails, BuildKnockDetailsPage(pageHost, knock, navigation), knock);
            Add(Nav.PageBattingInfo, BuildBattingInfoPage(pageHost, batting), batting);
            Add(Nav.PageUmpire, BuildUmpirePage(pageHost), _console);
            Add(Nav.PageMatchSettings, BuildMatchSettingsPage(pageHost, fieldMode, record, teamProfile), fieldMode);
            Add(Nav.PagePerkRules, BuildPerkRulesPage(pageHost, perkRules), perkRules);
            Add(Nav.PageBall, BuildBallVisibilityPage(pageHost, visibility), visibility);
            Add(Nav.PageSound, BuildSoundPage(pageHost, sound), sound);
            Add(Nav.PageStadium, BuildStadiumPage(pageHost, stadium), stadium);
            Add(Nav.PageDisplay, BuildDisplayPage(pageHost, gloveDisplay, pictures, panelSettings, fielding), gloveDisplay);
            Add(Nav.PageFps, BuildFpsPage(pageHost, fps, navigation), fps);
            Add(Nav.PageRecord, BuildRecordPage(pageHost, navigation), null);
            Add(Nav.PageLicences, BuildLicencesPage(pageHost), null);
            FinishTeamColors();
            start.Assign(practice);
            Set(practice, "placeTexts", placeTexts.ToArray());
            Set(practice, "pitchSettings", machine);
            Set(practice, "knockPanel", knock);
            Set(practice, "gloveLocker", glove);
            Set(home, "gloveStyle", gloveStyle);

            // Field-mode overlays: the Umpire page in practice mode, the knock in match mode (each the
            // last child of its page, so it covers and blocks it).
            (int page, int mode, string message, string change)[] covered =
            {
                (Nav.PageUmpire, MatchRules.FieldPractice, "@overlay.notInPractice", "@overlay.toMatch"),
                (Nav.PageKnock, MatchRules.FieldMatch, "@overlay.notInMatch", "@overlay.toPractice"),
            };
            int overlays = covered.Length;
            var overlayRoots = new GameObject[overlays];
            var overlayModes = new int[overlays];
            var switches = new Button[overlays];
            var claims = new Button[overlays];
            var claimImages = new Image[overlays];
            var claimTexts = new TextMeshProUGUI[overlays];
            var reasons = new TextMeshProUGUI[overlays];
            for (int i = 0; i < overlays; i++)
            {
                overlayRoots[i] = Overlay(PageContent(pages[covered[i].page]), fieldMode, covered[i].message, covered[i].change,
                    out switches[i], out claims[i], out claimImages[i], out claimTexts[i], out reasons[i]);
                overlayModes[i] = covered[i].mode;
            }
            Set(fieldMode, "overlays", overlayRoots);
            Set(fieldMode, "overlayModes", overlayModes);
            Set(fieldMode, "overlaySwitchButtons", switches);
            Set(fieldMode, "overlayClaimButtons", claims);
            Set(fieldMode, "overlayClaimImages", claimImages);
            Set(fieldMode, "overlayClaimTexts", claimTexts);
            Set(fieldMode, "overlayReasonTexts", reasons);
            Set(fieldMode, "console", _console);

            Set(navigation, "pages", pages);
            Set(navigation, "pageViews", views);
            // The pages' other views.
            (int page, UdonBehaviour view)[] others =
            {
                (Nav.PageHome, practice), (Nav.PageGlove, glove), (Nav.PageThrowing, fielding), (Nav.PageBatting, practice), (Nav.PagePitching, pitch),
                (Nav.PageKnock, practice), (Nav.PageMatchSettings, teamProfile), (Nav.PageMatchSettings, record),
                (Nav.PageDisplay, panelSettings), (Nav.PageDisplay, fielding), (Nav.PageDisplay, pictures),
            };
            Set(navigation, "extraViews", others.Select(o => o.view).ToArray());
            Set(navigation, "extraViewPages", others.Select(o => o.page).ToArray());
            Set(navigation, "pageToggles", pageToggles);
            Set(navigation, "categoryToggles", categoryToggles);
            Set(navigation, "categoryTabBars", tabBars);
            Set(navigation, "clickObserver", pitch);
            Set(navigation, "modeRoute", fieldMode);
            // Last, over the page of Home, which starts right under it.
            BuildHeader(screen, mainMenu, glove, fieldMode, language);
            return navigation;
        }

        // The page objects the builders return are the pages' Content areas.
        private static RectTransform PageContent(GameObject page) { return (RectTransform)page.transform; }

        // ---- Scrolling ----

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
                scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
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
            // Shown on the open places while the roster is locked (PLAY).
            internal readonly Image[] RoleLocks, OrderLocks;

            internal RosterParts(int teams)
            {
                int roles = teams * RosterRules.RoleCount, rows = teams * RosterRules.OrderCount;
                Roles = new Button[roles];
                Teleports = new Button[roles];
                RoleImages = new Image[roles];
                RoleTexts = new TextMeshProUGUI[roles];
                RoleLocks = new Image[roles];
                OrderLocks = new Image[rows];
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
                Set(roster, "roleLockIcons", RoleLocks);
                Set(roster, "orderLockIcons", OrderLocks);
                Set(roster, "orderButtons", Orders);
                Set(roster, "orderButtonImages", OrderImages);
                Set(roster, "orderNameTexts", OrderNames);
                Set(roster, "orderRoleTexts", OrderRoles);
                Set(roster, "orderUpButtons", Ups);
                Set(roster, "orderDownButtons", Downs);
            }
        }

        // The field picture, drawn for this layout: made again when it is missing or the space changed size.
        internal static Sprite RosterField()
        {
            var field = AssetDatabase.LoadAssetAtPath<Sprite>(RosterFieldImage.AssetPath);
            if (field != null && Mathf.RoundToInt(field.rect.width) == Mathf.RoundToInt(RosterImageW * 2f) &&
                Mathf.RoundToInt(field.rect.height) == Mathf.RoundToInt(RosterImageH * 2f)) return field;
            return RosterFieldImage.Generate(RosterImageW, RosterImageH);
        }

        // A lock in the middle of an open place's button: the panel shows it during PLAY.
        private static Image PlaceLock(Transform parent, string name, float x, float y, float w, float h)
        {
            const float side = 28f;
            var icon = IconImage(parent, name, x + (w - side) / 2f, y + (h - side) / 2f, side, LockIcon);
            icon.color = Color.clear;
            return icon;
        }

        // "No roster changes during PLAY", in a yellow frame. Hidden until the panel shows it.
        internal static GameObject RosterLockedBar(Transform parent, float x, float y, float w, float h)
        {
            var bar = Area(parent, "LockedBar", x, y, w, h);
            Box(bar, "Frame", 0f, 0f, w, h, AccentText, 14f);
            Box(bar, "Fill", 2f, 2f, w - 4f, h - 4f, Hex("#3A3226"), 12f);
            var line = InLine(bar, "Line", 16f, 0f, w - 32f, h, 14f, TextAnchor.MiddleCenter);
            var icon = IconImage(line, "Icon", 0f, 0f, 32f, LockIcon);
            icon.color = AccentText;
            Wide(icon, 32f);
            Label(line, "Text", 0f, 0f, 400f, h, "@RosterPanel.Locked", TextButton, AccentText);
            bar.gameObject.SetActive(false);
            return bar.gameObject;
        }

        // One team's field (RosterPanelW x RosterBodyH): each role's tag, TP and Entry stand at its place
        // on it. `team` is the team's place in the arrays (0 on a wall panel, which shows one team).
        // Entry is 170 x 52 with 1-unit label margins top and bottom: room for the taller lines
        // of VRChat's fallback fonts (Japanese names), which a shorter label drops altogether.
        internal static void BuildRosterField(Transform parent, string name, float panelX, float panelY, UdonBehaviour roster, int team, RosterParts parts)
        {
            const float tagW = 56f, tpW = 56f, topH = 40f, entryW = 170f, entryH = 52f, rowGap = 4f;
            const float groupW = entryW, groupH = topH + rowGap + entryH;
            var field = Area(parent, name, panelX, panelY, RosterPanelW, RosterBodyH);
            Part("Atoms/Panels/PanelWithBorder", field, "Background", 0f, 0f, RosterPanelW, RosterBodyH).GetComponent<Image>().raycastTarget = false;
            var image = Area(field, "FieldImage", RosterImagePad, RosterImageY, RosterImageW, RosterImageH).gameObject.AddComponent<Image>();
            image.sprite = RosterField();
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
                parts.Roles[slot] = MenuButton(field, "Entry" + role, x, y + topH + rowGap, entryW, entryH, "@=RosterPanel.Entry", TextButton, roster, "_Role" + slot, out parts.RoleTexts[slot]);
                parts.RoleImages[slot] = Indicator(parts.Roles[slot], "Fill");
                AutoSize(parts.RoleTexts[slot]);
                var margin = parts.RoleTexts[slot].margin;
                parts.RoleTexts[slot].margin = new Vector4(margin.x, 1f, margin.z, 1f);
                parts.RoleLocks[slot] = PlaceLock(field, "Lock" + role, x, y + topH + rowGap, entryW, entryH);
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
                parts.Orders[slot] = MenuButton(order, "Row" + row, nameX, y + 4f, nameW, orderRowH - 8f, "@=RosterPanel.Open", TextButton, roster, "_Order" + slot, out parts.OrderNames[slot]);
                parts.OrderImages[slot] = Indicator(parts.Orders[slot], "Fill");
                AutoSize(parts.OrderNames[slot]);
                parts.OrderLocks[slot] = PlaceLock(order, "Lock" + row, nameX, y + 4f, nameW, orderRowH - 8f);
                parts.OrderRoles[slot] = Label(order, "Role" + row, nameX + nameW + 8f, y, roleW, orderRowH, "", TextButton, TextColor);
                parts.Ups[slot] = MenuButton(order, "Up" + row, panelW - 16f - 2f * arrowW - 8f, y + 4f, arrowW, orderRowH - 8f, ArrowUp, FontSmall, roster, "_Up" + slot, out _);
                parts.Downs[slot] = MenuButton(order, "Down" + row, panelW - 16f - arrowW, y + 4f, arrowW, orderRowH - 8f, ArrowDown, FontSmall, roster, "_Down" + slot, out _);
            }
            return order;
        }

        // A team's heading in its panel's top-left corner: a team-coloured chip and the text.
        internal static TextMeshProUGUI RosterHeading(Transform parent, string name, float panelX, float panelY, string text, out Image chip)
        {
            chip = Part("Atoms/Panels/Panel", parent, name + "Chip", panelX + 16f, panelY + 14f, 12f, 28f).GetComponent<Image>();
            chip.raycastTarget = false;
            // Twice the text's height: a line of VRChat's Japanese and Korean fonts is about 1.45 times its
            // size, and a line higher than its label is cut to "…".
            var heading = Label(parent, name + "Heading", panelX + 36f, panelY, 420f, 56f, text, TextButton, TextColor);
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
            // The chips wear the teams' chosen colours (TeamColorPanelBehaviour draws them).
            RosterChips = headerImages;
            parts.Assign(roster);
            Set(roster, "statusText", status);
            Set(roster, "lockedBar", RosterLockedBar(page, 536f, 0f, InnerW - 536f, TabH));
            Set(roster, "closeAfterTeleport", mainMenu);
            RosterColours(roster);
            return page.gameObject;
        }

        // ---- Scene ----

        // Connects the open scene's Main Menu to the scene's match, roster, mounds, lanes, knock and
        // batting feedback, then retires the world UIs the menu replaces: the mound panels (removed,
        // or hidden inside another prefab instance) and the main field's batting pitcher panel and
        // SHOW / HIDE switch (the menu's Batting page). Nothing those UIs held as state is lost: they
        // held none.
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

            // Unity saves the sizes a layout works out, and the texts' derived values, into the scene as
            // overrides; on a rebuilt prefab they land on other parts. The menu has none of its own.
            var kept = PrefabUtility.GetPropertyModifications(menuRoot).Where(m => m.target != null && !(m.target is TMP_Text) &&
                (!(m.target is RectTransform) || m.target == asset.transform)).ToArray();
            PrefabUtility.SetPropertyModifications(menuRoot, kept);

            // The scene keeps each Behaviour's whole variable table as one override, so a table
            // written by an earlier Connect would hide what a rebuilt prefab added or moved. Start
            // every connected Behaviour again from the prefab; the roster's per-team points are
            // scene references, so they are carried over.
            var console = InMenu("UmpireConsoleBehaviour");
            var roster = InMenu("RosterPanelBehaviour");
            var pitch = InMenu("ManualPitchPanelBehaviour");
            var fieldMode = InMenu("FieldModeMenuBehaviour");
            var practice = InMenu("PracticeStartBehaviour");
            var home = InMenu("HomePageBehaviour");
            var teamProfile = InMenu("TeamProfilePanelBehaviour");
            var pictures = InMenu(nameof(PlayerPicturesBehaviour));
            var knockPanel = InMenu("AutomaticKnockPanelBehaviour");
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
            foreach (var udon in new[] { console, roster, pitch, fieldMode, practice, home, knockPanel, pitcherSettings, pitchPage, visibility, stadium, summon, teamColors, teamProfile, pictures })
                if (udon != null && PrefabUtility.IsPartOfPrefabInstance(udon))
                    PrefabUtility.RevertObjectOverride(udon, InteractionMode.UserAction);

            Link(console, "match", "MatchControllerBehaviour");
            Link(console, "authority", "ProductionMatchOperatorAuthorityBehaviour");
            Link(console, "roster", "RosterManagerBehaviour");
            Link(console, "teamNames", "MatchTeamMetadataBehaviour");
            Link(teamColors, "teamNames", "MatchTeamMetadataBehaviour");
            DugoutRosterPanelBuilder.LinkTeamColors(teamColors);
            Link(teamProfile, "teamNames", "MatchTeamMetadataBehaviour");
            Link(teamProfile, "match", "MatchControllerBehaviour");
            Link(pictures, "match", "MatchControllerBehaviour");
            Link(pictures, "roster", "RosterManagerBehaviour");
            PlayerPictureBuilder.PlaceIn(scene);
            Link(home, "match", "MatchControllerBehaviour");
            Link(home, "roster", "RosterManagerBehaviour");
            Link(home, "authority", "ProductionMatchOperatorAuthorityBehaviour");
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
            Link(practice, "knockSet", "AutomaticKnockSetBehaviour");
            Link(knockPanel, "knock", "AutomaticKnockBehaviour");
            Link(knockPanel, "presets", "KnockPresetTableBehaviour");

            // Every mound: one page, one set of the player's settings.
            var mounds = Outside("ManualPitchBehaviour");
            if (pitch != null) SetInScene(pitch, "mounds", mounds.ToArray());
            if (pitcherSettings != null) SetInScene(pitcherSettings, "mounds", mounds.ToArray());
            foreach (var mound in mounds) if (pitcherSettings != null) SetInScene(mound, "playerSettings", pitcherSettings);
            // The right stick selects the pitch type in pitcher mode (every mound) and in catcher mode.
            var stickUsers = new List<UdonBehaviour>(mounds);
            stickUsers.AddRange(Outside("CatcherLeadBehaviour"));
            if (summon != null) SetInScene(summon, "stickUsers", stickUsers.ToArray());
            // Local practice lanes (docs/development/local-practice-lane.md): the bullpens of the Practice pages.
            if (practice != null) SetInScene(practice, "localLanes",
                Outside("LocalLaneBehaviour").Where(lane => !UdonFields.Read(lane, "createOnRequest", false)).ToArray());
            var batting = InMenu("BattingInfoPageBehaviour");
            var panelSettings = InMenu(BattingResultPanelBuilder.SettingsProgram);
            // A local lane instantiates its mound at Start and lists it in these itself; it also gives
            // its batting feedback the info page and the panel settings.
            foreach (var localLane in Outside("LocalLaneBehaviour"))
            {
                bool onRequest = UdonFields.Read(localLane, "createOnRequest", false);
                // The scene's own parts (a ballpark with its own plates hides the parts') outlive the revert.
                var laneParts = UdonFields.Read<GameObject>(localLane, "partsPrefab");
                if (PrefabUtility.IsPartOfPrefabInstance(localLane))
                    PrefabUtility.RevertObjectOverride(localLane, InteractionMode.UserAction);
                if (laneParts != null) SetInScene(localLane, "partsPrefab", laneParts);
                if (onRequest) SetInScene(localLane, "createOnRequest", true);
                if (pitch != null) SetInScene(localLane, "pitchPanel", pitch);
                if (pitcherSettings != null) SetInScene(localLane, "pitcherSettings", pitcherSettings);
                if (summon != null) SetInScene(localLane, "menuSummon", summon);
                if (batting != null) SetInScene(localLane, "battingInfoPage", batting);
                if (panelSettings != null) SetInScene(localLane, "battingPanelSettings", panelSettings);
            }

            TutorialBuilder.Connect(scene);

            // The main field's lane (the knock's): the menu's Batting page is its page.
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
                if (practice != null && mainLane.publicVariables.TryGetVariableValue("mound", out UdonBehaviour mainMound)) SetInScene(practice, "mound", mainMound);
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
            else Debug.LogWarning("[VVBC] menu: no main field lane (AutomaticKnockSet.lane) for the Batting page");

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

        internal static void AutoSize(TextMeshProUGUI text)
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

        private static TMP_InputField TextField(Transform parent, string name, float x, float y, float w, float h, string placeholderText, int limit)
        {
            var rect = Part("Atoms/Input/TmpInputText", parent, name, x, y, w, h);
            var input = rect.GetComponent<TMP_InputField>();
            input.characterLimit = limit;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.navigation = new Navigation { mode = Navigation.Mode.None };
            if (input.textComponent != null)
            {
                input.textComponent.fontSize = TextButton / PartScale;
                input.textComponent.color = TextColor;
                input.textComponent.enableAutoSizing = true;
                input.textComponent.fontSizeMax = TextButton / PartScale;
                input.textComponent.fontSizeMin = 4f;
                input.textComponent.alignment = TextAlignmentOptions.MidlineLeft;
            }
            if (input.placeholder is TextMeshProUGUI placeholder)
            {
                placeholder.text = placeholderText;
                placeholder.fontSize = TextButton / PartScale;
            }
            return input;
        }

        // A category: its icon and name, framed while it is the chosen one.
        private static Toggle CategoryItem(Transform parent, string name, float x, float y, float w, float h, string label,
            string iconPath, ToggleGroup group, UdonBehaviour navigation, bool on)
        {
            const float icon = 34f, pad = 24f;
            var rect = Area(parent, name, x, y, w, h);
            var toggle = rect.gameObject.AddComponent<Toggle>();
            Box(rect, "Fill", 0f, 0f, w, h, CardColor, 20f);
            toggle.graphic = Chosen(rect, w, h, 20f);
            IconImage(rect, "Icon", pad, (h - icon) / 2f, icon, iconPath);
            Text(rect, "Label", pad + icon + 20f, 0f, w - 2f * pad - icon - 12f, h, label, TextRow, TextColor);
            Veil(toggle, w, h, 20f, Ground);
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
            text.fontSize = TextButton / PartScale;
            // A longer name in another language shrinks before it is cut.
            text.enableAutoSizing = true;
            text.fontSizeMax = TextButton / PartScale;
            text.fontSizeMin = TextMin / PartScale;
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
    }
}
