using TMPro;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// Where the release plate stands: the player's own, positions only. The plate's centre P0 is an
// offset from the mound's ReleaseAnchor (toward the plate, up, toward the throwing arm's side),
// limited to the release range. A player who never moved the plate pitches from the default
// position (defaultReleaseFromRubber); nothing has to be calibrated before pitching.
//
// The pitcher moves the plate by grabbing its grip (a VRCPickup at the plate centre, grabbable
// while the throwing hand holds no ball) and sets it by holding the trigger of the holding hand
// for plateConfirmSeconds; letting the grip go without that puts the plate back. The offset is the
// arm side's, so the other throwing hand uses the same plate mirrored.
//
// Persisted in PlayerData for the local player with the keys of the former calibration (version
// 1), so an earlier calibration is used as it is. Every mound restores the same stored values, and
// a plate set on one mound is handed to every other mound at once
// (ManualPitchPlayerSettingsBehaviour.ShareCalibration). "vvbc.pitching.calib.position" is the
// plate seen from the chest (right, up, forward), used only for the arm slot with
// poseFollowsArmSlot; "vvbc.pitching.calib.rotation" of an early calibration is never read.
public partial class ManualPitchBehaviour
{
    public const int CalibrationVersion = 1;
    private const string KeyVersion = "vvbc.pitching.calib.version";
    private const string KeyHand = "vvbc.pitching.calib.hand";
    private const string KeyPosition = "vvbc.pitching.calib.position";
    // Added after version 1 without changing it: a calibration saved before has no release
    // offset and uses the default position until the plate is moved.
    private const string KeyReleaseSet = "vvbc.pitching.calib.releaseSet";
    private const string KeyReleaseForward = "vvbc.pitching.calib.releaseForward";
    private const string KeyReleaseUp = "vvbc.pitching.calib.releaseUp";
    // Added with the release range: toward the throwing arm's side from ReleaseAnchor. A
    // calibration saved before has none and reads as 0 (the anchor's own side, then limited).
    private const string KeyReleaseSide = "vvbc.pitching.calib.releaseSide";
    // The chest height used for the arm slot when the avatar has no chest bone, in metres.
    private const float FallbackChestHeight = 1.2f;
    private const int GaugePoints = 33;

    [Header("Release plate position (the player's own; moved by grabbing the plate)")]
    [Tooltip("Where the plate stands until the player moves it, seen from MoundCenter (the pitcher's plate): x toward the throwing arm's side from ReleaseAnchor's line, y above the mound surface, z toward home, in metres. Limited to the release range. Default (0.3, 1.6, 0.5).")]
    public Vector3 defaultReleaseFromRubber = new Vector3(0.3f, 1.6f, 0.5f);
    [Tooltip("How long the trigger of the hand holding the plate is held to set the plate there, in seconds. Default 1.")]
    public float plateConfirmSeconds = 1f;
    [Tooltip("Radius of the hold gauge around the plate's grip, in metres. Default 0.09.")]
    public float plateGaugeRadius = 0.09f;
    [Tooltip("Colour of the plate's outline while it is held.")]
    public Color plateOutlineColor = new Color(1f, 1f, 1f, 0.85f);
    [Tooltip("Colour of the plate's outline while the release range stops it.")]
    public Color plateLimitColor = new Color(1f, 0.45f, 0.2f, 1f);

    [HideInInspector] public string statusText = "";

    private bool _hasCalibration;
    private int _calHand;
    private Vector3 _calPosition;
    // The plate's place relative to ReleaseAnchor: x toward the plate, y up, z toward the throwing
    // arm's side (metres). P0 is this, limited to the release range; without one, the default.
    private bool _calHasRelease;
    private Vector3 _calReleaseOffset;
    private bool _restored;

    // The plate's grip is held: the plate follows it, no course is locked and no release is a pitch.
    private bool _adjusting;
    private Vector3 _adjustCentre, _adjustAnchor, _adjustHome;
    private Vector3 _adjustOffset;
    private bool _adjustLimited;
    // When the holding hand's trigger went down (-1: not held down).
    private double _adjustUseSince = -1.0;

    // Found at Start among the mound's own children (scene instances keep their own variable
    // tables, so these are not Inspector references).
    private VRC_Pickup _plateGrip;
    private Transform _plateGripTransform;
    private LineRenderer _plateOutline, _plateGaugeTrack, _plateGauge, _plateRange;
    private TextMeshPro _plateLabel;
    private readonly Vector3[] _gaugePoints = new Vector3[GaugePoints];
    private readonly Vector3[] _outlinePoints = new Vector3[4];
    private readonly Vector3[] _rangePoints = new Vector3[16];
    // What the view shows now, so that nothing is written twice.
    // The release plate can be grabbed, or is. Read by the tutorial.
    [HideInInspector] public bool gripShown;
    private bool _outlineLimited;
    private Vector3 _labelOffset;
    private int _labelState;

    public bool Adjusting() { return _adjusting; }
    public Vector3 AdjustOffset() { return _adjustOffset; }
    public bool AdjustLimited() { return _adjustLimited; }
    public bool HasCalibration() { return _hasCalibration; }
    public int CalibratedHand() { return _calHand; }
    public Vector3 CalibratedPosition() { return _calPosition; }
    public bool HasCalibratedRelease() { return _calHasRelease; }
    public Vector3 CalibratedReleaseOffset() { return _calReleaseOffset; }

    // The plate's offset from the anchor before the range: the player's, else the default position.
    public Vector3 ReleaseOffsetAt(Vector3 centre, Vector3 anchor, Vector3 plate)
    {
        if (_calHasRelease) return _calReleaseOffset;
        return ManualPitchMath.DefaultReleaseOffset(defaultReleaseFromRubber,
            ManualPitchMath.AnchorFromCentre(centre, anchor, ManualPitchMath.HorizontalDirection(centre, plate)));
    }

    // ---- Moving the plate ----

    // The grip was grabbed: the plate follows it from now on. Refused outside pitcher mode.
    public bool BeginAdjustAt(Vector3 centre, Vector3 anchor, Vector3 plate)
    {
        if (state == StateInactive || offRubber || ManualPitchMath.HorizontalDirection(centre, plate) == Vector3.zero) return false;
        Unlock();
        // No crossing or auto release survives the move, and the last release's feedback goes.
        ClearCrossing();
        ClearReleaseFeedback();
        _adjusting = true;
        _adjustCentre = centre;
        _adjustAnchor = anchor;
        _adjustHome = plate;
        _adjustUseSince = -1.0;
        _adjustLimited = false;
        _adjustOffset = ManualPitchMath.LimitedOffset(ReleaseOffsetAt(centre, anchor, plate),
            ManualPitchMath.AnchorFromCentre(centre, anchor, ManualPitchMath.HorizontalDirection(centre, plate)), ReleaseRange());
        statusText = "Hold the trigger to set the release plate.";
        return true;
    }

    // The grip is at `grip`: the plate goes there, each axis stopped by the release range.
    public bool MoveAdjustAt(Vector3 grip)
    {
        if (!_adjusting || !ManualPitchMath.FiniteVector(grip)) return false;
        bool left = _activeHand == GloveBehaviour.HandLeft;
        Vector2 anchorFromCentre = ManualPitchMath.AnchorFromCentre(_adjustCentre, _adjustAnchor,
            ManualPitchMath.HorizontalDirection(_adjustCentre, _adjustHome));
        ReleaseRange range = ReleaseRange();
        Vector3 raw = ManualPitchMath.ReleaseOffset(_adjustCentre, _adjustAnchor, _adjustHome, grip, left);
        _adjustLimited = !ManualPitchMath.InReleaseRange(raw, anchorFromCentre, range);
        _adjustOffset = ManualPitchMath.LimitedOffset(raw, anchorFromCentre, range);
        _plate = ReleasePlateMath.Build(
            ManualPitchMath.FixedReleasePoint(_adjustCentre, _adjustAnchor, _adjustHome, _adjustOffset, left, range),
            _adjustCentre, _adjustHome, releasePlateWidth, releasePlateHeight);
        return true;
    }

    // The holding hand's trigger: down starts the hold, up forgets it.
    public void AdjustUseAt(bool down, double now)
    {
        if (!_adjusting) return;
        _adjustUseSince = down ? now : -1.0;
    }

    // 0..1 of the hold; 1 sets the plate.
    public float AdjustProgressAt(double now)
    {
        if (!_adjusting || _adjustUseSince < 0.0) return 0f;
        float seconds = ManualPitchMath.Finite(plateConfirmSeconds) ? Mathf.Max(0.05f, plateConfirmSeconds) : 1f;
        return Mathf.Clamp01((float)((now - _adjustUseSince) / seconds));
    }

    // The hold is complete: the plate stays where it is. chestHeight is the player's chest above
    // their feet (for the arm slot only). PlayerData is written by the caller. Refused until the
    // stored values have been read, so a later restore never replaces a plate just set.
    public bool CommitAdjust(float chestHeight)
    {
        if (!_adjusting) return false;
        if (!_restored)
        {
            statusText = "Saved data is not loaded yet; try again in a moment.";
            _adjustUseSince = -1.0;
            return false;
        }
        _hasCalibration = true;
        _calHand = _activeHand;
        _calHasRelease = true;
        _calReleaseOffset = _adjustOffset;
        _calPosition = ManualPitchMath.SlotPosition(_plate.centre, _adjustCentre, _adjustHome, ChestHeightOr(chestHeight));
        EndAdjust();
        InvalidateDefaultCourse();
        statusText = "Release plate set.";
        if (showDebug) Debug.Log("ManualPitch: release plate set, hand " + _calHand + ", " + ReleaseOffsetText(_calReleaseOffset) + SlotText(_calPosition));
        return true;
    }

    // The grip was let go (or the mode ended) before the hold was complete: the plate goes back.
    public bool CancelAdjust(string message)
    {
        if (!_adjusting) return false;
        EndAdjust();
        statusText = message;
        return true;
    }

    private void EndAdjust()
    {
        _adjusting = false;
        _adjustUseSince = -1.0;
        _adjustLimited = false;
        // The plate is placed again from the stored position.
        _markerPlaced = false;
    }

    // Back to the default position (the menu's Reset). PlayerData is written by the caller.
    public bool ResetPlateAt(Vector3 centre, Vector3 anchor, Vector3 plate, float chestHeight)
    {
        if (!_restored)
        {
            statusText = "Saved data is not loaded yet; try again in a moment.";
            return false;
        }
        CancelAdjust("");
        Unlock();
        _hasCalibration = true;
        _calHand = _activeHand;
        _calHasRelease = false;
        _calReleaseOffset = Vector3.zero;
        _calPosition = ManualPitchMath.SlotPosition(FixedReleaseAt(centre, anchor, plate), centre, plate, ChestHeightOr(chestHeight));
        _markerPlaced = false;
        InvalidateDefaultCourse();
        statusText = "Release plate reset.";
        return true;
    }

    private static float ChestHeightOr(float chestHeight)
    {
        return ManualPitchMath.Finite(chestHeight) && chestHeight > 0.05f ? chestHeight : FallbackChestHeight;
    }

    // "  slot 52 deg (sidearm)" with poseFollowsArmSlot (the arm slot the ideal palm is turned by:
    // 0 straight up, 90 to the side); empty otherwise, since nothing then uses the slot.
    public string SlotText(Vector3 relative)
    {
        if (!poseFollowsArmSlot) return "";
        float slotAngle = ManualPitchQuality.SlotAngle(relative);
        string form = slotAngle <= 45f ? "overhand" : slotAngle <= 110f ? "sidearm" : "underhand";
        return "  slot " + slotAngle.ToString("F0") + " deg (" + form + ")";
    }

    public static string ReleaseOffsetText(Vector3 offset)
    {
        return (offset.x >= 0f ? "+" : "") + offset.x.ToString("F2") + " m toward the plate, " +
            (offset.y >= 0f ? "+" : "") + offset.y.ToString("F2") + " m up, " +
            (offset.z >= 0f ? "+" : "") + offset.z.ToString("F2") + " m arm side from ReleaseAnchor";
    }

    // The plate's stored place lies outside the release range (P0 limited).
    public bool ReleaseLimited()
    {
        if (releaseAnchor == null || strikeZone == null) return false;
        Transform centre = moundCenter != null ? moundCenter : transform;
        Vector3 c = centre.position;
        Vector3 anchor = releaseAnchor.position;
        Vector3 plate = strikeZone.PlateTransform().position;
        return !ManualPitchMath.InReleaseRange(ReleaseOffsetAt(c, anchor, plate),
            ManualPitchMath.AnchorFromCentre(c, anchor, ManualPitchMath.HorizontalDirection(c, plate)), ReleaseRange());
    }

    // ---- The grip's events (ReleasePlateGripBehaviour forwards its pickup's) ----

#if VVBC_PROFILING
    public void _OnPlateGrabbed()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPlateGrabbed();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPlateGrabbed()
#else
    public void _OnPlateGrabbed()
#endif
    {
        Transform centre = moundCenter != null ? moundCenter : transform;
        if (releaseAnchor == null || strikeZone == null ||
            !BeginAdjustAt(centre.position, releaseAnchor.position, strikeZone.PlateTransform().position))
        {
            _DropPlateGrip();
            return;
        }
        ShowAdjustView();
        Notify();
    }

#if VVBC_PROFILING
    public void _OnPlateDropped()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPlateDropped();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPlateDropped()
#else
    public void _OnPlateDropped()
#endif
    {
        if (!CancelAdjust("Not set: the release plate went back.")) return;
        HideAdjustView();
        Notify();
    }

#if VVBC_PROFILING
    public void _OnPlateUseDown()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPlateUseDown();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPlateUseDown()
#else
    public void _OnPlateUseDown()
#endif
    {
        AdjustUseAt(true, Time.timeAsDouble);
    }

#if VVBC_PROFILING
    public void _OnPlateUseUp()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPlateUseUp();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPlateUseUp()
#else
    public void _OnPlateUseUp()
#endif
    {
        AdjustUseAt(false, Time.timeAsDouble);
        ShowGauge(0f);
    }

    // Per frame while the grip is held: the plate follows it and the hold gauge fills.
    private void FollowPlateGrip()
    {
        if (_plateGripTransform == null || !MoveAdjustAt(_plateGripTransform.position)) return;
        ShowAdjustingPlate();
        if (_adjustUseSince < 0.0) return;
        float progress = AdjustProgressAt(Time.timeAsDouble);
        if (progress < 1f) ShowGauge(progress);
        else ConfirmAdjust();
    }

    // The hold is complete: commit, save, let the grip go with a pulse in the holding hand.
    private void ConfirmAdjust()
    {
        if (!CommitAdjust(LocalChestHeight()))
        {
            ShowGauge(0f);
            Notify();
            return;
        }
        SavePlate();
        PulseHoldingHand();
        EndAdjustView();
        PlaceReleasePlate();
        Notify();
    }

    // The plate stopped being moved by something other than its grip's own drop: the grip is let
    // go and the view of the move is cleared.
    private void EndAdjustView()
    {
        _DropPlateGrip();
        HideAdjustView();
    }

    // The menu's Reset: the default position, saved and handed to every mound.
#if VVBC_PROFILING
    public void ResetReleasePlate()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ResetReleasePlate();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ResetReleasePlate()
#else
    public void ResetReleasePlate()
#endif
    {
        bool held = _adjusting;
        Transform centre = moundCenter != null ? moundCenter : transform;
        if (releaseAnchor != null && strikeZone != null &&
            ResetPlateAt(centre.position, releaseAnchor.position, strikeZone.PlateTransform().position, LocalChestHeight()))
        {
            SavePlate();
            if (held) EndAdjustView();
        }
        Notify();
    }

    // The local player's chest above their feet; 0 when the avatar has no chest bone.
    private float LocalChestHeight()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return 0f;
        Vector3 chest = player.GetBonePosition(HumanBodyBones.Chest);
        return chest == Vector3.zero ? 0f : chest.y - player.GetPosition().y;
    }

    private void PulseHoldingHand()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (_plateGrip == null || !Utilities.IsValid(player) || !_plateGrip.IsHeld) return;
        player.PlayHapticEventInHand(_plateGrip.currentHand, 0.15f, 1f, 150f);
    }

    // Lets the grip go when a hand holds it (its OnDrop then finds nothing to cancel) and puts it
    // back on the plate.
    public void _DropPlateGrip()
    {
        if (_plateGrip != null && _plateGrip.IsHeld) _plateGrip.Drop();
        PlaceGrip();
    }

    private void SavePlate()
    {
        PlayerData.SetInt(KeyVersion, CalibrationVersion);
        PlayerData.SetInt(KeyHand, _calHand);
        PlayerData.SetVector3(KeyPosition, _calPosition);
        PlayerData.SetBool(KeyReleaseSet, _calHasRelease);
        PlayerData.SetFloat(KeyReleaseForward, _calReleaseOffset.x);
        PlayerData.SetFloat(KeyReleaseUp, _calReleaseOffset.y);
        PlayerData.SetFloat(KeyReleaseSide, _calReleaseOffset.z);
        if (playerSettings != null) playerSettings.ShareCalibration(this);
    }

    // ---- The plate's view while it is moved (local, no colliders but the grip's) ----

    private void FindPlateParts()
    {
        _plateGripTransform = transform.Find("PlateGrip");
        if (_plateGripTransform != null) _plateGrip = (VRC_Pickup)_plateGripTransform.GetComponent(typeof(VRC_Pickup));
        _plateOutline = FeedbackLine("Feedback/ReleasePlate/Outline");
        _plateGaugeTrack = FeedbackLine("Feedback/ReleasePlate/GaugeTrack");
        _plateGauge = FeedbackLine("Feedback/ReleasePlate/Gauge");
        _plateRange = FeedbackLine("Feedback/ReleaseRange");
        _plateLabel = FeedbackText("Feedback/ReleasePlate/Label");
        // The gauge fills clockwise from the top as the pitcher sees it (the plate's local x is the
        // pitcher's right, y up).
        float radius = ManualPitchMath.Finite(plateGaugeRadius) ? Mathf.Max(0.01f, plateGaugeRadius) : 0.09f;
        for (int i = 0; i < GaugePoints; i++)
        {
            float angle = 2f * Mathf.PI * i / (GaugePoints - 1);
            _gaugePoints[i] = new Vector3(Mathf.Sin(angle) * radius, Mathf.Cos(angle) * radius, 0f);
        }
        float halfWidth = Mathf.Max(0f, releasePlateWidth) * 0.5f, halfHeight = Mathf.Max(0f, releasePlateHeight) * 0.5f;
        _outlinePoints[0] = new Vector3(-halfWidth, -halfHeight, 0f);
        _outlinePoints[1] = new Vector3(-halfWidth, halfHeight, 0f);
        _outlinePoints[2] = new Vector3(halfWidth, halfHeight, 0f);
        _outlinePoints[3] = new Vector3(halfWidth, -halfHeight, 0f);
        gripShown = true;
        ShowGrip(false);
        HideAdjustView();
    }

    // The grip is there while the plate may be moved; it is switched only when that changes.
    private void ShowGrip(bool shown)
    {
        if (shown == gripShown) return;
        gripShown = shown;
        _ApplyPlateGrip();
    }

    public void _ApplyPlateGrip()
    {
        SetActive(_plateGripTransform, gripShown);
    }

    // The grip rests on the plate centre whenever no hand holds it.
    private void PlaceGrip()
    {
        if (_adjusting || _plateGripTransform == null || !_plate.valid) return;
        _plateGripTransform.SetPositionAndRotation(_plate.centre, Quaternion.LookRotation(_plate.normal, Vector3.up));
    }

    // Grabbed: the plate's outline, the release range, the gauge's track and the label.
    private void ShowAdjustView()
    {
        if (_plateOutline != null)
        {
            _plateOutline.loop = true;
            _plateOutline.positionCount = 4;
            _plateOutline.SetPositions(_outlinePoints);
        }
        if (_plateGaugeTrack != null)
        {
            _plateGaugeTrack.positionCount = GaugePoints;
            _plateGaugeTrack.SetPositions(_gaugePoints);
        }
        if (_plateRange != null)
        {
            ManualPitchMath.ReleaseRangeBox(_rangePoints, _adjustCentre, _adjustAnchor, _adjustHome,
                _activeHand == GloveBehaviour.HandLeft, ReleaseRange());
            _plateRange.loop = false;
            _plateRange.positionCount = 16;
            _plateRange.SetPositions(_rangePoints);
        }
        _outlineLimited = true;
        ShowOutlineColor(false);
        ShowGauge(0f);
        _labelState = -1;
        ShowReleasePlate();
    }

    private void HideAdjustView()
    {
        ClearLine(_plateOutline);
        ClearLine(_plateGaugeTrack);
        ClearLine(_plateGauge);
        ClearLine(_plateRange);
        _labelState = -1;
        ShowPlateLabel();
    }

    // Per frame while held: the plate (and with it the outline, the gauge and the label, its
    // children) on the limited position, the outline's colour and the label's numbers.
    private void ShowAdjustingPlate()
    {
        if (releasePlate != null) releasePlate.position = _plate.centre;
        ShowOutlineColor(_adjustLimited);
        ShowPlateLabel();
    }

    private void ShowOutlineColor(bool limited)
    {
        if (_plateOutline == null || limited == _outlineLimited) return;
        _outlineLimited = limited;
        Color color = limited ? plateLimitColor : plateOutlineColor;
        _plateOutline.startColor = color;
        _plateOutline.endColor = color;
    }

    // The gauge around the grip: the part of the circle the hold has filled.
    private void ShowGauge(float progress)
    {
        if (_plateGauge == null) return;
        int points = progress > 0f ? 1 + Mathf.RoundToInt(Mathf.Clamp01(progress) * (GaugePoints - 1)) : 0;
        if (_plateGauge.positionCount == points) return;
        _plateGauge.positionCount = points;
        if (points > 0) _plateGauge.SetPositions(_gaugePoints);
    }

    // The label above the plate: while held, what the trigger does and where the plate stands;
    // before the player ever moved the plate, that it can be grabbed (the tutorial says so itself).
    // Written only when it changes
    // (while held: when the plate moved 5 mm).
    private void ShowPlateLabel()
    {
        if (_plateLabel == null) return;
        int labelState = _adjusting ? 2 : !_calHasRelease && !guided && state != StateInactive ? 1 : 0;
        if (labelState == _labelState && (labelState != 2 || (_adjustOffset - _labelOffset).sqrMagnitude < 0.000025f)) return;
        _labelState = labelState;
        _labelOffset = _adjustOffset;
        if (labelState == 2) _plateLabel.text = PlateLabelText();
        else if (labelState == 1) _plateLabel.text = "Grab to move";
        _ApplyPlateLabel();
    }

    public void _ApplyPlateLabel()
    {
        bool shown = _labelState != 0;
        if (_plateLabel.gameObject.activeSelf != shown) _plateLabel.gameObject.SetActive(shown);
    }

    public string PlateLabelText()
    {
        return "Hold trigger to set\n<size=70%>" +
            ManualPitchMath.ReleaseText(ManualPitchMath.FromRubber(_adjustCentre, _adjustHome, _plate.centre)) + "</size>";
    }

    // ---- Stored values ----

    // A plate set on another mound (ManualPitchPlayerSettingsBehaviour): used here as it is, the
    // offset relative to this mound's own ReleaseAnchor. A plate held here keeps following its grip.
    public bool AdoptCalibration(int hand, Vector3 position, bool hasRelease, Vector3 releaseOffset)
    {
        if ((hand != GloveBehaviour.HandLeft && hand != GloveBehaviour.HandRight) || !ManualPitchMath.ValidRelativePosition(position) ||
            !ManualPitchMath.FiniteVector(releaseOffset)) return false;
        _hasCalibration = true;
        _calHand = hand;
        _calPosition = position;
        _calHasRelease = hasRelease;
        _calReleaseOffset = hasRelease ? releaseOffset : Vector3.zero;
        _markerPlaced = false;
        InvalidateDefaultCourse();
        Notify();
        return true;
    }

    // Read once for the local player; the plate cannot be set until this has run. A mound
    // instantiated after the event (a local practice lane's) never receives it: Start restores it
    // instead when its playerSettings was already restored (_RestoreNow), so either order restores once.
#if VVBC_PROFILING
    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerRestored(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerRestored(VRCPlayerApi player)
#else
    public override void OnPlayerRestored(VRCPlayerApi player)
#endif
    {
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        _RestoreNow();
    }

    // Start: a mound instantiated after the local player's PlayerData was restored never receives
    // OnPlayerRestored, so it restores when its playerSettings already has.
    public void _RestoreIfMissed()
    {
        if (playerSettings != null && playerSettings.restored) _RestoreNow();
    }

    // Restores the local player's stored plate once; later calls do nothing.
    public void _RestoreNow()
    {
        if (_restored) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        _restored = true;
        if (PlayerData.TryGetInt(player, KeyVersion, out int version) &&
            PlayerData.TryGetInt(player, KeyHand, out int hand) &&
            PlayerData.TryGetVector3(player, KeyPosition, out Vector3 position) &&
            !RestoreCalibration(version, hand, position))
        {
            // Only an unreadable value (wrong version or hand, a non-finite position) is refused;
            // it stays stored until the plate is set again. The default position is used.
            Debug.LogWarning("ManualPitch: ignored an invalid stored release plate");
        }
        else if (_hasCalibration && PlayerData.TryGetBool(player, KeyReleaseSet, out bool releaseSet) && releaseSet &&
            PlayerData.TryGetFloat(player, KeyReleaseForward, out float forward) &&
            PlayerData.TryGetFloat(player, KeyReleaseUp, out float up))
            RestoreReleaseOffset(forward, up, PlayerData.TryGetFloat(player, KeyReleaseSide, out float side) ? side : 0f);
        Notify();
    }

    // Accepts stored values only when every one is valid; anything else keeps the default.
    // The stored format is version 1 without the rotation: every stored calibration with a
    // known hand and a finite position is used, whether or not an earlier rotation is stored
    // beside it.
    public bool RestoreCalibration(int version, int hand, Vector3 position)
    {
        if (version != CalibrationVersion || (hand != GloveBehaviour.HandLeft && hand != GloveBehaviour.HandRight) ||
            !ManualPitchMath.ValidRelativePosition(position)) return false;
        _hasCalibration = true;
        _calHand = hand;
        _calPosition = position;
        // A calibration saved before the release offset existed keeps the default position.
        _calHasRelease = false;
        _calReleaseOffset = Vector3.zero;
        _markerPlaced = false;
        InvalidateDefaultCourse();
        return true;
    }

    // The stored release offset of the restored plate (side 0 when it was saved before the
    // side existed); a non-finite one is ignored.
    public bool RestoreReleaseOffset(float forward, float up, float side)
    {
        if (!_hasCalibration || !ManualPitchMath.Finite(forward) || !ManualPitchMath.Finite(up) || !ManualPitchMath.Finite(side)) return false;
        _calHasRelease = true;
        _calReleaseOffset = new Vector3(forward, up, side);
        _markerPlaced = false;
        InvalidateDefaultCourse();
        return true;
    }
}
