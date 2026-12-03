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
    // them: hiding a page never stops a feature, only its drawing.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class UnifiedMenuNavigationBehaviour : TsukimiBehaviour
    {
        // Category ids. Training and System are reserved: no page uses them yet, so they are not shown.
        public const int CategoryMatch = 0;
        public const int CategoryPlayer = 1;
        public const int CategoryTraining = 2;
        public const int CategorySystem = 3;
        public const int CategoryCount = 4;

        // Page ids.
        public const int PageUmpire = 0;
        public const int PageRoster = 1;
        public const int PageManualPitch = 2;
        public const int PageGlove = 3;
        public const int PageBattingInfo = 4;
        public const int PageCount = 5;

        [Header("Pages (by page id: Umpire, Roster, Manual Pitch, Glove, Batting Info)")]
        [Tooltip("The page objects; only the selected one is active.")]
        public GameObject[] pages = new GameObject[PageCount];
        [Tooltip("The Behaviour drawing each page (sent _OnPageShown / _OnPageHidden). Empty entries are allowed.")]
        public UdonBehaviour[] pageViews = new UdonBehaviour[PageCount];
        [Tooltip("The sub tab of each page (in its category's tab bar).")]
        public Toggle[] pageToggles = new Toggle[PageCount];

        [Header("Categories (by category id: Match, Player, Training, System)")]
        [Tooltip("The category item of each category; empty for categories not shown.")]
        public Toggle[] categoryToggles = new Toggle[CategoryCount];
        [Tooltip("The tab bar of each category; only the selected category's is active.")]
        public GameObject[] categoryTabBars = new GameObject[CategoryCount];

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

        private void Start()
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
                case PageManualPitch: return CategoryPlayer;
                case PageGlove: return CategoryPlayer;
                case PageBattingInfo: return CategoryPlayer;
            }
            return -1;
        }

        // The first page of a category, or -1 when it has none (a reserved category).
        public static int FirstPageOf(int category)
        {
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
        public void _OnCategoryToggle()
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

        public void _OnPageToggle()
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
        public void _SelectUmpire() { NotifyClick(); SelectPage(PageUmpire); }
        public void _SelectRoster() { NotifyClick(); SelectPage(PageRoster); }
        public void _SelectManualPitch() { NotifyClick(); SelectPage(PageManualPitch); }
        public void _SelectGlove() { NotifyClick(); SelectPage(PageGlove); }
        public void _SelectBattingInfo() { NotifyClick(); SelectPage(PageBattingInfo); }

        private void NotifyClick()
        {
            if (clickObserver != null) clickObserver.SendCustomEvent("_OnMenuClick");
        }

        // ---- Menu visibility (MainMenuBehaviour) ----

        public void _OnMenuShown()
        {
            _menuShown = true;
            ApplyViews();
        }

        public void _OnMenuHidden()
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
            if (page < 0 || page >= pageViews.Length) return;
            UdonBehaviour view = pageViews[page];
            if (view != null) view.SendCustomEvent(eventName);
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
