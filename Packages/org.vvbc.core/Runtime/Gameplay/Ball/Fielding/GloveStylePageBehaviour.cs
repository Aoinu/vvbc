using Tsukimi;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.Components;

// The types and looks of the VVBC Main Menu's Glove page (docs/development/glove-variants.md): the glove
// type, the fine adjustment of the worn type, its preset skins and its custom image URL. It only
// asks the local player's glove and skin; their rules decide.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class GloveStylePageBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "GloveStylePageBehaviour", "none" };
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
    public const int SlotCount = 8;

    [Header("Types (one button per type id, up to 8)")]
    public Button[] typeButtons = new Button[0];
    public TextMeshProUGUI[] typeTexts = new TextMeshProUGUI[0];
    [Tooltip("Fills of the type buttons: the worn type is drawn selected.")]
    public Image[] typeFills = new Image[0];
    [Tooltip("Why the type cannot be changed now (empty when it can).")]
    public TextMeshProUGUI typeHintTmp;

    [Header("Fine adjustment")]
    [Tooltip("Interactable only while the worn type has its own fine adjustment.")]
    public Button resetOffsetButton;

    [Header("Skins of the worn type (up to 8)")]
    [Tooltip("The heading of the skins: hidden while the worn type has no preset skin with a texture.")]
    public GameObject skinHeading;
    [Tooltip("A slot is shown only for a preset skin that has a texture; its preview goes with it.")]
    public Button[] skinButtons = new Button[0];
    public TextMeshProUGUI[] skinTexts = new TextMeshProUGUI[0];
    public Image[] skinFills = new Image[0];
    [Tooltip("Preview of each preset skin's texture.")]
    public RawImage[] skinPreviews = new RawImage[0];

    [Header("Custom skin of the worn type")]
    [Tooltip("Image URL (sends _UrlEntered when the entry ends).")]
    public VRCUrlInputField urlField;
    [Tooltip("Picture switch (sends _CustomToggled): use the image instead of the preset.")]
    public Toggle customToggle;
    [Tooltip("The image's state on this client, and the URL in use.")]
    public TextMeshProUGUI customStatusTmp;

    public Color normalColor = new Color(0.16f, 0.22f, 0.28f, 1f);
    public Color selectedColor = new Color(0.12f, 0.55f, 0.85f, 1f);

    // The glove's and the skin's own (English) names that have a text, in the texts' order from
    // TextFielderGlove; any other name is shown as it is.
    [HideInInspector]
    public string[] knownNames = { "Fielder's Glove", "Catcher's Mitt", "First Base Mitt", "Black", "Tan" };

    private GloveBehaviour _glove;
    private GloveAppearanceBehaviour _skin;
    private bool _visible;
    private bool _applying;
    private bool _customOn;

    public bool IsVisible() { return _visible; }

    public void _OnPageShown()
    {
        _visible = true;
        Refresh();
    }

    public void _OnPageHidden() { _visible = false; }

    // The skin's status or choice changed (a download finished, the type changed).
    public void _OnAppearanceChanged() { Refresh(); }

    // ---- Buttons (one event per slot: a UI event carries no argument) ----

#if VVBC_PROFILING
    public void _Type0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type(0); VvbcEnd(vvbcStart); }
    public void _Type1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type(1); VvbcEnd(vvbcStart); }
    public void _Type2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type(2); VvbcEnd(vvbcStart); }
    public void _Type3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type(3); VvbcEnd(vvbcStart); }
    public void _Type4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type(4); VvbcEnd(vvbcStart); }
    public void _Type5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type(5); VvbcEnd(vvbcStart); }
    public void _Type6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type(6); VvbcEnd(vvbcStart); }
    public void _Type7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type(7); VvbcEnd(vvbcStart); }
    public void _Skin0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Skin(0); VvbcEnd(vvbcStart); }
    public void _Skin1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Skin(1); VvbcEnd(vvbcStart); }
    public void _Skin2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Skin(2); VvbcEnd(vvbcStart); }
    public void _Skin3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Skin(3); VvbcEnd(vvbcStart); }
    public void _Skin4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Skin(4); VvbcEnd(vvbcStart); }
    public void _Skin5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Skin(5); VvbcEnd(vvbcStart); }
    public void _Skin6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Skin(6); VvbcEnd(vvbcStart); }
    public void _Skin7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Skin(7); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Type(int slot) { ChooseType(slot); }
    private void VvbcBodyU_Skin(int slot) { ChooseSkin(slot); }
#else
    public void _Type0() { ChooseType(0); }
    public void _Type1() { ChooseType(1); }
    public void _Type2() { ChooseType(2); }
    public void _Type3() { ChooseType(3); }
    public void _Type4() { ChooseType(4); }
    public void _Type5() { ChooseType(5); }
    public void _Type6() { ChooseType(6); }
    public void _Type7() { ChooseType(7); }
    public void _Skin0() { ChooseSkin(0); }
    public void _Skin1() { ChooseSkin(1); }
    public void _Skin2() { ChooseSkin(2); }
    public void _Skin3() { ChooseSkin(3); }
    public void _Skin4() { ChooseSkin(4); }
    public void _Skin5() { ChooseSkin(5); }
    public void _Skin6() { ChooseSkin(6); }
    public void _Skin7() { ChooseSkin(7); }
#endif

    public void ChooseType(int type)
    {
        if (!Bind()) return;
        _glove.SelectType(type);
        Refresh();
    }

    public void ChooseSkin(int index)
    {
        if (!Bind() || _skin == null) return;
        _skin.SelectSkin(_glove.gloveType, index);
        Refresh();
    }

#if VVBC_PROFILING
    public void _ResetOffset() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ResetOffset(); VvbcEnd(vvbcStart); } private void VvbcBodyU_ResetOffset() { if (Bind()) _glove.ResetTypeOffset(); Refresh(); }
#else
    public void _ResetOffset() { if (Bind()) _glove.ResetTypeOffset(); Refresh(); }
#endif

    // The URL field's entry ended: the image becomes the worn type's custom skin (empty = off).
#if VVBC_PROFILING
    public void _UrlEntered()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_UrlEntered();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_UrlEntered()
#else
    public void _UrlEntered()
#endif
    {
        if (urlField == null || !Bind() || _skin == null) return;
        _skin.SetCustomUrl(_glove.gloveType, urlField.GetUrl());
        Refresh();
    }

#if VVBC_PROFILING
    public void _CustomToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_CustomToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_CustomToggled()
#else
    public void _CustomToggled()
#endif
    {
        if (_applying || customToggle == null) return;
        if (Bind() && _skin != null) _skin.UseCustom(_glove.gloveType, customToggle.isOn);
        Refresh();
    }

    // The local player's glove (and its skin, once bound).
    private bool Bind()
    {
        if (_glove == null)
        {
            VRCPlayerApi player = Networking.LocalPlayer;
            if (!Utilities.IsValid(player)) return false;
            GameObject[] objects = Networking.GetPlayerObjects(player);
            if (objects == null) return false;
            for (int i = 0; i < objects.Length && _glove == null; i++)
            {
                if (objects[i] == null) continue;
                _glove = objects[i].GetComponentInChildren<GloveBehaviour>(true);
            }
            if (_glove == null) return false;
        }
        if (_skin == null && _glove.appearance != null)
        {
            _skin = _glove.appearance;
            _skin.listener = this;
        }
        return true;
    }

    // ---- Drawing ----

    private void Refresh()
    {
        if (!_visible) return;
        if (!Bind())
        {
            SetText(typeHintTmp, texts[TextPreparing]);
            _ShowTypeSlots();
            _ShowSkinSlots();
            return;
        }
        int worn = _glove.gloveType;
        int role = _glove.AutomaticRole();
        bool automatic = _glove.IsAutomaticEquipment();
        string hint = "";
        if (_glove.HoldsBall() && _glove.IsTypePending()) hint = string.Format(texts[TextLater], Known(_glove.TypeName(_glove.ResolveType())));
        else if (automatic && role < 0) hint = texts[TextByPosition];
        else if (automatic && !_glove.TypeSelectable(worn)) hint = texts[TextDeadBallOnly];
        SetText(typeHintTmp, hint);
        _ShowTypeSlots();
        bool hasOffset = _glove.HasTypeOffset();
        SetInteractable(resetOffsetButton, hasOffset && !_glove.IsCalibrating());
        _ShowSkinSlots();
        string status = texts[TextUrlHint];
        bool hasUrl = false;
        _customOn = false;
        if (_skin != null)
        {
            hasUrl = _skin.HasUrl(worn);
            _customOn = _skin.CustomChosen(worn);
            if (hasUrl) status = (_customOn ? StatusText(_skin.status, _skin.statusMessage) : texts[TextPictureOff])
                + "\n" + _skin.UrlText(worn);
        }
        SetText(customStatusTmp, status);
        SetInteractable(customToggle, hasUrl);
        ShowCustom();
    }

    // Draws the type buttons. Holds only its loop counter (UI writes can run other code).
    public void _ShowTypeSlots()
    {
        for (int i = 0; i < typeButtons.Length; i++)
        {
            bool exists = _glove != null && i < _glove.TypeCount();
            if (typeButtons[i] != null && typeButtons[i].gameObject.activeSelf != exists) typeButtons[i].gameObject.SetActive(exists);
            if (!exists) continue;
            if (i < typeTexts.Length && typeTexts[i] != null) typeTexts[i].text = Known(_glove.TypeName(i));
            if (i < typeFills.Length && typeFills[i] != null) typeFills[i].color = i == _glove.gloveType ? selectedColor : normalColor;
            bool selectable = _glove.TypeSelectable(i) && !_glove.IsCalibrating();
            if (typeButtons[i] != null && typeButtons[i].interactable != selectable) typeButtons[i].interactable = selectable;
        }
    }

    // Draws the worn type's preset skins: a slot (button and preview) only for a skin with a texture,
    // and the heading only while one is shown. A menu refresh, not per frame.
    public void _ShowSkinSlots()
    {
        int type = _glove != null ? _glove.gloveType : 0;
        int count = _skin != null ? _skin.SkinCount(type) : 0;
        int chosen = _skin != null ? _skin.SkinIndexOf(type) : 0;
        bool custom = _skin != null && _skin.CustomChosen(type);
        bool any = false;
        for (int i = 0; i < skinButtons.Length; i++)
        {
            Texture texture = i < count ? _skin.SkinTexture(type, i) : null;
            bool exists = texture != null;
            any |= exists;
            if (skinButtons[i] != null && skinButtons[i].gameObject.activeSelf != exists) skinButtons[i].gameObject.SetActive(exists);
            RawImage preview = i < skinPreviews.Length ? skinPreviews[i] : null;
            if (preview != null && preview.gameObject.activeSelf != exists) preview.gameObject.SetActive(exists);
            if (!exists) continue;
            if (i < skinTexts.Length && skinTexts[i] != null) skinTexts[i].text = Known(_skin.SkinName(type, i));
            if (i < skinFills.Length && skinFills[i] != null) skinFills[i].color = !custom && i == chosen ? selectedColor : normalColor;
            if (preview != null) preview.texture = texture;
        }
        if (skinHeading != null && skinHeading.activeSelf != any) skinHeading.SetActive(any);
    }

    // Moves the picture switch; _applying keeps its notification from coming back as a press.
    public void ShowCustom()
    {
        if (customToggle == null || customToggle.isOn == _customOn) return;
        _applying = true;
        customToggle.isOn = _customOn;
        _applying = false;
    }

    public string StatusText(int value, string message)
    {
        switch (value)
        {
            case GloveAppearanceBehaviour.StatusLoading: return texts[TextLoading];
            case GloveAppearanceBehaviour.StatusLoaded: return texts[TextLoaded];
            case GloveAppearanceBehaviour.StatusBlocked: return texts[TextBlocked];
            case GloveAppearanceBehaviour.StatusFailed: return string.Format(texts[TextFailed], message);
            case GloveAppearanceBehaviour.StatusDropped: return texts[TextDropped];
        }
        return texts[TextUrlHint];
    }

    // The worn glove's name for the Home page ("" while there is no glove yet).
    public string WornName()
    {
        return Bind() ? Known(_glove.TypeName(_glove.gloveType)) : "";
    }

    // A name in the menu's language.
    public string Known(string name)
    {
        for (int i = 0; i < knownNames.Length; i++) if (knownNames[i] == name) return texts[TextFielderGlove + i];
        return name;
    }

    public void _OnTextsChanged() { Refresh(); }

    private static void SetText(TextMeshProUGUI text, string value)
    {
        if (text != null) text.text = value;
    }

    private static void SetInteractable(Button button, bool on)
    {
        if (button != null && button.interactable != on) button.interactable = on;
    }

    private static void SetInteractable(Toggle toggle, bool on)
    {
        if (toggle != null && toggle.interactable != on) toggle.interactable = on;
    }
}
