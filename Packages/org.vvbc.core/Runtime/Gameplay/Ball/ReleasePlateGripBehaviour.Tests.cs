using Tsukimi;
using UnityEngine;

// The grip is its mound's: an assigned mound is kept without a search. Moving the plate is the
// mound's (ManualPitchBehaviour, Calibration part, tested there).
public partial class ReleasePlateGripBehaviour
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
