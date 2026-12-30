using Tsukimi;

namespace VVBC.Menu
{
    public partial class UnifiedMenuNavigationBehaviour
    {
        [TsukimiTest]
        public void TheMenuStartsOnHome()
        {
            Initialize();
            Assert.AreEqual(CategoryHome, CurrentCategory());
            Assert.AreEqual(PageHome, CurrentPage());
        }

        [TsukimiTest]
        public void EveryPageBelongsToItsCategory()
        {
            Assert.AreEqual(CategoryHome, CategoryOfPage(PageHome));
            Assert.AreEqual(CategoryMatch, CategoryOfPage(PageRoster));
            Assert.AreEqual(CategoryMatch, CategoryOfPage(PagePerkPlayers));
            Assert.AreEqual(CategoryPrepare, CategoryOfPage(PageGlove));
            Assert.AreEqual(CategoryPrepare, CategoryOfPage(PageBat));
            Assert.AreEqual(CategoryPrepare, CategoryOfPage(PageThrowing));
            Assert.AreEqual(CategoryPrepare, CategoryOfPage(PageProfile));
            Assert.AreEqual(CategoryPractice, CategoryOfPage(PageBatting));
            Assert.AreEqual(CategoryPractice, CategoryOfPage(PageBattingInfo));
            Assert.AreEqual(CategoryPractice, CategoryOfPage(PageKnockDetails));
            Assert.AreEqual(CategoryUmpire, CategoryOfPage(PageUmpire));
            Assert.AreEqual(CategoryUmpire, CategoryOfPage(PagePerkRules));
            Assert.AreEqual(CategorySettings, CategoryOfPage(PageBall));
            Assert.AreEqual(CategorySettings, CategoryOfPage(PageLicences));
            Assert.AreEqual(CategorySettings, CategoryOfPage(PageRecord));
            Assert.AreEqual(-1, CategoryOfPage(PageCount));
            Assert.AreEqual(-1, CategoryOfPage(-1));
        }

        [TsukimiTest]
        public void EveryCategoryOpensOnItsFirstTab()
        {
            Assert.AreEqual(PageHome, FirstPageOf(CategoryHome));
            Assert.AreEqual(PageRoster, FirstPageOf(CategoryMatch));
            Assert.AreEqual(PageGlove, FirstPageOf(CategoryPrepare));
            Assert.AreEqual(PageBatting, FirstPageOf(CategoryPractice));
            Assert.AreEqual(PageUmpire, FirstPageOf(CategoryUmpire));
            Assert.AreEqual(PageBall, FirstPageOf(CategorySettings));
            Assert.AreEqual(-1, FirstPageOf(CategoryCount));
        }

        [TsukimiTest]
        public void CategoriesAndPagesOutsideTheRangeCannotBeSelected()
        {
            Assert.IsFalse(SelectCategory(CategoryCount));
            Assert.IsFalse(SelectCategory(-1));
            Assert.IsFalse(SelectPage(PageCount));
            Assert.IsFalse(SelectPage(-1));
            Assert.AreEqual(CategoryHome, CurrentCategory(), "the selection is unchanged");
            Assert.AreEqual(PageHome, CurrentPage());
        }

        [TsukimiTest]
        public void EachCategoryRemembersItsLastPage()
        {
            Assert.IsTrue(SelectPage(PagePerkPlayers));
            Assert.IsTrue(SelectCategory(CategoryPrepare));
            Assert.AreEqual(PageGlove, CurrentPage(), "the first tab of a category not visited yet");
            Assert.IsTrue(SelectPage(PagePerks));
            Assert.IsTrue(SelectCategory(CategoryMatch));
            Assert.AreEqual(PagePerkPlayers, CurrentPage(), "back on the page the category was left on");
            Assert.IsTrue(SelectCategory(CategoryPrepare));
            Assert.AreEqual(PagePerks, CurrentPage());
        }

        [TsukimiTest]
        public void APageWithoutATabGoesBackToThePageThatOpenedIt()
        {
            _SelectKnockDetails();
            Assert.AreEqual(PageKnockDetails, CurrentPage());
            Assert.AreEqual(PageKnock, ParentOf(CurrentPage()), "the Fielding tab stays lit");
            _Back();
            Assert.AreEqual(PageKnock, CurrentPage());
            _Back();
            Assert.AreEqual(PageKnock, CurrentPage(), "a page with a tab has nothing to go back to");
            _SelectRecord();
            Assert.AreEqual(CategorySettings, CurrentCategory());
            Assert.IsTrue(SelectCategory(CategoryPractice));
            Assert.IsTrue(SelectCategory(CategorySettings));
            Assert.AreEqual(PageFps, CurrentPage(), "a category is remembered by its tab");
        }

        [TsukimiTest]
        public void OnlyTheShownPagesViewDrawsAndClosingKeepsTheSelection()
        {
            Initialize();
            Apply();
            Assert.AreEqual(PageHome, ShownView());
            SelectPage(PageGlove);
            Assert.AreEqual(PageGlove, ShownView());
            _OnMenuHidden();
            Assert.AreEqual(-1, ShownView(), "a closed menu draws nothing");
            Assert.AreEqual(PageGlove, CurrentPage(), "closing keeps the selection");
            SelectCategory(CategoryUmpire);
            Assert.AreEqual(-1, ShownView(), "selecting while closed does not draw");
            _OnMenuShown();
            Assert.AreEqual(PageUmpire, ShownView(), "reopened on the selected page");
        }

        [TsukimiTest]
        public void ASummonOpensTheUmpiresPageThePracticePageLeftOpenOrHome()
        {
            Initialize();
            Assert.AreEqual(PageUmpire, PageForRoute(MenuMath.RouteUmpire));
            Assert.AreEqual(PageHome, PageForRoute(MenuMath.RoutePractice), "no practice page is open");
            Assert.IsTrue(SelectPage(PageKnock));
            Assert.AreEqual(PageKnock, PageForRoute(MenuMath.RoutePractice), "the practice page left open");
            Assert.AreEqual(PageHome, PageForRoute(MenuMath.RouteNone), "a match opens Home for everyone but the umpire");
            Assert.IsTrue(SelectPage(PageRoster));
            Assert.AreEqual(PageHome, PageForRoute(MenuMath.RoutePractice), "another category was open last");
        }

        [TsukimiTest]
        public void ASummonWithoutAModeRouteOpensHome()
        {
            modeRoute = null;
            Assert.IsTrue(SelectPage(PageKnock));
            _OnMenuSummoned();
            Assert.AreEqual(PageHome, CurrentPage());
        }
    }
}
