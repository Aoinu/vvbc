using Tsukimi;
using UnityEngine;

public partial class BallBehaviour
{
    [TsukimiTest]
    public void SpeedTrailShrinksBetween80And40KilometersPerHour()
    {
        minimumTrailSpeedKmh = 40f;
        fullTrailSpeedKmh = 80f;
        Assert.AreEqual(0f, TrailLengthFraction(40f / 3.6f));
        Assert.IsFalse(ShouldShowTrail(40f / 3.6f));
        Assert.IsTrue(Mathf.Abs(TrailLengthFraction(60f / 3.6f) - 0.5f) < 0.0001f);
        Assert.IsTrue(ShouldShowTrail(41f / 3.6f));
        Assert.AreEqual(1f, TrailLengthFraction(80f / 3.6f));
        Assert.AreEqual(1f, TrailLengthFraction(160f / 3.6f));
        Assert.IsFalse(ShouldShowTrail(0f));
    }

    [TsukimiTest]
    public void ResetClearsVisualSamplingState()
    {
        _trailVisible = true;
        _pathCount = 12;
        EndFlight();
        Assert.IsFalse(_trailVisible);
        Assert.AreEqual(0, _pathCount);
    }
    [TsukimiTest]
    public void EnlargementKeepsTheApparentSizeBeyondTheStartDistanceUpToTheCap()
    {
        enlargeStartDistance = 20f;
        enlargeMaxScale = 4f;
        Assert.AreEqual(1f, EnlargeScale(0f));
        Assert.AreEqual(1f, EnlargeScale(18.44f), "a pitch is never enlarged for the batter");
        Assert.AreEqual(1f, EnlargeScale(20f));
        Assert.IsTrue(Mathf.Abs(EnlargeScale(50f) - 2.5f) < 0.0001f);
        Assert.AreEqual(4f, EnlargeScale(80f));
        Assert.AreEqual(4f, EnlargeScale(150f), "capped");
    }

    [TsukimiTest]
    public void TheBroadcastSuspendsTheEnlargementWithoutChangingTheSetting()
    {
        ApplyVisibility(true, true, false, false, 20f);
        ApplyScale(2.5f);
        SuspendEnlargement(true);
        Assert.AreEqual(1f, _appliedScale, "back to scale 1 at once");
        Assert.IsFalse(EnlargesNow());
        Assert.IsTrue(Enlarges(), "the player's setting is kept");
        // A push from the settings store does not lift the suspension.
        ApplyVisibility(true, true, false, false, 20f);
        Assert.IsFalse(EnlargesNow());
        Assert.AreEqual(1f, _appliedScale);
        SuspendEnlargement(false);
        Assert.IsTrue(EnlargesNow(), "after the broadcast stops the setting applies again");
    }

    [TsukimiTest]
    public void TheBroadcastBallIsShownForHitsAndThrowsWhileTheBroadcastRuns()
    {
        flying = true;
        ApplyFlightRenderers();
        Assert.IsFalse(_broadcastBallShown, "no broadcast");
        // Started and stopped while the ball flies.
        SuspendEnlargement(true);
        Assert.IsTrue(_broadcastBallShown, "started mid-flight");
        SuspendEnlargement(false);
        Assert.IsFalse(_broadcastBallShown, "stopped mid-flight");
        SuspendEnlargement(true);
        EndFlight();
        Assert.IsFalse(_broadcastBallShown, "caught or recalled");
        flying = false;
        SuspendEnlargement(true);
        Assert.IsFalse(_broadcastBallShown, "a held ball");
    }

    [TsukimiTest]
    public void TheBroadcastBallLeavesAPitchAloneUntilItIsHit()
    {
        SuspendEnlargement(true);
        flying = true;
        _pitchFlight = true;
        ApplyFlightRenderers();
        Assert.IsFalse(_broadcastBallShown, "a pitch");
        _pitchFlight = false;
        ApplyFlightRenderers();
        Assert.IsTrue(_broadcastBallShown, "the hit on it");
    }

    [TsukimiTest]
    public void TheBroadcastTrailFollowsTheBroadcastBallWhileTheBallIsFast()
    {
        flying = true;
        _trailVisible = true;
        ApplyFlightRenderers();
        Assert.IsFalse(_broadcastTrailShown, "no broadcast");
        SuspendEnlargement(true);
        Assert.IsTrue(_broadcastTrailShown, "started mid-flight");
        SuspendEnlargement(false);
        Assert.IsFalse(_broadcastTrailShown, "stopped mid-flight");
        SuspendEnlargement(true);
        _trailVisible = false;
        ApplyFlightRenderers();
        Assert.IsFalse(_broadcastTrailShown, "too slow for a trail");
        Assert.IsTrue(_broadcastBallShown, "the ball itself stays");
        _trailVisible = true;
        ApplyFlightRenderers();
        EndFlight();
        Assert.IsFalse(_broadcastTrailShown, "caught or recalled");
    }

    [TsukimiTest]
    public void APitchKeepsTheSpeedTrailInTheBroadcast()
    {
        SuspendEnlargement(true);
        flying = true;
        _trailVisible = true;
        _pitchFlight = true;
        ApplyFlightRenderers();
        Assert.IsFalse(_broadcastTrailShown, "a pitch");
        _pitchFlight = false;
        ApplyFlightRenderers();
        Assert.IsTrue(_broadcastTrailShown, "the hit on it");
    }

    [TsukimiTest]
    public void ThePlayersSettingsDoNotChangeTheBroadcastBall()
    {
        SuspendEnlargement(true);
        flying = true;
        ApplyVisibility(false, false, false, false, 20f);
        Assert.IsTrue(_broadcastBallShown, "all aids off");
        ApplyVisibility(true, true, true, true, 60f);
        Assert.IsTrue(_broadcastBallShown, "all aids on");
        SuspendEnlargement(false);
        ApplyVisibility(true, true, true, true, 60f);
        Assert.IsFalse(_broadcastBallShown, "never without the broadcast");
    }

    [TsukimiTest]
    public void WithoutASettingsStoreTheBallKeepsTodaysLook()
    {
        Assert.IsTrue(ShowsPath());
        Assert.IsFalse(Enlarges());
        Assert.IsFalse(ShowsMarker());
        Assert.IsFalse(ShowsOutline());
    }

    [TsukimiTest]
    public void PushedVisibilityIsKeptAndPathOffClearsThePath()
    {
        _pathCount = 12;
        ApplyVisibility(false, true, true, true, 30f);
        Assert.IsFalse(ShowsPath());
        Assert.IsTrue(Enlarges());
        Assert.IsTrue(ShowsMarker());
        Assert.IsTrue(ShowsOutline());
        Assert.AreEqual(30f, enlargeStartDistance, "the player's enlargement distance");
        Assert.AreEqual(0, _pathCount, "turning the path off clears it");
        ApplyVisibility(true, false, false, false, 20f);
        Assert.IsTrue(ShowsPath());
        Assert.IsFalse(ShowsOutline());
        Assert.AreEqual(0, _pathCount, "not flying: the path starts with the next flight");
    }

    [TsukimiTest]
    public void APitchDrawsNoPathAndABattedFlightDoes()
    {
        ApplyVisibility(true, true, true, true, 20f);
        BeginFlight(true);
        Assert.IsTrue(PitchFlight());
        Assert.AreEqual(0, _pathCount, "a pitch has no flight path");
        BeginFlight(false);
        Assert.IsFalse(PitchFlight(), "a hit on the pitch begins a batted flight");
        EndFlight();
        Assert.IsFalse(PitchFlight());
    }

    [TsukimiTest]
    public void AudioUsesExistingThresholdsAndResetKeepsCooldown()
    {
        Assert.IsTrue(Mathf.Abs(ImpactVolume(5.4f, 0.8f, 10f, 0.35f, 1f) - 0.675f) < 0.0001f);
        Assert.AreEqual(0f, ImpactVolume(0.7f, 0.8f, 10f, 0.35f, 1f));
        Assert.AreEqual(0f, WindVolume(19f, 20f, 40f, 0.35f));
        Assert.IsTrue(Mathf.Abs(WindVolume(30f, 20f, 40f, 0.35f) - 0.175f) < 0.0001f);
        Assert.AreEqual(0.35f, WindVolume(40f, 20f, 40f, 0.35f));
        _nextImpactTime = 10f;
        Stage(Vector3.zero);
        Assert.AreEqual(10f, _nextImpactTime);
    }
}
