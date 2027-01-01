using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// The local player's volumes (docs/development/crowd-audio.md#personal-volume-d6): AMBIENT, REACTIONS,
// ORGAN, UMPIRE and PLAY, each 0-100 % in steps of 5. One per scene, on the menu's Logic object named
// CrowdBehaviour.SettingsName; local only, nothing synced. It is also the view of the menu's
// Settings / Sound page. The values are kept in PlayerData; the crowd registers at its Start and is
// pushed the values whenever one changes, the umpire calls' AudioSource registers and is scaled here,
// and the play sounds read playVolume when they sound.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class CrowdSoundSettingsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "CrowdSoundSettingsBehaviour", "none" };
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

    public const float DefaultPercent = 100f;
    public const float StepPercent = 5f;

    private const string KeyAmbient = "vvbc.volume.ambient";
    private const string KeyReactions = "vvbc.volume.reactions";
    private const string KeyOrgan = "vvbc.volume.organ";
    private const string KeyUmpire = "vvbc.volume.umpire";
    private const string KeyPlay = "vvbc.volume.play";

    [Header("Page (Settings / Sound)")]
    [Tooltip("AMBIENT slider, 0-100 (sends _AmbientChanged).")]
    public Slider ambientSlider;
    [Tooltip("REACTIONS slider, 0-100 (sends _ReactionsChanged).")]
    public Slider reactionsSlider;
    [Tooltip("ORGAN slider, 0-100 (sends _OrganChanged).")]
    public Slider organSlider;
    [Tooltip("UMPIRE slider, 0-100 (sends _UmpireChanged).")]
    public Slider umpireSlider;
    [Tooltip("PLAY slider, 0-100 (sends _PlayChanged).")]
    public Slider playSlider;
    public TextMeshProUGUI ambientText;
    public TextMeshProUGUI reactionsText;
    public TextMeshProUGUI organText;
    public TextMeshProUGUI umpireText;
    public TextMeshProUGUI playText;

    // The play sounds (bat, ball, glove, tag, base) read this 0-1 factor each time they sound, by name
    // where the program is in another folder.
    [System.NonSerialized] public float playVolume = 1f;

    private float _ambient = DefaultPercent;
    private float _reactions = DefaultPercent;
    private float _organ = DefaultPercent;
    private float _umpire = DefaultPercent;
    private float _play = DefaultPercent;
    private bool _restored;
    private bool _applying;
    private CrowdBehaviour _crowd;
    private AudioSource _umpireSource;
    private float _umpireSourceVolume;

    public float AmbientPercent() { return _ambient; }
    public float ReactionsPercent() { return _reactions; }
    public float OrganPercent() { return _organ; }
    public float UmpirePercent() { return _umpire; }
    public float PlayPercent() { return _play; }

    // ---- Settings ----

    // Before the stored values are read a change applies here only: the stored values replace it.
    public void SetAmbient(float percent)
    {
        percent = ClampPercent(percent);
        if (percent == _ambient) return;
        _ambient = percent;
        if (_restored) PlayerData.SetFloat(KeyAmbient, percent);
        Changed();
    }

    public void SetReactions(float percent)
    {
        percent = ClampPercent(percent);
        if (percent == _reactions) return;
        _reactions = percent;
        if (_restored) PlayerData.SetFloat(KeyReactions, percent);
        Changed();
    }

    public void SetOrgan(float percent)
    {
        percent = ClampPercent(percent);
        if (percent == _organ) return;
        _organ = percent;
        if (_restored) PlayerData.SetFloat(KeyOrgan, percent);
        Changed();
    }

    public void SetUmpire(float percent)
    {
        percent = ClampPercent(percent);
        if (percent == _umpire) return;
        _umpire = percent;
        if (_restored) PlayerData.SetFloat(KeyUmpire, percent);
        Changed();
    }

    public void SetPlay(float percent)
    {
        percent = ClampPercent(percent);
        if (percent == _play) return;
        _play = percent;
        if (_restored) PlayerData.SetFloat(KeyPlay, percent);
        Changed();
    }

    // Steps of 5 % within 0-100 (a stored value from another build is clamped too).
    public static float ClampPercent(float percent)
    {
        return Mathf.Clamp(Mathf.Round(percent / StepPercent) * StepPercent, 0f, 100f);
    }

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
        if (PlayerData.TryGetFloat(player, KeyAmbient, out float ambient)) _ambient = ClampPercent(ambient);
        if (PlayerData.TryGetFloat(player, KeyReactions, out float reactions)) _reactions = ClampPercent(reactions);
        if (PlayerData.TryGetFloat(player, KeyOrgan, out float organ)) _organ = ClampPercent(organ);
        if (PlayerData.TryGetFloat(player, KeyUmpire, out float umpire)) _umpire = ClampPercent(umpire);
        if (PlayerData.TryGetFloat(player, KeyPlay, out float play)) _play = ClampPercent(play);
        Changed();
    }

    // ---- Crowd ----

    // The crowd registers once, at its Start, and gets the current values at once.
    public void RegisterCrowd(CrowdBehaviour crowd)
    {
        _crowd = crowd;
        Push();
    }

    public bool HasCrowd() { return _crowd != null; }

    // ---- Umpire calls ----

    // UmpireCallBehaviour registers its source once, at its Start. The source's own volume scales every
    // one-shot, a call already playing included.
    public void RegisterUmpireSource(AudioSource source)
    {
        if (source == null || _umpireSource != null) return;
        _umpireSource = source;
        _umpireSourceVolume = source.volume;
        ApplyUmpire();
    }

    private void ApplyUmpire()
    {
        if (_umpireSource != null) _umpireSource.volume = _umpireSourceVolume * _umpire / 100f;
    }

    private void Changed()
    {
        playVolume = _play / 100f;
        ApplyUmpire();
        Push();
        Refresh();
    }

    // Kept small: the call into the crowd saves only this method's locals.
    public void Push()
    {
        if (_crowd != null) _crowd.ApplyVolumes(_ambient / 100f, _reactions / 100f, _organ / 100f);
    }

    // ---- Page ----

    public void _OnPageShown() { Refresh(); }
    public void _OnPageHidden() { }

#if VVBC_PROFILING
    public void _AmbientChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_AmbientChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_AmbientChanged()
#else
    public void _AmbientChanged()
#endif
    {
        if (!_applying && ambientSlider != null) SetAmbient(ambientSlider.value);
    }

#if VVBC_PROFILING
    public void _ReactionsChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ReactionsChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ReactionsChanged()
#else
    public void _ReactionsChanged()
#endif
    {
        if (!_applying && reactionsSlider != null) SetReactions(reactionsSlider.value);
    }

#if VVBC_PROFILING
    public void _OrganChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OrganChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OrganChanged()
#else
    public void _OrganChanged()
#endif
    {
        if (!_applying && organSlider != null) SetOrgan(organSlider.value);
    }

#if VVBC_PROFILING
    public void _UmpireChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_UmpireChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_UmpireChanged()
#else
    public void _UmpireChanged()
#endif
    {
        if (!_applying && umpireSlider != null) SetUmpire(umpireSlider.value);
    }

#if VVBC_PROFILING
    public void _PlayChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_PlayChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_PlayChanged()
#else
    public void _PlayChanged()
#endif
    {
        if (!_applying && playSlider != null) SetPlay(playSlider.value);
    }

    // The controls show the saved settings; _applying keeps a slider's notification from coming
    // back here as a change.
    private void Refresh()
    {
        _applying = true;
        SetValue(ambientSlider, ambientText, _ambient);
        SetValue(reactionsSlider, reactionsText, _reactions);
        SetValue(organSlider, organText, _organ);
        SetValue(umpireSlider, umpireText, _umpire);
        SetValue(playSlider, playText, _play);
        _applying = false;
    }

    private static void SetValue(Slider slider, TextMeshProUGUI text, float percent)
    {
        if (slider != null && slider.value != percent) slider.value = percent;
        if (text != null) text.text = PercentText(percent);
    }

    public static string PercentText(float percent)
    {
        return ((int)percent).ToString() + " %";
    }
}
