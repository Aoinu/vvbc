using Tsukimi;
using UnityEngine;

// The switch is its mound's: an assigned mound is kept without a search. The recall itself is the
// mound's (ManualPitchBehaviour.RecallBallAt, tested there).
public partial class MoundRecallSwitchBehaviour
{
    [TsukimiTest]
    public void AnAssignedMoundIsKept()
    {
        ManualPitchBehaviour assigned = mound;
        Assert.IsNotNull(assigned, "the runner wires the mound of this folder");
        Assert.IsTrue(ResolveMound() == assigned);
        Assert.IsFalse(_moundSearched, "no search");
    }
}
