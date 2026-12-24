using Tsukimi;
using UnityEngine;

// The at-bat's list: which pitches it holds and when the next plate appearance empties it. No parts
// are wired (nothing is drawn); the positions and texts are BroadcastRules' tests.
public partial class BroadcastPitchPanelBehaviour
{
    private void AddForTest(int pitches)
    {
        for (int i = 0; i < pitches; i++) Add(i % BroadcastRules.PitchTypes, 100 + i, false, true, new Vector2(0.5f, 0.5f));
    }

    [TsukimiTest]
    public void PitchesAreNumberedInTheirOrderAndTheOldestPlaceIsUsedAgain()
    {
        AddForTest(3);
        Assert.AreEqual(3, count);
        Assert.AreEqual(102, _speeds[2]);
        AddForTest(10);
        Assert.AreEqual(13, count);
        Assert.AreEqual(109, _speeds[0], "the 13th in the first one's place");
        Assert.AreEqual(101, _speeds[1]);
    }

    [TsukimiTest]
    public void TheNextPlateAppearanceStartsEmpty()
    {
        plateAppearance = 4;
        AddForTest(2);
        MatchStep(true, 4);
        Assert.AreEqual(2, count, "another change of the same plate appearance");
        MatchStep(true, 5);
        Assert.AreEqual(0, count);
        Assert.AreEqual(5, plateAppearance);
        AddForTest(1);
        MatchStep(false, 5);
        Assert.AreEqual(0, count, "no match any more");
    }

    [TsukimiTest]
    public void AThirdStrikeStaysWhileItIsShown()
    {
        plateAppearance = 4;
        AddForTest(5);
        shown = true;
        _fresh = true;
        MatchStep(true, 5);
        Assert.AreEqual(5, count);
        Assert.IsTrue(_over);
        SetShown(false);
        Assert.AreEqual(0, count, "gone with the center camera");
        Assert.IsFalse(_over);
        // Its ruling may even come before this client saw it pass the plate.
        plateAppearance = 7;
        AddForTest(2);
        shown = true;
        _coming = true;
        MatchStep(true, 8);
        Assert.IsTrue(_over);
        Assert.AreEqual(2, count);
    }
}
