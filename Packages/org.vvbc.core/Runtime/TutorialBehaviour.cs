using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The tutorial room (docs/development/tutorial.md): which of its places the local player is in, the
// parts made when they first come in, and the training assist. Everything here is this client's
// own. It runs ten times a second, only while the local player is in the room, and reads the
// position itself, so a door, a respawn or a teleport ends the assist as walking out does.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class TutorialBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "TutorialBehaviour", "none" };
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
    public const int PlaceNone = -1;
    public const int PlaceFielding = 0;
    public const int PlaceBatting = 1;
    public const int PlacePitching = 2;
    public const int PlacePerks = 3;
    public const int PlaceCount = 4;

    public const float TickSeconds = 0.1f;
    // A place is left only this far outside it, so standing on a line does not switch.
    public const float PlaceMargin = 0.3f;

    [Header("Scene (wired by the menu's Connect)")]
    public RosterManagerBehaviour roster;

    [Header("Places")]
    public TutorialFieldingBehaviour fielding;
    public TutorialBattingBehaviour batting;
    public TutorialPitchingBehaviour pitching;
    public TutorialPerksBehaviour perks;
    public LocalLaneBehaviour battingLane;
    public LocalLaneBehaviour pitchingLane;

    [Tooltip("Where the last page's button moves the player: in front of each place.")]
    public Transform[] entrances = new Transform[0];

    [Header("Room (local metres, x right, z into the room)")]
    public Vector3 roomMin = new Vector3(-9.2f, -1f, -1f);
    public Vector3 roomMax = new Vector3(9.2f, 5.6f, 29.6f);
    [Tooltip("The nets between the places, from the left.")]
    public float[] netX = { -4.7f, -0.2f, 4.3f };
    [Tooltip("The aisle ends here: the first three places are behind it.")]
    public float aisleZ = 5.2f;

    private bool _running;
    private int _place = PlaceNone;
    private int _made;
    private PlayerPerkBehaviour _playerPerks;

#if VVBC_PROFILING
    public override void OnPlayerTriggerEnter(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerTriggerEnter(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerTriggerEnter(VRCPlayerApi player)
#else
    public override void OnPlayerTriggerEnter(VRCPlayerApi player)
#endif
    {
        if (Utilities.IsValid(player) && player.isLocal) Wake();
    }

    public void Wake()
    {
        if (_running) return;
        _running = true;
        SendCustomEventDelayedFrames(nameof(_Tick), 1);
    }

    public int Place() { return _place; }
    public bool IsRunning() { return _running; }

#if VVBC_PROFILING
    public void _Tick()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Tick();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Tick()
#else
    public void _Tick()
#endif
    {
        if (!_running) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        bool inside = false;
        int place = PlaceNone;
        if (Utilities.IsValid(local))
        {
            Vector3 at = transform.InverseTransformPoint(local.GetPosition());
            inside = InRoom(at);
            if (inside) place = PlaceAt(at, _place);
        }
        ApplyAssist(place);
        if (inside && _made < 3) MakeNext();
        if (place != _place) MoveTo(place);
        if (!inside)
        {
            _running = false;
            return;
        }
        TickPlace();
        SendCustomEventDelayedSeconds(nameof(_Tick), TickSeconds);
    }

    // ---- Where the player is ----

    public bool InRoom(Vector3 at)
    {
        return at.x >= roomMin.x && at.x <= roomMax.x && at.y >= roomMin.y && at.y <= roomMax.y && at.z >= roomMin.z && at.z <= roomMax.z;
    }

    // current: the place the player was in, which reaches PlaceMargin further.
    public int PlaceAt(Vector3 at, int current)
    {
        if (current != PlaceNone && InPlace(at, current, PlaceMargin)) return current;
        for (int i = 0; i < PlaceCount; i++) if (InPlace(at, i, 0f)) return i;
        return PlaceNone;
    }

    private bool InPlace(Vector3 at, int place, float margin)
    {
        float left = place == 0 ? roomMin.x : netX[place - 1];
        float right = place == PlaceCount - 1 ? roomMax.x : netX[place];
        return at.x >= left - margin && at.x < right + margin && (place == PlacePerks || at.z >= aisleZ - margin);
    }

    // ---- The parts, one kind per tick so that no frame makes them all ----

    public void MakeNext()
    {
        int next = _made;
        _made++;
        if (next == 0 && battingLane != null) battingLane._EnsureParts();
        if (next == 1 && pitchingLane != null) pitchingLane._EnsureParts();
        if (next == 2 && fielding != null) fielding._EnsureParts();
    }

    public bool PartsMade() { return _made >= 3; }

    // ---- Training assist ----

    // Only in the first three places, only for a player known to be in no team, and only once their
    // saved perks were read.
    public static bool AssistAllowed(int place, bool rosterReady, int team, bool restored)
    {
        return place >= PlaceFielding && place <= PlacePitching && rosterReady && team == RosterRules.NotRegistered && restored;
    }

    private void ApplyAssist(int place)
    {
        if (_playerPerks == null)
        {
            if (place == PlaceNone) return;
            _playerPerks = PerkLookup.Local();
            if (_playerPerks == null) return;
        }
        VRCPlayerApi local = Networking.LocalPlayer;
        bool ready = roster != null && roster.IsRosterReady() && Utilities.IsValid(local);
        int team = ready ? roster.GetTeamOfPlayer(local.playerId) : RosterRules.InvalidQuery;
        _playerPerks.SetTrainingAssist(AssistAllowed(place, ready, team, _playerPerks.AreBuildsRestored()));
    }

#if VVBC_PROFILING
    private void OnDisable()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnDisable();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnDisable()
#else
    private void OnDisable()
#endif
    {
        if (_playerPerks != null) _playerPerks.SetTrainingAssist(false);
    }

#if VVBC_PROFILING
    private void OnEnable()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnEnable();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnEnable()
#else
    private void OnEnable()
#endif
    {
        // Disabled in the middle: the tick ended with it.
        _running = false;
    }

    // ---- The places ----

    // The last page's button of the place before.
#if VVBC_PROFILING
    public void _ToBatting() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ToBatting(); VvbcEnd(vvbcStart); } private void VvbcBodyU_ToBatting() { GoTo(PlaceBatting); }
#else
    public void _ToBatting() { GoTo(PlaceBatting); }
#endif
#if VVBC_PROFILING
    public void _ToPitching() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ToPitching(); VvbcEnd(vvbcStart); } private void VvbcBodyU_ToPitching() { GoTo(PlacePitching); }
#else
    public void _ToPitching() { GoTo(PlacePitching); }
#endif
#if VVBC_PROFILING
    public void _ToPerks() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ToPerks(); VvbcEnd(vvbcStart); } private void VvbcBodyU_ToPerks() { GoTo(PlacePerks); }
#else
    public void _ToPerks() { GoTo(PlacePerks); }
#endif

    private void GoTo(int place)
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local) || place >= entrances.Length || entrances[place] == null) return;
        local.TeleportTo(entrances[place].position, entrances[place].rotation);
    }

    public void MoveTo(int place)
    {
        int left = _place;
        _place = place;
        Leave(left);
        Enter(place);
    }

    public void Enter(int place)
    {
        if (place == PlaceFielding && fielding != null) fielding._Enter();
        if (place == PlaceBatting && batting != null) batting._Enter();
        if (place == PlacePitching && pitching != null) pitching._Enter();
        if (place == PlacePerks && perks != null) perks._Enter();
    }

    public void Leave(int place)
    {
        if (place == PlaceFielding && fielding != null) fielding._Leave();
        if (place == PlaceBatting && batting != null) batting._Leave();
        if (place == PlacePitching && pitching != null) pitching._Leave();
        if (place == PlacePerks && perks != null) perks._Leave();
    }

    public void TickPlace()
    {
        if (!PartsMade()) return;
        if (_place == PlaceFielding && fielding != null) fielding._Tick();
        else if (_place == PlaceBatting && batting != null) batting._Tick();
        else if (_place == PlacePitching && pitching != null) pitching._Tick();
        else if (_place == PlacePerks && perks != null) perks._Tick();
    }
}
