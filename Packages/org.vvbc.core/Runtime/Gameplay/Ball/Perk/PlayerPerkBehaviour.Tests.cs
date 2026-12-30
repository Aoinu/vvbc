using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

public partial class PlayerPerkBehaviour
{
    private static bool Near(float expected, float actual, float tolerance)
    {
        return Mathf.Abs(expected - actual) <= tolerance;
    }

    // The mound's control sigma (ReleasePlateMath.ControlSigma, tested with the mound):
    // sigma at score 0 x (1 - score / 100).
    private static float SigmaAt(float score, float sigmaAtZero)
    {
        return sigmaAtZero * (1f - score / 100f);
    }

    // An empty selection without instance rules (no bans, no grants); returns the rules the
    // runner wired, for the tests that use them.
    private PerkInstanceRulesBehaviour ResetForTest()
    {
        PerkInstanceRulesBehaviour rules = instanceRules;
        instanceRules = null;
        _selected = new int[PerkRules.MaxSelected];
        _count = 0;
        _revision = 0;
        _optOut = new int[PerkRules.MaxOptOut];
        _optOutCount = 0;
        _syncedPerks = new int[0];
        _syncedRevision = 0;
        _syncedOptOut = new int[0];
        _repertoireCount = PitchRepertoire.Initial(_repertoire);
        _syncedRepertoire = new int[0];
        _repertoireRestored = true;
        _repertoireDirty = false;
        Recalculate();
        return rules;
    }

    // Puts debuffs at the start of the selection without a commit (the revision stays) and
    // returns their count: points for the tests of other rules.
    private int Seed(int[] debuffs)
    {
        for (int i = 0; i < debuffs.Length; i++) _selected[_count + i] = debuffs[i];
        _count += debuffs.Length;
        Recalculate();
        return debuffs.Length;
    }

    // 17 pt of pitching and throwing debuffs, for batting, running and fielding tests.
    private int SeedPitchingDebuffs()
    {
        return Seed(new int[] { PerkCatalog.PitchSpeedDebuff, PerkCatalog.SpinDebuff, PerkCatalog.ControlDebuff,
            PerkCatalog.PitchRepertoireDebuff, PerkCatalog.ThrowSpeedDebuff });
    }

    // 22 pt of batting, running and fielding debuffs (no Sweet Spot), for pitching tests.
    private int SeedFieldDebuffs()
    {
        return Seed(new int[] { PerkCatalog.BattedBallSpeedDebuff, PerkCatalog.ContactRangeDebuff, PerkCatalog.MaxSpeedDebuff,
            PerkCatalog.AccelerationDebuff, PerkCatalog.CatchRadiusDebuff });
    }

    // ---- Catalog ----

    [TsukimiTest]
    public void CatalogIdsAreUniqueAndDescribed()
    {
        for (int i = 0; i < PerkCatalog.PerkCount; i++)
        {
            int id = PerkCatalog.IdAt(i);
            Assert.IsTrue(PerkCatalog.IsKnown(id), "every listed id is known");
            Assert.IsTrue(PerkCatalog.EffectCount(id) >= 1, "every perk has an effect");
            Assert.IsTrue(PerkCatalog.EffectAbility(id, 0) != PerkCatalog.AbilityNone);
            Assert.IsTrue(PerkCatalog.Description(id) != "", "described");
            Assert.IsTrue(PerkCatalog.EffectText(id) != "", "amount shown");
            Assert.AreEqual(PerkCatalog.IsImplemented(id), PerkCatalog.NotImplementedReason(id) == "", "a reason exactly when not implemented");
            for (int j = i + 1; j < PerkCatalog.PerkCount; j++)
                Assert.IsFalse(PerkCatalog.IdAt(j) == id, "ids are unique");
        }
        Assert.AreEqual(0, PerkCatalog.IdAt(PerkCatalog.PerkCount), "nothing past the end");
        Assert.IsFalse(PerkCatalog.IsKnown(0));
        Assert.IsFalse(PerkCatalog.IsKnown(1014));
        Assert.IsFalse(PerkCatalog.IsKnown(5001), "Pitch Fade I is retired");
        Assert.AreEqual("Homing III", PerkCatalog.Name(PerkCatalog.HomingIII));
        Assert.AreEqual("Max Speed Debuff", PerkCatalog.Name(PerkCatalog.MaxSpeedDebuff));
    }

    [TsukimiTest]
    public void ImplementedPerksAreTheConnectedSeries()
    {
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.Bunt));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.HomingII));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.PitchFade));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.LandingIndicator));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.MaxSpeedDebuff));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.JumpI));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.CatchRadiusIII));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.AccelerationI));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.AccelerationDebuff));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.PitchSpeedII));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.ThrowSpeedIII));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.SpinIII));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.ControlDebuff));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.BattedBallSpeedDebuff));
        Assert.IsTrue(PerkCatalog.IsImplemented(PerkCatalog.TimingI));
        Assert.IsFalse(PerkCatalog.IsImplemented(1014), "an unknown id is never selectable");
    }

    [TsukimiTest]
    public void NewBattingPerksAreCatalogued()
    {
        Assert.AreEqual(52, PerkCatalog.PerkCount, "32 before + 11 batting + 4 Pitch Repertoire + 4 Throw Speed - Pitch Fade I + Timing Tolerance II, III");
        int[] ids = { 1021, 1031, 1032, 1033, 1041, 1051, 1052, 1053, 1061, 1071, 1081, 1082, 1083 };
        for (int i = 0; i < ids.Length; i++)
        {
            Assert.IsTrue(PerkCatalog.IsKnown(ids[i]));
            Assert.AreEqual(PerkCatalog.CategoryBatting, PerkCatalog.Category(ids[i]));
        }
        Assert.AreEqual("Batted Ball Speed Debuff", PerkCatalog.Name(PerkCatalog.BattedBallSpeedDebuff));
        Assert.AreEqual("Sweet Spot Tolerance III", PerkCatalog.Name(PerkCatalog.SweetSpotIII));
        Assert.AreEqual("Contact Range I", PerkCatalog.Name(PerkCatalog.ContactRangeI));
        Assert.AreEqual("Timing Tolerance I", PerkCatalog.Name(PerkCatalog.TimingI));
        Assert.AreEqual(144f, PerkCatalog.EffectValue(PerkCatalog.BattedBallSpeedDebuff, 0));
        Assert.AreEqual(200f, PerkCatalog.EffectValue(PerkCatalog.BattedBallSpeedIII, 0));
        Assert.AreEqual(1.25f, PerkCatalog.EffectValue(PerkCatalog.SweetSpotDebuff, 0));
        Assert.AreEqual(0.70f, PerkCatalog.EffectValue(PerkCatalog.SweetSpotIII, 0));
        Assert.AreEqual(-2.0f, PerkCatalog.EffectValue(PerkCatalog.ContactRangeDebuff, 0));
        Assert.AreEqual(2.5f, PerkCatalog.EffectValue(PerkCatalog.ContactRangeI, 0));
        Assert.AreEqual(3, PerkCatalog.EffectCount(PerkCatalog.TimingI));
        Assert.AreEqual(60f, PerkCatalog.EffectValue(PerkCatalog.TimingI, 0));
        Assert.AreEqual(45f, PerkCatalog.EffectValue(PerkCatalog.TimingI, 1));
        // Timing Tolerance I-III: the same yaw tolerances, a timing window of 10 / 20 / 30 ms.
        int[] timing = { PerkCatalog.TimingI, PerkCatalog.TimingII, PerkCatalog.TimingIII };
        for (int i = 0; i < timing.Length; i++)
        {
            Assert.AreEqual(PerkCatalog.GroupTiming, PerkCatalog.Group(timing[i]));
            Assert.AreEqual(i + 1, PerkCatalog.Tier(timing[i]));
            Assert.AreEqual(3, PerkCatalog.EffectCount(timing[i]));
            Assert.AreEqual(PerkCatalog.AbilityTimingEarly, PerkCatalog.EffectAbility(timing[i], 0));
            Assert.AreEqual(PerkCatalog.AbilityTimingLate, PerkCatalog.EffectAbility(timing[i], 1));
            Assert.AreEqual(PerkCatalog.AbilityTimingWindow, PerkCatalog.EffectAbility(timing[i], 2));
            Assert.AreEqual(60f, PerkCatalog.EffectValue(timing[i], 0));
            Assert.AreEqual(45f, PerkCatalog.EffectValue(timing[i], 1));
            Assert.AreEqual(10f * (i + 1), PerkCatalog.EffectValue(timing[i], 2));
        }
        Assert.AreEqual("Timing Tolerance III", PerkCatalog.Name(PerkCatalog.TimingIII));
        Assert.AreEqual(PerkCatalog.KindLevel, PerkCatalog.AbilityKind(PerkCatalog.AbilityTimingWindow));
        Assert.AreEqual(0f, PerkCatalog.Standard(PerkCatalog.AbilityTimingWindow), "no window without the perk");
        Assert.AreEqual(-3, PerkCatalog.Points(PerkCatalog.TimingI));
        Assert.AreEqual(-6, PerkCatalog.Points(PerkCatalog.TimingII));
        Assert.AreEqual(-11, PerkCatalog.Points(PerkCatalog.TimingIII));
        Assert.IsFalse(PerkCatalog.IsDebuff(PerkCatalog.TimingII), "the series has no debuff");
        // Every buff/debuff pair of the new series excludes each other; the series combine.
        Assert.IsTrue(PerkRules.OppositeOnSameAbility(PerkCatalog.BattedBallSpeedDebuff, PerkCatalog.BattedBallSpeedII));
        Assert.IsTrue(PerkRules.OppositeOnSameAbility(PerkCatalog.SweetSpotDebuff, PerkCatalog.SweetSpotI));
        Assert.IsTrue(PerkRules.OppositeOnSameAbility(PerkCatalog.ContactRangeDebuff, PerkCatalog.ContactRangeI));
        Assert.IsFalse(PerkRules.OppositeOnSameAbility(PerkCatalog.BattedBallSpeedDebuff, PerkCatalog.SweetSpotI));
        Assert.IsFalse(PerkRules.OppositeOnSameAbility(PerkCatalog.ContactRangeDebuff, PerkCatalog.TimingI));
    }

    [TsukimiTest]
    public void BallSpeedIsSplitIntoPitchAndThrowSpeed()
    {
        Assert.AreEqual("Pitch Speed III", PerkCatalog.Name(PerkCatalog.PitchSpeedIII));
        Assert.AreEqual("Throw Speed Debuff", PerkCatalog.Name(PerkCatalog.ThrowSpeedDebuff));
        Assert.AreEqual(PerkCatalog.CategoryPitching, PerkCatalog.Category(PerkCatalog.PitchSpeedI));
        Assert.AreEqual(PerkCatalog.CategoryFielding, PerkCatalog.Category(PerkCatalog.ThrowSpeedI));
        Assert.AreEqual(1, PerkCatalog.EffectCount(PerkCatalog.PitchSpeedI));
        Assert.AreEqual(1, PerkCatalog.EffectCount(PerkCatalog.ThrowSpeedI));
        Assert.AreEqual(PerkCatalog.AbilityPitchSpeedCap, PerkCatalog.EffectAbility(PerkCatalog.PitchSpeedII, 0));
        Assert.AreEqual(PerkCatalog.AbilityThrowSpeedCap, PerkCatalog.EffectAbility(PerkCatalog.ThrowSpeedII, 0));
        float[] pitch = { 105f, 140f, 150f, 160f };
        float[] throws = { 90f, 135f, 145f, 155f };
        int[] pitchIds = { PerkCatalog.PitchSpeedDebuff, PerkCatalog.PitchSpeedI, PerkCatalog.PitchSpeedII, PerkCatalog.PitchSpeedIII };
        int[] throwIds = { PerkCatalog.ThrowSpeedDebuff, PerkCatalog.ThrowSpeedI, PerkCatalog.ThrowSpeedII, PerkCatalog.ThrowSpeedIII };
        for (int i = 0; i < 4; i++)
        {
            Assert.AreEqual(pitch[i], PerkCatalog.EffectValue(pitchIds[i], 0));
            Assert.AreEqual(throws[i], PerkCatalog.EffectValue(throwIds[i], 0));
        }
        Assert.IsFalse(PerkRules.OppositeOnSameAbility(PerkCatalog.PitchSpeedIII, PerkCatalog.ThrowSpeedDebuff), "the two series combine");
        Assert.IsTrue(PerkRules.OppositeOnSameAbility(PerkCatalog.ThrowSpeedI, PerkCatalog.ThrowSpeedDebuff));
    }

    [TsukimiTest]
    public void PitchFadeHasOneStage()
    {
        Assert.AreEqual("Pitch Fade", PerkCatalog.Name(PerkCatalog.PitchFade));
        Assert.AreEqual(0, PerkCatalog.Tier(PerkCatalog.PitchFade));
        Assert.AreEqual(2f, PerkCatalog.EffectValue(PerkCatalog.PitchFade, 0), "the former Fade II: 4 rings");
        int[] received = { 5001, PerkCatalog.PitchFade };
        Assert.AreEqual(PerkRules.UnknownPerk, PerkRules.Validate(received, 2, null), "a received 5001 is an unknown id");
        Assert.AreEqual(5001, PerkRules.InvalidPerk(received, 2, null, PerkRules.UnknownPerk));
    }

    [TsukimiTest]
    public void PointsFollowTheCostTable()
    {
        int earned = 0;
        int debuffs = 0;
        for (int i = 0; i < PerkCatalog.PerkCount; i++)
        {
            int id = PerkCatalog.IdAt(i);
            int points = PerkCatalog.Points(id);
            if (PerkCatalog.IsDebuff(id))
            {
                Assert.IsTrue(points > 0, PerkCatalog.Name(id) + " earns points");
                earned += points;
                debuffs++;
            }
            else Assert.IsTrue(points < 0, PerkCatalog.Name(id) + " spends points");
        }
        Assert.AreEqual(11, debuffs);
        Assert.AreEqual(43, earned, "all debuffs together (perk-build.md 2.3)");
        Assert.AreEqual(-24, PerkCatalog.Points(PerkCatalog.PitchSpeedIII));
        Assert.AreEqual(-11, PerkCatalog.Points(PerkCatalog.ControlII));
        Assert.AreEqual(-14, PerkCatalog.Points(PerkCatalog.HomingIII));
        Assert.AreEqual(-12, PerkCatalog.Points(PerkCatalog.MaxSpeedIII));
        Assert.AreEqual(-10, PerkCatalog.Points(PerkCatalog.AccelerationIII));
        Assert.AreEqual(2, PerkCatalog.Points(PerkCatalog.ThrowSpeedDebuff));
        Assert.AreEqual(-2, PerkCatalog.Points(PerkCatalog.PitchFade));
        Assert.AreEqual(-1, PerkCatalog.Points(PerkCatalog.LandingIndicator));
        Assert.AreEqual(0, PerkCatalog.Points(9999));
    }

    [TsukimiTest]
    public void SeriesJoinBuffsAndTheirDebuff()
    {
        Assert.AreEqual(PerkCatalog.GroupCatchRadius, PerkCatalog.Series(PerkCatalog.CatchRadiusDebuff));
        Assert.AreEqual(PerkCatalog.GroupCatchRadius, PerkCatalog.Series(PerkCatalog.CatchRadiusII));
        Assert.AreEqual(PerkCatalog.GroupThrowSpeed, PerkCatalog.Series(PerkCatalog.ThrowSpeedDebuff));
        Assert.AreEqual(PerkCatalog.GroupHoming, PerkCatalog.Series(PerkCatalog.HomingI));
        Assert.IsTrue(PerkCatalog.IsSeries(PerkCatalog.GroupPitchFade));
        Assert.IsFalse(PerkCatalog.IsSeries(PerkCatalog.GroupCatchRadiusDebuff), "a debuff group is not a series id");
        Assert.IsFalse(PerkCatalog.IsSeries(0));
        for (int i = 0; i < PerkCatalog.PerkCount; i++)
            Assert.IsTrue(PerkCatalog.IsSeries(PerkCatalog.Series(PerkCatalog.IdAt(i))), "every perk has a series");
    }

    [TsukimiTest]
    public void ResolvedValuesUseTheStandardWithoutAPerk()
    {
        Mimic.Join();
        ResetForTest();
        Assert.AreEqual(120f, GetValueOrStandard(PerkCatalog.AbilityPitchSpeedCap));
        Assert.AreEqual(120f, GetValueOrStandard(PerkCatalog.AbilityThrowSpeedCap));
        Assert.AreEqual(162f, GetValueOrStandard(PerkCatalog.AbilityBattedBallSpeed));
        Assert.AreEqual(1f, GetValueOrStandard(PerkCatalog.AbilitySweetSpot));
        Assert.AreEqual(0f, GetValueOrStandard(PerkCatalog.AbilityContactRange));
        Assert.AreEqual(0, GetStage(PerkCatalog.AbilitySpin));
        Assert.IsTrue(Near(0.90f, GetControlSigmaAtZero(), 0.0001f));
        SeedFieldDebuffs();
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.PitchSpeedDebuff));
        Assert.AreEqual(105f, GetValueOrStandard(PerkCatalog.AbilityPitchSpeedCap));
        Assert.AreEqual(120f, GetValueOrStandard(PerkCatalog.AbilityThrowSpeedCap), "the pitch perk leaves the throw");
        Assert.AreEqual(PerkRules.Ok, TryRemovePerk(PerkCatalog.PitchSpeedDebuff));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.ThrowSpeedDebuff));
        Assert.AreEqual(90f, GetValueOrStandard(PerkCatalog.AbilityThrowSpeedCap));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.PitchSpeedI));
        Assert.AreEqual(140f, GetValueOrStandard(PerkCatalog.AbilityPitchSpeedCap));
        Assert.AreEqual(90f, GetValueOrStandard(PerkCatalog.AbilityThrowSpeedCap));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.SpinDebuff));
        Assert.AreEqual(-1, GetStage(PerkCatalog.AbilitySpin));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.ControlI));
        Assert.AreEqual(1, GetStage(PerkCatalog.AbilityControl));
        Assert.IsTrue(Near(0.60f, GetControlSigmaAtZero(), 0.0001f));
        Assert.IsTrue(Near(0.09f, SigmaAt(85f, GetControlSigmaAtZero()), 0.0001f), "9 cm at score 85");
        controlSigmaAtZeroI = 0.25f;
        Assert.IsTrue(Near(0.25f, GetControlSigmaAtZero(), 0.0001f), "the Inspector value is used");
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.SweetSpotII));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.TimingI));
        Assert.AreEqual(0.80f, GetValueOrStandard(PerkCatalog.AbilitySweetSpot));
        Assert.AreEqual(60f, GetValueOrStandard(PerkCatalog.AbilityTimingEarly));
        Assert.AreEqual(45f, GetValueOrStandard(PerkCatalog.AbilityTimingLate));
        Assert.AreEqual(10f, GetValueOrStandard(PerkCatalog.AbilityTimingWindow));
        _ClearPerks();
        Assert.AreEqual(0f, GetValueOrStandard(PerkCatalog.AbilityTimingWindow));
        Assert.AreEqual(120f, GetValueOrStandard(PerkCatalog.AbilityPitchSpeedCap), "clear returns to the standard");
        Assert.AreEqual(0, GetStage(PerkCatalog.AbilityControl));
    }

    [TsukimiTest]
    public void ControlSigmaAtScore85MatchesTheDesign()
    {
        Assert.IsTrue(Near(0.195f, SigmaAt(85f, PerkCatalog.ControlSigmaAtZero(-1)), 0.0001f));
        Assert.IsTrue(Near(0.135f, SigmaAt(85f, PerkCatalog.ControlSigmaAtZero(0)), 0.0001f));
        Assert.IsTrue(Near(0.090f, SigmaAt(85f, PerkCatalog.ControlSigmaAtZero(1)), 0.0001f));
        Assert.IsTrue(Near(0.060f, SigmaAt(85f, PerkCatalog.ControlSigmaAtZero(2)), 0.0001f));
        Assert.IsTrue(Near(0.027f, SigmaAt(85f, PerkCatalog.ControlSigmaAtZero(3)), 0.0001f));
        Assert.AreEqual(0f, SigmaAt(100f, PerkCatalog.ControlSigmaAtZero(-1)), "an ideal release has no error");
        Assert.IsTrue(Near(1.30f, SigmaAt(0f, PerkCatalog.ControlSigmaAtZero(-1)), 0.0001f));
        Assert.IsTrue(Near(0.45f, SigmaAt(50f, PerkCatalog.ControlSigmaAtZero(0)), 0.0001f));
    }

    // ---- Selection rules ----

    [TsukimiTest]
    public void AddAndRemoveAPerk()
    {
        Mimic.Join();
        ResetForTest();
        int bank = SeedPitchingDebuffs();
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.HomingI));
        Assert.IsTrue(HasPerk(PerkCatalog.HomingI));
        Assert.AreEqual(bank + 1, GetSelectedCount());
        Assert.AreEqual(1, GetRevision());
        Assert.AreEqual(PerkRules.Ok, TryRemovePerk(PerkCatalog.HomingI));
        Assert.IsFalse(HasPerk(PerkCatalog.HomingI));
        Assert.AreEqual(bank, GetSelectedCount());
        Assert.AreEqual(PerkRules.NotSelected, TryRemovePerk(PerkCatalog.HomingI));
        Assert.AreEqual(2, GetRevision(), "a rejected removal does not commit");
    }

    [TsukimiTest]
    public void ReplaceChangesAStageInOneCommit()
    {
        Mimic.Join();
        ResetForTest();
        int bank = SeedPitchingDebuffs() + Seed(new int[] { PerkCatalog.BattedBallSpeedDebuff });
        TryAddPerk(PerkCatalog.Bunt);
        TryAddPerk(PerkCatalog.MaxSpeedI);
        Assert.AreEqual(2, GetRevision());
        Assert.AreEqual(PerkRules.Ok, TryReplacePerk(PerkCatalog.MaxSpeedI, PerkCatalog.MaxSpeedIII), "22 - 4 - 14 >= 0: only the difference is paid");
        Assert.AreEqual(3, GetRevision(), "one commit for the swap");
        Assert.AreEqual(bank + 2, GetSelectedCount());
        Assert.AreEqual(PerkCatalog.MaxSpeedIII, GetSelectedPerk(bank + 1), "in the old perk's place");
        Assert.AreEqual(PerkRules.Ok, TryReplacePerk(PerkCatalog.MaxSpeedIII, PerkCatalog.MaxSpeedDebuff), "a buff swaps for its own debuff");
        Assert.IsTrue(HasPerk(PerkCatalog.MaxSpeedDebuff));
        Assert.IsFalse(HasPerk(PerkCatalog.MaxSpeedIII));
        Assert.AreEqual(7.5f / 8f, GetFactor(PerkCatalog.AbilityMaxSpeed), "abilities follow the swap");
    }

    [TsukimiTest]
    public void RejectedReplaceChangesNothing()
    {
        Mimic.Join();
        ResetForTest();
        SeedPitchingDebuffs();
        TryAddPerk(PerkCatalog.HomingI);
        TryAddPerk(PerkCatalog.CatchRadiusII);
        Assert.AreEqual(PerkRules.NotSelected, TryReplacePerk(PerkCatalog.HomingII, PerkCatalog.HomingIII));
        Assert.AreEqual(PerkRules.Duplicate, TryReplacePerk(PerkCatalog.HomingI, PerkCatalog.HomingI));
        Assert.AreEqual(PerkRules.SeriesConflict, TryReplacePerk(PerkCatalog.HomingI, PerkCatalog.CatchRadiusI),
            "the new perk is checked against the rest of the selection");
        Assert.AreEqual(PerkRules.UnknownPerk, TryReplacePerk(PerkCatalog.HomingI, 9999));
        Assert.AreEqual(2, GetRevision());
        Assert.IsTrue(HasPerk(PerkCatalog.HomingI));
        Assert.IsTrue(HasPerk(PerkCatalog.CatchRadiusII));
    }

    [TsukimiTest]
    public void DuplicateIsRejected()
    {
        Mimic.Join();
        ResetForTest();
        int bank = SeedPitchingDebuffs();
        TryAddPerk(PerkCatalog.Bunt);
        Assert.AreEqual(PerkRules.Duplicate, TryAddPerk(PerkCatalog.Bunt));
        Assert.AreEqual(bank + 1, GetSelectedCount());
        Assert.AreEqual(1, GetRevision());
    }

    [TsukimiTest]
    public void StagesOfOneSeriesExcludeEachOther()
    {
        Mimic.Join();
        ResetForTest();
        int bank = SeedPitchingDebuffs();
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.HomingII));
        Assert.AreEqual(PerkRules.SeriesConflict, TryAddPerk(PerkCatalog.HomingI));
        Assert.AreEqual(PerkRules.SeriesConflict, TryAddPerk(PerkCatalog.HomingIII));
        Assert.AreEqual(PerkCatalog.HomingII, ConflictingPerk(PerkCatalog.HomingIII));
        Assert.AreEqual("Cannot add Homing III: it conflicts with Homing II (same series).",
            PerkRules.ResultText(PerkRules.SeriesConflict, PerkCatalog.HomingIII, PerkCatalog.HomingII));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.PitchFade));
        Assert.AreEqual(PerkRules.Duplicate, TryAddPerk(PerkCatalog.PitchFade));
        Assert.AreEqual(bank + 2, GetSelectedCount());
        Assert.AreEqual(PerkCatalog.HomingII, GetSelectedPerk(bank), "the existing selection is kept");
        Assert.AreEqual(PerkCatalog.PitchFade, GetSelectedPerk(bank + 1));
    }

    [TsukimiTest]
    public void BuffAndDebuffOfOneAbilityExcludeEachOther()
    {
        Mimic.Join();
        ResetForTest();
        int bank = SeedPitchingDebuffs();
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.MaxSpeedI));
        Assert.AreEqual(PerkRules.BuffDebuffConflict, TryAddPerk(PerkCatalog.MaxSpeedDebuff));
        Assert.AreEqual(PerkCatalog.MaxSpeedI, ConflictingPerk(PerkCatalog.MaxSpeedDebuff));
        Assert.AreEqual(PerkRules.Ok, TryRemovePerk(PerkCatalog.MaxSpeedI));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.CatchRadiusDebuff));
        Assert.AreEqual(PerkRules.BuffDebuffConflict, TryAddPerk(PerkCatalog.CatchRadiusII));
        Assert.AreEqual(bank + 1, GetSelectedCount(), "the rejected add changed nothing");
        Assert.IsTrue(HasPerk(PerkCatalog.CatchRadiusDebuff), "and removed nothing");
    }

    [TsukimiTest]
    public void BuffAndDebuffOfDifferentAbilitiesCombine()
    {
        Mimic.Join();
        ResetForTest();
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.MaxSpeedDebuff));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.SweetSpotDebuff));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.CatchRadiusI), "9 pt earned, 3 spent");
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.JumpI), "1 pt spent");
        Assert.AreEqual(4, GetSelectedCount());
        Assert.AreEqual(5, GetBalance());
    }

    [TsukimiTest]
    public void PerksOfSeveralAbilitiesConflictOnAnyOfThem()
    {
        // Acceleration changes the acceleration and the initial speed; either one is enough.
        Assert.IsTrue(PerkRules.OppositeOnSameAbility(PerkCatalog.AccelerationI, PerkCatalog.AccelerationDebuff));
        Assert.IsTrue(PerkRules.OppositeOnSameAbility(PerkCatalog.MaxSpeedDebuff, PerkCatalog.MaxSpeedIII));
        Assert.IsFalse(PerkRules.OppositeOnSameAbility(PerkCatalog.AccelerationI, PerkCatalog.AccelerationII), "same sign");
        Assert.IsFalse(PerkRules.OppositeOnSameAbility(PerkCatalog.PitchSpeedDebuff, PerkCatalog.SpinI), "no shared ability");
        Assert.IsFalse(PerkRules.OppositeOnSameAbility(PerkCatalog.MaxSpeedDebuff, PerkCatalog.CatchRadiusI));
        Assert.AreEqual(2, PerkCatalog.EffectCount(PerkCatalog.AccelerationI));
        Assert.AreEqual(PerkCatalog.AbilityInitialSpeed, PerkCatalog.EffectAbility(PerkCatalog.AccelerationI, 1));
    }

    [TsukimiTest]
    public void RunningPerksCombineAcrossSeries()
    {
        Mimic.Join();
        ResetForTest();
        int bank = SeedPitchingDebuffs();
        // Acceleration and its debuff share both abilities; one stage per series.
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.AccelerationI));
        Assert.AreEqual(PerkRules.BuffDebuffConflict, TryAddPerk(PerkCatalog.AccelerationDebuff));
        Assert.AreEqual(PerkRules.SeriesConflict, TryAddPerk(PerkCatalog.AccelerationIII));
        // The Max Speed Debuff caps the initial speed but changes no ability an Acceleration buff
        // raises, so the two go together; Max Speed buffs still conflict with it.
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.MaxSpeedDebuff));
        Assert.IsFalse(PerkRules.OppositeOnSameAbility(PerkCatalog.MaxSpeedDebuff, PerkCatalog.AccelerationIII));
        Assert.IsTrue(PerkRules.OppositeOnSameAbility(PerkCatalog.MaxSpeedDebuff, PerkCatalog.MaxSpeedI));
        Assert.IsTrue(PerkRules.OppositeOnSameAbility(PerkCatalog.AccelerationDebuff, PerkCatalog.AccelerationII));
        Assert.AreEqual(bank + 2, GetSelectedCount());
        Assert.IsTrue(HasEffect(PerkCatalog.AbilityInitialSpeedCap));
        Assert.AreEqual(2f, GetEffectValue(PerkCatalog.AbilityInitialSpeedCap));
        Assert.IsTrue(Near(3.2f / 3f, GetFactor(PerkCatalog.AbilityInitialSpeed), 0.0001f));
        Assert.IsTrue(Near(1.1f, GetFactor(PerkCatalog.AbilityAcceleration), 0.0001f));
        Assert.IsTrue(Near(7.5f / 8f, GetFactor(PerkCatalog.AbilityMaxSpeed), 0.0001f));
    }

    [TsukimiTest(maxSteps: 5000000)]
    public void FourBuffSlotsAndDebuffsWithoutSlots()
    {
        Mimic.Join();
        ResetForTest();
        int[] debuffs = { PerkCatalog.PitchSpeedDebuff, PerkCatalog.SpinDebuff, PerkCatalog.ControlDebuff, PerkCatalog.PitchRepertoireDebuff,
            PerkCatalog.ThrowSpeedDebuff, PerkCatalog.BattedBallSpeedDebuff, PerkCatalog.SweetSpotDebuff, PerkCatalog.ContactRangeDebuff,
            PerkCatalog.MaxSpeedDebuff, PerkCatalog.AccelerationDebuff, PerkCatalog.CatchRadiusDebuff };
        for (int i = 0; i < debuffs.Length; i++) Assert.AreEqual(PerkRules.Ok, TryAddPerk(debuffs[i]), "debuffs use no slot");
        Assert.AreEqual(43, GetBalance());
        Assert.AreEqual(0, GetBuffCount());
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.Bunt));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.HomingIII));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.PitchFade));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.LandingIndicator));
        Assert.AreEqual(4, GetBuffCount());
        Assert.AreEqual(25, GetBalance(), "43 - 1 - 14 - 2 - 1");
        int revision = GetRevision();
        Assert.AreEqual(PerkRules.SlotsFull, TryAddPerk(PerkCatalog.JumpI), "points left, no slot");
        Assert.AreEqual(revision, GetRevision(), "a rejection commits nothing");
        Assert.AreEqual("Cannot add Jump I: all 4 buff slots are used.", PerkRules.ResultText(PerkRules.SlotsFull, PerkCatalog.JumpI, 0));
        Assert.AreEqual(PerkRules.Ok, TryReplacePerk(PerkCatalog.Bunt, PerkCatalog.JumpI), "a swap keeps the slot count");
        Assert.AreEqual(43, GetEarnedPoints());
        Assert.AreEqual(18, GetSpentPoints());
        Assert.IsTrue(PerkRules.IsValidSelection(_selected, _count));
    }

    [TsukimiTest]
    public void GoingOverTheBudgetMakesTheBuildInvalid()
    {
        // Issue #52: a buff can be chosen first; the build is not in force until it fits.
        Mimic.Join();
        ResetForTest();
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.HomingIII), "a buff first, from 0 pt");
        Assert.AreEqual(1, GetRevision());
        Assert.IsFalse(IsBuildValid());
        Assert.AreEqual(PerkRules.InsufficientPoints, GetValidity());
        Assert.AreEqual("BUILD INVALID: over budget by 14 pt", GetInvalidText());
        Assert.AreEqual(0, GetEffectivePaidCount(), "nothing paid is in force");
        Assert.AreEqual(0f, GetHomingRate());
        Assert.AreEqual(14, GetSpentPoints());
        Assert.AreEqual(0, GetEarnedPoints());
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.MaxSpeedDebuff));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.BattedBallSpeedDebuff));
        Assert.IsFalse(IsBuildValid(), "10 of 14 pt");
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.AccelerationDebuff));
        Assert.IsTrue(IsBuildValid(), "14 of 14 pt: every selected perk is in force");
        Assert.AreEqual("", GetInvalidText());
        Assert.AreEqual(4, GetEffectivePaidCount());
        Assert.IsTrue(GetHomingRate() > 0.5f);
        Assert.AreEqual(PerkRules.Ok, TryRemovePerk(PerkCatalog.AccelerationDebuff), "removing a debuff that pays is allowed");
        Assert.AreEqual("BUILD INVALID: over budget by 4 pt", GetInvalidText());
        Assert.AreEqual(0f, GetHomingRate());
        Assert.AreEqual(4, PerkRules.SlotLimit, "the slot limit is a code constant");
    }

    [TsukimiTest]
    public void RejectionsFollowTheDesignOrder()
    {
        int[] none = new int[0];
        int[] banned = { PerkCatalog.HomingI, PerkCatalog.SpinDebuff };
        int[] full = { PerkCatalog.HomingI, PerkCatalog.Bunt, PerkCatalog.JumpI, PerkCatalog.PitchFade, PerkCatalog.LandingIndicator };
        Assert.AreEqual(PerkRules.UnknownPerk, PerkRules.CheckAdd(none, 0, 9999, banned));
        Assert.AreEqual(PerkRules.Banned, PerkRules.CheckAdd(full, 1, PerkCatalog.HomingI, banned), "banned comes before duplicate");
        Assert.AreEqual(PerkRules.Banned, PerkRules.CheckAdd(none, 0, PerkCatalog.SpinDebuff, banned), "a debuff can be banned");
        Assert.AreEqual(PerkRules.Duplicate, PerkRules.CheckAdd(full, 4, PerkCatalog.Bunt, none), "duplicate before slots");
        Assert.AreEqual(PerkRules.SeriesConflict, PerkRules.CheckAdd(full, 4, PerkCatalog.HomingII, none));
        Assert.AreEqual(PerkRules.SlotsFull, PerkRules.CheckAdd(full, 4, PerkCatalog.TimingI, none), "slots before points");
        Assert.AreEqual(PerkRules.Ok, PerkRules.CheckAdd(full, 3, PerkCatalog.TimingI, none), "points are not checked on add (issue #52)");
        Assert.AreEqual(PerkRules.Ok, PerkRules.CheckAdd(full, 4, PerkCatalog.MaxSpeedDebuff, none), "a debuff needs no slot");
        Assert.AreEqual("Pitch Speed II is banned in this instance.", PerkRules.ResultText(PerkRules.Banned, PerkCatalog.PitchSpeedII, 0));
    }

    [TsukimiTest]
    public void CombinationTableOfTheDesignHolds()
    {
        // perk-build.md 2.4: the most points a combination can use is every debuff except those of
        // its own abilities.
        int[] selection = new int[PerkRules.MaxSelected];
        int[] others = { PerkCatalog.SpinDebuff, PerkCatalog.PitchRepertoireDebuff, PerkCatalog.ThrowSpeedDebuff,
            PerkCatalog.BattedBallSpeedDebuff, PerkCatalog.SweetSpotDebuff, PerkCatalog.ContactRangeDebuff,
            PerkCatalog.MaxSpeedDebuff, PerkCatalog.AccelerationDebuff, PerkCatalog.CatchRadiusDebuff };
        for (int i = 0; i < others.Length; i++) selection[i] = others[i];
        Assert.AreEqual(34, PerkRules.Balance(selection, others.Length));
        selection[others.Length] = PerkCatalog.PitchSpeedIII;
        selection[others.Length + 1] = PerkCatalog.ControlII;
        Assert.AreEqual(PerkRules.InsufficientPoints, PerkRules.Validate(selection, others.Length + 2, null),
            "Pitch Speed III + Control II: 35 > 34");
        selection[others.Length + 1] = PerkCatalog.ControlI;
        Assert.AreEqual(PerkRules.Ok, PerkRules.Validate(selection, others.Length + 2, null), "Control I: 29 <= 34");
    }

    [TsukimiTest]
    public void ValidateJudgesTheWholeSelection()
    {
        int[] banned = { PerkCatalog.PitchSpeedII };
        int[] ids = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.SpinDebuff, PerkCatalog.PitchSpeedII, PerkCatalog.HomingI };
        Assert.AreEqual(PerkRules.Banned, PerkRules.Validate(ids, 4, banned), "banned comes before the budget");
        Assert.AreEqual(PerkCatalog.PitchSpeedII, PerkRules.InvalidPerk(ids, 4, banned, PerkRules.Banned));
        Assert.AreEqual("BUILD INVALID: Pitch Speed II is banned", PerkRules.InvalidText(PerkRules.Banned, PerkCatalog.PitchSpeedII, -12));
        Assert.AreEqual(PerkRules.InsufficientPoints, PerkRules.Validate(ids, 4, null), "8 - 14 - 3 < 0");
        Assert.AreEqual(PerkRules.Ok, PerkRules.Validate(ids, 2, banned), "the debuffs alone");
        int[] twice = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.MaxSpeedDebuff };
        Assert.AreEqual(PerkRules.Duplicate, PerkRules.Validate(twice, 2, null));
        int[] stages = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.HomingI, PerkCatalog.HomingII };
        Assert.AreEqual(PerkRules.SeriesConflict, PerkRules.Validate(stages, 3, null));
        Assert.AreEqual(PerkCatalog.HomingII, PerkRules.InvalidPerk(stages, 3, null, PerkRules.SeriesConflict));
        int[] opposite = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.MaxSpeedI };
        Assert.AreEqual(PerkRules.BuffDebuffConflict, PerkRules.Validate(opposite, 2, null));
        int[] unknown = { PerkCatalog.MaxSpeedDebuff, 9999 };
        Assert.AreEqual(PerkRules.UnknownPerk, PerkRules.Validate(unknown, 2, null));
        Assert.AreEqual(9999, PerkRules.InvalidPerk(unknown, 2, null, PerkRules.UnknownPerk));
        int[] five = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.AccelerationDebuff, PerkCatalog.CatchRadiusDebuff, PerkCatalog.SpinDebuff,
            PerkCatalog.ControlDebuff, PerkCatalog.Bunt, PerkCatalog.JumpI, PerkCatalog.PitchFade, PerkCatalog.LandingIndicator, PerkCatalog.TimingI };
        Assert.AreEqual(PerkRules.SlotsFull, PerkRules.Validate(five, 10, null), "five buffs");
        Assert.AreEqual("BUILD INVALID: more than 4 buffs", PerkRules.InvalidText(PerkRules.SlotsFull, 0, 0));
        Assert.AreEqual(PerkRules.Ok, PerkRules.Validate(five, 0, banned), "an empty build is valid");
        Assert.AreEqual("", PerkRules.InvalidText(PerkRules.Ok, 0, 0));
    }

    [TsukimiTest]
    public void UnknownPerksAreRejected()
    {
        Mimic.Join();
        ResetForTest();
        Assert.AreEqual(PerkRules.UnknownPerk, TryAddPerk(42));
        Assert.AreEqual(PerkRules.UnknownPerk, TryAddPerk(1022), "a gap between ids is no perk");
        Assert.AreEqual(0, GetSelectedCount());
        Assert.AreEqual(0, GetRevision());
    }

    [TsukimiTest]
    public void ClearAllEmptiesAndCommitsOnce()
    {
        Mimic.Join();
        ResetForTest();
        SeedPitchingDebuffs();
        TryAddPerk(PerkCatalog.HomingI);
        TryAddPerk(PerkCatalog.MaxSpeedII);
        Assert.AreEqual(PerkRules.Ok, _ClearPerks());
        Assert.AreEqual(0, GetSelectedCount());
        Assert.AreEqual(3, GetRevision());
        Assert.AreEqual(PerkRules.Ok, _ClearPerks());
        Assert.AreEqual(3, GetRevision(), "clearing an empty selection changes nothing");
        Assert.AreEqual(1f, GetFactor(PerkCatalog.AbilityMaxSpeed));
        Assert.AreEqual(0f, GetHomingRate());
    }

    // ---- Ability values ----

    [TsukimiTest]
    public void NoPerkKeepsTheBase()
    {
        Mimic.Join();
        ResetForTest();
        for (int ability = 1; ability <= PerkCatalog.AbilityCount; ability++)
        {
            Assert.AreEqual(1f, GetFactor(ability));
            Assert.AreEqual(0f, GetEffectValue(ability));
            Assert.IsFalse(HasEffect(ability));
        }
        Assert.AreEqual(0, GetFadeLevel());
        Assert.IsFalse(IsFlagOn(PerkCatalog.AbilityBunt));
    }

    [TsukimiTest]
    public void BuffAndDebuffGiveTheDesignValuesFromTheStandard()
    {
        Mimic.Join();
        ResetForTest();
        SeedPitchingDebuffs();
        TryAddPerk(PerkCatalog.MaxSpeedI);
        Assert.IsTrue(Near(8.9f, PerkStats.ApplyFactor(8f, GetFactor(PerkCatalog.AbilityMaxSpeed)), 0.0001f));
        TryRemovePerk(PerkCatalog.MaxSpeedI);
        TryAddPerk(PerkCatalog.MaxSpeedIII);
        Assert.IsTrue(Near(9.9f, PerkStats.ApplyFactor(8f, GetFactor(PerkCatalog.AbilityMaxSpeed)), 0.0001f));
        TryRemovePerk(PerkCatalog.MaxSpeedIII);
        TryAddPerk(PerkCatalog.MaxSpeedDebuff);
        Assert.IsTrue(Near(7.5f, PerkStats.ApplyFactor(8f, GetFactor(PerkCatalog.AbilityMaxSpeed)), 0.0001f));
        Assert.IsTrue(Near(-0.0625f, GetModifier(PerkCatalog.AbilityMaxSpeed), 0.0001f));
        TryRemovePerk(PerkCatalog.MaxSpeedDebuff);
        // Acceleration: x0.8 / x1.4 on the base (design 8 / 14 on a standard of 10) and the
        // initial speed 2.0 / 3.6 on a 3.0 standard.
        TryAddPerk(PerkCatalog.AccelerationDebuff);
        Assert.IsTrue(Near(0.8f, GetFactor(PerkCatalog.AbilityAcceleration), 0.0001f));
        Assert.IsTrue(Near(2.0f, PerkStats.ApplyFactor(3f, GetFactor(PerkCatalog.AbilityInitialSpeed)), 0.0001f));
        TryRemovePerk(PerkCatalog.AccelerationDebuff);
        TryAddPerk(PerkCatalog.AccelerationIII);
        Assert.IsTrue(Near(1.4f, GetFactor(PerkCatalog.AbilityAcceleration), 0.0001f));
        Assert.IsTrue(Near(3.6f, PerkStats.ApplyFactor(3f, GetFactor(PerkCatalog.AbilityInitialSpeed)), 0.0001f));
        TryRemovePerk(PerkCatalog.AccelerationIII);
        TryAddPerk(PerkCatalog.CatchRadiusII);
        Assert.IsTrue(Near(0.24f, PerkStats.ApplyFactor(0.18f, GetFactor(PerkCatalog.AbilityCatchRadius)), 0.0001f));
        TryAddPerk(PerkCatalog.JumpI);
        Assert.IsTrue(Near(0.55f, PerkStats.ApplyFactor(0.46f, GetFactor(PerkCatalog.AbilityJumpHeight)), 0.0001f));
    }

    [TsukimiTest]
    public void ModifiersAddUpOnTheBaseWhateverTheOrder()
    {
        // The composition itself: modifiers are summed on the base (this pair is not a legal
        // selection; the rules keep one stage per series).
        int[] both = { PerkCatalog.MaxSpeedI, PerkCatalog.MaxSpeedII };
        int[] reversed = { PerkCatalog.MaxSpeedII, PerkCatalog.MaxSpeedI };
        float sum = PerkStats.PercentModifier(both, 2, PerkCatalog.AbilityMaxSpeed);
        Assert.IsTrue(Near(0.1125f + 0.175f, sum, 0.0001f));
        Assert.AreEqual(sum, PerkStats.PercentModifier(reversed, 2, PerkCatalog.AbilityMaxSpeed));
        int[] mixed = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.MaxSpeedIII };
        Assert.IsTrue(Near(8f * (1f - 0.0625f + 0.2375f), PerkStats.ApplyFactor(8f, PerkStats.PercentFactor(mixed, 2, PerkCatalog.AbilityMaxSpeed)), 0.0001f));
        // A legal mixed selection in either order.
        int[] a = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.CatchRadiusIII, PerkCatalog.JumpI };
        int[] b = { PerkCatalog.JumpI, PerkCatalog.CatchRadiusIII, PerkCatalog.MaxSpeedDebuff };
        for (int ability = 1; ability <= PerkCatalog.AbilityCount; ability++)
            Assert.AreEqual(PerkStats.PercentFactor(a, 3, ability), PerkStats.PercentFactor(b, 3, ability));
    }

    [TsukimiTest]
    public void RemovalRecomputesFromTheBase()
    {
        Mimic.Join();
        ResetForTest();
        SeedPitchingDebuffs();
        // 30 pt: Catch Radius I, Max Speed II and Homing III (22 pt) fit together.
        Seed(new int[] { PerkCatalog.BattedBallSpeedDebuff, PerkCatalog.SweetSpotDebuff, PerkCatalog.ContactRangeDebuff });
        TryAddPerk(PerkCatalog.CatchRadiusI);
        TryAddPerk(PerkCatalog.MaxSpeedII);
        TryRemovePerk(PerkCatalog.CatchRadiusI);
        Assert.AreEqual(1f, GetFactor(PerkCatalog.AbilityCatchRadius));
        Assert.IsTrue(Near(1.175f, GetFactor(PerkCatalog.AbilityMaxSpeed), 0.0001f));
        TryAddPerk(PerkCatalog.CatchRadiusI);
        TryAddPerk(PerkCatalog.HomingI);
        TryRemovePerk(PerkCatalog.HomingI);
        TryAddPerk(PerkCatalog.HomingIII);
        Assert.AreEqual(0.75f, GetHomingRate());
        Assert.IsTrue(Near(21f / 18f, GetFactor(PerkCatalog.AbilityCatchRadius), 0.0001f), "the same value as the first time");
    }

    [TsukimiTest]
    public void LevelsAndFlagsFollowTheSelection()
    {
        Mimic.Join();
        ResetForTest();
        SeedPitchingDebuffs();
        Seed(new int[] { PerkCatalog.MaxSpeedDebuff, PerkCatalog.CatchRadiusDebuff });
        TryAddPerk(PerkCatalog.HomingI);
        Assert.AreEqual(0.4f, GetHomingRate());
        TryRemovePerk(PerkCatalog.HomingI);
        TryAddPerk(PerkCatalog.HomingII);
        Assert.AreEqual(0.6f, GetHomingRate());
        TryAddPerk(PerkCatalog.PitchFade);
        Assert.AreEqual(2, GetFadeLevel(), "on: the 4-ring level");
        TryRemovePerk(PerkCatalog.PitchFade);
        Assert.AreEqual(0, GetFadeLevel());
        TryAddPerk(PerkCatalog.Bunt);
        TryAddPerk(PerkCatalog.LandingIndicator);
        Assert.IsTrue(IsFlagOn(PerkCatalog.AbilityBunt));
        Assert.IsTrue(IsFlagOn(PerkCatalog.AbilityLandingIndicator));
        Assert.IsFalse(IsFlagOn(PerkCatalog.AbilityHoming), "a level is not a flag");
        _ClearPerks();
        Assert.IsFalse(IsFlagOn(PerkCatalog.AbilityBunt));
        Assert.AreEqual(0, GetFadeLevel());
    }

    [TsukimiTest]
    public void NonFiniteValuesNeverComeOut()
    {
        Assert.AreEqual(1f, PerkStats.Factor(float.NaN));
        Assert.AreEqual(1f, PerkStats.Factor(float.PositiveInfinity));
        Assert.AreEqual(PerkStats.MaxFactor, PerkStats.Factor(50f));
        Assert.AreEqual(PerkStats.MinFactor, PerkStats.Factor(-3f));
        Assert.AreEqual(0f, PerkStats.ApplyFactor(float.NaN, 1.2f));
        Assert.AreEqual(8f, PerkStats.ApplyFactor(8f, float.NaN));
        Assert.AreEqual(1f, PerkStats.JumpImpulseFactor(float.NaN));
        Assert.AreEqual(0f, PerkStats.JumpHeight(3f, 0f));
        Assert.AreEqual(1f, GetFactor(0), "an unknown ability has no effect");
        Assert.AreEqual(1f, GetFactor(99));
    }

    [TsukimiTest]
    public void JumpHeightAndImpulse()
    {
        Assert.IsTrue(Near(0.4587f, PerkStats.JumpHeight(3f, 9.81f), 0.0005f), "the 3 m/s world impulse is the 0.46 m standard");
        float factor = 0.55f / 0.46f;
        float impulse = 3f * PerkStats.JumpImpulseFactor(factor);
        Assert.IsTrue(Near(0.4587f * factor, PerkStats.JumpHeight(impulse, 9.81f), 0.0005f));
    }

    // ---- Owner, sync and late join ----

    [TsukimiTest]
    public void SelectionReachesOtherPlayers()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetForTest();
        TryAddPerk(PerkCatalog.MaxSpeedDebuff);
        TryAddPerk(PerkCatalog.SweetSpotDebuff);
        TryAddPerk(PerkCatalog.CatchRadiusDebuff);
        TryAddPerk(PerkCatalog.HomingII);
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsTrue(HasPerk(PerkCatalog.HomingII));
        Assert.IsTrue(HasPerk(PerkCatalog.MaxSpeedDebuff));
        Assert.AreEqual(4, GetSelectedCount());
        Assert.AreEqual(4, GetRevision());
        Assert.AreEqual(0.6f, GetHomingRate(), "abilities are derived from the ids on every client");
    }

    [TsukimiTest]
    public void OnlyTheOwnerCanEdit()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetForTest();
        TryAddPerk(PerkCatalog.MaxSpeedDebuff);
        TryAddPerk(PerkCatalog.Bunt);
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsFalse(CanEdit());
        Assert.AreEqual(PerkRules.NotEditable, TryAddPerk(PerkCatalog.HomingI));
        Assert.AreEqual(PerkRules.NotEditable, TryRemovePerk(PerkCatalog.Bunt));
        Assert.AreEqual(PerkRules.NotEditable, _ClearPerks());
        Assert.AreEqual(PerkRules.NotEditable, TryReplacePerk(PerkCatalog.Bunt, PerkCatalog.HomingI));
        Assert.AreEqual(PerkRules.NotEditable, TrySetOptOut(PerkCatalog.GroupHoming, true));
        Assert.AreEqual(PerkRules.NotEditable, _ApplyBuild(1));
        Assert.IsTrue(HasPerk(PerkCatalog.Bunt));
        Assert.AreEqual(2, GetSelectedCount());
        Mimic.Become(owner);
        Assert.AreEqual(2, GetSelectedCount(), "the owner's selection was not touched");
        Assert.IsFalse(HasPerk(PerkCatalog.HomingI));
    }

    [TsukimiTest]
    public void LateJoinerReceivesTheSelection()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetForTest();
        TryAddPerk(PerkCatalog.MaxSpeedDebuff);
        TryAddPerk(PerkCatalog.AccelerationDebuff);
        TryAddPerk(PerkCatalog.SweetSpotDebuff);
        TryAddPerk(PerkCatalog.CatchRadiusII);
        TryAddPerk(PerkCatalog.LandingIndicator);
        TrySetOptOut(PerkCatalog.GroupHoming, true);
        Mimic.Deliver();
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual(5, GetSelectedCount());
        Assert.AreEqual(PerkCatalog.CatchRadiusII, GetSelectedPerk(3));
        Assert.AreEqual(PerkCatalog.LandingIndicator, GetSelectedPerk(4));
        Assert.IsTrue(IsOptedOut(PerkCatalog.GroupHoming), "the opt-outs are synced too");
    }

    [TsukimiTest]
    public void RemovalAndClearReachOtherPlayers()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetForTest();
        TryAddPerk(PerkCatalog.BattedBallSpeedDebuff);
        TryAddPerk(PerkCatalog.MaxSpeedDebuff);
        TryAddPerk(PerkCatalog.Bunt);
        TryAddPerk(PerkCatalog.JumpI);
        Mimic.Deliver();
        TryRemovePerk(PerkCatalog.Bunt);
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.AreEqual(3, GetSelectedCount());
        Assert.IsTrue(HasPerk(PerkCatalog.JumpI));
        Mimic.Become(owner);
        _ClearPerks();
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.AreEqual(0, GetSelectedCount());
        Assert.AreEqual(6, GetRevision());
    }

    [TsukimiTest]
    public void OlderOrRepeatedSelectionsAreIgnored()
    {
        Mimic.Join();
        ResetForTest();
        int[] newer = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.AccelerationDebuff, PerkCatalog.CatchRadiusDebuff,
            PerkCatalog.SweetSpotDebuff, PerkCatalog.BattedBallSpeedDebuff, PerkCatalog.HomingIII };
        int[] older = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.HomingI };
        Assert.IsTrue(ReceiveSelection(newer, 5));
        Assert.IsFalse(ReceiveSelection(older, 4), "older revision");
        Assert.IsFalse(ReceiveSelection(older, 5), "same revision again");
        Assert.AreEqual(6, GetSelectedCount());
        Assert.AreEqual(PerkCatalog.HomingIII, GetSelectedPerk(5));
        Assert.AreEqual(5, GetRevision());
    }

    [TsukimiTest]
    public void ReceivedSelectionsAreKeptAndJudged()
    {
        // Issue #52: every client keeps the selection as sent and judges it the same way.
        Mimic.Join();
        ResetForTest();
        int[] bad = { PerkCatalog.ControlDebuff, PerkCatalog.CatchRadiusDebuff, PerkCatalog.SweetSpotDebuff, PerkCatalog.HomingI, 9999,
            PerkCatalog.HomingI };
        Assert.IsTrue(ReceiveSelection(bad, 1));
        Assert.AreEqual(bad.Length, GetSelectedCount(), "kept as sent");
        Assert.AreEqual(PerkRules.UnknownPerk, GetValidity());
        Assert.AreEqual(9999, GetInvalidPerk());
        Assert.AreEqual(0, GetEffectivePaidCount(), "an invalid build: nothing paid is in force");
        Assert.AreEqual(0f, GetHomingRate());
        int[] fine = { PerkCatalog.ControlDebuff, PerkCatalog.CatchRadiusDebuff, PerkCatalog.SweetSpotDebuff, PerkCatalog.HomingI };
        Assert.IsTrue(ReceiveSelection(fine, 2));
        Assert.IsTrue(IsBuildValid());
        Assert.AreEqual(0.4f, GetHomingRate());
        Assert.IsTrue(ReceiveSelection(null, 3));
        Assert.AreEqual(0, GetSelectedCount(), "a missing array is an empty selection");
    }

    [TsukimiTest]
    public void NewPlayerObjectStartsEmpty()
    {
        VRCPlayerApi owner = Mimic.Join();
        Start();
        Assert.AreEqual(0, GetSelectedCount());
        Assert.AreEqual(0, GetRevision());
        Assert.IsTrue(CanEdit());
    }

    [TsukimiTest]
    public void ValuesAreNeutralBeforeStart()
    {
        // Another Behaviour can read before this one's Start: the empty selection, never 0.
        instanceRules = null;
        Assert.AreEqual(1f, GetFactor(PerkCatalog.AbilityMaxSpeed));
        Assert.AreEqual(1f, GetFactor(PerkCatalog.AbilityCatchRadius));
        Assert.AreEqual(0f, GetHomingRate());
        Assert.IsFalse(HasEffect(PerkCatalog.AbilityBunt));
    }

    [TsukimiTest]
    public void TheDefaultGrantsApplyBeforeStart()
    {
        // The rules' Inspector defaults are read directly, before either Start.
        Assert.IsTrue(instanceRules != null, "the runner wires the rules");
        Assert.AreEqual(0.4f, GetHomingRate(), "Homing I is granted");
        Assert.IsTrue(Near(21f / 18f, GetFactor(PerkCatalog.AbilityCatchRadius), 0.0001f), "Catch Radius I is granted");
        Assert.AreEqual(0, GetSelectedCount(), "grants are not paid perks");
        Assert.AreEqual(2, GetEffectiveCount());
        Assert.IsTrue(IsGranted(PerkCatalog.HomingI));
        Assert.IsTrue(IsBanned(PerkCatalog.PitchSpeedIII));
    }

    // ---- Pitch Repertoire ----

    [TsukimiTest]
    public void PitchRepertoirePerksAreCatalogued()
    {
        int[] ids = { 2061, 2071, 2072, 2073 };
        float[] slots = { 1f, 3f, 4f, 6f };
        for (int i = 0; i < ids.Length; i++)
        {
            Assert.IsTrue(PerkCatalog.IsKnown(ids[i]));
            Assert.AreEqual(PerkCatalog.CategoryPitching, PerkCatalog.Category(ids[i]));
            Assert.AreEqual(PerkCatalog.AbilityPitchSlots, PerkCatalog.EffectAbility(ids[i], 0));
            Assert.AreEqual(slots[i], PerkCatalog.EffectValue(ids[i], 0));
        }
        Assert.AreEqual("Pitch Repertoire Debuff", PerkCatalog.Name(PerkCatalog.PitchRepertoireDebuff));
        Assert.AreEqual("Pitch Repertoire III", PerkCatalog.Name(PerkCatalog.PitchRepertoireIII));
        Assert.AreEqual(PerkCatalog.KindLevel, PerkCatalog.AbilityKind(PerkCatalog.AbilityPitchSlots));
        Assert.AreEqual(2f, PerkCatalog.Standard(PerkCatalog.AbilityPitchSlots));
        Assert.IsTrue(PerkRules.OppositeOnSameAbility(PerkCatalog.PitchRepertoireDebuff, PerkCatalog.PitchRepertoireI));
        Assert.IsFalse(PerkRules.OppositeOnSameAbility(PerkCatalog.PitchRepertoireDebuff, PerkCatalog.SpinI));
    }

    [TsukimiTest]
    public void SlotCountsFollowTheStage()
    {
        Mimic.Join();
        ResetForTest();
        SeedFieldDebuffs();
        Assert.AreEqual(2, GetPitchSlotCount(), "standard");
        TryAddPerk(PerkCatalog.PitchRepertoireDebuff);
        Assert.AreEqual(1, GetPitchSlotCount());
        TryReplacePerk(PerkCatalog.PitchRepertoireDebuff, PerkCatalog.PitchRepertoireI);
        Assert.AreEqual(3, GetPitchSlotCount());
        TryReplacePerk(PerkCatalog.PitchRepertoireI, PerkCatalog.PitchRepertoireII);
        Assert.AreEqual(4, GetPitchSlotCount());
        TryReplacePerk(PerkCatalog.PitchRepertoireII, PerkCatalog.PitchRepertoireIII);
        Assert.AreEqual(6, GetPitchSlotCount());
        Assert.AreEqual(2, PitchRepertoire.SlotsFor(false, 6f), "no perk: standard");
        Assert.AreEqual(2, PitchRepertoire.SlotsFor(true, float.NaN), "a non-finite value: standard");
    }

    [TsukimiTest]
    public void TheInitialRepertoireIsFourSeamAndSlider()
    {
        Mimic.Join();
        ResetForTest();
        Assert.AreEqual(2, GetRepertoireCount());
        Assert.AreEqual(PitchRepertoire.FourSeam, GetRepertoireType(0));
        Assert.AreEqual(PitchRepertoire.Slider, GetRepertoireType(1));
        Assert.AreEqual(-1, GetRepertoireType(2), "an empty slot");
        Assert.AreEqual(PerkRules.Ok, TryAddPitchType(6), "a third type is kept, locked");
        Assert.AreEqual(3, GetRepertoireCount());
        Assert.AreEqual(2, GetUsableRepertoireCount());
    }

    [TsukimiTest]
    public void TypesAreAddedAndRemovedByTheRules()
    {
        Mimic.Join();
        ResetForTest();
        SeedFieldDebuffs();
        TryAddPerk(PerkCatalog.PitchRepertoireII);
        int revision = GetRevision();
        Assert.AreEqual(PerkRules.Ok, TryAddPitchType(6));
        Assert.AreEqual(PerkRules.Ok, TryAddPitchType(8));
        Assert.AreEqual(revision + 2, GetRevision(), "one commit per edit");
        Assert.AreEqual(PerkRules.PitchTypeDuplicate, TryAddPitchType(6));
        Assert.AreEqual(PerkRules.UnknownPitchType, TryAddPitchType(10));
        Assert.AreEqual(PerkRules.UnknownPitchType, TryAddPitchType(-1));
        Assert.AreEqual(PerkRules.PitchTypeFixed, TryRemovePitchType(PitchRepertoire.FourSeam));
        Assert.AreEqual(PerkRules.PitchTypeNotSelected, TryRemovePitchType(9));
        Assert.AreEqual(revision + 2, GetRevision(), "a rejection commits nothing");
        Assert.AreEqual(PerkRules.Ok, TryRemovePitchType(PitchRepertoire.Slider));
        Assert.AreEqual(3, GetRepertoireCount());
        Assert.AreEqual(PitchRepertoire.FourSeam, GetRepertoireType(0));
        Assert.AreEqual(6, GetRepertoireType(1), "later slots move up");
        Assert.AreEqual(8, GetRepertoireType(2));
        Assert.AreEqual(PerkRules.Ok, TryAddPitchType(PitchRepertoire.Slider));
        Assert.AreEqual(PitchRepertoire.Slider, GetRepertoireType(3), "added again at the end");
        Assert.IsTrue(HasPitchType(8));
        Assert.IsFalse(HasPitchType(9));
        int[] copy = new int[PitchRepertoire.MaxSlots];
        Assert.AreEqual(4, CopyRepertoire(copy));
        Assert.AreEqual(8, copy[2]);
    }

    [TsukimiTest]
    public void ASlotTakesATypeOrChangesPlaces()
    {
        Mimic.Join();
        ResetForTest();
        int revision = GetRevision();
        Assert.AreEqual(PerkRules.Ok, TrySetPitchSlot(1, 6), "in place of the Slider");
        Assert.AreEqual(6, GetRepertoireType(1));
        Assert.IsFalse(HasPitchType(PitchRepertoire.Slider));
        Assert.AreEqual(PerkRules.Ok, TrySetPitchSlot(4, 8), "an empty slot: the first empty one");
        Assert.AreEqual(8, GetRepertoireType(2));
        Assert.AreEqual(3, GetRepertoireCount());
        Assert.AreEqual(PerkRules.Ok, TrySetPitchSlot(1, 8));
        Assert.AreEqual(8, GetRepertoireType(1), "the two change places");
        Assert.AreEqual(6, GetRepertoireType(2));
        Assert.AreEqual(revision + 3, GetRevision(), "one commit per edit");
        Assert.AreEqual(PerkRules.NothingChanged, TrySetPitchSlot(1, 8));
        Assert.AreEqual(PerkRules.PitchTypeFixed, TrySetPitchSlot(0, 7), "slot 1 is the 4-Seam's");
        Assert.AreEqual(PerkRules.PitchTypeFixed, TrySetPitchSlot(1, PitchRepertoire.FourSeam));
        Assert.AreEqual(PerkRules.PitchTypeDuplicate, TrySetPitchSlot(5, 6));
        Assert.AreEqual(PerkRules.UnknownPitchType, TrySetPitchSlot(1, 10));
        Assert.AreEqual(revision + 3, GetRevision());
    }

    [TsukimiTest]
    public void FewerSlotsLockTypesWithoutRemovingThem()
    {
        // Issue #53: the repertoire is kept up to MaxSlots; the slot count only decides how many
        // of the first types are usable.
        Mimic.Join();
        ResetForTest();
        SeedFieldDebuffs();
        TryAddPerk(PerkCatalog.PitchRepertoireIII);
        TryAddPitchType(6);
        TryAddPitchType(7);
        TryAddPitchType(8);
        Assert.AreEqual(5, GetRepertoireCount());
        int revision = GetRevision();
        Assert.AreEqual(PerkRules.Ok, TryRemovePerk(PerkCatalog.PitchRepertoireIII));
        Assert.AreEqual(revision + 1, GetRevision());
        Assert.AreEqual(5, GetRepertoireCount(), "nothing is removed");
        Assert.AreEqual(2, GetPitchSlotCount());
        Assert.AreEqual(2, GetUsableRepertoireCount());
        int[] copy = new int[PitchRepertoire.MaxSlots];
        Assert.AreEqual(2, CopyRepertoire(copy), "readers get the usable types only");
        Assert.AreEqual(PitchRepertoire.Slider, copy[1]);
        Assert.AreEqual(5, _syncedRepertoire.Length, "the locked types are synced too");
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.PitchRepertoireDebuff));
        Assert.AreEqual(1, GetUsableRepertoireCount(), "the Debuff: the 4-Seam alone is usable");
        Assert.AreEqual(PerkRules.Ok, TryAddPitchType(3), "into the last locked slot");
        Assert.AreEqual(1, GetUsableRepertoireCount());
        Assert.AreEqual(PerkRules.PitchSlotsFull, TryAddPitchType(1), "six types are the most");
        Assert.AreEqual(PerkRules.Ok, TryRemovePitchType(3));
        TryReplacePerk(PerkCatalog.PitchRepertoireDebuff, PerkCatalog.PitchRepertoireII);
        Assert.AreEqual(4, GetUsableRepertoireCount(), "a slot count back: the kept types are usable again");
        Assert.AreEqual(7, GetRepertoireType(3));
        Assert.AreEqual(4, IndexOfPitchType(8), "Change stays locked in slot 5");
        Assert.AreEqual(PerkRules.Ok, TryRemovePitchType(8), "a locked type can be removed");
        Assert.AreEqual(PerkRules.Ok, TryRemovePitchType(PitchRepertoire.Slider));
        Assert.AreEqual(3, GetRepertoireCount(), "later types move up");
        Assert.AreEqual(6, GetRepertoireType(1));
        _ClearPerks();
        Assert.AreEqual(3, GetRepertoireCount(), "Clear keeps the repertoire");
        Assert.AreEqual(2, GetUsableRepertoireCount());
    }

    [TsukimiTest]
    public void ReceivedRepertoiresAreSanitized()
    {
        Mimic.Join();
        ResetForTest();
        int[] perks = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.PitchRepertoireII };
        int[] types = { 6, 6, 12, PitchRepertoire.FourSeam, 7, 8, 9 };
        Assert.IsTrue(ReceiveState(perks, types, 3));
        Assert.AreEqual(5, GetRepertoireCount(), "up to MaxSlots, not cut to the 4 slots");
        Assert.AreEqual(4, GetUsableRepertoireCount());
        Assert.AreEqual(PitchRepertoire.FourSeam, GetRepertoireType(0), "the 4-Seam first");
        Assert.AreEqual(6, GetRepertoireType(1));
        Assert.AreEqual(7, GetRepertoireType(2));
        Assert.AreEqual(8, GetRepertoireType(3));
        Assert.AreEqual(9, GetRepertoireType(4), "kept, locked");
        Assert.IsTrue(ReceiveState(new int[0], null, 4));
        Assert.AreEqual(1, GetRepertoireCount(), "a missing repertoire is the 4-Seam alone");
        Assert.IsTrue(ReceiveSelection(perks, 5));
        Assert.AreEqual(1, GetRepertoireCount(), "a selection alone keeps the held repertoire");
    }

    [TsukimiTest]
    public void RepertoireReachesOtherPlayersAndLateJoiners()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetForTest();
        TryAddPerk(PerkCatalog.MaxSpeedDebuff);
        TryAddPerk(PerkCatalog.PitchRepertoireI);
        TryAddPitchType(9);
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.AreEqual(3, GetRepertoireCount());
        Assert.AreEqual(9, GetRepertoireType(2));
        Assert.AreEqual(PerkRules.NotEditable, TryAddPitchType(6));
        Assert.AreEqual(PerkRules.NotEditable, TryRemovePitchType(9));
        Mimic.Become(owner);
        TryRemovePerk(PerkCatalog.PitchRepertoireI);
        Mimic.Deliver();
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual(3, GetRepertoireCount(), "the locked type comes along");
        Assert.AreEqual(2, GetUsableRepertoireCount());
        Assert.AreEqual(9, GetRepertoireType(2));
        Mimic.Become(other);
        Assert.AreEqual(2, GetUsableRepertoireCount(), "every client counts the same usable types");
    }

    [TsukimiTest]
    public void TheRepertoireIsSavedAndRestored()
    {
        Mimic.Join();
        ResetForTest();
        _repertoireRestored = false;
        Assert.AreEqual(PerkRules.NotRestored, TryAddPitchType(6), "edits wait for PlayerData");
        Assert.AreEqual(PerkRules.NotRestored, TryRemovePitchType(PitchRepertoire.Slider));
        Assert.IsTrue(RestoreRepertoire(true, "1|0,6,7,8,6,99"));
        Assert.AreEqual(4, GetRepertoireCount(), "Sanitized to MaxSlots, not to the 2 slots");
        Assert.AreEqual(8, GetRepertoireType(3));
        Assert.AreEqual(2, GetUsableRepertoireCount());
        Assert.IsFalse(RestoreRepertoire(true, "1|0"), "taken once");
        Assert.AreEqual(PerkRules.Ok, TryRemovePitchType(7), "a locked type can be removed");
        Assert.IsTrue(_repertoireDirty, "the edit is saved");
        Assert.AreEqual("1|0,6,8", PitchRepertoire.Encode(_repertoire, _repertoireCount), "locked types are saved too");
        int[] into = new int[PitchRepertoire.TypeCount];
        Assert.AreEqual(0, PitchRepertoire.Decode("2|0,4", into), "another version");
        Assert.AreEqual(0, PitchRepertoire.Decode("garbage", into));
        Assert.AreEqual(0, PitchRepertoire.Decode(null, into));
        Assert.AreEqual(2, PitchRepertoire.Decode("1|0,x,4", into), "a broken item is skipped");
        ResetForTest();
        _repertoireRestored = false;
        Assert.IsFalse(RestoreRepertoire(false, ""), "no saved data keeps the held repertoire");
        Assert.AreEqual(2, GetRepertoireCount());
        Assert.IsTrue(IsRepertoireRestored());
    }

    [TsukimiTest]
    public void ReportedStatsAreKeptPerAbility()
    {
        ReportStat(PerkCatalog.AbilityMaxSpeed, 8f, 8.4f, StatApplied);
        ReportStat(99, 1f, 2f, StatApplied);
        Assert.AreEqual(8f, GetStatBase(PerkCatalog.AbilityMaxSpeed));
        Assert.AreEqual(8.4f, GetStatFinal(PerkCatalog.AbilityMaxSpeed));
        Assert.AreEqual(StatApplied, GetStatState(PerkCatalog.AbilityMaxSpeed));
        Assert.AreEqual(StatNotReported, GetStatState(PerkCatalog.AbilityJumpHeight));
        Assert.AreEqual(StatNotReported, GetStatState(99));
        Assert.IsTrue(_statsDirty, "a new value is pending notification");
        _NotifyStatsChanged();
        Assert.IsFalse(_statsDirty);
        ReportStat(PerkCatalog.AbilityMaxSpeed, 8f, 8.4f, StatApplied);
        Assert.IsFalse(_statsDirty, "the same value again is not a change");
    }

    // ---- Effective selection (perk-build.md 3) ----

    [TsukimiTest]
    public void ABanMakesTheWholeBuildFallBack()
    {
        int[] paid = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.SpinDebuff, PerkCatalog.HomingI };
        int[] into = new int[PerkRules.MaxSelected];
        Assert.AreEqual(3, PerkRules.EffectivePaid(paid, 3, null, into), "8 - 6 >= 0: all in force");
        Assert.AreEqual(PerkCatalog.HomingI, into[2]);
        int[] bannedDebuff = { PerkCatalog.SpinDebuff };
        Assert.AreEqual(0, PerkRules.EffectivePaid(paid, 3, bannedDebuff, into), "no perk is dropped alone: the build falls back to nothing");
        Assert.AreEqual(0, into[0]);
    }

    [TsukimiTest]
    public void GrantsJoinUnlessTheSeriesIsTakenOrDeclined()
    {
        int[] granted = { PerkCatalog.HomingI, PerkCatalog.CatchRadiusI, PerkCatalog.MaxSpeedDebuff, PerkCatalog.SpinII, 9999 };
        int[] banned = { PerkCatalog.SpinII };
        int[] none = new int[0];
        int[] into = new int[PerkRules.MaxSelected];
        Assert.AreEqual(2, PerkRules.AddGrants(into, 0, none, 0, banned, granted), "no debuff, banned or unknown grant");
        Assert.AreEqual(PerkCatalog.HomingI, into[0]);
        Assert.AreEqual(PerkCatalog.CatchRadiusI, into[1]);
        into[0] = PerkCatalog.CatchRadiusDebuff;
        Assert.AreEqual(2, PerkRules.AddGrants(into, 1, none, 0, banned, granted), "a paid debuff of the series replaces the grant");
        Assert.AreEqual(PerkCatalog.HomingI, into[1]);
        into[0] = PerkCatalog.HomingIII;
        Assert.AreEqual(2, PerkRules.AddGrants(into, 1, none, 0, banned, granted), "a paid stage of the series replaces the grant");
        Assert.AreEqual(PerkCatalog.CatchRadiusI, into[1]);
        int[] optOut = { PerkCatalog.GroupCatchRadius };
        Assert.AreEqual(1, PerkRules.AddGrants(into, 1, optOut, 1, banned, granted), "a declined series is left out");
        int[] twice = { PerkCatalog.HomingI, PerkCatalog.HomingII };
        Assert.AreEqual(1, PerkRules.AddGrants(into, 0, none, 0, none, twice), "one stage per series");
    }

    [TsukimiTest]
    public void GrantsCostNoPointAndNoSlot()
    {
        Mimic.Join();
        PerkInstanceRulesBehaviour rules = ResetForTest();
        instanceRules = rules;
        Recalculate();
        Assert.AreEqual(0.4f, GetHomingRate());
        Assert.AreEqual(0, GetBalance());
        Assert.AreEqual(PerkRules.Banned, TryAddPerk(PerkCatalog.PitchSpeedII));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.HomingII), "a granted series' upgrade costs the full price");
        Assert.AreEqual("BUILD INVALID: over budget by 6 pt", GetInvalidText());
        Assert.AreEqual(0.4f, GetHomingRate(), "invalid: the grants alone are in force");
        Seed(new int[] { PerkCatalog.MaxSpeedDebuff, PerkCatalog.AccelerationDebuff, PerkCatalog.SpinDebuff });
        Assert.IsTrue(IsBuildValid(), "12 pt - 6");
        Assert.AreEqual(0.6f, GetHomingRate(), "the paid stage replaces the grant");
        Assert.IsFalse(IsGranted(PerkCatalog.HomingI));
        Assert.AreEqual(PerkRules.Ok, TryRemovePerk(PerkCatalog.HomingII));
        Assert.AreEqual(0.4f, GetHomingRate(), "the grant is back");
        Assert.IsTrue(IsGranted(PerkCatalog.CatchRadiusI));
        Assert.AreEqual(PerkRules.Ok, TrySetOptOut(PerkCatalog.GroupCatchRadius, true));
        Assert.IsFalse(IsGranted(PerkCatalog.CatchRadiusI));
        Assert.AreEqual(1f, GetFactor(PerkCatalog.AbilityCatchRadius));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.CatchRadiusDebuff), "declined: its debuff earns points");
        Assert.AreEqual(16, GetBalance());
        Assert.AreEqual(PerkRules.NothingChanged, TrySetOptOut(PerkCatalog.GroupCatchRadius, true));
        Assert.AreEqual(PerkRules.UnknownSeries, TrySetOptOut(PerkCatalog.GroupCatchRadiusDebuff, true));
        Assert.AreEqual(PerkRules.Ok, TrySetOptOut(PerkCatalog.GroupCatchRadius, false));
        Assert.IsFalse(IsGranted(PerkCatalog.CatchRadiusI), "the paid debuff still takes the series");
    }

    [TsukimiTest]
    public void ANewBanInvalidatesTheBuildWithoutRewritingIt()
    {
        Mimic.Join();
        PerkInstanceRulesBehaviour rules = ResetForTest();
        instanceRules = rules;
        rules.AddChangeListener((VRC.Udon.UdonBehaviour)(Component)this);
        // The rules arrive as from the umpire (another Behaviour cannot send in a test).
        int[] grants = { PerkCatalog.HomingI };
        Seed(new int[] { PerkCatalog.MaxSpeedDebuff, PerkCatalog.AccelerationDebuff });
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.PitchRepertoireI));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.BattedBallSpeedI));
        TryAddPitchType(6);
        Assert.AreEqual(3, GetUsableRepertoireCount());
        int revision = GetRevision();
        Assert.IsTrue(rules.ReceiveRules(new int[] { PerkCatalog.AccelerationDebuff }, grants, 1));
        Assert.AreEqual(revision, GetRevision(), "nobody commits or resends the selection");
        Assert.IsTrue(HasPerk(PerkCatalog.AccelerationDebuff), "the selection is kept");
        Assert.IsTrue(HasPerk(PerkCatalog.BattedBallSpeedI));
        Assert.AreEqual(PerkRules.Banned, GetValidity());
        Assert.AreEqual("BUILD INVALID: Acceleration Debuff is banned", GetInvalidText());
        Assert.AreEqual(0.4f, GetHomingRate(), "the grant alone is in force");
        Assert.AreEqual(2, GetPitchSlotCount(), "the standard slots while invalid");
        Assert.AreEqual(3, GetRepertoireCount(), "the repertoire is kept");
        Assert.IsTrue(rules.ReceiveRules(new int[0], grants, 2));
        Assert.IsTrue(IsBuildValid(), "lifting the ban puts the build back in force as it was");
        Assert.AreEqual(3, GetUsableRepertoireCount());
        Assert.IsFalse(IsGranted(PerkCatalog.HomingI) && GetHomingRate() != 0.4f);
    }

    [TsukimiTest]
    public void TheGrantedStageIsTakenFreeNotBought()
    {
        // Issue #52: pressing the granted stage drops a paid stage or debuff of its series and
        // takes a declined grant back, in one commit; it never charges for the grant.
        Mimic.Join();
        PerkInstanceRulesBehaviour rules = ResetForTest();
        instanceRules = rules;
        Recalculate();
        Seed(new int[] { PerkCatalog.MaxSpeedDebuff, PerkCatalog.AccelerationDebuff, PerkCatalog.SpinDebuff });
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.HomingII));
        Assert.AreEqual(0.6f, GetHomingRate());
        int revision = GetRevision();
        Assert.AreEqual(PerkRules.Ok, TryTakeGrant(PerkCatalog.GroupHoming));
        Assert.AreEqual(revision + 1, GetRevision(), "one commit");
        Assert.IsFalse(HasPerk(PerkCatalog.HomingII), "the paid stage is gone");
        Assert.IsFalse(HasPerk(PerkCatalog.HomingI), "the grant is not bought");
        Assert.IsTrue(IsGranted(PerkCatalog.HomingI));
        Assert.AreEqual(0, GetSpentPoints());
        Assert.AreEqual(PerkRules.NothingChanged, TryTakeGrant(PerkCatalog.GroupHoming), "already in use: idempotent");
        Assert.AreEqual(revision + 1, GetRevision());
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.CatchRadiusDebuff));
        Assert.IsFalse(IsGranted(PerkCatalog.CatchRadiusI), "the debuff takes the series");
        Assert.AreEqual(PerkRules.Ok, TryTakeGrant(PerkCatalog.GroupCatchRadius));
        Assert.IsFalse(HasPerk(PerkCatalog.CatchRadiusDebuff));
        Assert.IsTrue(IsGranted(PerkCatalog.CatchRadiusI));
        Assert.AreEqual(PerkRules.Ok, TrySetOptOut(PerkCatalog.GroupHoming, true));
        Assert.AreEqual(0f, GetHomingRate());
        Assert.AreEqual(PerkRules.Ok, TryTakeGrant(PerkCatalog.GroupHoming), "a declined grant is taken back");
        Assert.IsFalse(IsOptedOut(PerkCatalog.GroupHoming));
        Assert.AreEqual(0.4f, GetHomingRate());
        Assert.AreEqual(PerkRules.UnknownSeries, TryTakeGrant(PerkCatalog.GroupCatchRadiusDebuff));
    }

    // ---- Builds (perk-build.md 11) ----

    [TsukimiTest]
    public void BuildStringsRoundTrip()
    {
        int[] ids = { 1011, 3013, 1021 };
        int[] optOut = { PerkCatalog.GroupCatchRadius };
        string text = PerkRules.EncodeBuild(ids, 3, optOut, 1);
        Assert.AreEqual("1|1011,3013,1021|" + PerkCatalog.GroupCatchRadius, text);
        int[] into = new int[PerkRules.MaxSelected];
        Assert.AreEqual(3, PerkRules.DecodeBuildPerks(text, into));
        Assert.AreEqual(3013, into[1]);
        Assert.AreEqual(1, PerkRules.DecodeBuildOptOuts(text, into));
        Assert.AreEqual(PerkCatalog.GroupCatchRadius, into[0]);
        Assert.AreEqual("1||", PerkRules.EncodeBuild(ids, 0, optOut, 0));
        Assert.AreEqual(0, PerkRules.DecodeBuildPerks("1||", into));
        Assert.AreEqual(0, PerkRules.DecodeBuildPerks("2|1011|", into), "another version is an empty build");
        Assert.AreEqual(0, PerkRules.DecodeBuildPerks("garbage", into));
        Assert.AreEqual(0, PerkRules.DecodeBuildPerks("", into));
        Assert.AreEqual(0, PerkRules.DecodeBuildPerks(null, into));
        Assert.AreEqual(2, PerkRules.DecodeBuildPerks("1|1011,x,3013|", into), "a broken item is skipped");
    }


    [TsukimiTest]
    public void BuildsAreSavedSwitchedAndCleared()
    {
        Mimic.Join();
        ResetForTest();
        Assert.AreEqual(PerkRules.NotRestored, _ApplyBuild(1), "nothing to switch to before PlayerData");
        TryAddPerk(PerkCatalog.MaxSpeedDebuff);
        RestoreBuilds(false, 0, "", "", "");
        Assert.IsTrue(AreBuildsRestored());
        Assert.AreEqual(0, GetActiveBuild());
        Assert.AreEqual("1|" + PerkCatalog.MaxSpeedDebuff + "|", GetBuildText(0), "a first visit keeps the selection as BUILD 1");
        TryAddPerk(PerkCatalog.Bunt);
        Assert.AreEqual("1|" + PerkCatalog.MaxSpeedDebuff + "," + PerkCatalog.Bunt + "|", GetBuildText(0), "every edit is saved");
        int revision = GetRevision();
        Assert.AreEqual(PerkRules.Ok, _ApplyBuild(1));
        Assert.AreEqual(revision + 1, GetRevision(), "one commit for the switch");
        Assert.AreEqual(0, GetSelectedCount(), "BUILD 2 is empty");
        TryAddPerk(PerkCatalog.SpinDebuff);
        Assert.AreEqual(PerkRules.Ok, _ApplyBuild(0));
        Assert.AreEqual(2, GetSelectedCount());
        Assert.IsTrue(HasPerk(PerkCatalog.Bunt));
        Assert.AreEqual("1|" + PerkCatalog.SpinDebuff + "|", GetBuildText(1));
        Assert.AreEqual(PerkRules.NothingChanged, _ApplyBuild(0));
        Assert.AreEqual(PerkRules.UnknownBuild, _ApplyBuild(3));
        Assert.AreEqual(PerkRules.Ok, _ClearPerks());
        Assert.AreEqual("1||", GetBuildText(0), "CLEAR empties the active build");
        Assert.AreEqual("1|" + PerkCatalog.SpinDebuff + "|", GetBuildText(1), "the others are kept");
    }

    [TsukimiTest]
    public void LoadingKeepsTheBuildAndJudgesIt()
    {
        Mimic.Join();
        PerkInstanceRulesBehaviour rules = ResetForTest();
        instanceRules = rules;
        string saved = "1|" + PerkCatalog.MaxSpeedDebuff + "," + PerkCatalog.SpinDebuff + "," + PerkCatalog.PitchSpeedII + "," + PerkCatalog.Bunt
            + "|" + PerkCatalog.GroupHoming;
        Assert.IsTrue(RestoreBuilds(true, 1, "", saved, ""));
        Assert.AreEqual(1, GetActiveBuild());
        Assert.AreEqual(1, GetRevision(), "the load is one commit");
        Assert.AreEqual(4, GetSelectedCount(), "nothing is dropped");
        Assert.IsTrue(HasPerk(PerkCatalog.PitchSpeedII));
        Assert.AreEqual("BUILD INVALID: Pitch Speed II is banned", GetInvalidText());
        Assert.IsTrue(IsOptedOut(PerkCatalog.GroupHoming));
        Assert.AreEqual(0.4f, GetHomingRate(), "invalid: the grants alone, the build's opt-out with it");
        Assert.AreEqual(saved, GetBuildText(1), "the stored build is not rewritten by loading");
        Assert.IsFalse(RestoreBuilds(true, 0, "", "", ""));
        Assert.AreEqual(1, GetActiveBuild(), "PlayerData is taken once");
        Assert.AreEqual(PerkRules.Ok, TryRemovePerk(PerkCatalog.PitchSpeedII));
        Assert.IsTrue(IsBuildValid(), "8 - 1 pt");
        Assert.AreEqual(0f, GetHomingRate(), "valid: the opt-out is in force");
        Assert.IsTrue(GetBuildText(1) != saved, "an edit saves the current build");
    }

    [TsukimiTest]
    public void OptOutsReachOtherPlayers()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        PerkInstanceRulesBehaviour rules = ResetForTest();
        instanceRules = rules;
        TrySetOptOut(PerkCatalog.GroupHoming, true);
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsTrue(IsOptedOut(PerkCatalog.GroupHoming));
        Assert.AreEqual(0f, GetHomingRate(), "every client computes the same effective selection");
        Assert.IsTrue(IsGranted(PerkCatalog.CatchRadiusI));
    }

    // ---- Training assist (the tutorial) ----

    private static bool IsAssisted(int ability)
    {
        return ability == PerkCatalog.AbilityCatchRadius || ability == PerkCatalog.AbilityHoming || ability == PerkCatalog.AbilityContactRange ||
            ability == PerkCatalog.AbilityTimingEarly || ability == PerkCatalog.AbilityTimingLate || ability == PerkCatalog.AbilityTimingWindow ||
            ability == PerkCatalog.AbilityControl;
    }

    // Asserts stand only in the tests: these say what is wrong, or nothing.
    private string AssistFault()
    {
        if (!Near(27f / 18f, GetFactor(PerkCatalog.AbilityCatchRadius), 0.0001f)) return "catch radius";
        if (!Near(0.75f, GetHomingRate(), 0.0001f)) return "contact assist";
        if (!Near(2.5f, GetValueOrStandard(PerkCatalog.AbilityContactRange), 0.0001f)) return "contact range";
        if (!Near(60f, GetValueOrStandard(PerkCatalog.AbilityTimingEarly), 0.0001f)) return "early";
        if (!Near(45f, GetValueOrStandard(PerkCatalog.AbilityTimingLate), 0.0001f)) return "late";
        if (!Near(30f, GetValueOrStandard(PerkCatalog.AbilityTimingWindow), 0.0001f)) return "window";
        if (GetStage(PerkCatalog.AbilityControl) != 3) return "control";
        return "";
    }

    // On and off around one selection: only the assisted abilities move, and all come back.
    private string FaultAroundAssist()
    {
        int abilities = PerkCatalog.AbilityCount + 1;
        float[] factors = new float[abilities];
        float[] values = new float[abilities];
        bool[] has = new bool[abilities];
        for (int i = 0; i < abilities; i++) { factors[i] = GetFactor(i); values[i] = GetEffectValue(i); has[i] = HasEffect(i); }
        int validity = _validity, effective = _effectiveCount, count = _count, revision = _revision;
        SetTrainingAssist(true);
        string fault = AssistFault();
        if (fault != "") return "not assisted: " + fault;
        for (int i = 0; i < abilities; i++)
            if (!IsAssisted(i) && !(factors[i] == GetFactor(i) && values[i] == GetEffectValue(i) && has[i] == HasEffect(i))) return "another ability moved: " + i;
        if (validity != _validity || effective != _effectiveCount || count != _count) return "the selection moved";
        if (revision != _revision) return "something to send";
        SetTrainingAssist(false);
        for (int i = 0; i < abilities; i++)
            if (!(factors[i] == GetFactor(i) && values[i] == GetEffectValue(i) && has[i] == HasEffect(i))) return "not back after the assist: " + i;
        return "";
    }

    [TsukimiTest]
    public void TheTrainingAssistMovesOnlyItsAbilitiesAndGivesThemBack()
    {
        Mimic.Join();
        ResetForTest();
        Assert.AreEqual("", FaultAroundAssist(), "no perks");
        SeedPitchingDebuffs();
        Assert.AreEqual("", FaultAroundAssist(), "control weakened");
        Seed(new int[] { PerkCatalog.HomingII });
        Assert.AreEqual("", FaultAroundAssist(), "contact assist II");
        ResetForTest();
        SeedFieldDebuffs();
        Assert.AreEqual("", FaultAroundAssist(), "catch radius and contact range weakened");
        ResetForTest();
        Seed(new int[] { PerkCatalog.HomingIII });
        Assert.IsFalse(IsEffective(PerkCatalog.HomingIII), "14 points short");
        Assert.AreEqual("", FaultAroundAssist(), "a build that is not in force");
        SetTrainingAssist(true);
        Assert.IsFalse(IsEffective(PerkCatalog.HomingIII), "the assist puts no perk in force");
        SetTrainingAssist(false);
    }

    [TsukimiTest]
    public void AnEditUnderTheTrainingAssistCountsOnceItEnds()
    {
        Mimic.Join();
        ResetForTest();
        SetTrainingAssist(true);
        SeedPitchingDebuffs();
        Assert.AreEqual("", AssistFault(), "after an edit");
        SetTrainingAssist(false);
        Assert.AreEqual(-1, GetStage(PerkCatalog.AbilityControl), "the new selection's own");
        Assert.IsTrue(Near(0f, GetHomingRate(), 0.0001f));
    }
}
