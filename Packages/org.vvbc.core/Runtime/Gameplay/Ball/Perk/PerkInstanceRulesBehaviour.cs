using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The instance's perk rules (docs/development/perk-build.md 4-5): the banned perks (no effect,
// not selectable, never granted) and the granted perks (in force for every player at no point and
// no slot cost, one stage per series, buffs only, a player may opt out per series).
//
// It sits on the UmpireAuthority GameObject next to the umpire authority token, so its owner is
// always the umpire: only the umpire's client can edit and send (Manual sync, one send per edit).
// While nothing has been edited (revision 0) every client uses the Inspector defaults, so nothing
// is sent until the first edit; a later umpire continues from the rules received.
//
// Readers (PlayerPerkBehaviour) read the public fields: defaultBannedPerks / defaultGrantedPerks
// while `revision` is 0, `banned` / `granted` after. Every change sends `_OnPerkRulesChanged` to
// the registered listeners; nothing runs per frame.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class PerkInstanceRulesBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    // Manual Sync Behaviours also write each send into the send history of the scene's FrameRateProfilerBehaviour
    // (its sendLog and sendObjects arrays, read once; no call crosses Behaviours per send) for the CLOG lines.
    private string[] _vvbcNames = { "PerkInstanceRulesBehaviour", "manual" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
    private VRC.Udon.UdonBehaviour _vvbcSink;
    private bool _vvbcSinkSought;
    private double[] _vvbcSendLog;
    private int _vvbcSendSource;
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
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
        if (!_vvbcSinkSought) VvbcFindSink();
        if (_vvbcSendLog == null || bytes <= 0) return;
        VvbcLogSend(Time.realtimeSinceStartupAsDouble, bytes);
        if (VRC.SDKBase.Networking.IsClogged) _vvbcSink.SendCustomEventDelayedFrames("_VvbcClogged", 0);
    }
    // Looks the profiler up once (it is absent outside development scenes) and registers this GameObject as a sender.
    private void VvbcFindSink()
    {
        _vvbcSinkSought = true;
        GameObject vvbcSink = GameObject.Find("VVBC Frame Rate Profiler");
        if (vvbcSink == null) return;
        _vvbcSink = (VRC.Udon.UdonBehaviour)vvbcSink.GetComponent(typeof(VRC.Udon.UdonBehaviour));
        if (_vvbcSink == null) return;
        double[] vvbcLog = (double[])_vvbcSink.GetProgramVariable("sendLog");
        GameObject[] vvbcSenders = (GameObject[])_vvbcSink.GetProgramVariable("sendObjects");
        if (vvbcLog == null || vvbcSenders == null) return;
        int vvbcCount = (int)vvbcLog[2];
        int vvbcSource = 0;
        while (vvbcSource < vvbcCount && vvbcSenders[vvbcSource] != gameObject) vvbcSource++;
        if (vvbcSource == vvbcCount)
        {
            if (vvbcCount < vvbcSenders.Length)
            {
                vvbcSenders[vvbcCount] = gameObject;
                vvbcLog[2] = vvbcCount + 1;
            }
            else vvbcSource = vvbcSenders.Length - 1;
        }
        _vvbcSendSource = vvbcSource;
        _vvbcSendLog = vvbcLog;
    }
    // sendLog: [0] next slot, [1] sends written, [2] senders registered, then per slot: time, bytes, sender index.
    private void VvbcLogSend(double now, int bytes)
    {
        int vvbcAt = 3 + 3 * (int)_vvbcSendLog[0];
        _vvbcSendLog[vvbcAt] = now;
        _vvbcSendLog[vvbcAt + 1] = bytes;
        _vvbcSendLog[vvbcAt + 2] = _vvbcSendSource;
        _vvbcSendLog[0] = vvbcAt + 3 < _vvbcSendLog.Length ? vvbcAt / 3 : 0;
        _vvbcSendLog[1] += 1.0;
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
    public override void OnPostSerialization(VRC.Udon.Common.SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
    }
#endif
    public const string ChangedEventName = "_OnPerkRulesChanged";

    [Tooltip("Perk ids banned while the umpire has not edited the rules (perk-build.md 4.3).")]
    public int[] defaultBannedPerks = { PerkCatalog.PitchSpeedII, PerkCatalog.PitchSpeedIII };
    [Tooltip("Perk ids granted to everyone while the umpire has not edited the rules.")]
    public int[] defaultGrantedPerks = { PerkCatalog.HomingI, PerkCatalog.CatchRadiusI };
    [Tooltip("Behaviours that receive _OnPerkRulesChanged. PlayerPerkBehaviours register at runtime.")]
    public UdonBehaviour[] changeListeners = new UdonBehaviour[0];

    // The rules after the first edit or receive (exact length); read by other Behaviours as fields.
    [HideInInspector] public int[] banned = new int[0];
    [HideInInspector] public int[] granted = new int[0];
    // 0 until the first edit or receive: the defaults are in force.
    [HideInInspector] public int revision;

    [UdonSynced] private int[] _syncedBanned = new int[0];
    [UdonSynced] private int[] _syncedGranted = new int[0];
    [UdonSynced] private int _syncedRevision;

    // ---- Reading ----

    public int[] CurrentBanned() { return revision == 0 ? defaultBannedPerks : banned; }
    public int[] CurrentGranted() { return revision == 0 ? defaultGrantedPerks : granted; }
    public bool IsBanned(int id) { return PerkRules.Contains(CurrentBanned(), id); }

    // The granted perk of a series (PerkCatalog.Series), 0 for none.
    public int GrantedOf(int series)
    {
        int[] list = CurrentGranted();
        if (list == null) return 0;
        for (int i = 0; i < list.Length; i++)
        {
            int id = list[i];
            if (PerkCatalog.IsKnown(id) && PerkCatalog.Series(id) == series && !IsBanned(id)) return id;
        }
        return 0;
    }

    // ---- Editing (the umpire, the owner of this GameObject) ----

    public bool CanEdit() { return Networking.IsOwner(gameObject); }

    // Bans or unbans one perk (any stage, buffs and debuffs). A banned perk leaves the grants.
    public int TrySetBanned(int id, bool on)
    {
        if (!CanEdit()) return PerkRules.NotEditable;
        if (!PerkCatalog.IsKnown(id)) return PerkRules.UnknownPerk;
        int[] bans = CurrentBanned();
        if (PerkRules.Contains(bans, id) == on) return PerkRules.NothingChanged;
        int[] grants = CurrentGranted();
        if (on)
        {
            bans = Append(bans, id);
            grants = Without(grants, id);
        }
        else bans = Without(bans, id);
        Commit(bans, grants);
        return PerkRules.Ok;
    }

    // Grants `id` for its series (replacing the series' grant), or with id 0 grants nothing there.
    public int TrySetGrant(int series, int id)
    {
        if (!CanEdit()) return PerkRules.NotEditable;
        if (!PerkCatalog.IsSeries(series)) return PerkRules.UnknownSeries;
        if (id != 0)
        {
            if (!PerkCatalog.IsKnown(id) || PerkCatalog.Series(id) != series || PerkCatalog.IsDebuff(id)) return PerkRules.UnknownPerk;
            if (IsBanned(id)) return PerkRules.Banned;
        }
        if (GrantedOf(series) == id) return PerkRules.NothingChanged;
        int[] grants = CurrentGranted();
        int[] kept = new int[(grants == null ? 0 : grants.Length) + 1];
        int count = 0;
        if (grants != null)
        {
            for (int i = 0; i < grants.Length; i++)
            {
                int held = grants[i];
                if (PerkCatalog.IsKnown(held) && PerkCatalog.Series(held) == series) continue;
                kept[count] = held;
                count++;
            }
        }
        if (id != 0)
        {
            kept[count] = id;
            count++;
        }
        Commit(CurrentBanned(), Copy(kept, count));
        return PerkRules.Ok;
    }

    // Back to the Inspector defaults (sent, so every client takes them).
    public int _ResetToDefaults()
    {
        if (!CanEdit()) return PerkRules.NotEditable;
        Commit(defaultBannedPerks, defaultGrantedPerks);
        return PerkRules.Ok;
    }

    private void Commit(int[] bans, int[] grants)
    {
        Take(bans, grants);
        revision++;
        _syncedBanned = Copy(banned, banned.Length);
        _syncedGranted = Copy(granted, granted.Length);
        _syncedRevision = revision;
        RequestSerialization();
        Notify();
    }

    // ---- Receiving ----

#if VVBC_PROFILING
    public override void OnDeserialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnDeserialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        if (Networking.IsOwner(gameObject)) return;
        ReceiveRules(_syncedBanned, _syncedGranted, _syncedRevision);
    }

    // A new umpire took the GameObject: the pages that show who may edit draw again.
#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnOwnershipTransferred(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player)
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player)
#endif
    {
        Notify();
    }

    // Takes rules newer than the held ones; returns whether they were taken.
    public bool ReceiveRules(int[] bans, int[] grants, int newRevision)
    {
        if (newRevision <= revision) return false;
        Take(bans, grants);
        revision = newRevision;
        Notify();
        return true;
    }

    // Sanitized copies: known unique bans; known buff grants, one per series, never banned.
    private void Take(int[] bans, int[] grants)
    {
        int length = bans == null ? 0 : bans.Length;
        int[] cleanBans = new int[length];
        int banCount = 0;
        for (int i = 0; i < length; i++)
        {
            int id = bans[i];
            if (!PerkCatalog.IsKnown(id) || PerkRules.IndexOf(cleanBans, banCount, id) >= 0) continue;
            cleanBans[banCount] = id;
            banCount++;
        }
        banned = Copy(cleanBans, banCount);
        length = grants == null ? 0 : grants.Length;
        int[] cleanGrants = new int[length];
        int grantCount = 0;
        for (int i = 0; i < length; i++)
        {
            int id = grants[i];
            if (!PerkCatalog.IsKnown(id) || PerkCatalog.IsDebuff(id) || PerkRules.Contains(banned, id)) continue;
            bool taken = false;
            for (int j = 0; j < grantCount; j++)
                if (PerkCatalog.Series(cleanGrants[j]) == PerkCatalog.Series(id)) taken = true;
            if (taken) continue;
            cleanGrants[grantCount] = id;
            grantCount++;
        }
        granted = Copy(cleanGrants, grantCount);
    }

    private static int[] Copy(int[] source, int count)
    {
        int[] copy = new int[count];
        for (int i = 0; i < count; i++) copy[i] = source[i];
        return copy;
    }

    private static int[] Append(int[] source, int id)
    {
        int length = source == null ? 0 : source.Length;
        int[] grown = new int[length + 1];
        for (int i = 0; i < length; i++) grown[i] = source[i];
        grown[length] = id;
        return grown;
    }

    private static int[] Without(int[] source, int id)
    {
        int length = source == null ? 0 : source.Length;
        int[] kept = new int[length];
        int count = 0;
        for (int i = 0; i < length; i++)
        {
            if (source[i] == id) continue;
            kept[count] = source[i];
            count++;
        }
        return Copy(kept, count);
    }

    // ---- Listeners ----

    public void AddChangeListener(UdonBehaviour listener)
    {
        if (listener == null) return;
        for (int i = 0; i < changeListeners.Length; i++)
            if (changeListeners[i] == listener) return;
        for (int i = 0; i < changeListeners.Length; i++)
        {
            if (Utilities.IsValid(changeListeners[i])) continue;
            changeListeners[i] = listener;
            return;
        }
        UdonBehaviour[] grown = new UdonBehaviour[changeListeners.Length + 1];
        for (int i = 0; i < changeListeners.Length; i++) grown[i] = changeListeners[i];
        grown[changeListeners.Length] = listener;
        changeListeners = grown;
    }

    private void Notify()
    {
        for (int i = 0; i < changeListeners.Length; i++)
            if (Utilities.IsValid(changeListeners[i])) changeListeners[i].SendCustomEvent(ChangedEventName);
    }
}
