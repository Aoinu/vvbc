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

    private void Start()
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

    public override void OnDeserialization()
    {
        ApplyMode();
        // Two players switching at once: the Owner re-sends what it holds, so everyone converges.
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player != null && Networking.IsOwner(player, gameObject)) RequestSerialization();
    }

    public override void OnPostSerialization(SerializationResult result)
    {
        if (!result.success) SendCustomEventDelayedSeconds(nameof(_RetrySerialization), Mathf.Max(0.1f, serializationRetrySeconds));
    }

    public void _RetrySerialization()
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
