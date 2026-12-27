using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Menu
{
    // Category and page selection of the VVBC Main Menu's content (docs/development/menu.md,
    // "Unified menu"). Local only: nothing is synced and switching pages sends nothing.
    //
    // Categories are the left column, pages the tabs above the content. Each page belongs to one
    // category; each category remembers its last page, so coming back to a category shows the
    // page it was left on. Closing and reopening the menu keeps the selection (the state lives
    // here, not in the hidden objects).
    //
    // Only the selected page's object is active. A page's view (the Behaviour that draws it) is
    // told when its page becomes visible (_OnPageShown: draw the current state once) and when it
    // stops being visible (_OnPageHidden: stop drawing). The views stay where the features need
    // them: hiding a page never stops a feature, only its drawing. A page made of sections (the
    // Fielding page) has a view per section: the first in pageViews, the others in extraViews.
    //
    // A summon (_OnMenuSummoned, from MainMenuBehaviour) opens the page for where the player is
    // and the field mode (MenuMath.SummonRoute): the routes are asked by name, since their
    // folders are not visible from here. Every other way the menu appears keeps the page.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class UnifiedMenuNavigationBehaviour : TsukimiBehaviour
    {
#if VVBC_PROFILING
        // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
        // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
        // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
        // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
        // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
        // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
        private string[] _vvbcNames = { "UnifiedMenuNavigationBehaviour", "none" };
        private double[] _vvbcStats = new double[14];
        private int _vvbcDepth;
        private double _vvbcWeight;
        // Counts an outermost call; returns the start time when it is timed (sampled events: one call in 16), else -1.
        private double VvbcBegin(bool sampled)
        {
            _vvbcDepth++;
            if (_vvbcDepth > 1) return -1.0;
            _vvbcStats[8] += 1.0;
            _vvbcWeight = 1.0;
            if (sampled)
            {
                double count = _vvbcStats[13] + 1.0;
                _vvbcStats[13] = count;
                if (((int)count & 15) != 1) return -1.0;
                _vvbcWeight = 16.0;
            }
            return Time.realtimeSinceStartupAsDouble;
        }
        private void VvbcEnd(double start)
        {
            _vvbcDepth--;
            if (start < 0.0) return;
            double now = Time.realtimeSinceStartupAsDouble;
            double elapsed = now - start;
            _vvbcStats[9] += 1.0;
            _vvbcStats[10] += elapsed;
            _vvbcStats[11] += elapsed * _vvbcWeight;
            if (elapsed > _vvbcStats[12]) _vvbcStats[12] = elapsed;
            if (_vvbcStats[1] == 0.0)
            {
                // First period: spread the flushes of Behaviours that start in the same frame.
                _vvbcStats[0] = start;
                _vvbcStats[1] = now + 10.0 + (now * 100000.0) % 10.0;
            }
            else if (now >= _vvbcStats[1])
            {
                // Log one frame later, outside every measured interval.
                _vvbcStats[1] = now + 10.0;
                SendCustomEventDelayedFrames(nameof(_VvbcFlush), 1);
            }
        }
        // Writes one CPU line for the component (and one NET line), then starts the next period.
        public void _VvbcFlush()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
                + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
            double calls = _vvbcStats[8];
            if (calls > 0.0)
            {
                Debug.Log("[VVBC-PROF] type=CPU" + head + " calls=" + (int)calls + " samples=" + (int)_vvbcStats[9]
                    + " total_ms=" + VvbcFixed(_vvbcStats[11] * 1000.0, 3)
                    + " avg_us=" + VvbcFixed(_vvbcStats[11] / calls * 1000000.0, 1)
                    + " max_us=" + VvbcFixed(_vvbcStats[12] * 1000000.0, 1));
                for (int k = 8; k < 13; k++) _vvbcStats[k] = 0.0;
            }
            _vvbcStats[0] = now;
            _vvbcStats[1] = now + 10.0;
        }
        // Culture-independent fixed-point text (a client locale may use a decimal comma).
        private static string VvbcFixed(double value, int digits)
        {
            long scale = digits >= 3 ? 1000L : digits == 2 ? 100L : 10L;
            bool negative = value < 0.0;
            long scaled = (long)((negative ? -value : value) * scale + 0.5);
            long whole = scaled / scale;
            string fraction = ((int)(scaled - whole * scale)).ToString();
            while (fraction.Length < digits) fraction = "0" + fraction;
            return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
        }
#endif
        // Category ids (shown Match, Practice, Player, Perks, Pitch, Config, Debug). Config takes the id that
        // was reserved as System.
        public const int CategoryMatch = 0;
        public const int CategoryPlayer = 1;
        public const int CategoryPractice = 2;
        public const int CategoryConfig = 3;
        public const int CategoryPerks = 4;
        // Pitch: the local player's pitch type repertoire (Pitch Repertoire perk).
        public const int CategoryPitch = 5;
        // Debug: how the instance runs (docs/development/fps-page.md).
        public const int CategoryDebug = 6;
        public const int CategoryCount = 7;

        // Page ids.
        public const int PageUmpire = 0;
        public const int PageRoster = 1;
        // Fielding: the Pitcher, Throwing, Glove and Feedback sections on one scrolling page.
        public const int PageFielding = 2;
        public const int PageBattingInfo = 3;
        public const int PagePracticeSettings = 4;
        public const int PageBattingPitcher = 5;
        public const int PageKnock = 6;
        public const int PageBallVisibility = 7;
        // Perks (docs/development/perk-build.md 6.0): the Build, Perks and Players tabs. The Perks
        // tab is one scrolling page of every perk category; the old per-category ids are
        // used by other categories.
        public const int PagePerks = 8;
        // Glove types and skins (docs/development/glove-variants.md): Player > Glove, Config > Glove.
        public const int PageGloveStyle = 9;
        public const int PageGloveDisplay = 10;
        // Config / Sound: the crowd volumes (CrowdSoundSettingsBehaviour).
        public const int PageSound = 11;
        // Debug / FPS (FpsPageBehaviour).
        public const int PageFps = 12;
        public const int PagePitchRepertoire = 13;
        // Match: the umpire's per-instance BAN and free grants.
        public const int PagePerkRules = 14;
        public const int PagePerkBuild = 15;
        public const int PagePerkPlayers = 16;
        // Config / Stadium: how this client draws the ballpark (StadiumSettingsBehaviour).
        public const int PageStadium = 17;
        // Debug / Record: play data for the umpire's log (RecordPageBehaviour).
        public const int PageRecord = 18;
        public const int PageCount = 19;

        [Header("Pages (by page id: Umpire, Roster, Fielding, Batting Info, Practice Settings, Batting Pitcher, Knock, Ball Visibility, Perks, Glove Style, Glove Display, Sound, FPS, Pitch Repertoire, Perk Rules, Perk Build, Perk Players, Stadium, Record)")]
        [Tooltip("The page objects; only the selected one is active.")]
        public GameObject[] pages = new GameObject[PageCount];
        [Tooltip("The Behaviour drawing each page (sent _OnPageShown / _OnPageHidden). Empty entries are allowed.")]
        public UdonBehaviour[] pageViews = new UdonBehaviour[PageCount];
        [Tooltip("More views of pages made of sections, each told the same as its page's view.")]
        public UdonBehaviour[] extraViews = new UdonBehaviour[0];
        [Tooltip("The page id of each extra view (same length as Extra Views).")]
        public int[] extraViewPages = new int[0];
        [Tooltip("The sub tab of each page (in its category's tab bar).")]
        public Toggle[] pageToggles = new Toggle[PageCount];

        [Header("Categories (by category id: Match, Player, Practice, Config, Perks, Pitch, Debug)")]
        [Tooltip("The category item of each category; empty for categories not shown.")]
        public Toggle[] categoryToggles = new Toggle[CategoryCount];
        [Tooltip("The tab bar of each category; only the selected category's is active.")]
        public GameObject[] categoryTabBars = new GameObject[CategoryCount];

        [Header("Summon routes (asked by name)")]
        [Tooltip("Sent _UpdateMenuRoute, then read menuRouteKind: pitching on a mound or standing in a batter box.")]
        public UdonBehaviour locationRoute;
        [Tooltip("Sent _UpdateMenuRoute, then read menuRouteKind: the field mode (and the umpire).")]
        public UdonBehaviour modeRoute;

        [Header("Clicks")]
        [Tooltip("Sent _OnMenuClick on every navigation press (the manual pitch page cancels the trigger press that made it).")]
        public UdonBehaviour clickObserver;

        private int _category = CategoryMatch;
        private int _page = PageUmpire;
        private readonly int[] _lastPage = new int[CategoryCount];
        private bool _menuShown = true;
        private int _shownView = -1;
        private bool _applying;
        private bool _initialized;
        private bool _viewsTold;

#if VVBC_PROFILING
        private void Start()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_Start();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_Start()
#else
        private void Start()
#endif
        {
            Initialize();
            Apply();
        }

        // The first page of each category is its page until another is chosen.
        private void Initialize()
        {
            if (_initialized) return;
            _initialized = true;
            for (int c = 0; c < CategoryCount; c++) _lastPage[c] = FirstPageOf(c);
            _category = CategoryMatch;
            _page = PageUmpire;
        }

        public int CurrentCategory() { return _category; }
        public int CurrentPage() { return _page; }
        public bool MenuShown() { return _menuShown; }
        public int ShownView() { return _shownView; }

        // ---- Page and category rules ----

        public static int CategoryOfPage(int page)
        {
            switch (page)
            {
                case PageUmpire: return CategoryMatch;
                case PageRoster: return CategoryMatch;
                case PageFielding: return CategoryPlayer;
                case PageBattingInfo: return CategoryPlayer;
                case PagePracticeSettings: return CategoryPractice;
                case PageBattingPitcher: return CategoryPractice;
                case PageKnock: return CategoryPractice;
                case PageBallVisibility: return CategoryConfig;
                case PageGloveStyle: return CategoryPlayer;
                case PageGloveDisplay: return CategoryConfig;
                case PageSound: return CategoryConfig;
                case PageFps: return CategoryDebug;
                case PagePerks: return CategoryPerks;
                case PagePitchRepertoire: return CategoryPitch;
                case PagePerkRules: return CategoryMatch;
                case PagePerkBuild: return CategoryPerks;
                case PagePerkPlayers: return CategoryPerks;
                case PageStadium: return CategoryConfig;
                case PageRecord: return CategoryDebug;
            }
            return -1;
        }

        // The page a summon route opens (-1: keep the page). Practice opens the Practice page the
        // category was left on (its Settings tab at first).
        public int PageForRoute(int route)
        {
            Initialize();
            switch (route)
            {
                case MenuMath.RoutePitcher: return PageFielding;
                case MenuMath.RouteBatter: return PageBattingInfo;
                case MenuMath.RoutePractice: return _lastPage[CategoryPractice];
                case MenuMath.RouteUmpire: return PageUmpire;
                case MenuMath.RouteRoster: return PageRoster;
            }
            return -1;
        }

        // The first page of a category (its first tab), or -1 when it has none (a reserved category).
        public static int FirstPageOf(int category)
        {
            // Perks: Build is the first tab although its id is not the lowest.
            if (category == CategoryPerks) return PagePerkBuild;
            for (int p = 0; p < PageCount; p++)
                if (CategoryOfPage(p) == category) return p;
            return -1;
        }

        // Selects a category and shows the page it was left on. A category without pages is
        // ignored. True when the selection is valid.
        public bool SelectCategory(int category)
        {
            Initialize();
            if (category < 0 || category >= CategoryCount || FirstPageOf(category) < 0) return false;
            _category = category;
            _page = _lastPage[category];
            Apply();
            return true;
        }

        // Selects a page (and its category), and remembers it for the category.
        public bool SelectPage(int page)
        {
            Initialize();
            int category = CategoryOfPage(page);
            if (category < 0) return false;
            _category = category;
            _page = page;
            _lastPage[category] = page;
            Apply();
            return true;
        }

        // ---- UI events ----

        // Category items and sub tabs are toggles in a ToggleGroup; every one of them sends its
        // change here, and the one that is on is read back.
#if VVBC_PROFILING
        public void _OnCategoryToggle()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_OnCategoryToggle();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_OnCategoryToggle()
#else
        public void _OnCategoryToggle()
#endif
        {
            if (_applying) return;
            NotifyClick();
            for (int c = 0; c < categoryToggles.Length && c < CategoryCount; c++)
            {
                Toggle toggle = categoryToggles[c];
                if (toggle != null && toggle.isOn && c != _category) { SelectCategory(c); return; }
            }
            // A toggle turned off without another turned on: keep the current one on.
            Apply();
        }

#if VVBC_PROFILING
        public void _OnPageToggle()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_OnPageToggle();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_OnPageToggle()
#else
        public void _OnPageToggle()
#endif
        {
            if (_applying) return;
            NotifyClick();
            for (int p = 0; p < pageToggles.Length && p < PageCount; p++)
            {
                Toggle toggle = pageToggles[p];
                if (toggle != null && toggle.isOn && p != _page && CategoryOfPage(p) == _category) { SelectPage(p); return; }
            }
            Apply();
        }

        // Buttons (any press works the same as the toggles).
        public void _SelectMatch() { NotifyClick(); SelectCategory(CategoryMatch); }
        public void _SelectPlayer() { NotifyClick(); SelectCategory(CategoryPlayer); }
        public void _SelectPractice() { NotifyClick(); SelectCategory(CategoryPractice); }
        public void _SelectConfig() { NotifyClick(); SelectCategory(CategoryConfig); }
        public void _SelectPerks() { NotifyClick(); SelectCategory(CategoryPerks); }
        public void _SelectPitch() { NotifyClick(); SelectCategory(CategoryPitch); }
        public void _SelectPracticeSettings() { NotifyClick(); SelectPage(PagePracticeSettings); }
        public void _SelectBattingPitcher() { NotifyClick(); SelectPage(PageBattingPitcher); }
        public void _SelectKnock() { NotifyClick(); SelectPage(PageKnock); }
        public void _SelectUmpire() { NotifyClick(); SelectPage(PageUmpire); }
        public void _SelectRoster() { NotifyClick(); SelectPage(PageRoster); }
        public void _SelectFielding() { NotifyClick(); SelectPage(PageFielding); }
        public void _SelectBattingInfo() { NotifyClick(); SelectPage(PageBattingInfo); }
        // The Perks tab (the Build tab's icons open it at a perk's section).
        public void _SelectPerksTab() { NotifyClick(); SelectPage(PagePerks); }

        private void NotifyClick()
        {
            if (clickObserver != null) clickObserver.SendCustomEvent("_OnMenuClick");
        }

        // ---- Summon (MainMenuBehaviour) ----

        // The summon gesture: the page for where the player is, else for the field mode. The
        // mode route is asked only when no location applies.
#if VVBC_PROFILING
        public void _OnMenuSummoned()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_OnMenuSummoned();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_OnMenuSummoned()
#else
        public void _OnMenuSummoned()
#endif
        {
            int location = QueryRoute(locationRoute);
            int mode = location == MenuMath.RoutePitcher || location == MenuMath.RouteBatter ? MenuMath.RouteNone : QueryRoute(modeRoute);
            int page = PageForRoute(MenuMath.SummonRoute(location, mode));
            if (page < 0) return;
            bool again = page == _shownView;
            SelectPage(page);
            // The page was shown already: it draws again for the new situation (its mound; the roster on POSITIONS).
            if (again) SendToView(page, "_OnPageShown");
        }

        private static int QueryRoute(UdonBehaviour route)
        {
            if (route == null) return MenuMath.RouteNone;
            route.SendCustomEvent("_UpdateMenuRoute");
            object kind = route.GetProgramVariable("menuRouteKind");
            return kind != null ? (int)kind : MenuMath.RouteNone;
        }

        // ---- Menu visibility (MainMenuBehaviour) ----

#if VVBC_PROFILING
        public void _OnMenuShown()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_OnMenuShown();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_OnMenuShown()
#else
        public void _OnMenuShown()
#endif
        {
            _menuShown = true;
            ApplyViews();
        }

#if VVBC_PROFILING
        public void _OnMenuHidden()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_OnMenuHidden();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_OnMenuHidden()
#else
        public void _OnMenuHidden()
#endif
        {
            _menuShown = false;
            ApplyViews();
        }

        // ---- Applying ----

        private void Apply()
        {
            _applying = true;
            for (int p = 0; p < pages.Length && p < PageCount; p++)
                SetActive(pages[p], p == _page);
            for (int c = 0; c < categoryTabBars.Length && c < CategoryCount; c++)
                SetActive(categoryTabBars[c], c == _category);
            for (int c = 0; c < categoryToggles.Length && c < CategoryCount; c++)
                SetOn(categoryToggles[c], c == _category);
            for (int p = 0; p < pageToggles.Length && p < PageCount; p++)
                if (CategoryOfPage(p) == _category) SetOn(pageToggles[p], p == _page);
            _applying = false;
            ApplyViews();
        }

        // The view of the shown page draws; the others do not. The view of the selected page is
        // shown only while the menu itself is shown.
        private void ApplyViews()
        {
            int want = _menuShown ? _page : -1;
            if (!_viewsTold)
            {
                // Views draw until told otherwise: the first time, every other view stops.
                _viewsTold = true;
                for (int p = 0; p < PageCount; p++)
                    if (p != want) SendToView(p, "_OnPageHidden");
            }
            if (want == _shownView) return;
            int previous = _shownView;
            _shownView = want;
            if (previous >= 0) SendToView(previous, "_OnPageHidden");
            if (want >= 0) SendToView(want, "_OnPageShown");
        }

        private void SendToView(int page, string eventName)
        {
            if (page < 0) return;
            if (page < pageViews.Length)
            {
                UdonBehaviour view = pageViews[page];
                if (view != null) view.SendCustomEvent(eventName);
            }
            for (int i = 0; i < extraViews.Length && i < extraViewPages.Length; i++)
                if (extraViewPages[i] == page && extraViews[i] != null) extraViews[i].SendCustomEvent(eventName);
        }

        private static void SetActive(GameObject go, bool on)
        {
            if (go != null && go.activeSelf != on) go.SetActive(on);
        }

        private static void SetOn(Toggle toggle, bool on)
        {
            if (toggle != null && toggle.isOn != on) toggle.isOn = on;
        }
    }
}
