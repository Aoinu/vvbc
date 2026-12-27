using Tsukimi;
using UnityEngine;

public partial class StadiumColorsBehaviour
{
    private static float Linear(float c) { return c <= 0.04045f ? c / 12.92f : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f); }

    private static float Brightness(Color c) { return 0.2126f * Linear(c.r) + 0.7152f * Linear(c.g) + 0.0722f * Linear(c.b); }

    private static float Contrast(Color one, Color other)
    {
        float a = Brightness(one);
        float b = Brightness(other);
        return (Mathf.Max(a, b) + 0.05f) / (Mathf.Min(a, b) + 0.05f);
    }

    private Color Of(int pattern, int role) { return ColorOf(table[pattern * TeamColorRules.RoleCount + role]); }

    // The team whose letters stand on it, and the least contrast of all patterns.
    private float Least(int on, int ground)
    {
        float least = 100f;
        for (int i = 0; i < TeamColorRules.PatternCount; i++) least = Mathf.Min(least, Contrast(Of(i, on), Of(i, ground)));
        return least;
    }

    [TsukimiTest]
    public void EveryPatternHasEveryRole()
    {
        Assert.AreEqual(TeamColorRules.PatternCount * TeamColorRules.RoleCount, table.Length);
        Color orange = Of(0, TeamColorRules.RoleSurface);
        Assert.AreEqual(249, Mathf.RoundToInt(orange.r * 255f));
        Assert.AreEqual(119, Mathf.RoundToInt(orange.g * 255f));
        Assert.AreEqual(9, Mathf.RoundToInt(orange.b * 255f));
    }

    [TsukimiTest]
    public void LettersCanBeReadInEveryPattern()
    {
        Assert.IsTrue(Least(TeamColorRules.RoleOnSurface, TeamColorRules.RoleSurface) >= 3f, "on the large areas");
        Assert.IsTrue(Least(TeamColorRules.RoleOnSurface, TeamColorRules.RoleStripe) >= 3f, "on their stripes");
        Assert.IsTrue(Least(TeamColorRules.RoleOnSide, TeamColorRules.RoleSide) >= 3f, "on the smaller areas");
        Assert.IsTrue(Least(TeamColorRules.RoleAccent, TeamColorRules.RolePanel) >= 3f, "the accent on the dark area");
        Assert.IsTrue(Least(TeamColorRules.RoleBandWord, TeamColorRules.RoleBandPeak) >= 3f, "on the LED bands");
        Assert.IsTrue(Least(TeamColorRules.RoleOnCloth, TeamColorRules.RoleCloth) >= 3f, "on the clothes");
        Assert.IsTrue(Least(TeamColorRules.RoleOnDarkCloth, TeamColorRules.RoleDarkCloth) >= 4.5f, "on the dark uniform");
        for (int i = 0; i < TeamColorRules.PatternCount; i++)
        {
            Assert.IsTrue(Contrast(Color.white, Of(i, TeamColorRules.RolePanel)) >= 3f, "a name on the dark area");
            Assert.IsTrue(Contrast(Color.white, Of(i, TeamColorRules.RoleRow)) >= 3f, "the pitcher's row");
        }
    }

    [TsukimiTest]
    public void BothTeamsColorsAreShown()
    {
        teamNames = null;
        Assert.IsTrue(Take(1, 16), "yellow at black");
        Assert.AreEqual(1, GetPattern(RosterRules.TeamAway));
        Assert.AreEqual(16, GetPattern(RosterRules.TeamHome));
        Assert.AreEqual(Of(1, TeamColorRules.RoleAccent).g, shown[TeamColorRules.RoleAccent].g);
        Assert.AreEqual(Of(16, TeamColorRules.RoleAccent).g, shown[TeamColorRules.RoleCount + TeamColorRules.RoleAccent].g);
        Assert.AreEqual(1f, _global[TeamColorRules.RoleCount + TeamColorRules.RoleRowQuiet].w, "known to the shaders");
        Assert.IsFalse(Take(1, 16), "nothing new");
        Assert.IsFalse(Take(-1, 16), "no pattern");
        Assert.AreEqual(1, GetPattern(RosterRules.TeamAway));
    }
}
