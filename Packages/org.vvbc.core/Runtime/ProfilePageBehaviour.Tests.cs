using Tsukimi;

public partial class ProfilePageBehaviour
{
    [TsukimiTest]
    public void ALongAddressLosesItsMiddle()
    {
        Assert.AreEqual("https://a.b/c.png", Shorten("https://a.b/c.png", 20));
        string shortened = Shorten("https://i.imgur.com/abcdefghijklmnop.png", 21);
        Assert.AreEqual(21, shortened.Length);
        Assert.IsTrue(shortened.StartsWith("https://"));
        Assert.IsTrue(shortened.EndsWith(".png"));
    }

    [TsukimiTest]
    public void EveryStateHasItsText()
    {
        Assert.AreEqual(TextFailed, TextRestoring + PlayerPicturesBehaviour.CheckFailed, "the texts are in the order of the states");
        Assert.AreEqual(TextReady, TextRestoring + PlayerPicturesBehaviour.CheckReady);
    }

    [TsukimiTest]
    public void NothingIsDrawnWithoutThePictures()
    {
        pictures = null;
        _OnPageShown();
        _UrlEdited();
        _Use();
        _Remove();
        Assert.IsFalse(_removeArmed);
        _OnPageHidden();
    }
}
