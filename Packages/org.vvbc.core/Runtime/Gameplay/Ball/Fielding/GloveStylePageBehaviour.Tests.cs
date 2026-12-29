using Tsukimi;

public partial class GloveStylePageBehaviour
{
    [TsukimiTest]
    public void TheCustomSkinStatusReadsAsASentence()
    {
        Assert.AreEqual(texts[TextUrlHint], StatusText(GloveAppearanceBehaviour.StatusNone, ""));
        Assert.AreEqual("Loading", StatusText(GloveAppearanceBehaviour.StatusLoading, ""));
        Assert.AreEqual("Could not load it 404", StatusText(GloveAppearanceBehaviour.StatusFailed, "404"));
        Assert.AreEqual(texts[TextBlocked], StatusText(GloveAppearanceBehaviour.StatusBlocked, ""));
    }

    [TsukimiTest]
    public void KnownNamesAreShownInTheMenusLanguage()
    {
        string[] own = texts;
        texts = (string[])own.Clone();
        texts[TextCatcherMitt] = "ミット";
        Assert.AreEqual("ミット", Known("Catcher's Mitt"));
        Assert.AreEqual("Tan", Known("Tan"));
        Assert.AreEqual("New glove", Known("New glove"), "a name without a text");
        texts = own;
    }
}
