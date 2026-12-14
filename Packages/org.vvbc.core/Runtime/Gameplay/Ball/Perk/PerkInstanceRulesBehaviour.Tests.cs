using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

public partial class PerkInstanceRulesBehaviour
{
    [TsukimiTest]
    public void TheDefaultsAreInForceUntilTheFirstEdit()
    {
        Assert.AreEqual(0, revision);
        Assert.IsTrue(IsBanned(PerkCatalog.PitchSpeedII));
        Assert.IsTrue(IsBanned(PerkCatalog.PitchSpeedIII));
        Assert.IsFalse(IsBanned(PerkCatalog.PitchSpeedI));
        Assert.AreEqual(PerkCatalog.HomingI, GrantedOf(PerkCatalog.GroupHoming));
        Assert.AreEqual(PerkCatalog.CatchRadiusI, GrantedOf(PerkCatalog.GroupCatchRadius));
        Assert.AreEqual(0, GrantedOf(PerkCatalog.GroupSpin));
    }

    [TsukimiTest]
    public void TheUmpireEditsBansAndGrants()
    {
        Mimic.Join();
        Assert.IsTrue(CanEdit());
        Assert.AreEqual(PerkRules.Ok, TrySetBanned(PerkCatalog.HomingIII, true));
        Assert.AreEqual(1, revision);
        Assert.IsTrue(IsBanned(PerkCatalog.HomingIII));
        Assert.IsTrue(IsBanned(PerkCatalog.PitchSpeedII), "the defaults are the starting point of the first edit");
        Assert.AreEqual(PerkRules.NothingChanged, TrySetBanned(PerkCatalog.HomingIII, true));
        Assert.AreEqual(1, revision, "no change, no send");
        Assert.AreEqual(PerkRules.Ok, TrySetGrant(PerkCatalog.GroupHoming, PerkCatalog.HomingII));
        Assert.AreEqual(PerkCatalog.HomingII, GrantedOf(PerkCatalog.GroupHoming), "one stage per series");
        Assert.AreEqual(2, granted.Length);
        Assert.AreEqual(PerkRules.Banned, TrySetGrant(PerkCatalog.GroupHoming, PerkCatalog.HomingIII));
        Assert.AreEqual(PerkRules.UnknownPerk, TrySetGrant(PerkCatalog.GroupCatchRadius, PerkCatalog.CatchRadiusDebuff), "no debuff grant");
        Assert.AreEqual(PerkRules.UnknownPerk, TrySetGrant(PerkCatalog.GroupCatchRadius, PerkCatalog.HomingI), "a stage of the series");
        Assert.AreEqual(PerkRules.Ok, TrySetBanned(PerkCatalog.HomingII, true));
        Assert.AreEqual(0, GrantedOf(PerkCatalog.GroupHoming), "a ban takes the perk out of the grants");
        Assert.AreEqual(PerkRules.Ok, TrySetGrant(PerkCatalog.GroupCatchRadius, 0));
        Assert.AreEqual(0, granted.Length);
        Assert.AreEqual(PerkRules.NothingChanged, TrySetGrant(PerkCatalog.GroupCatchRadius, 0));
        Assert.AreEqual(PerkRules.Ok, _ResetToDefaults());
        Assert.AreEqual(PerkCatalog.HomingI, GrantedOf(PerkCatalog.GroupHoming));
        Assert.IsFalse(IsBanned(PerkCatalog.HomingIII));
        Assert.AreEqual(5, revision, "a reset is an edit too, so every client takes it");
    }

    [TsukimiTest]
    public void RulesReachEveryClientAndLateJoiners()
    {
        VRCPlayerApi umpire = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        TrySetBanned(PerkCatalog.BattedBallSpeedIII, true);
        TrySetGrant(PerkCatalog.GroupLandingIndicator, PerkCatalog.LandingIndicator);
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsFalse(CanEdit());
        Assert.AreEqual(PerkRules.NotEditable, TrySetBanned(PerkCatalog.Bunt, true));
        Assert.AreEqual(2, revision);
        Assert.IsTrue(IsBanned(PerkCatalog.BattedBallSpeedIII));
        Assert.AreEqual(PerkCatalog.LandingIndicator, GrantedOf(PerkCatalog.GroupLandingIndicator));
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual(2, revision);
        Assert.IsTrue(IsBanned(PerkCatalog.PitchSpeedIII), "the edited list, not the defaults again");
    }

    [TsukimiTest]
    public void ANewUmpireContinuesFromTheReceivedRules()
    {
        VRCPlayerApi first = Mimic.Join();
        VRCPlayerApi second = Mimic.Join();
        TrySetBanned(PerkCatalog.Bunt, true);
        Mimic.Deliver();
        Mimic.Become(second);
        Networking.SetOwner(second, gameObject);
        Assert.IsTrue(CanEdit());
        Assert.AreEqual(PerkRules.Ok, TrySetBanned(PerkCatalog.JumpI, true));
        Assert.AreEqual(2, revision);
        Assert.IsTrue(IsBanned(PerkCatalog.Bunt), "the received ban is kept");
        Mimic.Deliver();
        Mimic.Become(first);
        Assert.IsTrue(IsBanned(PerkCatalog.JumpI));
    }

    [TsukimiTest]
    public void ReceivedRulesAreSanitized()
    {
        Mimic.Join();
        int[] bans = { PerkCatalog.Bunt, 9999, PerkCatalog.Bunt };
        int[] grants = { PerkCatalog.Bunt, PerkCatalog.HomingI, PerkCatalog.HomingII, PerkCatalog.SpinDebuff, 77 };
        Assert.IsTrue(ReceiveRules(bans, grants, 3));
        Assert.AreEqual(1, banned.Length);
        Assert.AreEqual(1, granted.Length, "banned, second stage, debuff and unknown grants are dropped");
        Assert.AreEqual(PerkCatalog.HomingI, granted[0]);
        Assert.IsFalse(ReceiveRules(new int[0], new int[0], 3), "the same revision again");
        Assert.IsTrue(ReceiveRules(null, null, 4));
        Assert.AreEqual(0, banned.Length);
    }
}
