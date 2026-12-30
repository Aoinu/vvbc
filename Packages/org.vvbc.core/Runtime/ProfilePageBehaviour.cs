using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon;

// Prepare / Profile of the main menu (docs/development/menu.md#prepare, docs/development/player-profile.md):
// the player's profile picture. It shows the published one, takes an address, shows the picture found there in
// private and publishes or removes it. The work and the states are PlayerPicturesBehaviour's; what is being
// checked stays there while the page is closed. Local, drawn on changes while the page is shown.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class ProfilePageBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "ProfilePageBehaviour", "none" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
    // Counts an outermost call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(bool sampled)
    {
        _vvbcDepth++;
        if (_vvbcDepth > 1) return -1.0;
        _vvbcStats[8] += 1.0;
        _vvbcWeight = 1.0;
        if (sampled)
        {
            double count = _vvbcStats[13] + 1.0;
            _vvbcStats[13] = count;
            if (((int)count & 15) != 1) return -1.0;
            _vvbcWeight = 16.0;
        }
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(double start)
    {
        _vvbcDepth--;
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        _vvbcStats[9] += 1.0;
        _vvbcStats[10] += elapsed;
        _vvbcStats[11] += elapsed * _vvbcWeight;
        if (elapsed > _vvbcStats[12]) _vvbcStats[12] = elapsed;
        if (_vvbcStats[1] == 0.0)
        {
            // First period: spread the flushes of Behaviours that start in the same frame.
            _vvbcStats[0] = start;
            _vvbcStats[1] = now + 10.0 + (now * 100000.0) % 10.0;
        }
        else if (now >= _vvbcStats[1])
        {
            // Log one frame later, outside every measured interval.
            _vvbcStats[1] = now + 10.0;
            SendCustomEventDelayedFrames(nameof(_VvbcFlush), 1);
        }
    }
    // Writes one CPU line for the component (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        double calls = _vvbcStats[8];
        if (calls > 0.0)
        {
            Debug.Log("[VVBC-PROF] type=CPU" + head + " calls=" + (int)calls + " samples=" + (int)_vvbcStats[9]
                + " total_ms=" + VvbcFixed(_vvbcStats[11] * 1000.0, 3)
                + " avg_us=" + VvbcFixed(_vvbcStats[11] / calls * 1000000.0, 1)
                + " max_us=" + VvbcFixed(_vvbcStats[12] * 1000000.0, 1));
            for (int k = 8; k < 13; k++) _vvbcStats[k] = 0.0;
        }
        _vvbcStats[0] = now;
        _vvbcStats[1] = now + 10.0;
    }
    // Culture-independent fixed-point text (a client locale may use a decimal comma).
    private static string VvbcFixed(double value, int digits)
    {
        long scale = digits >= 3 ? 1000L : digits == 2 ? 100L : 10L;
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * scale + 0.5);
        long whole = scaled / scale;
        string fraction = ((int)(scaled - whole * scale)).ToString();
        while (fraction.Length < digits) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }
#endif
    // A second press within this time removes the picture.
    private const float RemoveSeconds = 3f;
    private const int LongestAddress = 46;

    [Tooltip("Set by the menu's Connect.")]
    public PlayerPicturesBehaviour pictures;

    [Header("The published picture")]
    public RawImage ownImage;
    public GameObject ownEmpty;
    public TextMeshProUGUI ownStateText, ownNoteText;
    public Button removeButton;
    public TextMeshProUGUI removeText;

    [Header("Another picture")]
    public VRCUrlInputField urlInput;
    public Image stateBar;
    public TextMeshProUGUI stateText;
    public Button useButton, cancelButton;

    [Header("Preview")]
    [Tooltip("Large, as on the stadium screen, and the broadcast's smallest.")]
    public RawImage[] previewImages = new RawImage[0];
    [Tooltip("In the pictures' places without one, in the same order.")]
    public GameObject[] previewEmpties = new GameObject[0];
    public TextMeshProUGUI previewName;
    [Tooltip("Its two contents and their headings: the preview, or how to get an address.")]
    public GameObject previewColumn, howToPanel;

    [Header("Look")]
    public Color goodColor = new Color(0.345f, 0.812f, 0.576f, 1f);
    public Color noteColor = new Color(1f, 0.827f, 0.427f, 1f);
    public Color badColor = new Color(1f, 0.561f, 0.518f, 1f);
    public Color quietColor = new Color(0.227f, 0.255f, 0.286f, 1f);

    private bool _shown;
    private bool _removeArmed;
    private float _removeUntil;

#if VVBC_PROFILING
    void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        if (pictures != null) pictures.AddChangeListener((UdonBehaviour)(Component)this);
        VRCPlayerApi local = Networking.LocalPlayer;
        if (previewName != null && Utilities.IsValid(local)) previewName.text = local.displayName;
    }

#if VVBC_PROFILING
    public void _OnPageShown() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnPageShown(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnPageShown()
#else
    public void _OnPageShown()
#endif
    {
        _shown = true;
        if (pictures != null) pictures.SetPageShown(true);
        Draw();
    }

#if VVBC_PROFILING
    public void _OnPageHidden() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnPageHidden(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnPageHidden()
#else
    public void _OnPageHidden()
#endif
    {
        if (_shown && pictures != null) pictures.SetPageShown(false);
        _shown = false;
        _removeArmed = false;
    }

#if VVBC_PROFILING
    public void _OnTextsChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnTextsChanged(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnTextsChanged()
#else
    public void _OnTextsChanged()
#endif
    { Draw(); }

#if VVBC_PROFILING
    public void _OnPlayerPicturesChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnPlayerPicturesChanged(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnPlayerPicturesChanged()
#else
    public void _OnPlayerPicturesChanged()
#endif
    { Draw(); }

    // ---- Input ----

    // The end of an entry in the address field.
#if VVBC_PROFILING
    public void _UrlEdited() { double vvbcStart = VvbcBegin(false); VvbcBodyU_UrlEdited(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_UrlEdited()
#else
    public void _UrlEdited()
#endif
    {
        if (pictures == null || urlInput == null) return;
        pictures.CheckUrl(urlInput.GetUrl());
    }

#if VVBC_PROFILING
    public void _Use() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Use(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Use()
#else
    public void _Use()
#endif
    {
        if (pictures != null && pictures.Publish()) ClearInput();
    }

#if VVBC_PROFILING
    public void _Cancel() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Cancel(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Cancel()
#else
    public void _Cancel()
#endif
    {
        ClearInput();
        if (pictures != null) pictures.CancelCheck();
    }

    private void ClearInput()
    {
        if (urlInput != null) urlInput.SetUrl(VRCUrl.Empty);
    }

#if VVBC_PROFILING
    public void _Remove() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Remove(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Remove()
#else
    public void _Remove()
#endif
    {
        if (pictures == null) return;
        if (_removeArmed && Time.realtimeSinceStartup <= _removeUntil)
        {
            _removeArmed = false;
            pictures.RemovePicture();
            return;
        }
        _removeArmed = true;
        _removeUntil = Time.realtimeSinceStartup + RemoveSeconds;
        SendCustomEventDelayedSeconds(nameof(_RemoveTimeout), RemoveSeconds + 0.05f);
        Draw();
    }

#if VVBC_PROFILING
    public void _RemoveTimeout() { double vvbcStart = VvbcBegin(false); VvbcBodyU_RemoveTimeout(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_RemoveTimeout()
#else
    public void _RemoveTimeout()
#endif
    {
        if (!_removeArmed || Time.realtimeSinceStartup < _removeUntil) return;
        _removeArmed = false;
        Draw();
    }

    // The panel lies where the preview is.
#if VVBC_PROFILING
    public void _HowTo() { double vvbcStart = VvbcBegin(false); VvbcBodyU_HowTo(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_HowTo()
#else
    public void _HowTo()
#endif
    {
        if (howToPanel == null) return;
        bool open = !howToPanel.activeSelf;
        howToPanel.SetActive(open);
        if (previewColumn != null) previewColumn.SetActive(!open);
    }

    // ---- Drawing ----

    private void Draw()
    {
        if (!_shown || pictures == null) return;
        Texture own = pictures.OwnPicture();
        DrawOwn(own);
        DrawCheck(pictures.checkState);
        Texture preview = pictures.CheckedPicture();
        if (preview == null) preview = own;
        for (int i = 0; i < previewImages.Length; i++) SetPicture(previewImages[i], preview);
        for (int i = 0; i < previewEmpties.Length; i++) SetShown(previewEmpties[i], preview == null);
    }

    private void DrawOwn(Texture picture)
    {
        SetPicture(ownImage, picture);
        SetShown(ownEmpty, picture == null);
        int state = pictures.OwnState();
        bool none = state == PlayerPicturesBehaviour.OwnNone;
        if (none) _removeArmed = false;
        ownStateText.text = texts[none ? TextNone : state == PlayerPicturesBehaviour.OwnInUse ? TextInUse
            : state == PlayerPicturesBehaviour.OwnFailed ? TextOwnFailed : TextOwnLoading];
        ownNoteText.text = !pictures.shown ? texts[TextOff] : none ? texts[TextNoneNote] : Shorten(pictures.OwnUrl(), LongestAddress);
        removeButton.interactable = !none;
        removeText.text = texts[_removeArmed ? TextRemoveAgain : TextRemove];
    }

    private void DrawCheck(int state)
    {
        // The texts are in the order of the states.
        stateText.text = texts[TextRestoring + state];
        bool ready = pictures.CanPublish();
        stateBar.color = state == PlayerPicturesBehaviour.CheckReady ? goodColor : ready ? noteColor
            : state >= PlayerPicturesBehaviour.CheckBadFormat ? badColor : quietColor;
        useButton.interactable = ready;
        cancelButton.interactable = state != PlayerPicturesBehaviour.CheckRestoring && state != PlayerPicturesBehaviour.CheckIdle;
        urlInput.interactable = state != PlayerPicturesBehaviour.CheckRestoring;
    }

    private static void SetPicture(RawImage image, Texture picture)
    {
        if (image == null) return;
        image.texture = picture;
        image.enabled = picture != null;
    }

    private static void SetShown(GameObject part, bool on)
    {
        if (part != null && part.activeSelf != on) part.SetActive(on);
    }

    // The middle of a long address is left out.
    public static string Shorten(string address, int longest)
    {
        if (address.Length <= longest) return address;
        int end = (longest - 1) / 2;
        return address.Substring(0, longest - 1 - end) + "\u2026" + address.Substring(address.Length - end);
    }
}
