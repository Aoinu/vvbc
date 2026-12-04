using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;

// One automatic knock with its Shared / Local mode (docs/development/automatic-knock.md), the
// same model as HomePlateSet: only the mode is synced. In Local Mode every client suspends the
// shared knock, and each player may practise on a LocalRig (its own knock and Ball, localOnly)
// instantiated on their own client only, at the shared origin.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class AutomaticKnockSetBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "AutomaticKnockSetBehaviour", "manual", "Start", "OnDeserialization", "OnPostSerialization", "_RetrySerialization" };
    private double[] _vvbcStats = new double[8 + 4 * 4];
    // Counts the call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(int index, bool sampled)
    {
        int k = 8 + 4 * index;
        double calls = _vvbcStats[k] + 1.0;
        _vvbcStats[k] = calls;
        if (sampled && ((int)calls & 15) != 1) return -1.0;
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(int index, double start)
    {
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        int k = 8 + 4 * index;
        _vvbcStats[k + 1] += 1.0;
        _vvbcStats[k + 2] += elapsed;
        if (elapsed > _vvbcStats[k + 3]) _vvbcStats[k + 3] = elapsed;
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
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
    }
    // Writes one CPU line per event called in the period (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        for (int k = 8, i = 2; k < _vvbcStats.Length; k += 4, i++)
        {
            double calls = _vvbcStats[k];
            if (calls <= 0.0) continue;
            double samples = _vvbcStats[k + 1];
            Debug.Log("[VVBC-PROF] type=CPU" + head + " event=" + _vvbcNames[i] + " calls=" + (int)calls
                + " samples=" + (int)samples
                + " avg_us=" + (samples > 0.0 ? VvbcFixed(_vvbcStats[k + 2] / samples * 1000000.0, 1) : "0.0")
                + " max_us=" + VvbcFixed(_vvbcStats[k + 3] * 1000000.0, 1));
            _vvbcStats[k] = 0.0; _vvbcStats[k + 1] = 0.0; _vvbcStats[k + 2] = 0.0; _vvbcStats[k + 3] = 0.0;
        }
        if (_vvbcStats[2] > 0.0 || _vvbcStats[3] > 0.0)
        {
            Debug.Log("[VVBC-PROF] type=NET" + head + " sync=" + _vvbcNames[1] + " requests=" + (int)_vvbcStats[2]
                + " serializations=" + (int)_vvbcStats[3] + " successes=" + (int)_vvbcStats[4]
                + " failures=" + (int)_vvbcStats[5] + " bytes=" + (int)_vvbcStats[6]
                + " avg_bytes=" + (_vvbcStats[3] > 0.0 ? VvbcFixed(_vvbcStats[6] / _vvbcStats[3], 1) : "0.0")
                + " max_bytes=" + (int)_vvbcStats[7]);
            for (int k = 2; k < 8; k++) _vvbcStats[k] = 0.0;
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
    private new void RequestSerialization()
    {
        _vvbcStats[2] += 1.0;
        base.RequestSerialization();
    }
#endif
    [Tooltip("Allow players to switch between Shared and Local Mode. Off: Shared Mode only.")]
    public bool allowModeSwitching = true;
    [Header("Knock (wired inside the prefab)")]
    public AutomaticKnockBehaviour sharedKnock;
    [Tooltip("The knock panel(s) told about mode changes.")]
    public AutomaticKnockPanelBehaviour panel;
    [Tooltip("Prefab asset instantiated on this client for Local practice.")]
    public GameObject localRigPrefab;
    public float serializationRetrySeconds = 1f;

    [UdonSynced] private bool _localMode;

    private bool _started;
    private bool _appliedLocal;
    private bool _changing;
    private GameObject _localRig;
    private AutomaticKnockBehaviour _localKnock;
    // Diagnostics: LocalRigs created and destroyed on this client.
    [HideInInspector] public int localRigsCreated;
    [HideInInspector] public int localRigsDestroyed;

#if VVBC_PROFILING
    private void Start()
    {
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_Start();
        VvbcEnd(0, vvbcStart);
    }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        _started = true;
        ApplyMode();
    }

    // ---- Queries ----

    public bool IsLocalMode() { return allowModeSwitching && _localMode; }
    public bool HasLocalRig() { return _localRig != null; }
    public AutomaticKnockBehaviour LocalKnock() { return _localKnock; }

    // The knock the panel edits now: the LocalRig's in Local Mode (none before JOIN).
    public AutomaticKnockBehaviour ActiveKnock()
    {
        return IsLocalMode() ? _localKnock : sharedKnock;
    }

    // ---- Requests (any player) ----

    // Shared -> Local without confirmation; the requester joins at once. The shared knock stops.
    public void RequestLocalMode()
    {
        if (!allowModeSwitching) return;
        if (!_localMode)
        {
            if (!SetLocal(true)) return;
            if (sharedKnock != null) sharedKnock.RequestRunning(false);
        }
        JoinPractice();
    }

    // Local -> Shared. The UI asks for confirmation first; every LocalRig ends on its own client.
    public void RequestSharedMode()
    {
        if (!IsLocalMode()) return;
        SetLocal(false);
    }

    private bool SetLocal(bool local)
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player == null) return false;
        if (!Networking.IsOwner(player, gameObject)) Networking.SetOwner(player, gameObject);
        _localMode = local;
        RequestSerialization();
        ApplyMode();
        return true;
    }

#if VVBC_PROFILING
    public override void OnDeserialization()
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBody_OnDeserialization();
        VvbcEnd(1, vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        ApplyMode();
        // Two players switching at once: the Owner re-sends what it holds, so everyone converges.
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player != null && Networking.IsOwner(player, gameObject)) RequestSerialization();
    }

#if VVBC_PROFILING
    public override void OnPostSerialization(SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
        double vvbcStart = VvbcBegin(2, false);
        VvbcBody_OnPostSerialization(result);
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBody_OnPostSerialization(SerializationResult result)
#else
    public override void OnPostSerialization(SerializationResult result)
#endif
    {
        if (!result.success) SendCustomEventDelayedSeconds(nameof(_RetrySerialization), Mathf.Max(0.1f, serializationRetrySeconds));
    }

#if VVBC_PROFILING
    public void _RetrySerialization()
    {
        double vvbcStart = VvbcBegin(3, false);
        VvbcBodyU_RetrySerialization();
        VvbcEnd(3, vvbcStart);
    }
    private void VvbcBodyU_RetrySerialization()
#else
    public void _RetrySerialization()
#endif
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player != null && Networking.IsOwner(player, gameObject)) RequestSerialization();
    }

    // Brings this client to the synced mode; harmless to run again for the same mode.
    private void ApplyMode()
    {
        if (!_started) return;
        bool local = IsLocalMode();
        if (local != _appliedLocal)
        {
            _appliedLocal = local;
            if (local)
            {
                if (sharedKnock != null) sharedKnock.Suspend();
            }
            else
            {
                EndPractice();
                if (sharedKnock != null) sharedKnock.Resume();
            }
        }
        RefreshPanel();
    }

    // ---- LocalRig lifecycle (this client only) ----

    public void JoinPractice()
    {
        if (!IsLocalMode() || _localRig != null || _changing || localRigPrefab == null || sharedKnock == null) return;
        _changing = true;
        GameObject rig = Instantiate(localRigPrefab);
        Transform anchor = sharedKnock.origin != null ? sharedKnock.origin : transform;
        rig.transform.SetParent(anchor, false);
        rig.transform.localPosition = Vector3.zero;
        rig.transform.localRotation = Quaternion.identity;
        rig.transform.localScale = Vector3.one;
        AutomaticKnockBehaviour knock = rig.GetComponentInChildren<AutomaticKnockBehaviour>(true);
        if (knock == null)
        {
            Debug.LogError("AutomaticKnockSet: LocalRig has no AutomaticKnockBehaviour");
            Destroy(rig);
            _changing = false;
            return;
        }
        // Set again before their Start runs: the flags are baked in the prefab too.
        knock.localOnly = true;
        BallBehaviour[] balls = rig.GetComponentsInChildren<BallBehaviour>(true);
        for (int i = 0; i < balls.Length; i++) balls[i].localOnly = true;
        knock.CopyConfigurationFrom(sharedKnock);
        _localRig = rig;
        _localKnock = knock;
        localRigsCreated++;
        _changing = false;
        RefreshPanel();
    }

    // Ends only this client's LocalRig; the mode is unchanged.
    public void EndPractice()
    {
        if (_localRig == null || _changing) return;
        _changing = true;
        GameObject rig = _localRig;
        if (_localKnock != null) _localKnock.Suspend();
        _localRig = null;
        _localKnock = null;
        RefreshPanel();
        Destroy(rig);
        localRigsDestroyed++;
        _changing = false;
    }

    private void RefreshPanel()
    {
        if (panel != null) panel._OnLaneChanged();
    }
}
