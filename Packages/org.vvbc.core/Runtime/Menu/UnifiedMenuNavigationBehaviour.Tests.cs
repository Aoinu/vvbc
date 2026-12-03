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
            Assert.AreEqual(CategoryPlayer, CategoryOfPage(PageManualPitch));
            Assert.AreEqual(CategoryPlayer, CategoryOfPage(PageGlove));
            Assert.AreEqual(CategoryPlayer, CategoryOfPage(PageBattingInfo));
            Assert.AreEqual(-1, CategoryOfPage(PageCount));
            Assert.AreEqual(PageUmpire, FirstPageOf(CategoryMatch));
            Assert.AreEqual(PageManualPitch, FirstPageOf(CategoryPlayer));
        }

        [TsukimiTest]
        public void ReservedCategoriesHaveNoPagesAndCannotBeSelected()
        {
            Assert.AreEqual(-1, FirstPageOf(CategoryTraining));
            Assert.AreEqual(-1, FirstPageOf(CategorySystem));
            Assert.IsFalse(SelectCategory(CategoryTraining));
            Assert.IsFalse(SelectCategory(CategorySystem));
            Assert.IsFalse(SelectCategory(-1));
            Assert.AreEqual(CategoryMatch, CurrentCategory(), "the selection is unchanged");
            Assert.AreEqual(PageUmpire, CurrentPage());
        }

        [TsukimiTest]
        public void EachCategoryRemembersItsLastPage()
        {
            Assert.IsTrue(SelectPage(PageRoster));
            Assert.IsTrue(SelectCategory(CategoryPlayer));
            Assert.AreEqual(PageManualPitch, CurrentPage(), "the first page of a category not visited yet");
            Assert.IsTrue(SelectPage(PageBattingInfo));
            Assert.IsTrue(SelectCategory(CategoryMatch));
            Assert.AreEqual(PageRoster, CurrentPage(), "back on the page the category was left on");
            Assert.IsTrue(SelectCategory(CategoryPlayer));
            Assert.AreEqual(PageBattingInfo, CurrentPage());
        }

        [TsukimiTest]
        public void SelectingAPageSelectsItsCategory()
        {
            Assert.IsTrue(SelectPage(PageGlove));
            Assert.AreEqual(CategoryPlayer, CurrentCategory());
            Assert.IsFalse(SelectPage(PageCount));
            Assert.IsFalse(SelectPage(-1));
            Assert.AreEqual(PageGlove, CurrentPage());
        }

        [TsukimiTest]
        public void OnlyTheShownPagesViewDrawsAndClosingKeepsTheSelection()
        {
            Initialize();
            Apply();
            Assert.AreEqual(PageUmpire, ShownView());
            SelectPage(PageGlove);
            Assert.AreEqual(PageGlove, ShownView());
            _OnMenuHidden();
            Assert.AreEqual(-1, ShownView(), "a closed menu draws nothing");
            Assert.AreEqual(PageGlove, CurrentPage(), "closing keeps the selection");
            SelectCategory(CategoryMatch);
            Assert.AreEqual(-1, ShownView(), "selecting while closed does not draw");
            _OnMenuShown();
            Assert.AreEqual(PageUmpire, ShownView(), "reopened on the selected page");
            SelectCategory(CategoryPlayer);
            Assert.AreEqual(PageGlove, CurrentPage());
            Assert.AreEqual(PageGlove, ShownView());
        }
    }
}
