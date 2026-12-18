using Tsukimi;

public partial class GloveStylePageBehaviour
{
    [TsukimiTest]
    public void TheCustomSkinStatusReadsAsASentence()
    {
        Assert.AreEqual("No custom skin", StatusText(GloveAppearanceBehaviour.StatusNone, ""));
        Assert.AreEqual("Loading...", StatusText(GloveAppearanceBehaviour.StatusLoading, ""));
        Assert.AreEqual("Failed: 404", StatusText(GloveAppearanceBehaviour.StatusFailed, "404"));
        Assert.AreEqual("Failed to load the image", StatusText(GloveAppearanceBehaviour.StatusFailed, ""));
        Assert.IsTrue(StatusText(GloveAppearanceBehaviour.StatusBlocked, "").StartsWith("Blocked"));
    }
}
