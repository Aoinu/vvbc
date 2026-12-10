using Tsukimi;
using UnityEngine;

// The settings and what they hand to ThrowAim. PlayerData is not modelled here (the stored values
// are not read before OnPlayerRestored).
public partial class FieldingPlayerSettingsBehaviour
{
    [TsukimiTest]
    public void DefaultsAreGripForPlayersTriggerReleaseOnBarrierOn()
    {
        Assert.IsFalse(InvertTarget());
        Assert.IsTrue(TriggerRelease());
        Assert.IsTrue(BarrierShown());
        Assert.IsTrue(barrierShown, "the field the call effect reads");
    }

    [TsukimiTest]
    public void TheThrowSettingsReachThrowAim()
    {
        Assert.IsNotNull(throwAim, "the runner wires the ThrowAim of this folder");
        SetInvertTarget(true);
        Assert.IsTrue(throwAim.invertTargetMode);
        Assert.IsFalse(throwAim.triggerReleaseDisabled, "each setting changes only its own field");
        SetTriggerRelease(false);
        Assert.IsTrue(throwAim.triggerReleaseDisabled);
        SetInvertTarget(false);
        Assert.IsFalse(throwAim.invertTargetMode);
        SetTriggerRelease(true);
        Assert.IsFalse(throwAim.triggerReleaseDisabled);
    }

    [TsukimiTest]
    public void TheBarrierSwitchChangesOnlyTheBarrier()
    {
        SetBarrier(false);
        Assert.IsFalse(BarrierShown());
        Assert.IsFalse(barrierShown);
        Assert.IsFalse(InvertTarget());
        Assert.IsTrue(TriggerRelease());
        SetBarrier(true);
        Assert.IsTrue(barrierShown);
    }
}
