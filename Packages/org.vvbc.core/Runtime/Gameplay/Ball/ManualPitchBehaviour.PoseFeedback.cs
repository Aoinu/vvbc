using TMPro;
using UnityEngine;

// Pose guide and feedback (local to the pitcher, no collider, nothing synced), drawn at the
// centre of the release plate in its axes. The guide shows the selected type's ideal release
// palm: the snap (wrist bend) is not judged up to the snap limit, so every palm tipped from the
// ideal toward the slot axis s is ideal, and the guide is the half circle from -s through the
// ideal palm to +s, cut at the snap limit, with the good and bad ranges as bands of constant
// width (two open edges each, the half circle moved +-good and +-bad degrees to either side).
// It is redrawn only when what it shows changes, never per frame. After a pitch the
// measured palm (a thick line coloured by the pose quality) and the numbers are laid over it
// until the next hold. A diagnostic mode draws the twist live at the controller, with the
// controller's own axes, every frame while on. See docs/development/manual-pitching.md.
public partial class ManualPitchBehaviour
{
    [Header("Pose guide and feedback (local)")]
    [Tooltip("Show the selected type's ideal release palm at the release plate in pitcher mode: the ideal arc (about 270 degrees: free down past straight down to the palm facing away from the plate, and up to poseSnapLimit) with the good and bad bands about it. Default on.")]
    public bool showPoseGuide = true;
    [Tooltip("Lay the measured palm of the last pitch and its twist numbers over the guide until the next hold. Needs showReleaseFeedback. Default on.")]
    public bool showPoseFeedback = true;
    [Tooltip("Diagnostics: every frame in pitcher mode, the live twist of the selected type at the controller with its numbers, and the controller's X (red), Y (green), Z (blue) axes. Default off.")]
    public bool showLivePalm;
    [Tooltip("Radius of the guide and length of the palm lines, in metres. Default 0.25.")]
    public float poseArrowLength = 0.25f;
    [Tooltip("Width of the measured palm line, in metres; the guide's lines are thinner. Default 0.008.")]
    public float poseArrowWidth = 0.008f;
    [Tooltip("Font size of the twist numbers (TextMeshPro). Default 0.5.")]
    public float poseLabelFontSize = 0.5f;
    [Tooltip("Ideal half circle: one fixed colour, never a quality colour.")]
    public Color idealPalmColor = new Color(0.2f, 0.85f, 1f, 1f);
    [Tooltip("Lines of a type whose twist is not evaluated.")]
    public Color unevaluatedPalmColor = new Color(0.6f, 0.6f, 0.6f, 0.7f);
    [Tooltip("Measured palm at full quality; it turns to badPalmColor through the warning colour as the quality falls.")]
    public Color goodPalmColor = new Color(0.2f, 1f, 0.3f, 1f);
    public Color warnPalmColor = new Color(1f, 0.9f, 0.1f, 1f);
    public Color badPalmColor = new Color(1f, 0.2f, 0.15f, 1f);
    [Tooltip("Edges of the good band (full quality) around the ideal.")]
    public Color goodArcColor = new Color(0.2f, 1f, 0.3f, 0.45f);
    [Tooltip("Edges of the band up to the bad angle (no quality left) around the ideal.")]
    public Color badArcColor = new Color(1f, 0.25f, 0.2f, 0.45f);
    [Tooltip("The slot axis the twist is measured about.")]
    public Color slotAxisColor = new Color(1f, 1f, 1f, 0.6f);
    [Tooltip("Ideal half circle. When empty, the child Feedback/IdealPalm is used.")]
    public LineRenderer idealPalmLine;
    [Tooltip("Measured palm line. When empty, the child Feedback/ActualPalm is used.")]
    public LineRenderer actualPalmLine;
    [Tooltip("Supination-side edge of the good band. When empty, the child Feedback/GoodAngleRing is used.")]
    public LineRenderer goodAngleRing;
    [Tooltip("Supination-side edge of the bad band. When empty, the child Feedback/BadAngleRing is used.")]
    public LineRenderer badAngleRing;
    [Tooltip("Pronation-side edge of the good band. When empty, the child Feedback/GoodAngleEdge is used.")]
    public LineRenderer goodAngleEdge;
    [Tooltip("Pronation-side edge of the bad band. When empty, the child Feedback/BadAngleEdge is used.")]
    public LineRenderer badAngleEdge;
    [Tooltip("Arm slot axis line. When empty, the child Feedback/SlotAxis is used.")]
    public LineRenderer slotAxisLine;
    [Tooltip("Twist numbers of the last pitch. When empty, the child Feedback/PoseLabel is used.")]
    public TextMeshPro poseLabel;
    [Tooltip("Live measured palm (diagnostics). When empty, the child Feedback/LivePalm is used.")]
    public LineRenderer livePalmLine;
    [Tooltip("Live ideal palm of the selected type (diagnostics). When empty, the child Feedback/LiveIdealPalm is used.")]
    public LineRenderer liveIdealLine;
    [Tooltip("Live controller X, Y and Z axes (diagnostics). When empty, the children Feedback/LiveAxisX, LiveAxisY and LiveAxisZ are used.")]
    public LineRenderer liveAxisX;
    public LineRenderer liveAxisY;
    public LineRenderer liveAxisZ;
    [Tooltip("Live twist numbers (diagnostics). When empty, the child Feedback/LivePoseLabel is used.")]
    public TextMeshPro livePoseLabel;

    // Points of one arc of the guide (the ideal arc or a band edge, about 270 degrees, cut at the
    // upward snap limit): about 7.5 degrees apart.
    private const int GuideArcPoints = 37;
    private readonly Vector3[] _guideArc = new Vector3[GuideArcPoints];
    private readonly Vector3[] _arrowPoints = new Vector3[2];
    // The last pitch's measured palm is laid over the guide (set at the release, cleared by the
    // next hold).
    private bool _resultPoseValid;
    // Lines may be drawn (the first hide always clears what the scene saved).
    private bool _poseGuideDrawn = true;

    private void FindPoseFeedbackChildren()
    {
        if (idealPalmLine == null) idealPalmLine = FeedbackLine("Feedback/IdealPalm");
        if (actualPalmLine == null) actualPalmLine = FeedbackLine("Feedback/ActualPalm");
        if (goodAngleRing == null) goodAngleRing = FeedbackLine("Feedback/GoodAngleRing");
        if (badAngleRing == null) badAngleRing = FeedbackLine("Feedback/BadAngleRing");
        if (goodAngleEdge == null) goodAngleEdge = FeedbackLine("Feedback/GoodAngleEdge");
        if (badAngleEdge == null) badAngleEdge = FeedbackLine("Feedback/BadAngleEdge");
        if (slotAxisLine == null) slotAxisLine = FeedbackLine("Feedback/SlotAxis");
        if (livePalmLine == null) livePalmLine = FeedbackLine("Feedback/LivePalm");
        if (liveIdealLine == null) liveIdealLine = FeedbackLine("Feedback/LiveIdealPalm");
        if (liveAxisX == null) liveAxisX = FeedbackLine("Feedback/LiveAxisX");
        if (liveAxisY == null) liveAxisY = FeedbackLine("Feedback/LiveAxisY");
        if (liveAxisZ == null) liveAxisZ = FeedbackLine("Feedback/LiveAxisZ");
        if (poseLabel == null) poseLabel = FeedbackText("Feedback/PoseLabel");
        if (livePoseLabel == null) livePoseLabel = FeedbackText("Feedback/LivePoseLabel");
    }

    private LineRenderer FeedbackLine(string path)
    {
        Transform child = transform.Find(path);
        return child != null ? child.GetComponent<LineRenderer>() : null;
    }

    private TextMeshPro FeedbackText(string path)
    {
        Transform child = transform.Find(path);
        return child != null ? child.GetComponent<TextMeshPro>() : null;
    }

    // The release plate's axes (right, up, toward the plate): the frame the twist is judged and
    // the guide is drawn in.
    public Quaternion PlateFrame()
    {
        return ManualPitchMath.Frame(_plate.normal);
    }

    // The measured palm's colour: good at quality 1, warning at 0.5, bad at 0.
    public Color QualityColor(float quality)
    {
        float q = ManualPitchMath.Finite(quality) ? Mathf.Clamp01(quality) : 0f;
        return q >= 0.5f ? Color.Lerp(warnPalmColor, goodPalmColor, (q - 0.5f) * 2f) : Color.Lerp(badPalmColor, warnPalmColor, q * 2f);
    }

    private float ArrowLength()
    {
        return ManualPitchMath.Finite(poseArrowLength) ? Mathf.Max(0.01f, poseArrowLength) : 0.25f;
    }

    private float LineWidth()
    {
        return ManualPitchMath.Finite(poseArrowWidth) ? Mathf.Max(0.001f, poseArrowWidth) : 0.008f;
    }

    // ---- Guide at the release plate ----

    // The palm at a twist (pronation positive) about the slot axis s, tipped by the snap toward
    // +s (snap 90: along +s, -90: along -s), pitch-local and unit.
    public static Vector3 GuidePalm(Vector3 slotAxis, float twistDegrees, float snapDegrees, bool leftHanded)
    {
        Vector3 palm = ManualPitchQuality.PalmAtTwist(slotAxis, Vector3.forward, twistDegrees, leftHanded);
        float snap = (ManualPitchMath.Finite(snapDegrees) ? Mathf.Clamp(snapDegrees, -90f, 90f) : 0f) * Mathf.Deg2Rad;
        return ManualPitchQuality.Unit(palm * Mathf.Cos(snap) + ManualPitchQuality.Unit(slotAxis) * Mathf.Sin(snap));
    }

    // A point of the guide in world space: that palm from the plate centre, at the guide radius.
    public Vector3 GuidePoint(float twistDegrees, float snapDegrees)
    {
        return _plate.centre + ManualPitchMath.Rotate(PlateFrame(),
            GuidePalm(SlotAxisNow(), twistDegrees, snapDegrees, _activeHand == GloveBehaviour.HandLeft)) * ArrowLength();
    }

    // A point of a band edge in world space (ManualPitchQuality.BandPalm): the half circle of the
    // ideal twist moved offsetDegrees toward the pronation side, at the arc parameter.
    public Vector3 BandPoint(float idealTwistDegrees, float offsetDegrees, float arcDegrees)
    {
        return _plate.centre + ManualPitchMath.Rotate(PlateFrame(), ManualPitchQuality.BandPalm(SlotAxisNow(), idealTwistDegrees,
            offsetDegrees, arcDegrees, _activeHand == GloveBehaviour.HandLeft)) * ArrowLength();
    }

    // The ideal palm's tip (no snap) and the measured palm's tip of the last pitch, world.
    public Vector3 IdealPalmTip() { return GuidePoint(IdealTwist(_selectedType), 0f); }

    public Vector3 ActualPalmTip()
    {
        return _plate.centre + ManualPitchMath.Rotate(PlateFrame(), _resultQuality.handPalm) * ArrowLength();
    }

    public Vector3 PoseOrigin() { return _plate.centre; }

    // What the last pitch was judged by, for the tutorial (debugPoseQuality is its pose quality):
    // the signed error (PitchQuality.poseError), a palm tipped up too far, and when it was let go.
    public float ResultPoseError() { return _resultQuality.poseError; }
    public bool ResultSnapLimited() { return _resultQuality.snapLimited; }
    public int ResultTiming() { return _resultTiming; }

    // In pitcher mode with the plate placed, not while it is moved: with the guide on, or with the
    // last pitch's palm to lay over it (kept after the feet left the pitcher's plate).
    public bool PoseGuideShown()
    {
        return state != StateInactive && !_adjusting && _plate.valid && ((showPoseGuide && !offRubber) || PoseFeedbackShown());
    }

    // The last pitch's measured palm, until the next hold, while its type is the selected one
    // (another type's guide is not the one it was judged against).
    public bool PoseFeedbackShown()
    {
        return showReleaseFeedback && showPoseFeedback && _resultPitched && _resultPoseValid && _resultType == _selectedType &&
            state != StateInactive && !_adjusting && _plate.valid;
    }

    // Redraws the guide and the last pitch's palm. Called when what they show changes (pitcher
    // mode, the plate, the type, the calibration, the hand, an ideal recorded, a pitch, a hold);
    // when hidden it does nothing but clear once.
    public void ShowPoseGuide()
    {
        if (!PoseGuideShown())
        {
            if (_poseGuideDrawn) HidePoseGuide();
            return;
        }
        _poseGuideDrawn = true;
        int type = _selectedType;
        bool evaluated = PoseEvaluated(type);
        float ideal = IdealTwist(type);
        float length = ArrowLength();
        float width = LineWidth();
        float good = BandHalfWidth(PoseGoodAngle(type));
        float bad = BandHalfWidth(PoseBadAngle(type));
        DrawGuideArc(idealPalmLine, true, ideal, 0f, evaluated ? idealPalmColor : unevaluatedPalmColor, width * 0.5f);
        DrawGuideArc(goodAngleRing, evaluated, ideal, -good, goodArcColor, width * 0.4f);
        DrawGuideArc(goodAngleEdge, evaluated, ideal, good, goodArcColor, width * 0.4f);
        DrawGuideArc(badAngleRing, evaluated, ideal, -bad, badArcColor, width * 0.4f);
        DrawGuideArc(badAngleEdge, evaluated, ideal, bad, badArcColor, width * 0.4f);
        Vector3 axis = ManualPitchMath.Rotate(PlateFrame(), SlotAxisNow()) * length;
        DrawLine(slotAxisLine, _plate.centre - axis, _plate.centre + axis, slotAxisColor, width * 0.4f);
        if (PoseFeedbackShown())
        {
            PitchQuality q = _resultQuality;
            if (q.handPalm != Vector3.zero)
                DrawLine(actualPalmLine, _plate.centre, ActualPalmTip(), q.poseEvaluated ? QualityColor(q.poseQuality) : unevaluatedPalmColor, width);
            else ClearLine(actualPalmLine);
            ShowLabel(poseLabel, true, _plate.centre + axis * 0.35f, PoseLabelText(q));
        }
        else
        {
            ClearLine(actualPalmLine);
            ShowLabel(poseLabel, false, Vector3.zero, "");
        }
    }

    private void HidePoseGuide()
    {
        _poseGuideDrawn = false;
        ClearLine(idealPalmLine);
        ClearLine(actualPalmLine);
        ClearLine(goodAngleRing);
        ClearLine(badAngleRing);
        ClearLine(goodAngleEdge);
        ClearLine(badAngleEdge);
        ClearLine(slotAxisLine);
        ShowLabel(poseLabel, false, Vector3.zero, "");
    }

    // A band's half width as drawn, 0..90 degrees (an edge beyond 90 would lie behind the ideal).
    private static float BandHalfWidth(float degrees)
    {
        return Mathf.Clamp(ManualPitchMath.Finite(degrees) ? degrees : 0f, 0f, 90f);
    }

    // One open arc of the guide: the arc of the ideal twist (offset 0) or a band edge
    // offsetDegrees to the pronation side (negative: supination), from the palm facing away from
    // the plate (ManualPitchQuality.LowerArcDegrees) through -s up toward +s, cut where its palms
    // reach the upward snap limit (ManualPitchQuality.BandArcLimit). Not shown: cleared.
    private void DrawGuideArc(LineRenderer line, bool shown, float idealTwist, float offsetDegrees, Color color, float width)
    {
        if (line == null) return;
        if (!shown)
        {
            ClearLine(line);
            return;
        }
        float lower = ManualPitchQuality.LowerArcDegrees;
        float span = ManualPitchQuality.BandArcLimit(offsetDegrees, SnapLimit()) - lower;
        for (int i = 0; i < GuideArcPoints; i++)
            _guideArc[i] = BandPoint(idealTwist, offsetDegrees, lower + span * i / (GuideArcPoints - 1));
        line.loop = false;
        line.widthMultiplier = width;
        line.startColor = color;
        line.endColor = color;
        line.positionCount = GuideArcPoints;
        line.SetPositions(_guideArc);
    }

    // The label text: the ideal twist, the signed error from the ideal half circle and the pose
    // quality (ASCII: the label font has no Japanese).
    public string PoseLabelText(PitchQuality q)
    {
        if (!q.poseEvaluated) return "twist not evaluated";
        if (!q.poseMeasured) return "palm not measured";
        if (q.snapLimited)
            return "Ideal " + TwistLabel(q.idealTwist) + "\nSnap " + Mathf.Abs(q.snapAngle).ToString("F0") + "° > " +
                SnapLimit().ToString("F0") + "°  Pose " + Percent(q.poseQuality);
        return "Ideal " + TwistLabel(q.idealTwist) + "\nError " + TwistLabel(q.poseError) + "  Pose " + Percent(q.poseQuality);
    }

    private void DrawLine(LineRenderer line, Vector3 from, Vector3 to, Color color, float width)
    {
        if (line == null) return;
        _arrowPoints[0] = from;
        _arrowPoints[1] = to;
        line.loop = false;
        line.widthMultiplier = width;
        line.startColor = color;
        line.endColor = color;
        line.positionCount = 2;
        line.SetPositions(_arrowPoints);
    }

    // The label faces the pitcher (TextMeshPro reads along -Z), like the type label.
    private void ShowLabel(TextMeshPro label, bool shown, Vector3 position, string text)
    {
        if (label == null) return;
        if (shown)
        {
            ((Component)label).transform.SetPositionAndRotation(position, Quaternion.LookRotation(_plate.valid ? _plate.normal : Vector3.forward, Vector3.up));
            label.fontSize = Mathf.Max(0.01f, poseLabelFontSize);
            label.text = text;
        }
        if (label.gameObject.activeSelf != shown) label.gameObject.SetActive(shown);
    }

    private static void ClearLine(LineRenderer line)
    {
        if (line != null && line.positionCount != 0) line.positionCount = 0;
    }

    // ---- Live twist (diagnostics) ----

    // Every frame while showLivePalm: from the controller, the selected type's ideal palm and the
    // measured palm about the slot axis with the numbers, and the controller's own axes, to take
    // a pose or to read which controller axis is the palm.
    private void ShowLivePalm(Vector3 position, Quaternion rotation)
    {
        if (!showLivePalm || state == StateInactive || !_plate.valid)
        {
            // Off: nothing per frame, only one clean-up after the last live frame.
            if (_livePalmShown) HideLivePalm();
            return;
        }
        _livePalmShown = true;
        Quaternion frame = PlateFrame();
        PitchQuality q = EvaluateQuality(_selectedType, rotation, frame, ReleasePlateMath.TimingIdeal);
        float length = ArrowLength();
        float width = LineWidth();
        DrawLine(liveIdealLine, position, position + ManualPitchMath.Rotate(frame, q.idealPalm) * length,
            q.poseEvaluated ? idealPalmColor : unevaluatedPalmColor, width * 0.5f);
        if (q.handPalm != Vector3.zero)
            DrawLine(livePalmLine, position, position + ManualPitchMath.Rotate(frame, q.handPalm) * length,
                q.poseEvaluated ? QualityColor(q.poseQuality) : unevaluatedPalmColor, width);
        else ClearLine(livePalmLine);
        ShowLabel(livePoseLabel, true, position + ManualPitchMath.Rotate(frame, q.slotAxis) * (length * 0.35f), PoseLabelText(q));
        float axisLength = length * 0.4f;
        DrawLine(liveAxisX, position, position + ManualPitchMath.Rotate(rotation, Vector3.right) * axisLength, Color.red, width * 0.5f);
        DrawLine(liveAxisY, position, position + ManualPitchMath.Rotate(rotation, Vector3.up) * axisLength, Color.green, width * 0.5f);
        DrawLine(liveAxisZ, position, position + ManualPitchMath.Rotate(rotation, Vector3.forward) * axisLength, Color.blue, width * 0.5f);
    }

    private bool _livePalmShown;

    private void HideLivePalm()
    {
        _livePalmShown = false;
        ClearLine(livePalmLine);
        ClearLine(liveIdealLine);
        ClearLine(liveAxisX);
        ClearLine(liveAxisY);
        ClearLine(liveAxisZ);
        ShowLabel(livePoseLabel, false, Vector3.zero, "");
    }
}
