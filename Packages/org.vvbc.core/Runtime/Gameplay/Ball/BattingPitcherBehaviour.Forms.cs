using Tsukimi;
using UnityEngine;

// Pitching forms: a Humanoid model with several pitching motions, one of them chosen by the players.
// Each form has its own throwing hand, release point and times. A pitcher without forms (a machine)
// plays the single Pitching motion. The chosen form is shared state (PitchPlaylist.Form); the form of
// a scheduled pitch is part of its snapshot. See docs/development/batting-pitcher.md.
public partial class BattingPitcherBehaviour
{
    [Header("Pitching forms (none: the single Pitching motion)")]
    [Tooltip("Controller state of each form's motion, in the order of the settings page; its set pose is the state of the same name with \" Idle\" added. This list and the four below are written by Tools > VVBC > Pitcher.")]
    public string[] formStates = new string[0];
    public bool[] formLeftHanded = new bool[0];
    [Tooltip("Seconds from the motion start to the release.")]
    public float[] formReleaseSeconds = new float[0];
    [Tooltip("Length of the motion in seconds.")]
    public float[] formMotionSeconds = new float[0];
    [Tooltip("The ball in the hand at the release, local to this object.")]
    public Vector3[] formReleasePositions = new Vector3[0];
    [Tooltip("The ball in the model's left hand; animationBall is the one in its right hand.")]
    public GameObject leftAnimationBall;
    [Tooltip("The gloves of a right-handed form (on the left hand, as the model is made) and of a left-handed one.")]
    public GameObject rightHanderGlove, leftHanderGlove;
    [Tooltip("The finger roots of each hand. Those inside the glove are scaled away.")]
    public Transform[] leftFingers = new Transform[0];
    public Transform[] rightFingers = new Transform[0];
    [Tooltip("Seconds from the end pose of a pitch back to the set pose.")]
    public float setPoseBlendSeconds = 0.6f;
    [Tooltip("The model goes back to the set pose this long before the next pitch may be prepared.")]
    public float setPoseLeadSeconds = 1f;

    // The form whose set pose the model stands in or moves to; -1 from a motion start until the return.
    private int _poseForm = -1;
    // The pitch whose end pose the model has left.
    private int _returnedId;
    private bool _leftHanded, _ballInHand;
    // An event this much too early was armed for another pitch or before its contact was known.
    private const float EarlyReturnSeconds = 0.5f;
    // The state of a form's set pose: the name of its motion with this added.
    public const string SetPoseSuffix = " Idle";

    // The form the next pitch is prepared with.
    public int SelectedForm() { return SafeForm(PitchPlaylist.Form(_playlistState)); }

    private int SafeForm(int form) { return form > 0 && form < formStates.Length ? form : 0; }

    private float ReleaseSeconds(int form) { return formStates.Length > 0 ? formReleaseSeconds[form] : releaseOffsetSeconds; }

    private float MotionSeconds(int form) { return formStates.Length > 0 ? formMotionSeconds[form] : motionSeconds; }

    private Vector3 ReleasePosition(int form)
    {
        return formStates.Length > 0 ? transform.TransformPoint(formReleasePositions[form]) : releasePoint.position;
    }

    // ---- The model's poses: set pose, motion, its end pose, set pose again ----

    // A schedule was accepted: its motion starts from its own set pose.
    private void PrepareForm(float untilStart)
    {
        if (untilStart > 0f) ShowSetPose(_appliedForm, Mathf.Min(untilStart, setPoseBlendSeconds));
        ArmReturn();
    }

    private void PlayForm(float normalizedTime)
    {
        _poseForm = -1;
        ShowHands(formLeftHanded[_appliedForm]);
        animator.Play(formStates[_appliedForm], 0, Mathf.Clamp01(normalizedTime));
    }

    private void ShowSetPose(int form, float seconds)
    {
        if (formStates.Length == 0 || _poseForm == form) return;
        _poseForm = form;
        ShowHands(formLeftHanded[form]);
        if (animator == null || !animator.isActiveAndEnabled) return;
        string state = formStates[form] + SetPoseSuffix;
        if (seconds > 0f) animator.CrossFadeInFixedTime(state, seconds, 0, 0f);
        else animator.Play(state, 0, 0f);
    }

    // The set pose follows the chosen form, but never interrupts a pitch or the end pose after it.
    private void RefreshSetPose()
    {
        if (_returnedId == _appliedId) ShowSetPose(SelectedForm(), setPoseBlendSeconds);
    }

    // The end pose holds until shortly before the next pitch may be prepared.
    private double ReturnAt()
    {
        return Later(_appliedStart + MotionSeconds(_appliedForm), CycleReadyAt() - setPoseLeadSeconds);
    }

    // Armed with each pitch, and again when its contact moves the time.
    private void ArmReturn()
    {
        if (formStates.Length > 0) SendCustomEventDelayedSeconds(nameof(_OnReturnDue), DelayUntil(ReturnAt(), ServerNow()));
    }

#if VVBC_PROFILING
    public void _OnReturnDue()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnReturnDue();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnReturnDue()
#else
    public void _OnReturnDue()
#endif
    {
        if (_returnedId == _appliedId) return;
        float late = ServerLate(ReturnAt());
        if (!IsDue(late))
        {
            if (late > -EarlyReturnSeconds) SendCustomEventDelayedSeconds(nameof(_OnReturnDue), -late);
            return;
        }
        _returnedId = _appliedId;
        RefreshSetPose();
    }

    // ---- The model's hands ----

    private void ShowHands(bool leftHanded)
    {
        if (_leftHanded == leftHanded) return;
        _leftHanded = leftHanded;
        _ApplyHands();
    }

    public void _ApplyHands()
    {
        // A clone without the licensed model has none of its parts either.
        if (animator == null) return;
        if (rightHanderGlove != null) rightHanderGlove.SetActive(!_leftHanded);
        if (leftHanderGlove != null) leftHanderGlove.SetActive(_leftHanded);
        for (int i = 0; i < leftFingers.Length; i++) leftFingers[i].localScale = _leftHanded ? Vector3.one : Vector3.zero;
        for (int i = 0; i < rightFingers.Length; i++) rightFingers[i].localScale = _leftHanded ? Vector3.zero : Vector3.one;
        _ApplyHandBall();
    }

    // free: the real ball neither flies nor is held. A model with forms also waits until it is out of
    // sight, so the hand is empty after a pitch and holds a ball again once the next one is staged.
    private void ShowHandBall(bool free)
    {
        _ballInHand = free && (formStates.Length == 0 || ball.ballRenderer == null || !ball.ballRenderer.enabled);
        _ApplyHandBall();
    }

    public void _ApplyHandBall()
    {
        if (animationBall != null) animationBall.SetActive(_ballInHand && !_leftHanded);
        if (leftAnimationBall != null) leftAnimationBall.SetActive(_ballInHand && _leftHanded);
    }
}
