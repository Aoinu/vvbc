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
    // category; each category remembers its last tab, so coming back to a category shows the
    // page it was left on. A few pages have no tab: they open from a row of their parent page
    // (ParentOf), whose tab stays lit, and _Back returns there. Closing and reopening the menu
    // keeps the selection (the state lives here, not in the hidden objects).
    //
    // Only the selected page's object is active. A page's view (the Behaviour that draws it) is
    // told when its page becomes visible (_OnPageShown: draw the current state once) and when it
    // stops being visible (_OnPageHidden: stop drawing). The views stay where the features need
    // them: hiding a page never stops a feature, only its drawing. A page made of several views
    // has the first in pageViews and the others in extraViews.
    //
    // A summon (_OnMenuSummoned, from MainMenuBehaviour) opens the umpire's page for the umpire of
    // a match, the practice page left open in practice mode, and Home otherwise. The mode route is
    // asked by name, since its folder is not visible from here. Every other way the menu appears
    // keeps the page.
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
        // Category ids, in the order shown.
        public const int CategoryHome = 0;
        public const int CategoryMatch = 1;
        public const int CategoryPrepare = 2;
        public const int CategoryPractice = 3;
        public const int CategoryUmpire = 4;
        public const int CategorySettings = 5;
        public const int CategoryCount = 6;

        // Page ids: the tabs of every category in the order shown, then the pages without a tab.
        public const int PageHome = 0;
        public const int PageRoster = 1;
        public const int PagePerkPlayers = 2;
        public const int PageGlove = 3;
        public const int PagePitchTypes = 4;
        public const int PagePerks = 5;
        public const int PageBat = 6;
        public const int PageThrowing = 7;
        public const int PageProfile = 8;
        public const int PageBatting = 9;
        public const int PagePitching = 10;
        public const int PageKnock = 11;
        public const int PageBattingInfo = 12;
        public const int PageUmpire = 13;
        public const int PageMatchSettings = 14;
        public const int PagePerkRules = 15;
        public const int PageBall = 16;
        public const int PageSound = 17;
        public const int PageStadium = 18;
        public const int PageDisplay = 19;
        public const int PageFps = 20;
        public const int PageLicences = 21;
        // The number of pages with a tab.
        public const int TabCount = 22;
        // Opened from Knock.
        public const int PageKnockDetails = 22;
        // Opened from FPS (docs/development/play-record.md).
        public const int PageRecord = 23;
        public const int PageCount = 24;

        [Header("Pages (by page id)")]
        [Tooltip("The page objects; only the selected one is active.")]
        public GameObject[] pages = new GameObject[PageCount];
        [Tooltip("The Behaviour drawing each page (sent _OnPageShown / _OnPageHidden). Empty entries are allowed.")]
        public UdonBehaviour[] pageViews = new UdonBehaviour[PageCount];
        [Tooltip("More views of pages made of sections, each told the same as its page's view.")]
        public UdonBehaviour[] extraViews = new UdonBehaviour[0];
        [Tooltip("The page id of each extra view (same length as Extra Views).")]
        public int[] extraViewPages = new int[0];
        [Tooltip("The tab of each page that has one (in its category's tab bar).")]
        public Toggle[] pageToggles = new Toggle[TabCount];

        [Header("Categories (by category id)")]
        [Tooltip("The category item of each category.")]
        public Toggle[] categoryToggles = new Toggle[CategoryCount];
        [Tooltip("The tab bar of each category; only the selected category's is active.")]
        public GameObject[] categoryTabBars = new GameObject[CategoryCount];

        [Header("Summon route (asked by name)")]
        [Tooltip("Sent _UpdateMenuRoute, then read menuRouteKind: the field mode and the umpire.")]
        public UdonBehaviour modeRoute;

        [Header("Clicks")]
        [Tooltip("Sent _OnMenuClick on every navigation press (the manual pitch page cancels the trigger press that made it).")]
        public UdonBehaviour clickObserver;

        private int _category = CategoryHome;
        private int _page = PageHome;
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

        // The menu starts on Home; the first tab of each category is its page until another is chosen.
        private void Initialize()
        {
            if (_initialized) return;
            _initialized = true;
            for (int c = 0; c < CategoryCount; c++) _lastPage[c] = FirstPageOf(c);
            _category = CategoryHome;
            _page = PageHome;
        }

        public int CurrentCategory() { return _category; }
        public int CurrentPage() { return _page; }
        public bool MenuShown() { return _menuShown; }
        public int ShownView() { return _shownView; }

        // ---- Page and category rules ----

        public static int CategoryOfPage(int page)
        {
            if (page < 0 || page >= PageCount) return -1;
            if (page == PageKnockDetails) return CategoryPractice;
            if (page == PageRecord) return CategorySettings;
            if (page < PageRoster) return CategoryHome;
            if (page < PageGlove) return CategoryMatch;
            if (page < PageBatting) return CategoryPrepare;
            if (page < PageUmpire) return CategoryPractice;
            if (page < PageBall) return CategoryUmpire;
            return CategorySettings;
        }

        // The page whose tab is lit for a page: itself, or the page that opened it.
        public static int ParentOf(int page)
        {
            if (page == PageKnockDetails) return PageKnock;
            if (page == PageRecord) return PageFps;
            return page;
        }

        // The page a summon opens: the umpire's page, the practice page left open, or Home.
        public int PageForRoute(int route)
        {
            Initialize();
            if (route == MenuMath.RouteUmpire) return PageUmpire;
            if (route == MenuMath.RoutePractice && _category == CategoryPractice) return _page;
            return PageHome;
        }

        // The first page of a category (its first tab), or -1.
        public static int FirstPageOf(int category)
        {
            for (int p = 0; p < TabCount; p++)
                if (CategoryOfPage(p) == category) return p;
            return -1;
        }

        // Selects a category and shows the page it was left on. True when the selection is valid.
        public bool SelectCategory(int category)
        {
            Initialize();
            if (category < 0 || category >= CategoryCount) return false;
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
            _lastPage[category] = ParentOf(page);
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
            int lit = ParentOf(_page);
            for (int p = 0; p < pageToggles.Length && p < TabCount; p++)
            {
                Toggle toggle = pageToggles[p];
                if (toggle != null && toggle.isOn && p != lit && CategoryOfPage(p) == _category) { SelectPage(p); return; }
            }
            Apply();
        }

        // Rows and buttons that open a page.
        public void _SelectHome() { Open(PageHome); }
        public void _SelectRoster() { Open(PageRoster); }
        public void _SelectPerkPlayers() { Open(PagePerkPlayers); }
        public void _SelectGlove() { Open(PageGlove); }
        public void _SelectPitchTypes() { Open(PagePitchTypes); }
        public void _SelectPerks() { Open(PagePerks); }
        public void _SelectBat() { Open(PageBat); }
        public void _SelectThrowing() { Open(PageThrowing); }
        public void _SelectBatting() { Open(PageBatting); }
        public void _SelectPitching() { Open(PagePitching); }
        public void _SelectKnock() { Open(PageKnock); }
        public void _SelectKnockDetails() { Open(PageKnockDetails); }
        public void _SelectUmpire() { Open(PageUmpire); }
        public void _SelectStadium() { Open(PageStadium); }
        public void _SelectRecord() { Open(PageRecord); }
        // From a page without a tab to the page that opened it.
        public void _Back() { Open(ParentOf(_page)); }

        private void Open(int page)
        {
            NotifyClick();
            SelectPage(page);
        }

        private void NotifyClick()
        {
            if (clickObserver != null) clickObserver.SendCustomEvent("_OnMenuClick");
        }

        // ---- Summon (MainMenuBehaviour) ----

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
            int page = PageForRoute(QueryRoute(modeRoute));
            bool again = page == _shownView;
            SelectPage(page);
            // The page was shown already: it draws again.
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
            int lit = ParentOf(_page);
            for (int p = 0; p < pages.Length && p < PageCount; p++)
                SetActive(pages[p], p == _page);
            for (int c = 0; c < categoryTabBars.Length && c < CategoryCount; c++)
                SetActive(categoryTabBars[c], c == _category);
            for (int c = 0; c < categoryToggles.Length && c < CategoryCount; c++)
                SetOn(categoryToggles[c], c == _category);
            for (int p = 0; p < pageToggles.Length && p < TabCount; p++)
                if (CategoryOfPage(p) == _category) SetOn(pageToggles[p], p == lit);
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
