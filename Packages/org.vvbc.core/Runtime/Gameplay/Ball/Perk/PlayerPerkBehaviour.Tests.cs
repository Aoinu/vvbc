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
        _lastTrimmed = "";
        _lastRulesRemoved = "";
        _lastBuildNote = "";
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
        Assert.AreEqual(50, PerkCatalog.PerkCount, "32 before + 11 batting + 4 Pitch Repertoire + 4 Throw Speed - Pitch Fade I");
        int[] ids = { 1021, 1031, 1032, 1033, 1041, 1051, 1052, 1053, 1061, 1071, 1081 };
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
        Assert.AreEqual(2, PerkCatalog.EffectCount(PerkCatalog.TimingI));
        Assert.AreEqual(60f, PerkCatalog.EffectValue(PerkCatalog.TimingI, 0));
        Assert.AreEqual(45f, PerkCatalog.EffectValue(PerkCatalog.TimingI, 1));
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
        int[] into = new int[PerkRules.MaxSelected];
        Assert.AreEqual(1, PerkRules.Sanitize(received, into), "a received 5001 is dropped as unknown");
        Assert.AreEqual(PerkCatalog.PitchFade, into[0]);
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
        Assert.AreEqual(-18, PerkCatalog.Points(PerkCatalog.HomingIII));
        Assert.AreEqual(-14, PerkCatalog.Points(PerkCatalog.MaxSpeedIII));
        Assert.AreEqual(-13, PerkCatalog.Points(PerkCatalog.AccelerationIII));
        Assert.AreEqual(2, PerkCatalog.Points(PerkCatalog.ThrowSpeedDebuff));
        Assert.AreEqual(-5, PerkCatalog.Points(PerkCatalog.PitchFade));
        Assert.AreEqual(-3, PerkCatalog.Points(PerkCatalog.LandingIndicator));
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
        _ClearPerks();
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
        Assert.AreEqual(PerkRules.InsufficientPoints, TryReplacePerk(PerkCatalog.HomingI, PerkCatalog.HomingIII), "17 - 7 = 10 < 18");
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
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.CatchRadiusI), "9 pt earned, 4 spent");
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.JumpI), "5 pt spent");
        Assert.AreEqual(4, GetSelectedCount());
        Assert.AreEqual(0, GetBalance());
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
        Assert.AreEqual(13, GetBalance(), "43 - 4 - 18 - 5 - 3");
        int revision = GetRevision();
        Assert.AreEqual(PerkRules.SlotsFull, TryAddPerk(PerkCatalog.JumpI), "points left, no slot");
        Assert.AreEqual(revision, GetRevision(), "a rejection commits nothing");
        Assert.AreEqual("Cannot add Jump I: all 4 buff slots are used.", PerkRules.ResultText(PerkRules.SlotsFull, PerkCatalog.JumpI, 0));
        Assert.AreEqual(PerkRules.Ok, TryReplacePerk(PerkCatalog.Bunt, PerkCatalog.JumpI), "a swap keeps the slot count");
        Assert.AreEqual(43, GetEarnedPoints());
        Assert.AreEqual(31, GetSpentPoints());
        Assert.IsTrue(PerkRules.IsValidSelection(_selected, _count));
    }

    [TsukimiTest]
    public void PointsMustStayAtZeroOrAbove()
    {
        Mimic.Join();
        ResetForTest();
        Assert.AreEqual(PerkRules.InsufficientPoints, TryAddPerk(PerkCatalog.Bunt), "0 pt at the start");
        Assert.AreEqual("Cannot add Homing III: needs 18 pt, 12 pt left.", PerkRules.ResultText(PerkRules.InsufficientPoints, PerkCatalog.HomingIII, 12));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.MaxSpeedDebuff));
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.Bunt), "5 - 4 = 1");
        Assert.AreEqual(1, GetBalance());
        Assert.AreEqual(PerkRules.InsufficientPoints, TryRemovePerk(PerkCatalog.MaxSpeedDebuff), "the balance would be -4");
        Assert.AreEqual("Cannot remove Max Speed Debuff: the balance would be -3 pt.",
            PerkRules.ResultText(PerkRules.InsufficientPoints, PerkCatalog.MaxSpeedDebuff, 2));
        Assert.IsTrue(HasPerk(PerkCatalog.MaxSpeedDebuff));
        Assert.AreEqual(PerkRules.Ok, TryRemovePerk(PerkCatalog.Bunt));
        Assert.AreEqual(PerkRules.Ok, TryRemovePerk(PerkCatalog.MaxSpeedDebuff), "nothing spent any more");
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
        Assert.AreEqual(PerkRules.InsufficientPoints, PerkRules.CheckAdd(full, 3, PerkCatalog.TimingI, none));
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
        Assert.AreEqual(PerkRules.Ok, PerkRules.CheckAdd(selection, others.Length, PerkCatalog.PitchSpeedIII, null));
        Assert.AreEqual(PerkRules.InsufficientPoints, PerkRules.CheckAdd(selection, others.Length + 1, PerkCatalog.ControlII, null),
            "Pitch Speed III + Control II: 35 > 34");
        Assert.AreEqual(PerkRules.Ok, PerkRules.CheckAdd(selection, others.Length + 1, PerkCatalog.ControlI, null), "Control I: 29 <= 34");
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
        // 30 pt: Catch Radius I, Max Speed II and Homing III (29 pt) fit together.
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
        Assert.AreEqual(0.25f, GetHomingRate());
        TryRemovePerk(PerkCatalog.HomingI);
        TryAddPerk(PerkCatalog.HomingII);
        Assert.AreEqual(0.5f, GetHomingRate());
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
        Assert.AreEqual(0.5f, GetHomingRate(), "abilities are derived from the ids on every client");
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
    public void InvalidReceivedSelectionIsSanitized()
    {
        Mimic.Join();
        ResetForTest();
        int[] bad = { PerkCatalog.ControlDebuff, PerkCatalog.CatchRadiusDebuff, PerkCatalog.SweetSpotDebuff, PerkCatalog.HomingI, 9999,
            PerkCatalog.HomingI, PerkCatalog.HomingII, PerkCatalog.SpinI, PerkCatalog.MaxSpeedI, PerkCatalog.MaxSpeedDebuff, PerkCatalog.Bunt,
            PerkCatalog.JumpI };
        Assert.IsTrue(ReceiveSelection(bad, 1));
        // Combination rules first; then Jump I (a 5th buff) goes, then buffs from the end while the
        // 13 pt do not cover them (Bunt, Max Speed I).
        Assert.AreEqual(5, GetSelectedCount());
        Assert.AreEqual(PerkCatalog.HomingI, GetSelectedPerk(3));
        Assert.AreEqual(PerkCatalog.SpinI, GetSelectedPerk(4));
        Assert.IsFalse(HasPerk(PerkCatalog.MaxSpeedI));
        Assert.AreEqual(3, GetBalance());
        Assert.IsTrue(PerkRules.IsValidSelection(_selected, _count));
        Assert.IsTrue(ReceiveSelection(null, 2));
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
        Assert.AreEqual(0.25f, GetHomingRate(), "Homing I is granted");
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
        Assert.AreEqual(PerkRules.PitchSlotsFull, TryAddPitchType(6), "the standard's 2 slots are full");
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
        Assert.AreEqual(PerkRules.PitchSlotsFull, TryAddPitchType(7), "4 slots");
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
    public void FewerSlotsTrimFromTheEndInTheSameCommit()
    {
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
        Assert.AreEqual(revision + 1, GetRevision(), "the perk and the trim are one commit");
        Assert.AreEqual(2, GetRepertoireCount());
        Assert.AreEqual(PitchRepertoire.Slider, GetRepertoireType(1));
        Assert.AreEqual("Curve, Split, Change", GetLastTrimmed());
        Assert.AreEqual(2, _syncedRepertoire.Length, "the synced repertoire is the trimmed one");
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.PitchRepertoireDebuff));
        Assert.AreEqual(1, GetRepertoireCount(), "the Debuff keeps the 4-Seam alone");
        Assert.AreEqual(PitchRepertoire.FourSeam, GetRepertoireType(0));
        Assert.AreEqual("Slider", GetLastTrimmed());
        TryReplacePerk(PerkCatalog.PitchRepertoireDebuff, PerkCatalog.PitchRepertoireI);
        Assert.AreEqual(1, GetRepertoireCount(), "more slots stay empty");
        Assert.AreEqual("", GetLastTrimmed());
        TryAddPitchType(3);
        TryAddPitchType(5);
        _ClearPerks();
        Assert.AreEqual(2, GetRepertoireCount(), "Clear All goes back to the standard's 2 slots");
        Assert.AreEqual(3, GetRepertoireType(1));
    }

    [TsukimiTest]
    public void ReceivedRepertoiresAreSanitized()
    {
        Mimic.Join();
        ResetForTest();
        int[] perks = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.PitchRepertoireII };
        int[] types = { 6, 6, 12, PitchRepertoire.FourSeam, 7, 8, 9 };
        Assert.IsTrue(ReceiveState(perks, types, 3));
        Assert.AreEqual(4, GetRepertoireCount(), "4 slots");
        Assert.AreEqual(PitchRepertoire.FourSeam, GetRepertoireType(0), "the 4-Seam first");
        Assert.AreEqual(6, GetRepertoireType(1));
        Assert.AreEqual(7, GetRepertoireType(2));
        Assert.AreEqual(8, GetRepertoireType(3));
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
        Assert.AreEqual(2, GetRepertoireCount());
        Assert.AreEqual(PitchRepertoire.Slider, GetRepertoireType(1));
        Mimic.Become(other);
        Assert.AreEqual(2, GetRepertoireCount());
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
    public void BansRemoveFromTheEffectiveSelection()
    {
        int[] paid = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.SpinDebuff, PerkCatalog.HomingI, PerkCatalog.PitchSpeedII };
        int[] banned = { PerkCatalog.PitchSpeedII };
        int[] into = new int[PerkRules.MaxSelected];
        Assert.AreEqual(3, PerkRules.EffectivePaid(paid, 4, banned, into), "8 pt, Homing I paid: Pitch Speed II is out");
        Assert.AreEqual(PerkCatalog.HomingI, into[2]);
        int[] bannedDebuff = { PerkCatalog.SpinDebuff };
        int[] cheaper = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.SpinDebuff, PerkCatalog.Bunt, PerkCatalog.HomingI };
        Assert.AreEqual(2, PerkRules.EffectivePaid(cheaper, 4, bannedDebuff, into),
            "a banned debuff leaves 5 pt: buffs go from the end until the balance holds (Homing I)");
        Assert.AreEqual(PerkCatalog.MaxSpeedDebuff, into[0]);
        Assert.AreEqual(PerkCatalog.Bunt, into[1]);
        Assert.AreEqual(0, into[2]);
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
        Assert.AreEqual(0.25f, GetHomingRate());
        Assert.AreEqual(0, GetBalance());
        Assert.AreEqual(PerkRules.Banned, TryAddPerk(PerkCatalog.PitchSpeedII));
        Assert.AreEqual(PerkRules.InsufficientPoints, TryAddPerk(PerkCatalog.HomingII), "a granted series' upgrade costs the full price");
        Seed(new int[] { PerkCatalog.MaxSpeedDebuff, PerkCatalog.AccelerationDebuff, PerkCatalog.SpinDebuff });
        Assert.AreEqual(PerkRules.Ok, TryAddPerk(PerkCatalog.HomingII), "12 pt - 11");
        Assert.AreEqual(0.5f, GetHomingRate(), "the paid stage replaces the grant");
        Assert.IsFalse(IsGranted(PerkCatalog.HomingI));
        Assert.AreEqual(PerkRules.Ok, TryRemovePerk(PerkCatalog.HomingII));
        Assert.AreEqual(0.25f, GetHomingRate(), "the grant is back");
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
    public void ANewBanRemovesThePaidPerkInOneCommit()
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
        Assert.AreEqual(3, GetRepertoireCount());
        int revision = GetRevision();
        Assert.IsTrue(rules.ReceiveRules(new int[] { PerkCatalog.AccelerationDebuff }, grants, 1));
        Assert.AreEqual(revision + 1, GetRevision(), "one commit for the removal and the trim");
        Assert.IsFalse(HasPerk(PerkCatalog.AccelerationDebuff));
        Assert.IsTrue(HasPerk(PerkCatalog.PitchRepertoireI), "5 pt: the first buff stays");
        Assert.IsFalse(HasPerk(PerkCatalog.BattedBallSpeedI), "the last buff goes");
        Assert.AreEqual("Acceleration Debuff (banned), Batted Ball Speed I", GetRulesRemoved());
        Assert.AreEqual(3, GetRepertoireCount(), "Pitch Repertoire I kept: 3 slots");
        Assert.IsTrue(rules.ReceiveRules(new int[] { PerkCatalog.AccelerationDebuff, PerkCatalog.PitchRepertoireI }, grants, 2));
        Assert.AreEqual(2, GetRepertoireCount(), "the trim is in the same commit");
        Assert.IsTrue(rules.ReceiveRules(new int[] { PerkCatalog.PitchRepertoireI }, grants, 3));
        Assert.IsFalse(HasPerk(PerkCatalog.AccelerationDebuff), "an unban gives nothing back");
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
    public void SanitizeBuildAppliesTheCurrentRules()
    {
        int[] saved = { PerkCatalog.MaxSpeedDebuff, PerkCatalog.SpinDebuff, PerkCatalog.ControlDebuff, PerkCatalog.PitchSpeedII,
            PerkCatalog.Bunt, PerkCatalog.HomingI, PerkCatalog.JumpI, PerkCatalog.LandingIndicator, PerkCatalog.PitchFade };
        int[] banned = { PerkCatalog.PitchSpeedII };
        int[] into = new int[PerkRules.MaxSelected];
        int count = PerkRules.SanitizeBuild(saved, banned, into);
        // 13 pt; Pitch Speed II banned; Pitch Fade is a 5th buff; Bunt 4 + Homing I 6 = 10, Jump I
        // would make 15: Landing Indicator then Jump I go from the end.
        Assert.AreEqual(5, count);
        Assert.AreEqual(PerkCatalog.HomingI, into[4]);
        Assert.AreEqual("Pitch Speed II (banned), Jump I, Landing Indicator, Pitch Fade",
            RemovedNames(saved, saved.Length, into, count, banned));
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
    public void LoadingDropsBannedPerksWithoutRewritingTheBuild()
    {
        Mimic.Join();
        PerkInstanceRulesBehaviour rules = ResetForTest();
        instanceRules = rules;
        string saved = "1|" + PerkCatalog.MaxSpeedDebuff + "," + PerkCatalog.SpinDebuff + "," + PerkCatalog.PitchSpeedII + "," + PerkCatalog.Bunt
            + "|" + PerkCatalog.GroupHoming;
        RestoreBuilds(true, 1, "", saved, "");
        Assert.AreEqual(1, GetActiveBuild());
        Assert.AreEqual(1, GetRevision(), "the load is one commit");
        Assert.AreEqual(3, GetSelectedCount());
        Assert.IsFalse(HasPerk(PerkCatalog.PitchSpeedII));
        Assert.IsTrue(IsOptedOut(PerkCatalog.GroupHoming));
        Assert.AreEqual(0f, GetHomingRate(), "the declined grant is not in force");
        Assert.AreEqual("BUILD 2: Pitch Speed II (banned) removed.", GetBuildNote());
        Assert.AreEqual(saved, GetBuildText(1), "the stored build is not rewritten by loading");
        RestoreBuilds(true, 0, "", "", "");
        Assert.AreEqual(1, GetActiveBuild(), "PlayerData is taken once");
        TryAddPerk(PerkCatalog.LandingIndicator);
        Assert.AreEqual("", GetBuildNote());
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
}
