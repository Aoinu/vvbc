using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.Persistence;
using VRC.Udon;

// The local player's glove display settings (docs/development/glove-variants.md): hide your own
// glove, hide everyone else's (AI fielders included), and do not load others' custom skins. Local,
// kept in PlayerData. Gloves register when they first look for it (by name, VVBCGloveDisplay) and
// read its fields; AI bodies register through Udon. It is also the Settings / Display page's view.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class GloveDisplaySettingsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "GloveDisplaySettingsBehaviour", "none" };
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
    public const string SettingsName = "VVBCGloveDisplay";
    public const int DefaultMaxCustomSkins = 24;
    private const string KeyHideOwn = "vvbc.glove.hideOwn";
    private const string KeyHideOthers = "vvbc.glove.hideOthers";
    private const string KeyHideOthersCustomSkins = "vvbc.glove.hideOthersCustomSkins";

    [Header("Page (Settings / Display): a switch on = shown")]
    [Tooltip("Your own glove (sends _OwnToggled).")]
    public Toggle ownToggle;
    [Tooltip("Other players' and AI fielders' gloves (sends _OthersToggled).")]
    public Toggle othersToggle;
    [Tooltip("Other players' custom skins (sends _CustomSkinsToggled).")]
    public Toggle customSkinsToggle;

    [Header("Custom Skins")]
    [Tooltip("Most downloaded custom skin textures kept at once on this client; past it, the one shown longest ago is dropped (its glove shows its preset skin). Your own is never dropped. Default 24.")]
    public int maxCustomSkins = DefaultMaxCustomSkins;

    // Read as fields by the gloves and skins (no call per read). Local, never synced.
    [HideInInspector] public bool hideOwn;
    [HideInInspector] public bool hideOthers;
    [HideInInspector] public bool hideOthersCustomSkins;
    // Increases each time a skin is shown: the custom skin shown longest ago has the lowest stamp.
    [HideInInspector] public int useStamp;
    // An AI body registers through Udon (Ball/Ai cannot see this type): it sets this, then sends
    // _RegisterPendingAiBody, then reads hideOthers.
    [HideInInspector] public UdonBehaviour pendingAiBody;

    private GloveBehaviour[] _gloves = new GloveBehaviour[16];
    private int _gloveCount;
    private UdonBehaviour[] _aiBodies = new UdonBehaviour[18];
    private int _aiCount;
    private bool _restored;
    private bool _visible;
    private bool _applying;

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
        if (!Utilities.IsValid(player) || !player.isLocal || _restored) return;
        _restored = true;
        if (PlayerData.TryGetBool(player, KeyHideOwn, out bool own)) hideOwn = own;
        if (PlayerData.TryGetBool(player, KeyHideOthers, out bool others)) hideOthers = others;
        if (PlayerData.TryGetBool(player, KeyHideOthersCustomSkins, out bool skins)) hideOthersCustomSkins = skins;
        Changed();
    }

    public void SetHideOwn(bool value)
    {
        if (hideOwn == value) return;
        hideOwn = value;
        if (_restored) PlayerData.SetBool(KeyHideOwn, value);
        Changed();
    }

    public void SetHideOthers(bool value)
    {
        if (hideOthers == value) return;
        hideOthers = value;
        if (_restored) PlayerData.SetBool(KeyHideOthers, value);
        Changed();
    }

    public void SetHideOthersCustomSkins(bool value)
    {
        if (hideOthersCustomSkins == value) return;
        hideOthersCustomSkins = value;
        if (_restored) PlayerData.SetBool(KeyHideOthersCustomSkins, value);
        Changed();
    }

    private void Changed()
    {
        _PushAll();
        Refresh();
    }

    // ---- Registered gloves and AI bodies ----

    // A glove registers once, when it first looks for the settings, and reads the fields itself.
    // Entries of destroyed gloves (a player who left) are reused.
    public void RegisterGlove(GloveBehaviour glove)
    {
        if (glove == null) return;
        int free = -1;
        for (int i = 0; i < _gloveCount; i++)
        {
            if (_gloves[i] == glove) return;
            if (free < 0 && _gloves[i] == null) free = i;
        }
        if (free < 0)
        {
            if (_gloveCount == _gloves.Length)
            {
                GloveBehaviour[] grown = new GloveBehaviour[_gloves.Length * 2];
                for (int i = 0; i < _gloveCount; i++) grown[i] = _gloves[i];
                _gloves = grown;
            }
            free = _gloveCount;
            _gloveCount++;
        }
        _gloves[free] = glove;
    }

    public int RegisteredGloveCount() { return _gloveCount; }
    public int RegisteredAiBodyCount() { return _aiCount; }

#if VVBC_PROFILING
    public void _RegisterPendingAiBody()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RegisterPendingAiBody();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RegisterPendingAiBody()
#else
    public void _RegisterPendingAiBody()
#endif
    {
        UdonBehaviour body = pendingAiBody;
        pendingAiBody = null;
        if (body == null) return;
        for (int i = 0; i < _aiCount; i++) if (_aiBodies[i] == body) return;
        if (_aiCount == _aiBodies.Length)
        {
            UdonBehaviour[] grown = new UdonBehaviour[_aiBodies.Length * 2];
            for (int i = 0; i < _aiCount; i++) grown[i] = _aiBodies[i];
            _aiBodies = grown;
        }
        _aiBodies[_aiCount] = body;
        _aiCount++;
    }

    // Tells every glove and AI body. Holds only its loop counter: each call can run other code.
    public void _PushAll()
    {
        for (int i = 0; i < _gloveCount; i++) if (_gloves[i] != null) _gloves[i]._OnDisplayChanged();
        for (int i = 0; i < _aiCount; i++)
        {
            if (_aiBodies[i] == null) continue;
            _aiBodies[i].SetProgramVariable("gloveHidden", hideOthers);
            _aiBodies[i].SendCustomEvent("_ApplyGloveVisibility");
        }
    }

    // ---- Custom skin budget ----

    // A custom skin finished loading: past the budget, the one shown longest ago (not the loader's,
    // not the local player's) is dropped.
    public void NoteCustomSkinLoaded(GloveAppearanceBehaviour loaded)
    {
        int count = 0;
        GloveAppearanceBehaviour oldest = null;
        int oldestStamp = 0;
        for (int i = 0; i < _gloveCount; i++)
        {
            GloveBehaviour glove = _gloves[i];
            if (glove == null) continue;
            GloveAppearanceBehaviour skin = glove.appearance;
            if (skin == null || !skin.customLoaded) continue;
            count++;
            if (skin == loaded || skin.ownedLocally) continue;
            if (oldest == null || skin.shownStamp < oldestStamp)
            {
                oldest = skin;
                oldestStamp = skin.shownStamp;
            }
        }
        if (count > maxCustomSkins && oldest != null) oldest._EvictCustomSkin();
    }

    public int NextUseStamp()
    {
        useStamp++;
        return useStamp;
    }

    // ---- Page ----

    public void _OnPageShown()
    {
        _visible = true;
        Refresh();
    }

    public void _OnPageHidden() { _visible = false; }

#if VVBC_PROFILING
    public void _OwnToggled() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OwnToggled(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OwnToggled() { if (!_applying && ownToggle != null) SetHideOwn(!ownToggle.isOn); }
#else
    public void _OwnToggled() { if (!_applying && ownToggle != null) SetHideOwn(!ownToggle.isOn); }
#endif
#if VVBC_PROFILING
    public void _OthersToggled() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OthersToggled(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OthersToggled() { if (!_applying && othersToggle != null) SetHideOthers(!othersToggle.isOn); }
#else
    public void _OthersToggled() { if (!_applying && othersToggle != null) SetHideOthers(!othersToggle.isOn); }
#endif
#if VVBC_PROFILING
    public void _CustomSkinsToggled() { double vvbcStart = VvbcBegin(false); VvbcBodyU_CustomSkinsToggled(); VvbcEnd(vvbcStart); } private void VvbcBodyU_CustomSkinsToggled() { if (!_applying && customSkinsToggle != null) SetHideOthersCustomSkins(!customSkinsToggle.isOn); }
#else
    public void _CustomSkinsToggled() { if (!_applying && customSkinsToggle != null) SetHideOthersCustomSkins(!customSkinsToggle.isOn); }
#endif

    // Moves the switches to the settings; _applying keeps their notifications from coming back as presses.
    private void Refresh()
    {
        if (!_visible) return;
        _applying = true;
        if (ownToggle != null && ownToggle.isOn == hideOwn) ownToggle.isOn = !hideOwn;
        if (othersToggle != null && othersToggle.isOn == hideOthers) othersToggle.isOn = !hideOthers;
        if (customSkinsToggle != null && customSkinsToggle.isOn == hideOthersCustomSkins) customSkinsToggle.isOn = !hideOthersCustomSkins;
        _applying = false;
    }
}
