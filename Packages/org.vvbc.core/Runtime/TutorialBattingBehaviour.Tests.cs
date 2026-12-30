using Tsukimi;

public partial class TutorialBattingBehaviour
{
    [TsukimiTest]
    public void BothWaysOfHoldingCountInEitherOrder()
    {
        Assert.IsFalse(CountGrip(BatGripConstants.GripIdle));
        Assert.IsFalse(CountGrip(BatGripConstants.GripLocked));
        Assert.IsFalse(CountGrip(BatGripConstants.GripIdle), "letting go is neither");
        Assert.IsTrue(CountGrip(BatGripConstants.GripTwoHandHeld));
    }
}
