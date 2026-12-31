using Tsukimi;
using UnityEngine;

public partial class PerkPageBehaviour
{
    [TsukimiTest(maxSteps: 5000000)]
    public void EveryPerkIsOnExactlyOneCardSlot()
    {
        int[] table = new int[PageCardMax * SlotCount];
        int[] categories = new int[PageCardMax];
        int cards = PerkCards.AllCards(table, categories);
        Assert.AreEqual(17, cards, "6 + 4 + 3 + 2 + 2 cards");
        int total = 0;
        for (int card = 0; card < cards; card++)
        {
            Assert.AreEqual(0, table[card * SlotCount + SlotStandard], "the normal stage is no perk");
            string series = "";
            for (int slot = 0; slot < SlotCount; slot++)
            {
                int id = table[card * SlotCount + slot];
                if (id == 0) continue;
                total++;
                if (series == "") series = PerkCatalog.SeriesName(id);
                Assert.AreEqual(categories[card], PerkCatalog.Category(id));
                Assert.AreEqual(series, PerkCatalog.SeriesName(id), "one series per card");
                Assert.AreEqual(slot, PerkCards.SlotOf(id));
            }
        }
        Assert.AreEqual(PerkCatalog.PerkCount, total, "every perk is on a card; none is cut off");
        Assert.AreEqual(0, PerkCards.FirstCardOf(PerkCatalog.CategoryBatting));
        Assert.AreEqual(6, PerkCards.FirstCardOf(PerkCatalog.CategoryPitching));
        Assert.AreEqual(10, PerkCards.FirstCardOf(PerkCatalog.CategoryRunning));
        Assert.AreEqual(13, PerkCards.FirstCardOf(PerkCatalog.CategoryFielding));
        Assert.AreEqual(15, PerkCards.FirstCardOf(PerkCatalog.CategoryVisual));
    }

    [TsukimiTest(maxSteps: 5000000)]
    public void CardsFollowTheCatalogSeries()
    {
        int[] table = new int[PageCardMax * SlotCount];
        PerkCards.AllCards(table, null);
        Assert.AreEqual(PerkCatalog.Bunt, table[SlotI]);
        Assert.AreEqual(0, table[SlotCount + SlotDebuff], "Homing has no debuff");
        Assert.AreEqual(PerkCatalog.HomingIII, table[SlotCount + SlotIII]);
        Assert.AreEqual(PerkCatalog.BattedBallSpeedDebuff, table[2 * SlotCount + SlotDebuff]);
        Assert.AreEqual(PerkCatalog.ContactRangeI, table[4 * SlotCount + SlotI]);
        Assert.AreEqual(0, table[4 * SlotCount + SlotII]);
        Assert.AreEqual(PerkCatalog.PitchRepertoireIII, table[9 * SlotCount + SlotIII]);
        Assert.AreEqual(PerkCatalog.JumpI, table[12 * SlotCount + SlotI]);
        Assert.AreEqual(PerkCatalog.ThrowSpeedIII, table[14 * SlotCount + SlotIII]);
        Assert.AreEqual("PitchRepertoire", IconName(PerkCatalog.PitchRepertoireI));
        Assert.AreEqual("BattedBallSpeed", IconName(PerkCatalog.BattedBallSpeedDebuff));
    }

    [TsukimiTest(maxSteps: 5000000)]
    public void ThePerkNamesFollowTheCards()
    {
        Assert.AreEqual("Bunt", NameOf(PerkCatalog.Bunt));
        Assert.AreEqual("Power", NameOf(PerkCatalog.BattedBallSpeedDebuff));
        Assert.AreEqual("Velocity", NameOf(PerkCatalog.PitchSpeedII));
        Assert.AreEqual("Pitch slots", NameOf(PerkCatalog.PitchRepertoireDebuff));
        Assert.AreEqual("Speed", NameOf(PerkCatalog.MaxSpeedI));
        Assert.AreEqual("Catch range", NameOf(PerkCatalog.CatchRadiusI));
        Assert.AreEqual("Landing guide", NameOf(PerkCatalog.LandingIndicator));
    }

    [TsukimiTest]
    public void StagePressesBecomeOneRequest()
    {
        Assert.AreEqual(ActionNone, StageAction(PerkCatalog.HomingI, PerkCatalog.HomingI));
        Assert.AreEqual(ActionNone, StageAction(0, 0));
        Assert.AreEqual(ActionAdd, StageAction(0, PerkCatalog.HomingII));
        Assert.AreEqual(ActionRemove, StageAction(PerkCatalog.HomingII, 0));
        Assert.AreEqual(ActionReplace, StageAction(PerkCatalog.MaxSpeedI, PerkCatalog.MaxSpeedDebuff));
    }

    [TsukimiTest]
    public void GrantedStagesAreTakenNotBought()
    {
        // Issue #52: on a granted series the granted stage takes the grant, the normal stage
        // declines it, and any other stage is bought as usual.
        Assert.AreEqual(GrantTake, GrantAction(false, PerkCatalog.HomingI, PerkCatalog.HomingI), "from a paid stage or a decline");
        Assert.AreEqual(GrantTake, GrantAction(true, PerkCatalog.HomingI, PerkCatalog.HomingI), "already in use: idempotent");
        Assert.AreEqual(GrantDecline, GrantAction(true, PerkCatalog.HomingI, 0));
        Assert.AreEqual(GrantNone, GrantAction(false, PerkCatalog.HomingI, 0), "without the grant in use a plain removal");
        Assert.AreEqual(GrantNone, GrantAction(true, PerkCatalog.HomingI, PerkCatalog.HomingII), "an upgrade is bought");
        Assert.AreEqual(GrantNone, GrantAction(false, 0, PerkCatalog.HomingI), "no grant");
    }

    [TsukimiTest]
    public void StageLabelsShowPointsBannedAndFree()
    {
        Assert.AreEqual("II\n<size=86%>−14", StageLabel(SlotII, PerkCatalog.PitchSpeedII, false, false));
        Assert.AreEqual("▼\n<size=86%>+4", StageLabel(SlotDebuff, PerkCatalog.PitchSpeedDebuff, false, false));
        Assert.AreEqual("Normal", StageLabel(SlotStandard, 0, false, false));
        Assert.AreEqual("II\n<size=86%>BAN", StageLabel(SlotII, PerkCatalog.PitchSpeedII, true, true), "a ban wins over the grant");
        Assert.AreEqual("I\n<size=86%>FREE", StageLabel(SlotI, PerkCatalog.HomingI, false, true));
        Assert.IsTrue(StageLabel(SlotI, PerkCatalog.Bunt, false, false).StartsWith("ON"), "an on / off perk");
    }

    [TsukimiTest]
    public void TheSlotColourSaysFullAndOver()
    {
        Assert.AreEqual(buffColor, SlotsColor(0));
        Assert.AreEqual(buffColor, SlotsColor(PerkRules.SlotLimit - 1));
        Assert.AreEqual(slotsFullColor, SlotsColor(PerkRules.SlotLimit));
        Assert.AreEqual(badColor, SlotsColor(PerkRules.SlotLimit + 1), "a saved build over the limit");
    }

    [TsukimiTest]
    public void OnlyPaidUpgradesUseASlotAndComeFirst()
    {
        Assert.IsTrue(UsesSlot(PerkCatalog.HomingI, false));
        Assert.IsTrue(!UsesSlot(PerkCatalog.HomingI, true), "granted");
        Assert.IsTrue(!UsesSlot(PerkCatalog.SpinDebuff, false), "weaker");
        int[] chosen = { PerkCatalog.SpinDebuff, PerkCatalog.HomingII, PerkCatalog.MaxSpeedDebuff, PerkCatalog.JumpI, 0 };
        int[] ordered = new int[5];
        UpgradesFirst(chosen, 4, ordered);
        Assert.AreEqual(PerkCatalog.HomingII, ordered[0]);
        Assert.AreEqual(PerkCatalog.JumpI, ordered[1]);
        Assert.AreEqual(PerkCatalog.SpinDebuff, ordered[2]);
        Assert.AreEqual(PerkCatalog.MaxSpeedDebuff, ordered[3]);
        Assert.AreEqual(0, ordered[4], "only the chosen ones");
    }

    [TsukimiTest]
    public void EffectsAreShownFromTheNormalValue()
    {
        Assert.AreEqual("0 → 60 %", EffectText(PerkCatalog.HomingII));
        Assert.AreEqual("8.0 → 9.4 m/s", EffectText(PerkCatalog.MaxSpeedII));
        Assert.AreEqual("120 → 105 km/h", EffectText(PerkCatalog.PitchSpeedDebuff));
        Assert.AreEqual("18 → 12 cm", EffectText(PerkCatalog.CatchRadiusDebuff));
        Assert.AreEqual("0.46 → 0.55 m", EffectText(PerkCatalog.JumpI));
        Assert.AreEqual("0 → 20 ms", EffectText(PerkCatalog.TimingII));
        Assert.AreEqual("2 → 4", EffectText(PerkCatalog.PitchRepertoireII));
        Assert.AreEqual("", EffectText(PerkCatalog.SpinDebuff), "the stage says it");
        Assert.AreEqual("", EffectText(PerkCatalog.PitchFade));
        Assert.AreEqual("▼", StageName(PerkCatalog.SpinDebuff));
        Assert.AreEqual("ON", StageName(PerkCatalog.PitchFade));
        Assert.AreEqual("II", StageName(PerkCatalog.HomingII));
    }

    [TsukimiTest(maxSteps: 5000000)]
    public void TheStatusSaysWhyABuildIsNotInForce()
    {
        Assert.AreEqual("", StatusText(PerkRules.Ok, true, PerkRules.Ok, 0));
        Assert.AreEqual("", StatusText(PerkRules.Ok, true, PerkRules.InsufficientPoints, 0), "shown beside the points");
        Assert.AreEqual("Up to 4 upgrades", StatusText(PerkRules.SlotsFull, true, PerkRules.Ok, 0));
        Assert.AreEqual("A chosen perk is BAN: Velocity", StatusText(PerkRules.Ok, true, PerkRules.Banned, PerkCatalog.PitchSpeedII));
        Assert.AreEqual("Could not change it", StatusText(PerkRules.NotEditable, true, PerkRules.Ok, 0));
        Assert.AreEqual("Loading your saved data", StatusText(PerkRules.Ok, false, PerkRules.Ok, 0));
    }
}
