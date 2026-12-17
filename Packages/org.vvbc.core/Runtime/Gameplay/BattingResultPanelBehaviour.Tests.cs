using Tsukimi;
using UnityEngine;

// Layout, labels and the show / hide lifecycle. The canvas objects are left empty here; the
// composed values are checked instead. The plate frame: origin at 0, pitcher toward +Z, first
// base toward +X.
public partial class BattingResultPanelBehaviour
{
    [TsukimiTest]
    public void GaugeColourByShownPercent()
    {
        Assert.IsTrue(SameColor(GaugeColor(0), redColor));
        Assert.IsTrue(SameColor(GaugeColor(50), redColor), "50 % is red");
        Assert.IsTrue(SameColor(GaugeColor(51), orangeColor));
        Assert.IsTrue(SameColor(GaugeColor(80), orangeColor), "80 % is orange");
        Assert.IsTrue(SameColor(GaugeColor(81), onTimeColor));
        Assert.IsTrue(SameColor(GaugeColor(100), onTimeColor));
    }

    // Color == is not modelled by the test runner.
    private static bool SameColor(Color a, Color b)
    {
        return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
    }

    private bool PrepareFrame()
    {
        if (_observer == null || _observer.zone == null) return false;
        StrikeZoneBehaviour zone = _observer.zone;
        zone.snapshotOrigin = Vector3.zero;
        zone.snapshotForward = Vector3.forward;
        zone.snapshotRight = Vector3.right;
        zone.snapshotWidth = 0.4f;
        zone.snapshotBottom = 0.5f;
        zone.snapshotTop = 1.0f;
        _observer.hasResult = false;
        _observer.bounced = false;
        _observer.hasFrontCrossing = false;
        return true;
    }

    private void PrepareContact()
    {
        settings = null;
        _contact = true;
        _batPosition = new Vector3(-0.3f, 0.9f, 0f);
        _batAxis = Vector3.right;
        _ballPosition = new Vector3(0.2f, 0.9f, 0.1f);
        _yaw = 4.4f; _yellow = 15f; _red = 30f;
        _batLength = 0.855f; _sweetSpot = 0.8f;
        _quality = 0.95f; _power = 0.8f;
        _planeX = 0.6f; _normalizedX = 0f; _normalizedY = 0f; _vertical = 0f;
        _exitVelocity = new Vector3(0f, 22f, 40f);
        _releaseVelocity = new Vector3(0f, 0f, -38f);
    }

    [TsukimiTest]
    public void TimingLabelsBandsAndBunt()
    {
        Assert.IsTrue(TimingText(4.4f, 15f, false) == "ON TIME +4°");
        Assert.IsTrue(TimingText(-15f, 15f, false) == "ON TIME -15°");
        Assert.IsTrue(TimingText(16f, 15f, false) == "EARLY +16°");
        Assert.IsTrue(TimingText(-31.2f, 15f, false) == "LATE -31°");
        Assert.IsTrue(TimingText(0.2f, 15f, false) == "ON TIME 0°");
        Assert.IsTrue(TimingText(40f, 15f, true) == "BUNT");
        Assert.IsTrue(TimingBand(-10f, 15f, 30f) == 0);
        Assert.IsTrue(TimingBand(20f, 15f, 30f) == 1);
        Assert.IsTrue(TimingBand(-31f, 15f, 30f) == 2);
    }

    [TsukimiTest]
    public void RatingFromQualityAndSideOfTheSweetSpot()
    {
        Assert.IsTrue(Rating(0.95f, 0.1f, 0f, 0f) == "SWEET SPOT");
        Assert.IsTrue(Rating(0.70f, -0.1f, 0f, 0f) == "GOOD");
        Assert.IsTrue(Rating(0.30f, 0.4f, 0f, 0f) == "TIP");
        Assert.IsTrue(Rating(0.30f, -0.4f, 0f, 0f) == "HANDLE");
        Assert.IsTrue(Rating(0.95f, 0f, -0.7f, 0.7f) == "SWEET SPOT UNDER", "the ball above the Bat");
        Assert.IsTrue(Rating(0.70f, 0f, 0.7f, -0.7f) == "GOOD TOPPED", "the ball below the Bat");
    }

    [TsukimiTest]
    public void PlacedInFrontOfTheOppositeBoxFacingTheHead()
    {
        // Right-handed batter: head on the third-base side, the panel across the plate.
        Vector3 head = new Vector3(-0.9f, 1.6f, -0.1f);
        ComposePlacement(Vector3.zero, Vector3.forward, Vector3.right, head, true);
        float s = Mathf.Sin(25f * Mathf.Deg2Rad), c = Mathf.Cos(25f * Mathf.Deg2Rad);
        Assert.IsTrue((_panelPosition - new Vector3(2f * s, 0.32f, 2f * c)).magnitude < 0.001f, "first-base side, 25 deg");
        Vector3 away = _panelPosition - head; away.y = 0f;
        Vector3 flat = _panelForward; flat.y = 0f;
        Assert.IsTrue(Vector3.Dot(flat.normalized, away.normalized) > 0.9999f, "turned toward the head");
        float elevation = Mathf.Asin(-_panelForward.y) * Mathf.Rad2Deg;
        float expected = Mathf.Atan2(1.6f - 0.32f, away.magnitude) * Mathf.Rad2Deg;
        Assert.IsTrue(Mathf.Abs(elevation - expected) < 0.01f, "tilted up to the head");

        // Left-handed batter: the mirror image.
        ComposePlacement(Vector3.zero, Vector3.forward, Vector3.right, new Vector3(0.9f, 1.6f, -0.1f), true);
        Assert.IsTrue((_panelPosition - new Vector3(-2f * s, 0.32f, 2f * c)).magnitude < 0.001f, "third-base side");

        // A head right above the panel is clamped to the maximum elevation.
        ComposePlacement(Vector3.zero, Vector3.forward, Vector3.right, new Vector3(-0.9f, 9f, 1.5f), true);
        Assert.IsTrue(Mathf.Abs(Mathf.Asin(-_panelForward.y) * Mathf.Rad2Deg - maxElevation) < 0.01f);
    }

    [TsukimiTest]
    public void WithoutAHeadTheBatPicksTheSideAndTheDefaultElevation()
    {
        _batPosition = new Vector3(0.7f, 0.9f, 0f);
        ComposePlacement(Vector3.zero, Vector3.forward, Vector3.right, Vector3.zero, false);
        Assert.IsTrue(_panelPosition.x < -0.8f, "a left-handed batter's Bat: panel on the third-base side");
        Assert.IsTrue(Mathf.Abs(Mathf.Asin(-_panelForward.y) * Mathf.Rad2Deg - defaultElevation) < 0.01f);
        Vector3 toBox = new Vector3(boxOffset, 0f, 0f) - _panelPosition; toBox.y = 0f;
        Vector3 flat = _panelForward; flat.y = 0f;
        Assert.IsTrue(Vector3.Dot(flat.normalized, toBox.normalized) < -0.9999f, "faces the batter's box");
    }

    [TsukimiTest]
    public void TimingFigureMapsTheBatAndTheFan()
    {
        PrepareContact();
        ComposeTiming(Vector3.zero, Vector3.forward, Vector3.right);
        Assert.IsTrue((_batPoint - new Vector2(-60f, -20f)).magnitude < 0.01f, "root, 0.10 m view offset");
        Assert.IsTrue((_ballPoint - new Vector2(40f, 0f)).magnitude < 0.01f);
        Assert.IsTrue(Mathf.Abs(_batBarLength - 0.855f * 200f) < 0.01f);
        Assert.IsTrue(Mathf.Abs(_batAngle) < 0.01f && Mathf.Abs(_fanAngle + 90f) < 0.01f, "Bat toward first base");
        Assert.IsTrue(_timingText == "ON TIME +4°" && _timingBand == 0);

        _batPosition = new Vector3(0.3f, 0.9f, 0f);
        _batAxis = new Vector3(-0.6f, 0.6f, 0.2f);
        ComposeTiming(Vector3.zero, Vector3.forward, Vector3.right);
        float flat = Mathf.Sqrt(0.36f + 0.04f);
        Assert.IsTrue(Mathf.Abs(_batBarLength - 0.855f * flat * 200f) < 0.01f, "projected to the ground");
        Assert.IsTrue(Mathf.Abs(_fanAngle - 90f) < 0.01f, "Bat toward third base");
        Assert.IsTrue(_batAngle > 90f && _batAngle < 180f);

        // Very late: the Bat has wrapped past the catcher and points out of the box. The fan still
        // opens across the plate from the batter's side.
        _batPosition = new Vector3(-0.3f, 0.9f, -0.8f);
        _batAxis = new Vector3(-0.14f, 0f, -0.99f);
        ComposeTiming(Vector3.zero, Vector3.forward, Vector3.right);
        Assert.IsTrue(Mathf.Abs(_fanAngle + 90f) < 0.01f, "right-handed batter, wrapped Bat: fan toward first base");
        _batPosition = new Vector3(0.3f, 0.9f, -0.8f);
        _batAxis = new Vector3(0.14f, 0f, -0.99f);
        ComposeTiming(Vector3.zero, Vector3.forward, Vector3.right);
        Assert.IsTrue(Mathf.Abs(_fanAngle - 90f) < 0.01f, "left-handed batter, wrapped Bat: fan toward third base");

        // On the centre line the Bat's direction decides.
        _batPosition = new Vector3(0f, 0.9f, 0f);
        _batAxis = Vector3.left;
        ComposeTiming(Vector3.zero, Vector3.forward, Vector3.right);
        Assert.IsTrue(Mathf.Abs(_fanAngle - 90f) < 0.01f, "centre line: side of the Bat");

        _batPosition = new Vector3(-5f, 0f, 0f);
        ComposeTiming(Vector3.zero, Vector3.forward, Vector3.right);
        Assert.IsTrue(Mathf.Abs(_batPoint.x + timingHalfSize.x) < 0.01f, "kept inside the figure");
    }

    [TsukimiTest]
    public void PitchFigureMapsTheCrossingAndPlacesTheLabel()
    {
        PrepareContact();
        ComposePitch(Vector3.zero, Vector3.right, 0.4f, 0.5f, 1.0f, true, new Vector3(0.1f, 0.75f, 0f), false);
        Assert.IsTrue(_showBall && !_showBounce);
        Assert.IsTrue((_pitchPoint - new Vector2(26f + zoneCenter.x, zoneCenter.y)).magnitude < 0.01f, "zone centre height");
        Assert.IsTrue((_zoneSize - new Vector2(104f, 130f)).magnitude < 0.01f);
        Assert.IsTrue(_labelBelow && _labelPoint.y < _pitchPoint.y, "label below the ball");

        ComposePitch(Vector3.zero, Vector3.right, 0.4f, 0.5f, 1.0f, true, new Vector3(0f, 0.2f, 0f), true);
        Assert.IsTrue(_showBounce);
        Assert.IsTrue(!_labelBelow && _labelPoint.y > _pitchPoint.y, "no room below: above the ball");

        ComposePitch(Vector3.zero, Vector3.right, 0.4f, 0.5f, 1.0f, false, Vector3.zero, false);
        Assert.IsFalse(_showBall, "no crossing: no ball and no label");
        Assert.IsTrue(_speedText == "137 km/h");
    }

    [TsukimiTest]
    public void BatStripAndResultBand()
    {
        PrepareContact();
        _vertical = 0.5f;
        ComposePitch(Vector3.zero, Vector3.right, 0.4f, 0.5f, 1.0f, false, Vector3.zero, false);
        float along = 0.6f / 0.855f;
        Assert.IsTrue((_stripContact - new Vector2((along - 0.5f) * batStripLength, 0.5f * batStripHalfHeight)).magnitude < 0.01f);
        Assert.IsTrue(Mathf.Abs(_stripSweet - 0.3f * batStripLength) < 0.01f);
        ComposeBand();
        Assert.IsTrue(_ratingText == "CONTACT SWEET SPOT");
        Assert.IsTrue(_exitText == "EV " + (new Vector3(0f, 22f, 40f).magnitude * 3.6f).ToString("F1") + " km/h");
        Assert.IsTrue(_launchText == "LA 29°");
        Assert.IsTrue(_barrel, "164 km/h at 29 deg");
        _bunt = true;
        ComposeBand();
        Assert.IsFalse(_barrel);
        _bunt = false; _contact = false;
        ComposeBand();
        Assert.IsFalse(_barrel, "a miss has no badge");
    }

    [TsukimiTest]
    public void ContactShowsThenHidesAfterItsOwnTimer()
    {
        Assert.IsTrue(PrepareFrame(), "the runner wires the Ball's observer and zone");
        PrepareContact();
        visual = null;
        ScheduleShow();
        Assert.IsTrue(pending && !shown);
        ShowWithHead(new Vector3(-0.9f, 1.6f, -0.1f), true);
        Assert.IsTrue(shown && !pending);
        Assert.IsTrue(_hideQueued == 1);
        // A second result restarts the five seconds.
        ScheduleShow();
        ShowWithHead(new Vector3(-0.9f, 1.6f, -0.1f), true);
        _HideDue();
        Assert.IsTrue(shown, "the first timer is stale");
        _HideDue();
        Assert.IsFalse(shown);
    }

    [TsukimiTest]
    public void AStaleShowIsIgnoredAndTheNextPitchCancels()
    {
        Assert.IsTrue(PrepareFrame());
        PrepareContact();
        visual = null;
        ScheduleShow();
        ScheduleShow();
        Assert.IsTrue(_showQueued == 2);
        _showQueued--;  // the first delay arrives: a later one is still to come
        Assert.IsTrue(pending && !shown);
        _OnPitch();
        Assert.IsFalse(pending, "the next pitch drops the waiting show");
        ShowWithHead(Vector3.zero, false);
        Assert.IsTrue(shown, "a show only follows a result");
        _OnPitch();
        Assert.IsFalse(shown, "the next pitch hides the panel");
    }

    [TsukimiTest]
    public void TurningThePanelOffHidesIt()
    {
        VVBC.Menu.BattingPanelSettingsBehaviour store = settings;
        Assert.IsNotNull(store, "the runner wires the Menu settings");
        Assert.IsTrue(PrepareFrame());
        PrepareContact();
        settings = store;
        visual = null;
        ShowWithHead(Vector3.zero, false);
        Assert.IsTrue(shown);
        settings.panelEnabled = false;
        _OnSettingsChanged();
        Assert.IsFalse(shown);
        ScheduleShow();
        ShowWithHead(Vector3.zero, false);
        Assert.IsFalse(shown, "nothing is shown while the panel is off");
        settings.panelEnabled = true;
        settings.showMiss = false;
        _contact = false;
        ShowWithHead(Vector3.zero, false);
        Assert.IsFalse(shown, "a miss is not shown when SHOW ON MISS is off");
        _contact = true;
        ShowWithHead(Vector3.zero, false);
        Assert.IsTrue(shown);
    }

    [TsukimiTest]
    public void LateMissWithoutGeometryHasNoTimingOrContactBadge()
    {
        Assert.IsTrue(PrepareFrame());
        PrepareContact();
        _timingText = "EARLY";
        _contact = false;
        _missingTiming = true;
        Assert.IsTrue(Compose(new Vector3(-0.9f, 1.6f, -0.1f), true));
        Assert.IsTrue(_timingText == "—");
        Assert.IsFalse(_barrel || _showBall);
    }
}
