using Tsukimi;

namespace VVBC.Menu
{
    public partial class MenuTextsBehaviour
    {
        [TsukimiTest]
        public void AMissingTranslationReadsTheEnglishText()
        {
            english = new[] { "Close", "Menu" };
            japanese = new[] { "閉じる", "" };
            korean = new[] { "닫기", "메뉴" };
            Assert.AreEqual("Close", TextOf(0));
            _language = Japanese;
            Assert.AreEqual("閉じる", TextOf(0));
            Assert.AreEqual("Menu", TextOf(1));
            _language = Korean;
            Assert.AreEqual("메뉴", TextOf(1));
        }

        [TsukimiTest]
        public void EachViewGetsItsOwnTexts()
        {
            english = new[] { "a", "b", "c", "d" };
            viewStarts = new[] { 0, 1, 3 };
            viewTexts = new[] { 3, 0, 2 };
            Assert.AreEqual(1, TextsOfView(0).Length);
            Assert.AreEqual("d", TextsOfView(0)[0]);
            Assert.AreEqual(2, TextsOfView(1).Length);
            Assert.AreEqual("a", TextsOfView(1)[0]);
            Assert.AreEqual("c", TextsOfView(1)[1]);
        }
    }
}
