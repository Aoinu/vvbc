using Tsukimi;

namespace VVBC.Menu
{
    public partial class UnifiedMenuNavigationBehaviour
    {
        [TsukimiTest]
        public void TheMenuOpensOnTheUmpirePageOfTheMatchCategory()
        {
            Initialize();
            Assert.AreEqual(CategoryMatch, CurrentCategory());
            Assert.AreEqual(PageUmpire, CurrentPage());
        }

        [TsukimiTest]
        public void EveryPageBelongsToItsCategory()
        {
            Assert.AreEqual(CategoryMatch, CategoryOfPage(PageUmpire));
            Assert.AreEqual(CategoryMatch, CategoryOfPage(PageRoster));
            Assert.AreEqual(CategoryPlayer, CategoryOfPage(PageFielding));
            Assert.AreEqual(CategoryPlayer, CategoryOfPage(PageBattingInfo));
            Assert.AreEqual(CategoryPractice, CategoryOfPage(PagePracticeSettings));
            Assert.AreEqual(CategoryPractice, CategoryOfPage(PageBattingPitcher));
            Assert.AreEqual(CategoryPractice, CategoryOfPage(PageKnock));
            Assert.AreEqual(CategoryConfig, CategoryOfPage(PageBallVisibility));
            Assert.AreEqual(CategoryPlayer, CategoryOfPage(PageGloveStyle), "glove types and skins");
            Assert.AreEqual(CategoryConfig, CategoryOfPage(PageGloveDisplay), "hiding gloves");
            Assert.AreEqual(CategoryConfig, CategoryOfPage(PageSound), "crowd volumes");
            Assert.AreEqual(CategoryConfig, CategoryOfPage(PageStadium), "stadium model and crowd");
            Assert.AreEqual(-1, CategoryOfPage(PageCount));
            Assert.AreEqual(PageUmpire, FirstPageOf(CategoryMatch));
            Assert.AreEqual(PageFielding, FirstPageOf(CategoryPlayer));
            Assert.AreEqual(PagePracticeSettings, FirstPageOf(CategoryPractice));
            Assert.AreEqual(PageBallVisibility, FirstPageOf(CategoryConfig));
        }

        [TsukimiTest]
        public void CategoriesOutsideTheRangeCannotBeSelected()
        {
            Assert.AreEqual(-1, FirstPageOf(CategoryCount));
            Assert.IsFalse(SelectCategory(CategoryCount));
            Assert.IsFalse(SelectCategory(-1));
            Assert.AreEqual(CategoryMatch, CurrentCategory(), "the selection is unchanged");
            Assert.AreEqual(PageUmpire, CurrentPage());
        }

        [TsukimiTest]
        public void ConfigCategoryOpensTheBallPage()
        {
            Assert.IsTrue(SelectCategory(CategoryConfig));
            Assert.AreEqual(PageBallVisibility, CurrentPage());
            Assert.IsTrue(SelectCategory(CategoryMatch));
            Assert.IsTrue(SelectPage(PageBallVisibility));
            Assert.AreEqual(CategoryConfig, CurrentCategory());
        }

        [TsukimiTest]
        public void PerksCategoryHasBuildPerksAndPlayersTabs()
        {
            Assert.AreEqual(CategoryPerks, CategoryOfPage(PagePerkBuild));
            Assert.AreEqual(CategoryPerks, CategoryOfPage(PagePerks));
            Assert.AreEqual(CategoryPerks, CategoryOfPage(PagePerkPlayers));
            Assert.AreEqual(CategoryMatch, CategoryOfPage(PagePerkRules), "Perk Rules is a Match tab");
            Assert.AreEqual(CategoryPitch, CategoryOfPage(PagePitchRepertoire));
            Assert.AreEqual(PagePitchRepertoire, FirstPageOf(CategoryPitch));
            Assert.AreEqual(PagePerkBuild, FirstPageOf(CategoryPerks), "Build is the first tab");
            Assert.IsTrue(SelectCategory(CategoryPerks));
            Assert.AreEqual(PagePerkBuild, CurrentPage());
            _SelectPerksTab();
            Assert.AreEqual(PagePerks, CurrentPage(), "a Build icon opens the Perks tab");
            Assert.IsTrue(SelectPage(PagePerkPlayers));
            Assert.IsTrue(SelectCategory(CategoryMatch));
            Assert.IsTrue(SelectCategory(CategoryPerks));
            Assert.AreEqual(PagePerkPlayers, CurrentPage(), "the Perks tab last shown");
        }

        [TsukimiTest]
        public void DebugCategoryOpensTheFpsPage()
        {
            Assert.AreEqual(CategoryDebug, CategoryOfPage(PageFps));
            Assert.AreEqual(CategoryDebug, CategoryOfPage(PageRecord));
            Assert.IsTrue(SelectCategory(CategoryDebug));
            Assert.AreEqual(PageFps, CurrentPage());
        }

        [TsukimiTest]
        public void EachCategoryRemembersItsLastPage()
        {
            Assert.IsTrue(SelectPage(PageRoster));
            Assert.IsTrue(SelectCategory(CategoryPlayer));
            Assert.AreEqual(PageFielding, CurrentPage(), "the first page of a category not visited yet");
            Assert.IsTrue(SelectPage(PageBattingInfo));
            Assert.IsTrue(SelectCategory(CategoryMatch));
            Assert.AreEqual(PageRoster, CurrentPage(), "back on the page the category was left on");
            Assert.IsTrue(SelectCategory(CategoryPlayer));
            Assert.AreEqual(PageBattingInfo, CurrentPage());
        }

        [TsukimiTest]
        public void SelectingAPageSelectsItsCategory()
        {
            Assert.IsTrue(SelectPage(PageFielding));
            Assert.AreEqual(CategoryPlayer, CurrentCategory());
            Assert.IsFalse(SelectPage(PageCount));
            Assert.IsFalse(SelectPage(-1));
            Assert.AreEqual(PageFielding, CurrentPage());
        }

        [TsukimiTest]
        public void OnlyTheShownPagesViewDrawsAndClosingKeepsTheSelection()
        {
            Initialize();
            Apply();
            Assert.AreEqual(PageUmpire, ShownView());
            SelectPage(PageFielding);
            Assert.AreEqual(PageFielding, ShownView());
            _OnMenuHidden();
            Assert.AreEqual(-1, ShownView(), "a closed menu draws nothing");
            Assert.AreEqual(PageFielding, CurrentPage(), "closing keeps the selection");
            SelectCategory(CategoryMatch);
            Assert.AreEqual(-1, ShownView(), "selecting while closed does not draw");
            _OnMenuShown();
            Assert.AreEqual(PageUmpire, ShownView(), "reopened on the selected page");
            SelectCategory(CategoryPlayer);
            Assert.AreEqual(PageFielding, CurrentPage());
            Assert.AreEqual(PageFielding, ShownView());
        }

        [TsukimiTest]
        public void ASummonOpensThePageForWhereThePlayerIsThenForTheFieldMode()
        {
            Assert.AreEqual(MenuMath.RoutePitcher, MenuMath.SummonRoute(MenuMath.RoutePitcher, MenuMath.RouteUmpire), "pitching first");
            Assert.AreEqual(MenuMath.RouteBatter, MenuMath.SummonRoute(MenuMath.RouteBatter, MenuMath.RouteRoster), "then the batter box");
            Assert.AreEqual(MenuMath.RouteUmpire, MenuMath.SummonRoute(MenuMath.RouteNone, MenuMath.RouteUmpire));
            Assert.AreEqual(MenuMath.RouteRoster, MenuMath.SummonRoute(MenuMath.RouteNone, MenuMath.RouteRoster));
            Assert.AreEqual(MenuMath.RoutePractice, MenuMath.SummonRoute(MenuMath.RouteNone, MenuMath.RoutePractice));
            Assert.AreEqual(MenuMath.RoutePractice, MenuMath.SummonRoute(MenuMath.RouteNone, MenuMath.RouteNone), "an unknown mode is practice");
        }

        [TsukimiTest]
        public void PracticeOpensTheLastPracticePageOfTheSession()
        {
            Initialize();
            Assert.AreEqual(PagePracticeSettings, PageForRoute(MenuMath.RoutePractice), "the Settings tab at first");
            Assert.IsTrue(SelectPage(PageKnock));
            Assert.IsTrue(SelectPage(PageRoster));
            Assert.AreEqual(PageKnock, PageForRoute(MenuMath.RoutePractice), "the tab it was left on");
            Assert.AreEqual(PageFielding, PageForRoute(MenuMath.RoutePitcher));
            Assert.AreEqual(PageBattingInfo, PageForRoute(MenuMath.RouteBatter));
            Assert.AreEqual(PageUmpire, PageForRoute(MenuMath.RouteUmpire));
            Assert.AreEqual(PageRoster, PageForRoute(MenuMath.RouteRoster));
            Assert.AreEqual(-1, PageForRoute(MenuMath.RouteNone));
        }

        [TsukimiTest]
        public void ASummonWithoutRoutesOpensPractice()
        {
            Initialize();
            locationRoute = null;
            modeRoute = null;
            _OnMenuSummoned();
            Assert.AreEqual(CategoryPractice, CurrentCategory());
            Assert.AreEqual(PagePracticeSettings, CurrentPage());
        }
    }
}
