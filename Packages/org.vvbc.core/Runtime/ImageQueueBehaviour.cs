using Tsukimi;
using UnityEngine;
using VRC.Udon;

// The one place where images are waited for (docs/development/player-profile.md#loading). VRChat downloads one
// image per five seconds for the whole scene and takes what is asked together in any order, so whoever needs
// an image asks here and downloads it only when told: one at a time, the lowest rank first, and first come
// first served within a rank. Local, nothing synced; nothing runs while nobody waits.
//
// Its users are in folders that do not see this class (Match/, Gameplay/): they find it by its object name,
// set askBy and askRank and send _Ask; on _OnImageTurn they start their download, and send _Leave (askBy again)
// when it is over or no longer wanted.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class ImageQueueBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "ImageQueueBehaviour", "none" };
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
    public const string ObjectName = "VVBCImageQueue";
    // The ranks. A user outside this folder writes its number down again.
    public const int RankPreview = 0;
    public const int RankNext = 1;
    public const int RankRegistered = 2;
    public const int RankLogo = 3;
    public const int RankGlove = 4;
    // A download that says nothing for this long is given up: the others go on.
    public const float TurnSeconds = 60f;
    // Whoever has the turn can disappear with it (a player's object when they leave).
    private const float CheckSeconds = 5f;
    private const int Never = int.MaxValue;

    [HideInInspector] public UdonBehaviour askBy;
    [HideInInspector] public int askRank;

    private UdonBehaviour[] _waiting = new UdonBehaviour[8];
    private int[] _ranks = new int[8];
    private int _count;
    private UdonBehaviour _holder;
    private bool _held;
    private float _heldUntil;
    private bool _nextQueued;
    private bool _checkQueued;

    public int WaitingCount() { return _count; }
    public UdonBehaviour Holder() { return _holder; }

    // Waits for a turn; asked again, only the rank changes. Whoever has the turn gives it back by asking.
#if VVBC_PROFILING
    public void _Ask() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Ask(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Ask()
#else
    public void _Ask()
#endif
    {
        UdonBehaviour user = askBy;
        askBy = null;
        if (user == null) return;
        if (_held && _holder == user) Release();
        Wait(user, askRank);
        QueueNext();
    }

    // Wants nothing any more: gives the turn back, or the place in the queue.
#if VVBC_PROFILING
    public void _Leave() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Leave(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Leave()
#else
    public void _Leave()
#endif
    {
        UdonBehaviour user = askBy;
        askBy = null;
        if (user == null) return;
        if (_held && _holder == user) Release();
        Remove(user);
        QueueNext();
    }

    private void Release()
    {
        _held = false;
        _holder = null;
    }

    public void Wait(UdonBehaviour user, int rank)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_waiting[i] != user) continue;
            _ranks[i] = rank;
            return;
        }
        if (_count == _waiting.Length) Grow();
        _waiting[_count] = user;
        _ranks[_count] = rank;
        _count++;
    }

    private void Grow()
    {
        UdonBehaviour[] waiting = new UdonBehaviour[_count * 2];
        int[] ranks = new int[_count * 2];
        for (int i = 0; i < _count; i++)
        {
            waiting[i] = _waiting[i];
            ranks[i] = _ranks[i];
        }
        _waiting = waiting;
        _ranks = ranks;
    }

    // Keeps the order of the others: it is who came first.
    public void Remove(UdonBehaviour user)
    {
        int kept = 0;
        for (int i = 0; i < _count; i++)
        {
            if (_waiting[i] == null || _waiting[i] == user) continue;
            _waiting[kept] = _waiting[i];
            _ranks[kept] = _ranks[i];
            kept++;
        }
        for (int i = kept; i < _count; i++) _waiting[i] = null;
        _count = kept;
    }

    // The place of the next user, -1 without one.
    public int NextUp()
    {
        int best = -1, rank = Never;
        for (int i = 0; i < _count; i++)
        {
            if (_waiting[i] == null || _ranks[i] >= rank) continue;
            best = i;
            rank = _ranks[i];
        }
        return best;
    }

    // One frame later, when everything asked together is known.
    private void QueueNext()
    {
        if (_held || _nextQueued || _count == 0) return;
        _nextQueued = true;
        SendCustomEventDelayedFrames(nameof(_Next), 1);
    }

#if VVBC_PROFILING
    public void _Next() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Next(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Next()
#else
    public void _Next()
#endif
    {
        _nextQueued = false;
        if (_held) return;
        int next = NextUp();
        if (next < 0)
        {
            _count = 0;
            return;
        }
        _holder = _waiting[next];
        Remove(_holder);
        _held = true;
        _heldUntil = Time.realtimeSinceStartup + TurnSeconds;
        QueueCheck();
        _holder.SendCustomEvent("_OnImageTurn");
    }

    private void QueueCheck()
    {
        if (_checkQueued) return;
        _checkQueued = true;
        SendCustomEventDelayedSeconds(nameof(_CheckTurn), CheckSeconds);
    }

#if VVBC_PROFILING
    public void _CheckTurn() { double vvbcStart = VvbcBegin(false); VvbcBodyU_CheckTurn(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_CheckTurn()
#else
    public void _CheckTurn()
#endif
    {
        _checkQueued = false;
        if (!_held) return;
        if (_holder != null && Time.realtimeSinceStartup < _heldUntil)
        {
            QueueCheck();
            return;
        }
        Release();
        QueueNext();
    }
}
