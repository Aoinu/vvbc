using Tsukimi;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

// One player's perk selection (docs/development/player-perks.md, docs/development/perk-build.md),
// on the `Perks` child of VVBCPlayerObjectTemplate. The PlayerObject's owner is the only writer:
// they add, remove and clear perks here, and every other client only reads what arrives.
//
// Synced (Manual): the paid selection (ids in selection order), the opted-out granted series, the
// pitch type repertoire and a revision that grows with every committed change. Abilities are not
// synced: every client derives them from the effective selection (perk-build.md 3: the paid perks
// minus the instance's banned ones, plus the instance's grants) with the shared catalog, and only
// the owner's client applies them to the game (PerkEffectsBehaviour). Received states older than
// or equal to the held revision are ignored; a received selection is rebuilt with the same rules.
//
// The instance rules (PerkInstanceRulesBehaviour, `instanceRules`) are synced by the umpire. On
// their change every client recomputes the effective selection; the owner also removes the newly
// banned perks from the paid selection in one commit (perk-build.md 4.1).
//
// Builds (perk-build.md 11): three saved paid selections with their opt-outs, in PlayerData, read
// once at OnPlayerRestored. Every committed edit is saved to the active build; switching loads a
// build as one commit. Other clients only see the synced current selection.
//
// The pitch type repertoire (Pitch Repertoire perk, PitchRepertoire): the 4-Seam first, at most
// the slot count of the effective stage, the initial one 4-Seam and Slider. A change that lowers
// the slot count trims it from the end in the same commit. It is synced because the catcher's
// client reads the pitcher's repertoire. It is not part of a build.
//
// Listeners: the custom event `_OnPerksChanged` goes to every Behaviour in changeListeners and to
// those registered with AddChangeListener, after each local commit, each accepted state and each
// rules change.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class PlayerPerkBehaviour : TsukimiBehaviour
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
    private string[] _vvbcNames = { "PlayerPerkBehaviour", "manual" };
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
    public const string ChangedEventName = "_OnPerksChanged";
    // Sent after the applied values (ReportStat) changed, e.g. once a system became ready.
    public const string StatsChangedEventName = "_OnPerkStatsChanged";
    // Display state of a reported ability (ReportStat).
    public const int StatNotReported = 0;
    public const int StatApplied = 1;
    public const int StatUnavailable = 2;

    // Builds (perk-build.md 11.4).
    public const int BuildCount = 3;
    public const string ActiveBuildKey = "vvbc.perks.active";
    public const string BuildKeyPrefix = "vvbc.perks.build";

    [Tooltip("Behaviours that receive _OnPerksChanged (the PlayerObject's PerkEffects). Others register at runtime.")]
    public UdonBehaviour[] changeListeners = new UdonBehaviour[0];

    [Tooltip("The instance's BAN and grant rules (PerkInstanceRules on MatchManager/UmpireAuthority). Empty: no bans, no grants.")]
    public PerkInstanceRulesBehaviour instanceRules;

    [Header("Control perk: error 1 sigma at control score 0 (m; sigma at 85 = 0.15 x), provisional")]
    public float controlSigmaAtZeroDebuff = 1.30f;
    public float controlSigmaAtZeroStandard = 0.90f;
    public float controlSigmaAtZeroI = 0.60f;
    public float controlSigmaAtZeroII = 0.40f;
    public float controlSigmaAtZeroIII = 0.18f;

    [UdonSynced] private int[] _syncedPerks = new int[0];
    [UdonSynced] private int _syncedRevision;
    [UdonSynced] private int[] _syncedRepertoire = new int[0];
    [UdonSynced] private int[] _syncedOptOut = new int[0];

    // The paid selection (points and slots apply to it).
    private int[] _selected = new int[PerkRules.MaxSelected];
    private int _count;
    private int _revision;
    // Opted-out granted series (PerkCatalog.Series).
    private int[] _optOut = new int[PerkRules.MaxOptOut];
    private int _optOutCount;

    // The effective selection: the paid perks in force, then the grants (from _effectivePaidCount).
    private int[] _effective = new int[PerkRules.MaxSelected];
    private int _effectiveCount;
    private int _effectivePaidCount;
    // The instance lists read by the last Recalculate (null: none).
    private int[] _rulesBanned;
    private int[] _rulesGranted;
    // The perks the last rules change removed from the paid selection ("" for none).
    private string _lastRulesRemoved = "";

    // The pitch type repertoire (PitchRepertoire.MaxSlots entries, _repertoireCount used).
    private int[] _repertoire = { PitchRepertoire.FourSeam, PitchRepertoire.Slider, 0, 0, 0, 0 };
    private int _repertoireCount = 2;
    // The types the last commit removed because the slot count went down ("" for none).
    private string _lastTrimmed = "";

    // Builds: the saved strings (PerkRules.EncodeBuild), the active one, and the PlayerData state.
    private string[] _builds = { "", "", "" };
    private bool[] _buildDirty = new bool[BuildCount];
    private int _activeBuild;
    private bool _buildsRestored;
    private bool _writeQueued;
    // What the last build load dropped ("" for nothing).
    private string _lastBuildNote = "";

    // Ability values of the effective selection, recomputed only when it changes (index = ability).
    private float[] _factor = new float[PerkCatalog.AbilityCount + 1];
    private float[] _value = new float[PerkCatalog.AbilityCount + 1];
    private bool[] _has = new bool[PerkCatalog.AbilityCount + 1];
    // False until the first calculation: another Behaviour may read before this one's Start.
    private bool _calculated;

    // What the owner's PerkEffects actually applied (display only; never synced).
    private float[] _statBase = new float[PerkCatalog.AbilityCount + 1];
    private float[] _statFinal = new float[PerkCatalog.AbilityCount + 1];
    private int[] _statState = new int[PerkCatalog.AbilityCount + 1];
    private bool _statsDirty;

#if VVBC_PROFILING
    void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        if (instanceRules != null) instanceRules.AddChangeListener((UdonBehaviour)(Component)this);
        Recalculate();
        // The owner's start is a state too: it switches every perk effect to the grants alone.
        if (Networking.IsOwner(gameObject)) Notify();
    }

    // ---- Editing (the owner only) ----

    public bool CanEdit()
    {
        return Networking.IsOwner(gameObject);
    }

    // PerkRules result; the selection changes only on Ok.
    public int TryAddPerk(int id)
    {
        if (!CanEdit()) return PerkRules.NotEditable;
        ReadRules();
        int result = PerkRules.CheckAdd(_selected, _count, id, _rulesBanned);
        if (result != PerkRules.Ok) return result;
        _selected[_count] = id;
        _count++;
        Commit(true);
        return PerkRules.Ok;
    }

    public int TryRemovePerk(int id)
    {
        if (!CanEdit()) return PerkRules.NotEditable;
        int result = PerkRules.CheckRemove(_selected, _count, id);
        if (result != PerkRules.Ok) return result;
        int index = PerkRules.IndexOf(_selected, _count, id);
        for (int i = index; i < _count - 1; i++) _selected[i] = _selected[i + 1];
        _count--;
        _selected[_count] = 0;
        Commit(true);
        return PerkRules.Ok;
    }

    // Swaps a selected perk for another (a stage change on the menu) as one change: one commit,
    // one sync, so no client ever holds the selection without either. The new perk is checked
    // against the selection without the old one (points and slots included); on any rejection
    // nothing changes.
    public int TryReplacePerk(int oldId, int newId)
    {
        if (!CanEdit()) return PerkRules.NotEditable;
        int index = PerkRules.IndexOf(_selected, _count, oldId);
        if (index < 0) return PerkRules.NotSelected;
        if (oldId == newId) return PerkRules.Duplicate;
        int[] rest = new int[_selected.Length];
        int restCount = 0;
        for (int i = 0; i < _count; i++)
            if (i != index) rest[restCount++] = _selected[i];
        ReadRules();
        int result = PerkRules.CheckAdd(rest, restCount, newId, _rulesBanned);
        if (result != PerkRules.Ok) return result;
        _selected[index] = newId;
        Commit(true);
        return PerkRules.Ok;
    }

    // Opts out of (true) or back into (false) the grant of a series (PerkCatalog.Series).
    public int TrySetOptOut(int series, bool optOut)
    {
        if (!CanEdit()) return PerkRules.NotEditable;
        if (!PerkCatalog.IsSeries(series)) return PerkRules.UnknownSeries;
        int index = PerkRules.IndexOf(_optOut, _optOutCount, series);
        if ((index >= 0) == optOut) return PerkRules.NothingChanged;
        if (optOut)
        {
            if (_optOutCount >= _optOut.Length) return PerkRules.Full;
            _optOut[_optOutCount] = series;
            _optOutCount++;
        }
        else
        {
            for (int i = index; i < _optOutCount - 1; i++) _optOut[i] = _optOut[i + 1];
            _optOutCount--;
            _optOut[_optOutCount] = 0;
        }
        Commit(true);
        return PerkRules.Ok;
    }

    // CLEAR: empties the active build (paid perks and opt-outs; grants stay).
    public int _ClearPerks()
    {
        if (!CanEdit()) return PerkRules.NotEditable;
        if (_count == 0 && _optOutCount == 0) return PerkRules.Ok;
        for (int i = 0; i < _count; i++) _selected[i] = 0;
        _count = 0;
        for (int i = 0; i < _optOutCount; i++) _optOut[i] = 0;
        _optOutCount = 0;
        Commit(true);
        return PerkRules.Ok;
    }

    // One commit and one sync for every change; `save` writes the result to the active build.
    private void Commit(bool save)
    {
        Recalculate();
        TrimRepertoire();
        _revision++;
        int[] ids = new int[_count];
        for (int i = 0; i < _count; i++) ids[i] = _selected[i];
        _syncedPerks = ids;
        int[] series = new int[_optOutCount];
        for (int i = 0; i < _optOutCount; i++) series[i] = _optOut[i];
        _syncedOptOut = series;
        int[] types = new int[_repertoireCount];
        for (int i = 0; i < _repertoireCount; i++) types[i] = _repertoire[i];
        _syncedRepertoire = types;
        _syncedRevision = _revision;
        RequestSerialization();
        if (save) SaveActiveBuild();
        Notify();
    }

    // ---- Instance rules (PerkInstanceRulesBehaviour) ----

    // The rules changed: recompute; the owner removes what the new bans took out (one commit,
    // not saved to the build: a build is only rewritten by the player's own edit).
#if VVBC_PROFILING
    public void _OnPerkRulesChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPerkRulesChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPerkRulesChanged()
#else
    public void _OnPerkRulesChanged()
#endif
    {
        Recalculate();
        if (Networking.IsOwner(gameObject) && _effectivePaidCount != _count)
        {
            _lastRulesRemoved = RemovedNames(_selected, _count, _effective, _effectivePaidCount, _rulesBanned);
            for (int i = 0; i < _effectivePaidCount; i++) _selected[i] = _effective[i];
            for (int i = _effectivePaidCount; i < _count; i++) _selected[i] = 0;
            _count = _effectivePaidCount;
            Commit(false);
            return;
        }
        Notify();
    }

    private void ReadRules()
    {
        PerkInstanceRulesBehaviour rules = instanceRules;
        if (rules == null)
        {
            _rulesBanned = null;
            _rulesGranted = null;
            return;
        }
        bool defaults = rules.revision == 0;
        _rulesBanned = defaults ? rules.defaultBannedPerks : rules.banned;
        _rulesGranted = defaults ? rules.defaultGrantedPerks : rules.granted;
    }

    // "Pitch Speed II (banned), Homing III" for the ids of `source` that `kept` lacks.
    public static string RemovedNames(int[] source, int sourceCount, int[] kept, int keptCount, int[] banned)
    {
        string text = "";
        for (int i = 0; i < sourceCount; i++)
        {
            int id = source[i];
            if (!PerkCatalog.IsKnown(id) || PerkRules.IndexOf(kept, keptCount, id) >= 0) continue;
            text += (text == "" ? "" : ", ") + PerkCatalog.Name(id) + (PerkRules.Contains(banned, id) ? " (banned)" : "");
        }
        return text;
    }

    // ---- Builds (perk-build.md 11) ----

    // PlayerData arrives for the local player: read the three builds once and load the active one.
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
        if (player == null || !player.isLocal || !Networking.IsOwner(gameObject)) return;
        int active;
        bool saved = PlayerData.TryGetInt(player, ActiveBuildKey, out active);
        string b0;
        string b1;
        string b2;
        if (!PlayerData.TryGetString(player, BuildKeyPrefix + "0", out b0)) b0 = "";
        if (!PlayerData.TryGetString(player, BuildKeyPrefix + "1", out b1)) b1 = "";
        if (!PlayerData.TryGetString(player, BuildKeyPrefix + "2", out b2)) b2 = "";
        RestoreBuilds(saved, active, b0, b1, b2);
    }

    // Takes the saved builds (once). Without saved data the current selection becomes BUILD 1;
    // otherwise the active build is loaded as one commit, without rewriting what is stored.
    public void RestoreBuilds(bool saved, int active, string build0, string build1, string build2)
    {
        if (_buildsRestored || !CanEdit()) return;
        _buildsRestored = true;
        _builds[0] = build0 == null ? "" : build0;
        _builds[1] = build1 == null ? "" : build1;
        _builds[2] = build2 == null ? "" : build2;
        if (!saved || active < 0 || active >= BuildCount) active = 0;
        _activeBuild = active;
        if (!saved)
        {
            SaveActiveBuild();
            Notify();
            return;
        }
        LoadBuild(active);
    }

    // Switches to build `index` (0-2): one commit, one sync. The active build again: nothing.
    public int _ApplyBuild(int index)
    {
        if (!CanEdit()) return PerkRules.NotEditable;
        if (!_buildsRestored) return PerkRules.NotRestored;
        if (index < 0 || index >= BuildCount) return PerkRules.UnknownBuild;
        if (index == _activeBuild) return PerkRules.NothingChanged;
        _activeBuild = index;
        QueueWrite();
        LoadBuild(index);
        return PerkRules.Ok;
    }

    private void LoadBuild(int index)
    {
        ReadRules();
        string text = _builds[index];
        int[] raw = new int[PerkRules.MaxSelected];
        int rawCount = PerkRules.DecodeBuildPerks(text, raw);
        int[] source = new int[rawCount];
        for (int i = 0; i < rawCount; i++) source[i] = raw[i];
        _count = PerkRules.SanitizeBuild(source, _rulesBanned, _selected);
        for (int i = _count; i < _selected.Length; i++) _selected[i] = 0;
        int[] series = new int[PerkRules.MaxOptOut];
        int seriesCount = PerkRules.DecodeBuildOptOuts(text, series);
        _optOutCount = PerkRules.SanitizeOptOut(series, seriesCount, _optOut);
        for (int i = _optOutCount; i < _optOut.Length; i++) _optOut[i] = 0;
        string dropped = RemovedNames(source, rawCount, _selected, _count, _rulesBanned);
        _lastBuildNote = dropped == "" ? "" : "BUILD " + (index + 1) + ": " + dropped + " removed.";
        Commit(false);
    }

    // Stores the current paid selection and opt-outs as the active build (written next frame).
    private void SaveActiveBuild()
    {
        if (!_buildsRestored) return;
        string text = PerkRules.EncodeBuild(_selected, _count, _optOut, _optOutCount);
        if (text == _builds[_activeBuild]) return;
        _builds[_activeBuild] = text;
        _buildDirty[_activeBuild] = true;
        _lastBuildNote = "";
        QueueWrite();
    }

    private void QueueWrite()
    {
        if (_writeQueued) return;
        _writeQueued = true;
        SendCustomEventDelayedFrames(nameof(_WriteBuilds), 1);
    }

    // One PlayerData write per frame at most, the owner's client only.
    public void _WriteBuilds()
    {
        _writeQueued = false;
        if (!_buildsRestored || !CanEdit()) return;
        PlayerData.SetInt(ActiveBuildKey, _activeBuild);
        for (int i = 0; i < BuildCount; i++)
        {
            if (!_buildDirty[i]) continue;
            _buildDirty[i] = false;
            PlayerData.SetString(BuildKeyPrefix + i, _builds[i]);
        }
    }

    public bool AreBuildsRestored() { return _buildsRestored; }
    public int GetActiveBuild() { return _activeBuild; }
    // The stored string of a build (PerkRules.EncodeBuild), "" for an empty or unknown one.
    public string GetBuildText(int index) { return index >= 0 && index < BuildCount ? _builds[index] : ""; }
    // What the last build load dropped, until the next saved edit ("" for nothing).
    public string GetBuildNote() { return _lastBuildNote; }
    // What the last rules change removed from the paid selection ("" for nothing).
    public string GetRulesRemoved() { return _lastRulesRemoved; }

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
        ReceiveState(_syncedPerks, _syncedRepertoire, _syncedOptOut, _syncedRevision);
    }

    // Accepts a selection newer than the held one, keeping the held repertoire (trimmed to the
    // new slot count) and opt-outs. Returns whether it was taken.
    public bool ReceiveSelection(int[] ids, int revision)
    {
        int[] held = new int[_repertoireCount];
        for (int i = 0; i < _repertoireCount; i++) held[i] = _repertoire[i];
        return ReceiveState(ids, held, CopyOptOut(), revision);
    }

    // Accepts a selection and repertoire newer than the held ones, keeping the held opt-outs.
    public bool ReceiveState(int[] ids, int[] types, int revision)
    {
        return ReceiveState(ids, types, CopyOptOut(), revision);
    }

    // Accepts a state newer than the held one, rebuilt with the local rules (PerkRules.Sanitize
    // and Limit without bans: the bans apply in the effective selection; SanitizeOptOut; then
    // PitchRepertoire.Sanitize for the effective slot count).
    public bool ReceiveState(int[] ids, int[] types, int[] optOut, int revision)
    {
        if (revision <= _revision) return false;
        _count = PerkRules.SanitizeBuild(ids, null, _selected);
        for (int i = _count; i < _selected.Length; i++) _selected[i] = 0;
        _optOutCount = PerkRules.SanitizeOptOut(optOut, optOut == null ? 0 : optOut.Length, _optOut);
        for (int i = _optOutCount; i < _optOut.Length; i++) _optOut[i] = 0;
        Recalculate();
        _repertoireCount = PitchRepertoire.Sanitize(types, types == null ? 0 : types.Length, SlotsOfSelection(), _repertoire);
        _revision = revision;
        Notify();
        return true;
    }

    private int[] CopyOptOut()
    {
        int[] copy = new int[_optOutCount];
        for (int i = 0; i < _optOutCount; i++) copy[i] = _optOut[i];
        return copy;
    }

    // ---- Pitch type repertoire (Pitch Repertoire) ----

    // Adds a type to the first empty slot. PerkRules result; the repertoire changes only on Ok.
    public int TryAddPitchType(int type)
    {
        if (!CanEdit()) return PerkRules.NotEditable;
        int result = PitchRepertoire.CheckAdd(_repertoire, _repertoireCount, SlotsOfSelection(), type);
        if (result != PerkRules.Ok) return result;
        _repertoire[_repertoireCount] = type;
        _repertoireCount++;
        Commit(false);
        return PerkRules.Ok;
    }

    // Removes a type; the later slots move up. The 4-Seam cannot be removed.
    public int TryRemovePitchType(int type)
    {
        if (!CanEdit()) return PerkRules.NotEditable;
        int result = PitchRepertoire.CheckRemove(_repertoire, _repertoireCount, type);
        if (result != PerkRules.Ok) return result;
        int index = PitchRepertoire.IndexOf(_repertoire, _repertoireCount, type);
        for (int i = index; i < _repertoireCount - 1; i++) _repertoire[i] = _repertoire[i + 1];
        _repertoireCount--;
        _repertoire[_repertoireCount] = 0;
        Commit(false);
        return PerkRules.Ok;
    }

    // What TryAddPitchType would answer now for the rules (not for edit rights).
    public int CheckAddPitchType(int type) { return PitchRepertoire.CheckAdd(_repertoire, _repertoireCount, SlotsOfSelection(), type); }

    // Slots of the effective Pitch Repertoire stage (2 without one).
    public int GetPitchSlotCount() { return SlotsOfSelection(); }
    public int GetRepertoireCount() { return _repertoireCount; }
    public int GetRepertoireType(int index) { return index >= 0 && index < _repertoireCount ? _repertoire[index] : -1; }
    public bool HasPitchType(int type) { return PitchRepertoire.IndexOf(_repertoire, _repertoireCount, type) >= 0; }
    // The types removed by the last commit's trim, "" for none.
    public string GetLastTrimmed() { return _lastTrimmed; }

    // Copies the repertoire into `into` (one call for a reader on another Behaviour); returns the
    // number copied.
    public int CopyRepertoire(int[] into)
    {
        if (into == null) return 0;
        int count = _repertoireCount < into.Length ? _repertoireCount : into.Length;
        for (int i = 0; i < count; i++) into[i] = _repertoire[i];
        return count;
    }

    private int SlotsOfSelection()
    {
        if (!_calculated) Recalculate();
        int ability = PerkCatalog.AbilityPitchSlots;
        return PitchRepertoire.SlotsFor(PerkStats.HasEffect(_effective, _effectiveCount, ability), PerkStats.EffectValue(_effective, _effectiveCount, ability));
    }

    // Drops the types beyond the selection's slot count, from the end, and remembers them.
    private void TrimRepertoire()
    {
        _lastTrimmed = "";
        int slots = SlotsOfSelection();
        if (_repertoireCount <= slots) return;
        for (int i = slots; i < _repertoireCount; i++)
        {
            _lastTrimmed += (i == slots ? "" : ", ") + PitchRepertoire.TypeName(_repertoire[i]);
            _repertoire[i] = 0;
        }
        _repertoireCount = slots;
    }

    // ---- Queries ----

    // The paid selection (what the player chose and pays for).
    public bool HasPerk(int id) { return PerkRules.IndexOf(_selected, _count, id) >= 0; }
    public int GetSelectedCount() { return _count; }
    public int GetSelectedPerk(int index) { return index >= 0 && index < _count ? _selected[index] : 0; }
    public int GetRevision() { return _revision; }

    public int[] GetSelectedPerks()
    {
        int[] ids = new int[_count];
        for (int i = 0; i < _count; i++) ids[i] = _selected[i];
        return ids;
    }

    // Points and buff slots of the paid selection.
    public int GetBalance() { return PerkRules.Balance(_selected, _count); }
    public int GetEarnedPoints() { return PerkRules.Earned(_selected, _count); }
    public int GetSpentPoints() { return PerkRules.Spent(_selected, _count); }
    public int GetBuffCount() { return PerkRules.BuffCount(_selected, _count); }

    // The effective selection: paid perks in force (0 .. GetEffectivePaidCount() - 1), then grants.
    public int GetEffectiveCount()
    {
        if (!_calculated) Recalculate();
        return _effectiveCount;
    }
    public int GetEffectivePaidCount()
    {
        if (!_calculated) Recalculate();
        return _effectivePaidCount;
    }
    public int GetEffectivePerk(int index) { return index >= 0 && index < GetEffectiveCount() ? _effective[index] : 0; }
    // Copies the effective selection into `into` (one call for a reader on another Behaviour).
    public int CopyEffective(int[] into)
    {
        if (into == null) return 0;
        int total = GetEffectiveCount();
        int count = total < into.Length ? total : into.Length;
        for (int i = 0; i < count; i++) into[i] = _effective[i];
        return count;
    }
    // Whether `id` is in force through a grant.
    public bool IsGranted(int id)
    {
        int count = GetEffectiveCount();
        for (int i = _effectivePaidCount; i < count; i++)
            if (_effective[i] == id) return true;
        return false;
    }
    // Whether `id` is in force (paid and not banned, or granted).
    public bool IsEffective(int id) { return PerkRules.IndexOf(_effective, GetEffectiveCount(), id) >= 0; }
    public bool IsOptedOut(int series) { return PerkRules.IndexOf(_optOut, _optOutCount, series) >= 0; }
    public int GetOptOutCount() { return _optOutCount; }
    public bool IsBanned(int id)
    {
        ReadRules();
        return PerkRules.Contains(_rulesBanned, id);
    }
    // The instance's grant of a series (in force or not for this player), 0 for none.
    public int GrantOf(int series)
    {
        ReadRules();
        if (_rulesGranted == null) return 0;
        for (int i = 0; i < _rulesGranted.Length; i++)
        {
            int id = _rulesGranted[i];
            if (PerkCatalog.IsKnown(id) && !PerkCatalog.IsDebuff(id) && PerkCatalog.Series(id) == series && !PerkRules.Contains(_rulesBanned, id)) return id;
        }
        return 0;
    }

    // What TryAddPerk would answer now for the rules (not for edit rights), and with what.
    public int CheckAdd(int id)
    {
        ReadRules();
        return PerkRules.CheckAdd(_selected, _count, id, _rulesBanned);
    }
    public int ConflictingPerk(int id) { return PerkRules.ConflictingPerk(_selected, _count, id); }

    // ---- Abilities of the effective selection (cached; see PerkStats) ----

    // One pass over the effective selection (same results as PerkStats.HasEffect, EffectValue and
    // PercentFactor per ability: the first effect's value, the sum of the finite percent modifiers).
    private void Recalculate()
    {
        _calculated = true;
        ReadRules();
        _effectivePaidCount = PerkRules.EffectivePaid(_selected, _count, _rulesBanned, _effective);
        _effectiveCount = PerkRules.AddGrants(_effective, _effectivePaidCount, _optOut, _optOutCount, _rulesBanned, _rulesGranted);
        for (int i = _effectiveCount; i < _effective.Length; i++) _effective[i] = 0;
        for (int ability = 0; ability <= PerkCatalog.AbilityCount; ability++)
        {
            _has[ability] = false;
            _value[ability] = 0f;
            _factor[ability] = 0f;
        }
        for (int i = 0; i < _effectiveCount; i++)
        {
            int id = _effective[i];
            int effects = PerkCatalog.EffectCount(id);
            for (int e = 0; e < effects; e++)
            {
                int ability = PerkCatalog.EffectAbility(id, e);
                if (ability < 1 || ability > PerkCatalog.AbilityCount) continue;
                float value = PerkCatalog.EffectValue(id, e);
                if (!_has[ability])
                {
                    _has[ability] = true;
                    _value[ability] = value;
                }
                if (PerkCatalog.AbilityKind(ability) != PerkCatalog.KindPercent) continue;
                float standard = PerkCatalog.Standard(ability);
                if (!(standard > 0f)) continue;
                float modifier = value / standard - 1f;
                if (PerkStats.Finite(modifier)) _factor[ability] += modifier;
            }
        }
        for (int ability = 0; ability <= PerkCatalog.AbilityCount; ability++)
            _factor[ability] = PerkStats.Factor(PerkStats.Finite(_factor[ability]) ? _factor[ability] : 0f);
    }

    private static bool ValidAbility(int ability) { return ability >= 1 && ability <= PerkCatalog.AbilityCount; }

    // 1 + summed modifier of a percent ability (1 without perks).
    public float GetFactor(int ability)
    {
        if (!_calculated) Recalculate();
        return ValidAbility(ability) ? _factor[ability] : 1f;
    }
    public float GetModifier(int ability) { return GetFactor(ability) - 1f; }
    // Level or cap value of the selected stage (0 without).
    public float GetEffectValue(int ability)
    {
        if (!_calculated) Recalculate();
        return ValidAbility(ability) ? _value[ability] : 0f;
    }

    public bool HasEffect(int ability)
    {
        if (!_calculated) Recalculate();
        return ValidAbility(ability) && _has[ability];
    }
    public bool IsFlagOn(int ability) { return HasEffect(ability) && PerkCatalog.AbilityKind(ability) == PerkCatalog.KindFlag; }

    public float GetHomingRate()
    {
        float rate = GetEffectValue(PerkCatalog.AbilityHoming);
        return PerkStats.Finite(rate) ? Mathf.Clamp01(rate) : 0f;
    }

    public int GetFadeLevel()
    {
        float level = GetEffectValue(PerkCatalog.AbilityPitchFade);
        return PerkStats.Finite(level) ? Mathf.Clamp(Mathf.RoundToInt(level), 0, 2) : 0;
    }

    // The selected cap or level value, else the design standard (Ball Speed caps in km/h,
    // Batted Ball Speed km/h, gamma, contact width offset cm, early / late yaw degrees).
    public float GetValueOrStandard(int ability)
    {
        if (!HasEffect(ability)) return PerkCatalog.Standard(ability);
        float value = GetEffectValue(ability);
        return PerkStats.Finite(value) ? value : PerkCatalog.Standard(ability);
    }

    // Stage of Spin or Control: -1 debuff, 0 none, 1-3 I-III.
    public int GetStage(int ability)
    {
        if (!HasEffect(ability)) return 0;
        float value = GetEffectValue(ability);
        return PerkStats.Finite(value) ? Mathf.Clamp(Mathf.RoundToInt(value), -1, 3) : 0;
    }

    // The control error's 1 sigma at control score 0 (metres) for the selected Control stage,
    // from the tunable values above.
    public float GetControlSigmaAtZero()
    {
        int stage = GetStage(PerkCatalog.AbilityControl);
        float sigma = stage == -1 ? controlSigmaAtZeroDebuff : stage == 1 ? controlSigmaAtZeroI
            : stage == 2 ? controlSigmaAtZeroII : stage == 3 ? controlSigmaAtZeroIII : controlSigmaAtZeroStandard;
        return PerkStats.Finite(sigma) && sigma >= 0f ? sigma : PerkCatalog.ControlSigmaAtZero(stage);
    }

    // ---- Applied values (reported by the owner's PerkEffects, read by the UI) ----

    public void ReportStat(int ability, float baseValue, float finalValue, int state)
    {
        if (!ValidAbility(ability)) return;
        if (_statBase[ability] != baseValue || _statFinal[ability] != finalValue || _statState[ability] != state) _statsDirty = true;
        _statBase[ability] = baseValue;
        _statFinal[ability] = finalValue;
        _statState[ability] = state;
    }

    // Tells the listeners once that reported values changed since the last call.
    public void _NotifyStatsChanged()
    {
        if (!_statsDirty) return;
        _statsDirty = false;
        for (int i = 0; i < changeListeners.Length; i++)
            if (Utilities.IsValid(changeListeners[i])) changeListeners[i].SendCustomEvent(StatsChangedEventName);
    }

    public float GetStatBase(int ability) { return ValidAbility(ability) ? _statBase[ability] : 0f; }
    public float GetStatFinal(int ability) { return ValidAbility(ability) ? _statFinal[ability] : 0f; }
    public int GetStatState(int ability) { return ValidAbility(ability) ? _statState[ability] : StatNotReported; }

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
