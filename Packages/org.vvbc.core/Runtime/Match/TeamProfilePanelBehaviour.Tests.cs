using Tsukimi;

public partial class TeamProfilePanelBehaviour
{
    [TsukimiTest]
    public void NothingIsDrawnBeforeTheNamesAreThere()
    {
        teamNames = null;
        match = null;
        Assert.IsFalse(IsUmpire(), "no match: nobody can edit");
        _OnPageShown();
        _NameEdited0();
        _LogoEdited1();
        Assert.AreEqual("", _urls[0]);
        Assert.AreEqual("None", texts[TextNone]);
        _OnPageHidden();
    }
}
