using Tsukimi;
using UnityEngine;

public partial class PerkPageBehaviour
{
    [TsukimiTest(maxSteps: 5000000)]
    public void EveryPerkIsOnExactlyOneCardSlot()
    {
        int total = 0;
        int[] table = new int[(CardMax + 1) * SlotCount];
        for (int category = 0; category < PerkCatalog.CategoryCount; category++)
        {
            int cards = FillCardPerks(category, table);
            Assert.AreEqual(CardCount(category), cards);
            Assert.IsTrue(cards >= 1 && cards <= CardMax, "every category fits one page");
            for (int card = 0; card < cards; card++)
            {
                Assert.AreEqual(0, table[card * SlotCount + SlotStandard], "the standard is no perk");
                string series = "";
                for (int slot = 0; slot < SlotCount; slot++)
                {
                    int id = table[card * SlotCount + slot];
                    if (id == 0) continue;
                    total++;
                    if (series == "") series = PerkCatalog.SeriesName(id);
                    Assert.AreEqual(category, PerkCatalog.Category(id));
                    Assert.AreEqual(series, PerkCatalog.SeriesName(id), "one series per card");
                    Assert.AreEqual(slot, SlotOf(id));
                }
            }
            Assert.AreEqual(0, table[cards * SlotCount + SlotI], "nothing past the last card");
        }
        Assert.AreEqual(PerkCatalog.PerkCount, total, "every perk is on a card; none is cut off");
    }

    [TsukimiTest(maxSteps: 5000000)]
    public void CardsFollowTheCatalogSeries()
    {
        Assert.AreEqual(6, CardCount(PerkCatalog.CategoryBatting));
        Assert.AreEqual(4, CardCount(PerkCatalog.CategoryPitching));
        Assert.AreEqual(PerkCatalog.PitchRepertoireDebuff, CardPerk(PerkCatalog.CategoryPitching, 3, SlotDebuff));
        Assert.AreEqual(PerkCatalog.PitchRepertoireIII, CardPerk(PerkCatalog.CategoryPitching, 3, SlotIII));
        Assert.AreEqual("PitchRepertoire", IconName(PerkCatalog.PitchRepertoireI));
        Assert.AreEqual(3, CardCount(PerkCatalog.CategoryRunning));
        Assert.AreEqual(2, CardCount(PerkCatalog.CategoryFielding));
        Assert.AreEqual(PerkCatalog.ThrowSpeedIII, CardPerk(PerkCatalog.CategoryFielding, 1, SlotIII));
        Assert.AreEqual("ThrowSpeed", IconName(PerkCatalog.ThrowSpeedDebuff));
        Assert.AreEqual("PitchSpeed", IconName(PerkCatalog.PitchSpeedI));
        Assert.AreEqual(2, CardCount(PerkCatalog.CategoryVisual));
        Assert.AreEqual("Bunt", CardTitle(PerkCatalog.CategoryBatting, 0));
        Assert.IsTrue(CardIsFlag(PerkCatalog.CategoryBatting, 0));
        Assert.AreEqual(PerkCatalog.Bunt, CardPerk(PerkCatalog.CategoryBatting, 0, SlotI));
        Assert.AreEqual(PerkCatalog.HomingIII, CardPerk(PerkCatalog.CategoryBatting, 1, SlotIII));
        Assert.AreEqual(0, CardPerk(PerkCatalog.CategoryBatting, 1, SlotDebuff), "Homing has no debuff");
        Assert.AreEqual(PerkCatalog.BattedBallSpeedDebuff, CardPerk(PerkCatalog.CategoryBatting, 2, SlotDebuff));
        Assert.AreEqual(PerkCatalog.ContactRangeI, CardPerk(PerkCatalog.CategoryBatting, 4, SlotI));
        Assert.AreEqual(0, CardPerk(PerkCatalog.CategoryBatting, 4, SlotII));
        Assert.AreEqual(PerkCatalog.TimingI, CardPerk(PerkCatalog.CategoryBatting, 5, SlotI));
        Assert.AreEqual(PerkCatalog.TimingII, CardPerk(PerkCatalog.CategoryBatting, 5, SlotII));
        Assert.AreEqual(PerkCatalog.TimingIII, CardPerk(PerkCatalog.CategoryBatting, 5, SlotIII));
        Assert.AreEqual(0, CardPerk(PerkCatalog.CategoryBatting, 5, SlotDebuff), "Timing Tolerance has no debuff");
        Assert.IsFalse(CardIsFlag(PerkCatalog.CategoryBatting, 5), "Timing I is a stage, not a switch");
        Assert.AreEqual(PerkCatalog.ControlDebuff, CardPerk(PerkCatalog.CategoryPitching, 2, SlotDebuff));
        Assert.AreEqual(PerkCatalog.JumpI, CardPerk(PerkCatalog.CategoryRunning, 2, SlotI));
        Assert.AreEqual(PerkCatalog.PitchFade, CardPerk(PerkCatalog.CategoryVisual, 0, SlotI));
        Assert.IsTrue(CardIsFlag(PerkCatalog.CategoryVisual, 0), "Pitch Fade is a switch");
        Assert.IsFalse(CardIsFlag(PerkCatalog.CategoryRunning, 2), "Jump I is a stage");
        Assert.IsTrue(CardIsFlag(PerkCatalog.CategoryVisual, 1));
        Assert.AreEqual("Landing Indicator", CardTitle(PerkCatalog.CategoryVisual, 1));
        Assert.AreEqual("BattedBallSpeed", IconName(PerkCatalog.BattedBallSpeedDebuff));
        Assert.AreEqual("LandingIndicator", IconName(PerkCatalog.LandingIndicator));
    }

    [TsukimiTest]
    public void StagePressesBecomeOneRequest()
    {
        Assert.AreEqual(ActionNone, StageAction(PerkCatalog.HomingI, PerkCatalog.HomingI));
        Assert.AreEqual(ActionNone, StageAction(0, 0));
        Assert.AreEqual(ActionAdd, StageAction(0, PerkCatalog.HomingII));
        Assert.AreEqual(ActionRemove, StageAction(PerkCatalog.HomingII, 0));
        Assert.AreEqual(ActionReplace, StageAction(PerkCatalog.MaxSpeedI, PerkCatalog.MaxSpeedDebuff));
        Assert.AreEqual("Homing II selected.", StatusText(ActionAdd, PerkRules.Ok, 0, PerkCatalog.HomingII, 0));
        Assert.AreEqual("Homing II removed.", StatusText(ActionRemove, PerkRules.Ok, PerkCatalog.HomingII, 0, 0));
        Assert.AreEqual("Max Speed Debuff selected (was Max Speed I).",
            StatusText(ActionReplace, PerkRules.Ok, PerkCatalog.MaxSpeedI, PerkCatalog.MaxSpeedDebuff, 0));
        Assert.AreEqual("Only the player who owns these perks can change them.",
            StatusText(ActionAdd, PerkRules.NotEditable, 0, PerkCatalog.Bunt, 0));
        Assert.AreEqual("", StatusText(ActionNone, PerkRules.Ok, 0, 0, 0));
    }

    [TsukimiTest]
    public void GrantedStagesAreTakenNotBought()
    {
        // Issue #52: on a granted series the granted stage takes the grant, STD declines it, and
        // any other stage is bought as usual.
        Assert.AreEqual(GrantTake, GrantAction(false, PerkCatalog.HomingI, PerkCatalog.HomingI), "from a paid stage or a decline");
        Assert.AreEqual(GrantTake, GrantAction(true, PerkCatalog.HomingI, PerkCatalog.HomingI), "already in use: idempotent");
        Assert.AreEqual(GrantDecline, GrantAction(true, PerkCatalog.HomingI, 0));
        Assert.AreEqual(GrantNone, GrantAction(false, PerkCatalog.HomingI, 0), "STD without the grant in use is a plain removal");
        Assert.AreEqual(GrantNone, GrantAction(true, PerkCatalog.HomingI, PerkCatalog.HomingII), "an upgrade is bought");
        Assert.AreEqual(GrantNone, GrantAction(false, 0, PerkCatalog.HomingI), "no grant");
    }

    [TsukimiTest]
    public void CardTexts()
    {
        Assert.AreEqual("Homing II: 50%", EffectLine(PerkCatalog.HomingII, false));
        Assert.AreEqual("Standard (no perk)", EffectLine(0, false));
        Assert.AreEqual("Off", EffectLine(0, true));
        Assert.AreEqual("Bunt: On", EffectLine(PerkCatalog.Bunt, true));
        Assert.AreEqual("III", BadgeText(PerkCatalog.SpinIII, "v"));
        Assert.AreEqual("v", BadgeText(PerkCatalog.SpinDebuff, "v"));
        Assert.AreEqual("", BadgeText(PerkCatalog.Bunt, "v"), "an on/off perk has no stage badge");
        Assert.AreEqual("", BadgeText(0, "v"));
        Assert.AreEqual("DEBUFF", StageLabel(SlotDebuff));
        Assert.AreEqual("STD", StageLabel(SlotStandard));
        Assert.AreEqual("III", StageLabel(SlotIII));
        Assert.AreEqual("EDITING BUILD 2   SLOTS 3 / 4", HeaderText(true, 1, 3, ""));
        Assert.AreEqual("EDITING BUILD 1   SLOTS 5 / 4   <color=#FF7366>BUILD INVALID: more than 4 buffs</color>",
            HeaderText(true, 0, 5, "BUILD INVALID: more than 4 buffs"));
        Assert.AreEqual("WAITING FOR YOUR PLAYER OBJECT", HeaderText(false, 0, 0, ""));
        Assert.AreEqual("Homing I (free) declined.", OptOutText(PerkRules.Ok, PerkCatalog.HomingI, true));
        Assert.AreEqual("Catch Radius I (free) selected.", OptOutText(PerkRules.Ok, PerkCatalog.CatchRadiusI, false));
        Assert.AreEqual("", OptOutText(PerkRules.NothingChanged, PerkCatalog.CatchRadiusI, false));
        Assert.AreEqual("27 / 30 pt", PerkCards.PointsText(27, 30));
        Assert.IsTrue(PerkCards.WithinBudget(30, 30));
        Assert.IsFalse(PerkCards.WithinBudget(31, 30));
        Assert.AreEqual(PerkCatalog.BattedBallSpeedI, DescribedPerk(PerkCatalog.CategoryBatting, 2), "the buff describes the card");
    }

    [TsukimiTest]
    public void AbilityLines()
    {
        Assert.AreEqual("Max Speed: 8.00 -> 8.40 m/s (+5.0%)",
            PercentLine("Max Speed", 8f, 8.4f, 0.05f, "m/s", "F2", PlayerPerkBehaviour.StatApplied));
        Assert.AreEqual("Max Speed: 8.00 -> 6.00 m/s (-25.0%)",
            PercentLine("Max Speed", 8f, 6f, -0.25f, "m/s", "F2", PlayerPerkBehaviour.StatApplied));
        Assert.AreEqual("Max Speed: not available (system not connected)",
            PercentLine("Max Speed", 0f, 0f, 0f, "m/s", "F2", PlayerPerkBehaviour.StatUnavailable));
        Assert.AreEqual("Jump Height: 0.46 -> 0.46 m (+19.6%) - not applied",
            PercentLine("Jump Height", 0.46f, 0.46f, 0.55f / 0.46f - 1f, "m", "F2", PlayerPerkBehaviour.StatUnavailable));
        Assert.AreEqual("Catch Radius: not reported (no PerkEffects for this player)",
            PercentLine("Catch Radius", 0f, 0f, 0f, "cm", "F1", PlayerPerkBehaviour.StatNotReported));
        Assert.AreEqual("+0.0%", SignedPercent(0.0001f));
        Assert.IsTrue(Mathf.Abs(RatioModifier(6.24f, 6.864f) - 0.1f) < 0.0001f, "the percentage of what Locomotion uses");
        Assert.AreEqual(0f, RatioModifier(0f, 3f));
        Assert.AreEqual("Batted Ball Speed: up to 185 km/h (std 162; bonus from Power 0.85 and quality 0.90)", BattedSpeedLine(185f));
        Assert.AreEqual("Batted Ball Speed: capped at 144 km/h (std 162)", BattedSpeedLine(144f));
        Assert.AreEqual("Batted Ball Speed: 162 km/h top (std)", BattedSpeedLine(162f));
        Assert.AreEqual("Spin: 4S 2200 rpm, breaking x1.00, Split 900, Change 1650 rpm, Knuckle SSW 0.040", SpinLine(0));
        Assert.AreEqual("Spin: 4S 2800 rpm, breaking x1.40, Split 180, Change 1350 rpm, Knuckle SSW 0.055", SpinLine(3));
    }

    [TsukimiTest(maxSteps: 5000000)]
    public void OnePageHoldsEveryCategoryInSections()
    {
        int[] table = new int[PageCardMax * SlotCount];
        int[] categories = new int[PageCardMax];
        int cards = PerkCards.AllCards(table, categories);
        Assert.AreEqual(17, cards, "6 + 4 + 3 + 2 + 2 cards");
        Assert.IsTrue(cards <= PageCardMax);
        Assert.AreEqual(0, PerkCards.FirstCardOf(PerkCatalog.CategoryBatting));
        Assert.AreEqual(6, PerkCards.FirstCardOf(PerkCatalog.CategoryPitching));
        Assert.AreEqual(10, PerkCards.FirstCardOf(PerkCatalog.CategoryRunning));
        Assert.AreEqual(13, PerkCards.FirstCardOf(PerkCatalog.CategoryFielding));
        Assert.AreEqual(15, PerkCards.FirstCardOf(PerkCatalog.CategoryVisual));
        for (int category = 0; category < PerkCatalog.CategoryCount; category++)
        {
            int first = PerkCards.FirstCardOf(category);
            int count = CardCount(category);
            for (int card = 0; card < count; card++)
            {
                Assert.AreEqual(category, categories[first + card]);
                for (int slot = 0; slot < SlotCount; slot++)
                    Assert.AreEqual(CardPerk(category, card, slot), table[(first + card) * SlotCount + slot], "the same card as its category's");
            }
        }
    }

    [TsukimiTest]
    public void StageLabelsShowPointsBanAndFree()
    {
        Assert.AreEqual("II\n-14", PerkCards.StageText(SlotII, PerkCatalog.PitchSpeedII, false, false));
        Assert.AreEqual("DEBUFF\n+4", PerkCards.StageText(SlotDebuff, PerkCatalog.PitchSpeedDebuff, false, false));
        Assert.AreEqual("STD", PerkCards.StageText(SlotStandard, 0, false, false));
        Assert.AreEqual("II\nBAN", PerkCards.StageText(SlotII, PerkCatalog.PitchSpeedII, true, false), "a ban wins over the grant");
        Assert.AreEqual("I\nFREE", PerkCards.StageText(SlotI, PerkCatalog.HomingI, false, true));
    }
}
