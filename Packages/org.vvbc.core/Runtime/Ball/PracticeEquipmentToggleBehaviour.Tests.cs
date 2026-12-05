using Tsukimi;

public partial class PracticeEquipmentToggleBehaviour
{
    [TsukimiTest]
    public void WithoutAKnockSetTheSwitchesDoNothing()
    {
        knockSet = null;
        _PitcherToggled();
        _KnockToggled();
        _OnPracticeDisplayChanged();
        Assert.IsFalse(_applying);
    }
}
