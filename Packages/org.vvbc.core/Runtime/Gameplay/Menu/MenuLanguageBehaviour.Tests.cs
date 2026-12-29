using Tsukimi;

namespace VVBC.Menu
{
    public partial class MenuLanguageBehaviour
    {
        [TsukimiTest]
        public void AutoFollowsTheLanguageCode()
        {
            Assert.AreEqual(Japanese, LanguageOf("ja"));
            Assert.AreEqual(Japanese, LanguageOf("ja-JP"));
            Assert.AreEqual(Korean, LanguageOf("ko"));
            Assert.AreEqual(Korean, LanguageOf("KO-kr"));
            Assert.AreEqual(English, LanguageOf("en"));
            Assert.AreEqual(English, LanguageOf("fr"), "every other language reads English");
            Assert.AreEqual(English, LanguageOf(""));
        }

        [TsukimiTest]
        public void AChoiceWinsOverTheLanguageCode()
        {
            Assert.AreEqual(English, LanguageFor(ChoiceEnglish, "ja"));
            Assert.AreEqual(Korean, LanguageFor(ChoiceKorean, "ja"));
            Assert.AreEqual(Japanese, LanguageFor(ChoiceJapanese, "en"));
            Assert.AreEqual(Japanese, LanguageFor(ChoiceAuto, "ja"));
        }

        [TsukimiTest]
        public void AChangedLanguageIsIgnoredWhileALanguageIsChosen()
        {
            _choice = ChoiceKorean;
            language = Korean;
            OnLanguageChanged("ja");
            Assert.AreEqual(Korean, language);
            _choice = ChoiceAuto;
            OnLanguageChanged("ja");
            Assert.AreEqual(Japanese, language);
        }
    }
}
