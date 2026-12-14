using Tsukimi;
using UnityEngine;

// Out of play (docs/development/automatic-umpire.md#out-of-play): the exit of a batted ball found
// in the tracker's samples, its ruling and what the award does to the play. Same field as
// UmpireEngineBehaviour.Tests.cs (home at the origin, first base on +x+z, third base on -x+z);
// the stadium below is axis-aligned boxes around it.
public partial class UmpireEngineBehaviour
{
    private const float TestRadius = 0.037f;

    private void ZoneForTest(int kind, Vector3 center, Vector3 half)
    {
        int at = _zoneCount++;
        _zoneKind[at] = kind;
        _zoneCenter[at] = center;
        _zoneAxisX[at] = Vector3.right;
        _zoneAxisY[at] = Vector3.up;
        _zoneAxisZ[at] = Vector3.forward;
        _zoneHalf[at] = half;
        _zonesLoaded = true;
    }

    // Outfield stands behind a fence at z 105 (home-run boundary), foul stands beyond x ±40, two
    // dugouts by the lines, a scoreboard over fair ground (general), the left-field pole (fence 3 m).
    private void StadiumForTest()
    {
        _zoneCount = 0;
        _zoneBallRadius = TestRadius;
        ZoneForTest(OutOfPlayRules.ExitHomeRunBoundary, new Vector3(0f, 10f, 110f), new Vector3(60f, 10f, 5f));
        ZoneForTest(OutOfPlayRules.ExitGeneral, new Vector3(-45f, 5f, 20f), new Vector3(5f, 5f, 25f));
        ZoneForTest(OutOfPlayRules.ExitGeneral, new Vector3(45f, 5f, 20f), new Vector3(5f, 5f, 25f));
        ZoneForTest(OutOfPlayRules.ExitGeneral, new Vector3(-20f, 1f, 5f), new Vector3(3f, 1.5f, 6f));
        ZoneForTest(OutOfPlayRules.ExitGeneral, new Vector3(20f, 1f, 5f), new Vector3(3f, 1.5f, 6f));
        ZoneForTest(OutOfPlayRules.ExitGeneral, new Vector3(30f, 15f, 90f), new Vector3(4f, 4f, 2f));
        _poleCount = 1;
        _polePosition[0] = new Vector3(-70.71f, 0f, 70.71f);
        _poleRadius = 0.15f;
        _poleBottom = 3f;
        _poleTop = 20f;
        _exitDistance = 0f;
    }

    private void NoZonesForTest()
    {
        _zoneCount = 0;
        _poleCount = 0;
        _exitDistance = 0f;
        _zoneBallRadius = TestRadius;
        _zonesLoaded = true;
    }

    // Two samples of the batted flight of pitch number (grounded as the ball says at each).
    private void FlyForTest(int number, Vector3 from, double fromTime, Vector3 to, double toTime, bool grounded)
    {
        TrackSample(true, grounded, TP, number, from, Vector3.one * 20f, AtForTest(fromTime));
        TrackSample(true, grounded, TP, number, to, Vector3.one * 20f, AtForTest(toTime));
    }

    private int RunsForTest() { return _p[PlayRules.DRuns]; }
    private int AwayHitsForTest() { return _p[PlayRules.DHits + RosterRules.TeamAway]; }

    // ---- Geometry ----

    [TsukimiTest]
    public void ExitsAreFoundWhereThePathFirstEntersAZone()
    {
        Vector3 c = new Vector3(0f, 0f, 10f);
        Vector3 half = new Vector3(1f, 1f, 0.05f);
        float f = OutOfPlayRules.BoxEntry(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 20f), c, Vector3.right, Vector3.up, Vector3.forward, half, 0.04f);
        Assert.IsTrue(Mathf.Abs(f - (10f - 0.05f - 0.04f) / 20f) < 1e-4f, "a thin box crossed within one step is found where it was entered");
        Assert.AreEqual(OutOfPlayRules.NoEntry, OutOfPlayRules.BoxEntry(new Vector3(2f, 0f, 0f), new Vector3(2f, 0f, 20f), c, Vector3.right, Vector3.up, Vector3.forward, half, 0.04f), "beside it: none");
        Assert.AreEqual(OutOfPlayRules.NoEntry, OutOfPlayRules.BoxEntry(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 9.5f), c, Vector3.right, Vector3.up, Vector3.forward, half, 0.04f), "short of it: none");
        Assert.AreEqual(OutOfPlayRules.AlreadyInside, OutOfPlayRules.BoxEntry(c, c + Vector3.forward, c, Vector3.right, Vector3.up, Vector3.forward, half, 0.04f));
        // A box turned 90° about y: its x half extent lies along world z.
        float r = OutOfPlayRules.BoxEntry(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 20f), c, Vector3.forward, Vector3.up, Vector3.left, new Vector3(3f, 1f, 1f), 0f);
        Assert.IsTrue(Mathf.Abs(r - 7f / 20f) < 1e-4f, "rotated boxes use their own axes");
        Assert.IsTrue(OutOfPlayRules.InsideBox(c + new Vector3(0f, 0f, 0.08f), c, Vector3.right, Vector3.up, Vector3.forward, half, 0.04f), "the radius counts");

        Vector3 pole = new Vector3(0f, 0f, 10f);
        float p = OutOfPlayRules.PoleEntry(new Vector3(-5f, 8f, 10f), new Vector3(5f, 8f, 10f), pole, 0.15f, 3f, 20f, 0.04f);
        Assert.IsTrue(Mathf.Abs(p - (5f - 0.19f) / 10f) < 1e-3f, "the pole above the fence");
        Assert.AreEqual(OutOfPlayRules.NoEntry, OutOfPlayRules.PoleEntry(new Vector3(-5f, 1f, 10f), new Vector3(5f, 1f, 10f), pole, 0.15f, 3f, 20f, 0.04f), "below the fence top the pole does not count");
        Assert.AreEqual(OutOfPlayRules.NoEntry, OutOfPlayRules.PoleEntry(new Vector3(-5f, 8f, 11f), new Vector3(5f, 8f, 11f), pole, 0.15f, 3f, 20f, 0.04f), "passing it");
    }

    [TsukimiTest]
    public void TheOutcomeTableFollowsTheRules()
    {
        int u = FairFoulRules.Undecided, fair = FairFoulRules.Fair, foul = FairFoulRules.Foul;
        int hr = OutOfPlayRules.ExitHomeRunBoundary, gen = OutOfPlayRules.ExitGeneral, pole = OutOfPlayRules.ExitFoulPole;
        Assert.AreEqual(OutOfPlayRules.OutcomeHomeRun, OutOfPlayRules.Outcome(hr, false, u, true), "fair fly over the outfield stands");
        Assert.AreEqual(OutOfPlayRules.OutcomeFoul, OutOfPlayRules.Outcome(hr, false, u, false), "foul fly over the stands beyond the pole");
        Assert.AreEqual(OutOfPlayRules.OutcomeFoul, OutOfPlayRules.Outcome(gen, false, u, false), "foul fly into the foul stands");
        Assert.AreEqual(OutOfPlayRules.OutcomeTwoBases, OutOfPlayRules.Outcome(gen, false, u, true), "fair fly over a general boundary: not a home run, two bases");
        Assert.AreEqual(OutOfPlayRules.OutcomeTwoBases, OutOfPlayRules.Outcome(gen, false, fair, true), "a fly ruled fair leaving over a general boundary: two bases");
        Assert.AreEqual(OutOfPlayRules.OutcomeHomeRun, OutOfPlayRules.Outcome(hr, false, fair, true));
        Assert.AreEqual(OutOfPlayRules.OutcomeHomeRun, OutOfPlayRules.Outcome(pole, false, u, true), "the pole in flight");
        Assert.AreEqual(OutOfPlayRules.OutcomeTwoBases, OutOfPlayRules.Outcome(pole, true, u, true), "the pole on the bounce: two bases");
        Assert.AreEqual(OutOfPlayRules.OutcomeTwoBases, OutOfPlayRules.Outcome(hr, true, fair, true), "bounced over the fence");
        Assert.AreEqual(OutOfPlayRules.OutcomeTwoBases, OutOfPlayRules.Outcome(gen, true, fair, false), "fair already: into a dugout is two bases, never foul");
        Assert.AreEqual(OutOfPlayRules.OutcomeFoul, OutOfPlayRules.Outcome(gen, true, u, false), "a grounder rolling out over foul ground before the bases");
        Assert.AreEqual(OutOfPlayRules.OutcomeTwoBases, OutOfPlayRules.Outcome(gen, true, u, true), "a grounder leaving over fair ground before the bases: two bases");
        Assert.AreEqual(OutOfPlayRules.OutcomeTwoBases, OutOfPlayRules.Outcome(gen, true, u, true));
        Assert.AreEqual(OutOfPlayRules.OutcomeFoul, OutOfPlayRules.Outcome(hr, true, foul, true), "foul already");
        // Any other kind of exit (a zone type not known, the legacy distance) is a general one.
        Assert.AreEqual(OutOfPlayRules.OutcomeTwoBases, OutOfPlayRules.Outcome(OutOfPlayRules.ExitDistance, false, u, true));
        Assert.AreEqual(OutOfPlayRules.OutcomeFoul, OutOfPlayRules.Outcome(OutOfPlayRules.ExitDistance, false, u, false));
        Assert.AreEqual(OutOfPlayRules.OutcomeTwoBases, OutOfPlayRules.Outcome(99, true, fair, false));
        Assert.AreEqual(OutOfPlayRules.OutcomeFoul, OutOfPlayRules.Outcome(99, false, u, false));
    }

    // ---- Rulings ----

    [TsukimiTest]
    public void FliesIntoTheFoulStandsAreFouls()
    {
        NewGameForTest();
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(-30f, 8f, 18f), hit + 1.0, new Vector3(-44f, 6f, 20f), hit + 1.05, false);
        Assert.AreEqual(OutOfPlayRules.ExitGeneral, _exitKind, "left-field foul stands");
        PassForTest(hit + 1.2);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFoul), "decisionDelaySeconds after the exit first");
        PassForTest(hit + 2.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul));
        Assert.IsTrue(_deadForTest && _deadCauseForTest == PlayRules.DeadFoul);
        Assert.AreEqual(1, StrikesForTest());

        // Right field, with two strikes: no strike.
        NewGameForTest();
        StadiumForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        hit = HitPitchForTest(3, 109.0);
        FlyForTest(3, new Vector3(30f, 8f, 18f), hit + 1.0, new Vector3(44f, 6f, 20f), hit + 1.05, false);
        PassForTest(hit + 2.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul));
        Assert.AreEqual(2, StrikesForTest(), "a foul with two strikes is no strike");
    }

    [TsukimiTest]
    public void FairFliesOverTheOutfieldStandsAreHomeRuns()
    {
        NewGameForTest();
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(0f, 15f, 100f), hit + 4.0, new Vector3(0f, 14f, 108f), hit + 4.05, false);
        Assert.AreEqual(OutOfPlayRules.ExitHomeRunBoundary, _exitKind);
        Assert.IsTrue(Mathf.Abs(_exitPoint.z - (105f - TestRadius)) < 0.01f, "the exit is where the ball entered, not the next sample");
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "the fair ball first");
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward), "then the home run");
        Assert.IsTrue(_endsLive, "the award ends the live period");
        Assert.AreEqual(1, RunsForTest(), "bases empty: one run");
        Assert.AreEqual(1, AwayHitsForTest(), "one hit");
        Assert.AreEqual(0, OnBaseForTest(1) + OnBaseForTest(2) + OnBaseForTest(3), "nobody on base");
        Assert.AreEqual(12, BatterForTest(), "the next batter is up");
        Assert.AreEqual(1, _p[PlayRules.DPaEnded], "one plate appearance ended");
        Assert.AreEqual(PlayRules.DeadHomeRun, PlayRules.EndCause(PlayRules.JudgeOutOfPlayAward, RunnerRules.Scored));

        // Bases loaded: four runs, one hit, the bases cleared.
        NewGameWithRunnersForTest(11, 12, 13);
        StadiumForTest();
        hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(-20f, 15f, 100f), hit + 4.0, new Vector3(-20f, 14f, 108f), hit + 4.05, false);
        PassForTest(hit + 5.0);
        Assert.AreEqual(4, RunsForTest(), "a grand slam");
        Assert.AreEqual(1, AwayHitsForTest());
        Assert.AreEqual(0, OnBaseForTest(1) + OnBaseForTest(2) + OnBaseForTest(3));
        Assert.AreEqual(0, _p[PlayRules.PendingCount]);
    }

    [TsukimiTest]
    public void TheFoulPoleAboveTheFenceIsAHomeRun()
    {
        NewGameForTest();
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(-73f, 10f, 68.4f), hit + 4.0, new Vector3(-68.4f, 10f, 73f), hit + 4.05, false);
        Assert.AreEqual(OutOfPlayRules.ExitFoulPole, _exitKind);
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        Assert.AreEqual(1, RunsForTest());

        // The same path below the fence top: nothing leaves the field.
        NewGameForTest();
        StadiumForTest();
        hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(-73f, 1f, 68.4f), hit + 4.0, new Vector3(-68.4f, 1f, 73f), hit + 4.05, false);
        Assert.AreEqual(OutOfPlayRules.ExitNone, _exitKind, "the pole's foot does not count");
    }

    [TsukimiTest]
    public void ATouchAtThePoleBetweenSamplesIsThePole()
    {
        // The samples pass beside the pole (the touch turned the ball away between them); the
        // touch is reported a step later on the foul side: the pole, a home run.
        NewGameForTest();
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(-69f, 11f, 69f), hit + 3.9, new Vector3(-71.5f, 10f, 70.6f), hit + 4.0, false);
        Assert.AreEqual(OutOfPlayRules.ExitNone, _exitKind, "the sweep misses it");
        FenceForTest(1, new Vector3(-71.1f, 10.5f, 70.71f), hit + 3.95);
        Assert.AreEqual(OutOfPlayRules.ExitFoulPole, _exitKind);
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFoul));
        Assert.AreEqual(1, RunsForTest());

        // A metre from it, or at its foot: the stands over foul ground.
        NewGameForTest();
        StadiumForTest();
        hit = HitPitchForTest(1, 101.0);
        FenceForTest(1, new Vector3(-71.9f, 10.5f, 70.71f), hit + 3.95);
        Assert.AreEqual(OutOfPlayRules.ExitNone, _exitKind);
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul));
        NewGameForTest();
        StadiumForTest();
        hit = HitPitchForTest(1, 101.0);
        FenceForTest(1, new Vector3(-71.1f, 1f, 70.71f), hit + 3.95);
        Assert.AreEqual(OutOfPlayRules.ExitNone, _exitKind, "below the fence top");
    }

    [TsukimiTest]
    public void FairBallsLeavingAfterTheGroundAreTwoBases()
    {
        // Bounced over the outfield fence, runners on first and second: from where they started,
        // the runner from second scores, first goes to third, the batter to second.
        NewGameWithRunnersForTest(11, 12, 0);
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, new Vector3(0f, 0f, 95f), hit + 3.0);
        FlyForTest(1, new Vector3(0f, 0.5f, 100f), hit + 3.2, new Vector3(0f, 0.4f, 108f), hit + 3.3, true);
        PassForTest(hit + 4.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        Assert.AreEqual(1, RunsForTest(), "the runner from second scores");
        Assert.AreEqual(11, OnBaseForTest(3), "first to third");
        Assert.AreEqual(14, OnBaseForTest(2), "the batter to second");
        Assert.AreEqual(0, OnBaseForTest(1));
        Assert.AreEqual(1, AwayHitsForTest());

        // A fair ball ruled earlier rolls into the dugout: two bases, the batter-runner and the
        // plate appearance from the fair ball only.
        NewGameForTest();
        StadiumForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(30f, 2f), hit + 1.0);
        PassForTest(hit + 1.6);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall));
        Assert.AreEqual(1, _p[PlayRules.RunnerSeq], "one batter-runner");
        FlyForTest(1, new Vector3(25f, 0.1f, 5f), hit + 3.0, new Vector3(21f, 0.1f, 5f), hit + 3.05, true);
        PassForTest(hit + 4.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFairBall), "the fair ball is not ruled again");
        Assert.AreEqual(2, BaseOfForTest(11), "the batter to second");
        Assert.AreEqual(1, _p[PlayRules.RunnerSeq], "no second batter-runner");
        Assert.AreEqual(1, _p[PlayRules.DPaEnded], "the plate appearance ended once");
        Assert.AreEqual(1, AwayHitsForTest(), "one hit");
    }

    [TsukimiTest]
    public void AFairBallNeverBecomesFoulByWhereItLeaves()
    {
        NewGameForTest();
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(40f, 2f), hit + 1.0);
        PassForTest(hit + 1.6);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall));
        FlyForTest(1, new Vector3(38f, 0.1f, 30f), hit + 3.0, new Vector3(42f, 0.1f, 30f), hit + 3.05, true);
        PassForTest(hit + 4.0);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFoul), "into the foul stands after a fair ball");
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        Assert.AreEqual(2, BaseOfForTest(11));
    }

    [TsukimiTest]
    public void GroundersRollingOutBeforeTheBasesAreFouls()
    {
        NewGameForTest();
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(3f, 8f), hit + 0.4);
        FlyForTest(1, new Vector3(-12f, 0.1f, 5f), hit + 1.0, new Vector3(-18f, 0.1f, 5f), hit + 1.05, true);
        PassForTest(hit + 2.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "into the third-base dugout before the base");
        Assert.IsFalse(RuledForTest(PlayRules.JudgeOutOfPlayAward));
    }

    [TsukimiTest]
    public void WhatTheFactsDoNotSettleIsRuledByDefault()
    {
        // A fair fly over a general boundary (a scoreboard): not a home run, two bases.
        NewGameWithRunnersForTest(11, 0, 0);
        StadiumForTest();
        int batter = BatterForTest();
        double hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(30f, 15f, 85f), hit + 3.0, new Vector3(30f, 15f, 89f), hit + 3.05, false);
        PassForTest(hit + 4.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward), "two bases");
        Assert.AreEqual(3, BaseOfForTest(11), "the runner from first");
        Assert.AreEqual(2, BaseOfForTest(batter), "the batter-runner");
        Assert.AreEqual(0, RunsForTest());
        Assert.IsFalse(IsRefused(11), "the runners stay the engine's");

        // A catch reaching over the fence right after the ball entered the stands: the catch stands.
        NewGameForTest();
        StadiumForTest();
        hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(0f, 6f, 103f), hit + 4.0, new Vector3(0f, 5.5f, 107f), hit + 4.05, false);
        CatchForTest(1, 28, hit + 4.1, new Vector3(0f, 5f, 106f));
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "catch and exit too close: caught");
        Assert.AreEqual(1, OutsForTest());
        Assert.IsFalse(RuledForTest(PlayRules.JudgeOutOfPlayAward));

        // The flight was not seen from the hit here: a ground contact not observed did not happen (a fly).
        NewGameForTest();
        StadiumForTest();
        hit = HitPitchForTest(1, 101.0);
        _obsPitcher[ObsBatted] = 0;
        FlyForTest(1, new Vector3(0f, 15f, 100f), hit + 4.0, new Vector3(0f, 14f, 108f), hit + 4.05, false);
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward), "a home run");
        Assert.AreEqual(1, RunsForTest());

        // The ground contact and the exit too close to order: the ground first (two bases).
        NewGameForTest();
        StadiumForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, new Vector3(0f, 0f, 100f), hit + 4.0);
        FlyForTest(1, new Vector3(0f, 1f, 100f), hit + 4.0, new Vector3(0f, 1f, 108f), hit + 4.05, true);
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        Assert.AreEqual(2, BaseOfForTest(11), "two bases, not a home run");
        Assert.AreEqual(0, RunsForTest());

        // A field without zones: past the legacy distance is a general exit (a fair fly: two bases).
        NewGameForTest();
        NoZonesForTest();
        _exitDistance = 120f;
        hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(0f, 15f, 110f), hit + 4.0, new Vector3(0f, 14f, 125f), hit + 4.05, false);
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        Assert.AreEqual(2, BaseOfForTest(11));
    }

    [TsukimiTest]
    public void ACatchBeforeTheExitIsTheCatch()
    {
        // Caught at the fence; this client's flight went on into the stands until the catch arrived.
        NewGameForTest();
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        CatchForTest(1, 28, hit + 3.9, new Vector3(0f, 4f, 104f));
        FlyForTest(1, new Vector3(0f, 5f, 103f), hit + 4.0, new Vector3(0f, 5f, 107f), hit + 4.05, false);
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "a foul or fair fly caught first is the out");
        Assert.IsFalse(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        Assert.AreEqual(1, OutsForTest());
    }

    // ---- Events ----

    [TsukimiTest]
    public void OverlappingZonesTakeTheFirstEntryWhateverTheirOrder()
    {
        NewGameForTest();
        NoZonesForTest();
        // The general box starts first along the path; the home-run box overlaps it.
        ZoneForTest(OutOfPlayRules.ExitHomeRunBoundary, new Vector3(0f, 10f, 110f), new Vector3(10f, 10f, 5f));
        ZoneForTest(OutOfPlayRules.ExitGeneral, new Vector3(0f, 10f, 104f), new Vector3(10f, 10f, 2f));
        double hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(0f, 15f, 95f), hit + 4.0, new Vector3(0f, 14f, 112f), hit + 4.05, false);
        Assert.AreEqual(OutOfPlayRules.ExitGeneral, _exitKind, "the earlier entry");

        NewGameForTest();
        NoZonesForTest();
        ZoneForTest(OutOfPlayRules.ExitGeneral, new Vector3(0f, 10f, 104f), new Vector3(10f, 10f, 2f));
        ZoneForTest(OutOfPlayRules.ExitHomeRunBoundary, new Vector3(0f, 10f, 110f), new Vector3(10f, 10f, 5f));
        hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(0f, 15f, 95f), hit + 4.0, new Vector3(0f, 14f, 112f), hit + 4.05, false);
        Assert.AreEqual(OutOfPlayRules.ExitGeneral, _exitKind, "the same in the other order");

        // Entered at the same point: the general zone, never a home run from the overlap.
        NewGameForTest();
        NoZonesForTest();
        ZoneForTest(OutOfPlayRules.ExitHomeRunBoundary, new Vector3(0f, 10f, 110f), new Vector3(10f, 10f, 5f));
        ZoneForTest(OutOfPlayRules.ExitGeneral, new Vector3(0f, 10f, 107f), new Vector3(10f, 10f, 2f));
        hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(0f, 15f, 95f), hit + 4.0, new Vector3(0f, 14f, 112f), hit + 4.05, false);
        Assert.AreEqual(OutOfPlayRules.ExitGeneral, _exitKind);
    }

    [TsukimiTest]
    public void AnExitIsRuledOnceAndNothingAfterItCounts()
    {
        NewGameForTest();
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        FlyForTest(1, new Vector3(0f, 15f, 100f), hit + 4.0, new Vector3(0f, 14f, 108f), hit + 4.05, false);
        double exit = _exitTime;
        // The ball flies on (bounces in the stands, enters another zone, a trigger again).
        TrackSample(true, true, TP, 1, new Vector3(0f, 0.2f, 112f), Vector3.one, hit + 4.5);
        TrackSample(true, true, TP, 1, new Vector3(0f, 0.2f, 100f), Vector3.one, hit + 4.6);
        Assert.AreEqual(exit, _exitTime, "the first exit is kept");
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        PassForTest(hit + 5.5);
        Assert.AreEqual(0, _lastOutRulings, "never ruled twice");
        Assert.AreEqual(1, RunsForTest());
        Assert.AreEqual(1, AwayHitsForTest());
        Assert.AreEqual(0, _p[PlayRules.BattedBall], "the award closes the batted ball");
    }

    [TsukimiTest]
    public void ThrowsAndOlderPitchesNeverLeaveTheField()
    {
        // A thrown ball (no batted flight) through the stands.
        NewGameForTest();
        StadiumForTest();
        TrackSample(false, false, TP, 1, new Vector3(-30f, 2f, 18f), Vector3.one, 102.0);
        TrackSample(false, false, TP, 1, new Vector3(-44f, 2f, 20f), Vector3.one, 102.05);
        Assert.AreEqual(OutOfPlayRules.ExitNone, _exitKind);

        // The previous pitch's batted flight arrives late, after the next pitch was released:
        // the new pitch is called as usual and the old flight rules nothing.
        NewGameForTest();
        StadiumForTest();
        CallPitchForTest(1, 0, 101.0);
        PitchForTest(2, 105.0);
        ResultForTest(BatterForTest(), 2, 0, 105.5);
        FlyForTest(1, new Vector3(-30f, 8f, 18f), 105.6, new Vector3(-44f, 6f, 20f), 105.65, false);
        PassForTest(106.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeBall));
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFoul));
        Assert.AreEqual(2, BallsForTest());
    }

    [TsukimiTest]
    public void ANewOwnerRulesFromWhatItSees()
    {
        // The Owner changes after the fair ball was ruled, before the exit: the new Owner's own
        // samples find it, the award follows once (the fair ball is in the PlayState).
        NewGameForTest();
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(30f, 2f), hit + 1.0);
        PassForTest(hit + 1.6);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall));
        ResetLocal();
        BeginPlay(1);
        StadiumForTest();
        FlyForTest(1, new Vector3(25f, 0.1f, 5f), hit + 3.0, new Vector3(21f, 0.1f, 5f), hit + 3.05, true);
        PassForTest(hit + 4.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFairBall));
        Assert.AreEqual(1, _p[PlayRules.RunnerSeq]);

        // The new Owner's first sample is already inside the stands: where it left is unknown.
        NewGameForTest();
        StadiumForTest();
        hit = HitPitchForTest(1, 101.0);
        ResetLocal();
        BeginPlay(1);
        StadiumForTest();
        TrackSample(true, false, TP, 1, new Vector3(0f, 10f, 110f), Vector3.one, hit + 4.5);
        Assert.AreEqual(OutOfPlayRules.ExitHomeRunBoundary, _exitKind, "the zone it was first seen in, left where it was first seen");
        PassForTest(hit + 5.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward), "ruled as usual: a fair fly into the outfield stands");
        Assert.AreEqual(1, RunsForTest());
    }

    // ---- The award in the PlayState ----

    [TsukimiTest]
    public void AWalkOffHomeRunCountsEveryRun()
    {
        int[] roles = new int[RosterRules.RoleTableLength];
        int[] batters = new int[RosterRules.OrderTableLength];
        for (int r = 0; r < 9; r++)
        {
            roles[RosterRules.RoleSlot(0, r)] = 11 + r; batters[RosterRules.OrderSlot(0, r)] = 11 + r;
            roles[RosterRules.RoleSlot(1, r)] = 21 + r; batters[RosterRules.OrderSlot(1, r)] = 21 + r;
        }
        int[] m = MatchRules.NewState();
        m[MatchRules.Revision] = 1;
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        m[MatchRules.Inning] = 9;
        m[MatchRules.Half] = MatchRules.HalfBottom;
        m[MatchRules.InningRunsIndex(RosterRules.TeamAway, 1)] = 3;
        m[MatchRules.InningRunsIndex(RosterRules.TeamHome, 1)] = 2;
        m[MatchRules.Runners] = 28;
        m[MatchRules.Runners + 1] = 29;
        int[] p = PlayRules.NewPlay();
        double[] t = PlayRules.NewTimes();
        PlayRules.TakeRoster(p, roles, batters);
        Assert.AreEqual(0, PlayRules.Begin(p, t, m, 1, 100.0, 1, 1, 9));
        int source = PlayEvents.SourceEngineBase + 1;
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(p, t, m, PlayRules.JudgeFairBall, 0, 0, source, 1, 110.0, false));
        Assert.AreEqual(PlayRules.ResultEndsLive, PlayRules.Apply(p, t, m, PlayRules.JudgeOutOfPlayAward, 0, RunnerRules.Scored, source, 2, 114.0, false));
        Assert.AreEqual(3, p[PlayRules.DRuns], "both runners and the batter score");
        Assert.AreEqual(1, p[PlayRules.DGameEnd]);
        Assert.AreEqual(1, p[PlayRules.DHits + RosterRules.TeamHome]);
        PlayRules.ApplyDeadBallCause(p, t, m, PlayRules.EndCause(PlayRules.JudgeOutOfPlayAward, RunnerRules.Scored), 114.0);
        p[PlayRules.Live] = 0;
        int[] next = new int[MatchRules.Length];
        PlayRules.Commit(m, p, next, 12, false);
        Assert.AreEqual(MatchRules.PhaseEnded, next[MatchRules.Phase]);
        Assert.AreEqual(MatchRules.ResultHomeWin, next[MatchRules.Result]);
        Assert.AreEqual(5, MatchRules.TeamRuns(next, RosterRules.TeamHome), "every run of the home run counts");
        Assert.AreEqual(0, next[MatchRules.Attention] & MatchRules.AttentionGameEndReview, "no review for a home run's runs");
        Assert.AreEqual(0, PlayRules.FindViolation(p, t, m), "the play stays valid");
    }

    [TsukimiTest]
    public void AnAwardLeavesTheRunnersItCannotPlaceAsTheyAre()
    {
        // A run ruled after the ball left the field stands; the others get their bases.
        NewGameWithRunnersForTest(11, 0, 0);
        int batter = BatterForTest();
        int source = PlayEvents.SourceEngineBase + 1;
        Assert.AreEqual(PlayRules.RejectedNotAccepting, PlayRules.Apply(_p, _t, _m, PlayRules.JudgeOutOfPlayAward, 0, 2, source, 1, 105.0, false), "no fair ball");
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(_p, _t, _m, PlayRules.JudgeFairBall, 0, 0, source, 2, 105.0, false));
        int slot = RunnerRules.FindActiveByPlayer(_p, 11);
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(_p, _t, _m, PlayRules.JudgeRunnerAdvance, _p[RunnerRules.At(slot, RunnerRules.Id)], 2, source, 3, 106.0, false));
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(_p, _t, _m, PlayRules.JudgeRunnerAdvance, _p[RunnerRules.At(slot, RunnerRules.Id)], 3, source, 4, 106.5, false));
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(_p, _t, _m, PlayRules.JudgeRunScored, _p[RunnerRules.At(slot, RunnerRules.Id)], 0, source, 5, 107.0, false));
        Assert.AreEqual(PlayRules.RejectedInvalid, PlayRules.Apply(_p, _t, _m, PlayRules.JudgeOutOfPlayAward, 0, 3, source, 6, 108.0, false), "two or four bases only");
        Assert.AreEqual(PlayRules.ResultEndsLive, PlayRules.Apply(_p, _t, _m, PlayRules.JudgeOutOfPlayAward, 0, 2, source, 7, 106.8, false), "a run ruled after the ball left the field does not refuse the award");
        Assert.AreEqual(1, _p[PlayRules.DRuns], "the run stands (never taken back)");
        Assert.AreEqual(2, BaseOfForTest(batter), "the batter-runner gets two bases");
        Assert.AreEqual(0, PlayRules.FindViolation(_p, _t, _m), "the play stays valid");

        // A runner already past the award stays there.
        NewGameForTest();
        batter = BatterForTest();
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(_p, _t, _m, PlayRules.JudgeFairBall, 0, 0, source, 1, 105.0, false));
        slot = RunnerRules.FindActiveByPlayer(_p, batter);
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(_p, _t, _m, PlayRules.JudgeRunnerAdvance, _p[RunnerRules.At(slot, RunnerRules.Id)], 1, source, 2, 106.0, false));
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(_p, _t, _m, PlayRules.JudgeRunnerAdvance, _p[RunnerRules.At(slot, RunnerRules.Id)], 2, source, 3, 107.0, false));
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(_p, _t, _m, PlayRules.JudgeRunnerAdvance, _p[RunnerRules.At(slot, RunnerRules.Id)], 3, source, 4, 108.0, false));
        Assert.AreEqual(PlayRules.ResultEndsLive, PlayRules.Apply(_p, _t, _m, PlayRules.JudgeOutOfPlayAward, 0, 2, source, 5, 109.0, false));
        Assert.AreEqual(3, BaseOfForTest(batter), "left on third, not moved back");
        Assert.AreEqual(0, PlayRules.FindViolation(_p, _t, _m));
    }
}
