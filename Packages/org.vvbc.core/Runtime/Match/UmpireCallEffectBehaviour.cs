using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The OUT / SAFE effect over the player a call was about (docs/development/automatic-umpire.md#call-effects).
// UmpireCallBehaviour hands over each OUT or SAFE as soon as it reads the applied ruling, with the
// player logged with that ruling (PlayEvents.LogPlayer); nothing here is synced. Every client shows
// it over the same player: popping text at a fixed height and a barrier around them (SAFE: a green
// icosphere that swells and pulses; OUT: a red one that appears and shatters into falling shards).
//
// Up to MaxSlots players at once. A slot follows its player's feet while it is shown (one delayed
// frame loop, only while a slot is in use) and ends early when the player leaves. A second call
// about a player still shown replaces theirs; with every slot in use the oldest is replaced.
// Everything that moves is done by the Particle Systems the prefab holds (built by
// Tools > VVBC > Umpire > Build Call Effect Prefab).
//
// Colours, heights, sizes and timing come from the scene's VVBCConfigRoot (umpireEffect*), read
// at the first effect (docs/development/config-system.md).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class UmpireCallEffectBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "UmpireCallEffectBehaviour", "none" };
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
    public const int KindNone = 0;
    public const int KindOut = 1;
    public const int KindSafe = 2;

    public const int MaxSlots = 4;
    // The Particle Systems of a slot, at slot * SystemsPerSlot + System*.
    public const int SystemsPerSlot = 7;
    public const int SystemOutText = 0;
    public const int SystemOutBarrier = 1;
    public const int SystemOutShards = 2;
    public const int SystemOutSparks = 3;
    public const int SystemSafeText = 4;
    public const int SystemSafeBarrier = 5;
    public const int SystemSafeMotes = 6;
    // How long the shards and sparks of a broken barrier live (their Particle Systems' lifetime, set
    // by the prefab builder): an OUT slot lasts until they are gone.
    public const float ShardSeconds = 1.6f;

    [Header("References (set by the prefab builder)")]
    [Tooltip("One root per slot, moved to the player's feet while it is shown.")]
    public Transform[] slots;
    [Tooltip("Per slot: the text's parent (raised to the text height, scaled to the text size).")]
    public Transform[] textAnchors;
    [Tooltip("Per slot: the barrier's parent (raised to the barrier centre, scaled to the barrier radius).")]
    public Transform[] barrierAnchors;
    [Tooltip("Per slot, SystemsPerSlot each: OUT text, OUT barrier, OUT shards, OUT sparks, SAFE text, SAFE barrier, SAFE motes.")]
    public ParticleSystem[] systems;

    // From VVBCConfigRoot (umpireEffect*); these defaults apply without a root.
    private bool _configLoaded;
    private Color outColor = new Color(1f, 0.16f, 0.12f, 1f);
    private Color safeColor = new Color(0.16f, 1f, 0.36f, 1f);
    private float emission = 1.5f;
    private float textHeight = 2.3f;
    private float textSize = 1.2f;
    private float textSeconds = 2f;
    private float barrierHeight = 1f;
    private float barrierRadius = 1.5f;
    private float barrierSeconds = 1.4f;
    private float shatterDelay = 0.2f;

    private readonly int[] _slotPlayer = new int[MaxSlots];
    private readonly int[] _slotKind = new int[MaxSlots];
    private readonly float[] _slotStart = new float[MaxSlots];
    private readonly float[] _slotEnd = new float[MaxSlots];
    private bool _following;

    // The local player's OUT / SAFE barrier switch (FieldingPlayerSettingsBehaviour.barrierShown),
    // read by name at each Show: Match/ cannot see the settings' folder. None found = shown.
    public const string FieldingSettingsName = "VVBCFieldingSettings";
    private UdonBehaviour _fieldingSettings;
    private bool _fieldingSettingsSearched;

    // Diagnostics.
    private int _shown;
    private int _skippedNoPlayer;

    public int GetShownCount() { return _shown; }
    public int GetSkippedNoPlayerCount() { return _skippedNoPlayer; }
    public int GetSlotPlayer(int slot) { return slot >= 0 && slot < MaxSlots ? _slotPlayer[slot] : 0; }
    public int GetSlotKind(int slot) { return slot >= 0 && slot < MaxSlots ? _slotKind[slot] : KindNone; }

    // Shows OUT or SAFE over the player at once. Nothing for an id that is no player in the
    // instance (none logged, a virtual runner, someone who has left).
    public void Show(int kind, int playerId)
    {
        if (playerId <= 0 || (kind != KindOut && kind != KindSafe)) return;
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(playerId);
        if (!Utilities.IsValid(player))
        {
            _skippedNoPlayer++;
            return;
        }
        LoadConfig();
        int slot = ShowAt(kind, playerId, Time.time);
        PlaySlot(slot, kind, player.GetPosition(), BarrierShown());
        if (!_following)
        {
            _following = true;
            SendCustomEventDelayedFrames(nameof(_Follow), 1);
        }
    }

    // Takes a slot for the player at local time now and returns it.
    public int ShowAt(int kind, int playerId, float now)
    {
        int slot = ChooseSlot(playerId, now);
        _slotPlayer[slot] = playerId;
        _slotKind[slot] = kind;
        _slotStart[slot] = now;
        _slotEnd[slot] = now + SlotSeconds(kind);
        _shown++;
        return slot;
    }

    // The player's own slot while it is shown, else a free one, else the oldest.
    public int ChooseSlot(int playerId, float now)
    {
        for (int i = 0; i < MaxSlots; i++)
            if (_slotPlayer[i] == playerId && now < _slotEnd[i]) return i;
        for (int i = 0; i < MaxSlots; i++)
            if (_slotPlayer[i] == 0 || now >= _slotEnd[i]) return i;
        int oldest = 0;
        for (int i = 1; i < MaxSlots; i++)
            if (_slotStart[i] < _slotStart[oldest]) oldest = i;
        return oldest;
    }

    // How long a slot is in use: until its text and its barrier (or the shards) are gone.
    public float SlotSeconds(int kind)
    {
        float barrier = kind == KindOut ? shatterDelay + ShardSeconds : barrierSeconds;
        return Mathf.Max(textSeconds, barrier);
    }

#if VVBC_PROFILING
    public void _Follow()
    {
        double vvbcStart = VvbcBegin(true);
        VvbcBodyU_Follow();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Follow()
#else
    public void _Follow()
#endif
    {
        if (FollowAt(Time.time)) SendCustomEventDelayedFrames(nameof(_Follow), 1);
        else _following = false;
    }

    // Moves every slot in use to its player; frees the slots that are over or whose player has
    // left. True while a slot is still in use.
    public bool FollowAt(float now)
    {
        bool any = false;
        for (int i = 0; i < MaxSlots; i++)
        {
            if (_slotPlayer[i] == 0) continue;
            if (now >= _slotEnd[i])
            {
                _slotPlayer[i] = 0;
                _slotKind[i] = KindNone;
                continue;
            }
            VRCPlayerApi player = VRCPlayerApi.GetPlayerById(_slotPlayer[i]);
            if (!Utilities.IsValid(player))
            {
                StopSlot(i);
                _slotPlayer[i] = 0;
                _slotKind[i] = KindNone;
                continue;
            }
            Transform root = SlotRoot(i);
            if (root != null) root.position = player.GetPosition();
            any = true;
        }
        return any;
    }

    private Transform SlotRoot(int slot)
    {
        return slots != null && slot < slots.Length ? slots[slot] : null;
    }

    private ParticleSystem SystemAt(int slot, int system)
    {
        int index = slot * SystemsPerSlot + system;
        return systems != null && index < systems.Length ? systems[index] : null;
    }

    // Without the barrier only the text plays (the barrier, shards, sparks and motes do not).
    private void PlaySlot(int slot, int kind, Vector3 position, bool barrier)
    {
        Transform root = SlotRoot(slot);
        if (root != null) root.position = position;
        StopSlot(slot);
        int first = kind == KindOut ? SystemOutText : SystemSafeText;
        int last = !barrier ? first : kind == KindOut ? SystemOutSparks : SystemSafeMotes;
        for (int s = first; s <= last; s++)
        {
            ParticleSystem system = SystemAt(slot, s);
            if (system != null) system.Play(true);
        }
    }

    private void StopSlot(int slot)
    {
        for (int s = 0; s < SystemsPerSlot; s++)
        {
            ParticleSystem system = SystemAt(slot, s);
            if (system != null) system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }

    public bool BarrierShown()
    {
        if (!_fieldingSettingsSearched)
        {
            _fieldingSettingsSearched = true;
            GameObject settings = GameObject.Find(FieldingSettingsName);
            if (settings != null) _fieldingSettings = (UdonBehaviour)settings.GetComponent(typeof(UdonBehaviour));
        }
        if (_fieldingSettings == null) return true;
        object shown = _fieldingSettings.GetProgramVariable("barrierShown");
        return shown == null || (bool)shown;
    }

    // ---- Configuration ----

    // Once, before the first effect: reads the root (outside this folder, so by name; a value it
    // does not hold keeps the default) and sets the slots up with the values.
    private void LoadConfig()
    {
        if (_configLoaded) return;
        _configLoaded = true;
        GameObject rootObject = GameObject.Find(ConfigRootName);
        UdonBehaviour config = rootObject != null ? (UdonBehaviour)rootObject.GetComponent(typeof(UdonBehaviour)) : null;
        if (config != null)
        {
            outColor = ConfigColor(config, "umpireEffectOutColor", outColor);
            safeColor = ConfigColor(config, "umpireEffectSafeColor", safeColor);
            emission = ConfigFloat(config, "umpireEffectEmission", emission);
            textHeight = ConfigFloat(config, "umpireEffectTextHeight", textHeight);
            textSize = ConfigFloat(config, "umpireEffectTextSize", textSize);
            textSeconds = ConfigFloat(config, "umpireEffectTextSeconds", textSeconds);
            barrierHeight = ConfigFloat(config, "umpireEffectBarrierHeight", barrierHeight);
            barrierRadius = ConfigFloat(config, "umpireEffectBarrierRadius", barrierRadius);
            barrierSeconds = ConfigFloat(config, "umpireEffectBarrierSeconds", barrierSeconds);
            shatterDelay = ConfigFloat(config, "umpireEffectShatterDelay", shatterDelay);
        }
        ApplyConfig();
    }

    private void ApplyConfig()
    {
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        for (int slot = 0; slot < MaxSlots; slot++)
        {
            if (textAnchors != null && slot < textAnchors.Length && textAnchors[slot] != null)
            {
                textAnchors[slot].localPosition = new Vector3(0f, textHeight, 0f);
                textAnchors[slot].localScale = new Vector3(textSize, textSize, textSize);
            }
            if (barrierAnchors != null && slot < barrierAnchors.Length && barrierAnchors[slot] != null)
            {
                barrierAnchors[slot].localPosition = new Vector3(0f, barrierHeight, 0f);
                barrierAnchors[slot].localScale = new Vector3(barrierRadius, barrierRadius, barrierRadius);
            }
            for (int s = 0; s < SystemsPerSlot; s++)
            {
                ParticleSystem system = SystemAt(slot, s);
                if (system == null) continue;
                ParticleSystem.MainModule main = system.main;
                if (s == SystemOutText || s == SystemSafeText) main.startLifetimeMultiplier = textSeconds;
                else if (s == SystemSafeBarrier) main.startLifetimeMultiplier = barrierSeconds;
                else if (s == SystemOutBarrier) main.startLifetimeMultiplier = shatterDelay;
                else if (s == SystemOutShards || s == SystemOutSparks) main.startDelayMultiplier = shatterDelay;
                ParticleSystemRenderer renderer = (ParticleSystemRenderer)system.GetComponent(typeof(ParticleSystemRenderer));
                if (renderer == null) continue;
                block.Clear();
                block.SetColor("_Color", s < SystemSafeText ? outColor : safeColor);
                block.SetFloat("_Emission", emission);
                renderer.SetPropertyBlock(block);
            }
        }
    }

    private const string ConfigRootName = "VVBCConfigRoot";

    private static float ConfigFloat(UdonBehaviour config, string name, float fallback)
    {
        object value = config.GetProgramVariable(name);
        return value != null ? (float)value : fallback;
    }

    private static Color ConfigColor(UdonBehaviour config, string name, Color fallback)
    {
        object value = config.GetProgramVariable(name);
        return value != null ? (Color)value : fallback;
    }
}
