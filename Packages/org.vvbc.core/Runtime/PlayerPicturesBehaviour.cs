using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Image;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;

// The profile pictures on this client (docs/development/player-profile.md): loads the published pictures of the
// registered players, keeps them small and hands them to the stadium screen and the broadcast; and what the
// menu's profile page works with: checking an address in private, publishing and removing it. Nothing here is
// synced: the address is the player's own (PlayerPictureBehaviour). Whether pictures are shown is the local
// player's setting (Settings / Display), kept in PlayerData. Every download goes through ImageQueueBehaviour.
//
// Pictures are square (1:1): each is kept at 512 x 512 as it is and the downloaded one is let go. It has no
// words: the states are numbers, and _OnPlayerPicturesChanged says that something changed.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class PlayerPicturesBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "PlayerPicturesBehaviour", "none" };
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
    public const string ObjectName = "VVBCPlayerPictures";
    public const string ChangedEventName = "_OnPlayerPicturesChanged";

    // The private check of an address.
    public const int CheckRestoring = 0;
    public const int CheckIdle = 1;
    public const int CheckQueued = 2;
    public const int CheckLoading = 3;
    public const int CheckReady = 4;
    public const int CheckReadyUnlisted = 5;
    public const int CheckBadFormat = 6;
    public const int CheckBlocked = 7;
    public const int CheckNotPicture = 8;
    public const int CheckFailed = 9;

    // The local player's published picture.
    public const int OwnNone = 0;
    public const int OwnLoading = 1;
    public const int OwnInUse = 2;
    public const int OwnFailed = 3;

    // A player's picture.
    private const int StateNone = 0;
    private const int StateWaiting = 1;
    private const int StateLoaded = 2;
    private const int StateRetry = 3;
    private const int StateFailed = 4;

    public const int Side = 512;
    public const float RetrySeconds = 60f;
    private const string KeyHide = "vvbc.pictures.hide";
    private const int NextBatters = 3;
    private const int Nobody = -1;
    private const int Preview = -2;

    // Hosts VRChat loads images from without "Allow Untrusted URLs" (creators.vrchat.com, image loading,
    // read 2026-12-30); one that starts with a dot stands for every name under it.
    private static readonly string[] ListedHosts =
    {
        ".disbridge.com", "dl.dropbox.com", "dl.dropboxusercontent.com", ".github.io", "images4.imagebam.com", "i.ibb.co",
        "images2.imgbox.com", "i.imgur.com", "i.postimg.cc", "i.redd.it", "pbs.twimg.com", ".vrcdn.cloud", "assets.vrchat.com", "i.ytimg.com"
    };

    [Tooltip("Where every image waits for its turn.")]
    public ImageQueueBehaviour queue;
    [Tooltip("Who bats and pitches next: their pictures are loaded first.")]
    public MatchControllerBehaviour match;
    [Tooltip("Only registered players' pictures are loaded.")]
    public RosterManagerBehaviour roster;
    [Tooltip("The switch on Settings / Display, on = shown (sends _ShownToggled).")]
    public Toggle shownToggle;
    [Range(1, 80), Tooltip("Pictures kept at once, about 1.3 MB each; the one not used for the longest goes first. Default 24.")]
    public int maxPictures = 24;

    // The local player's setting. Off: no picture on this client's screens and none loaded, except a check.
    [HideInInspector] public bool shown = true;
    [HideInInspector] public int checkState = CheckRestoring;

    // By player.
    private PlayerPictureBehaviour[] _players = new PlayerPictureBehaviour[32];
    private int _playerCount;
    private string[] _urls = new string[32];
    private int[] _states = new int[32];
    private int[] _slots = new int[32];
    private bool[] _retried = new bool[32];
    private float[] _retryAt = new float[32];
    private int _own = Nobody;

    // The pictures kept: whose, and when last asked for.
    private RenderTexture[] _pictures;
    private int[] _pictureOf;
    private int[] _usedAt;
    private int _stamp;

    // The private check.
    private RenderTexture _preview;
    private VRCUrl _checkUrl;
    private bool _pageShown;

    // The download going on: a player's place, Preview or Nobody.
    private int _loading = Nobody;
    private string _loadingUrl = "";
    private VRCImageDownloader _downloader;
    private int _askedRank = -1;
    private int _best = Nobody;

    private int[] _state;
    private readonly int[] _next = new int[NextBatters + 2];
    private UdonBehaviour[] _listeners = new UdonBehaviour[0];
    private bool _settingRestored;
    private bool _movingSwitch;

#if VVBC_PROFILING
    void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (roster != null) roster.AddChangeListener(self);
        if (match != null) match.AddDeferredChangeListener(self, true);
    }

    public void AddChangeListener(UdonBehaviour listener)
    {
        if (listener == null) return;
        int count = _listeners.Length;
        for (int i = 0; i < count; i++) if (_listeners[i] == listener) return;
        UdonBehaviour[] next = new UdonBehaviour[count + 1];
        for (int i = 0; i < count; i++) next[i] = _listeners[i];
        next[count] = listener;
        _listeners = next;
    }

    // Kept small: the listeners run on the spot.
    public void Notify()
    {
        for (int i = 0; i < _listeners.Length; i++)
            if (_listeners[i] != null) _listeners[i].SendCustomEvent(ChangedEventName);
    }

    // ---- What changes the order or stops the loading ----

#if VVBC_PROFILING
    public void _OnMatchChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnMatchChanged(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnMatchChanged()
#else
    public void _OnMatchChanged()
#endif
    { if (AnyWaiting()) Plan(); }

#if VVBC_PROFILING
    public void _OnRosterChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnRosterChanged(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnRosterChanged()
#else
    public void _OnRosterChanged()
#endif
    { if (AnyWaiting()) Plan(); }

#if VVBC_PROFILING
    public void _OnRetryTime() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnRetryTime(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnRetryTime()
#else
    public void _OnRetryTime()
#endif
    { Plan(); }

    // ---- Shown or not (Settings / Display) ----

#if VVBC_PROFILING
    public override void OnPlayerRestored(VRCPlayerApi player) { double vvbcStart = VvbcBegin(false); VvbcBody_OnPlayerRestored(player); VvbcEnd(vvbcStart); }
    private void VvbcBody_OnPlayerRestored(VRCPlayerApi player)
#else
    public override void OnPlayerRestored(VRCPlayerApi player)
#endif
    {
        if (_settingRestored || !Utilities.IsValid(player) || !player.isLocal) return;
        _settingRestored = true;
        if (PlayerData.TryGetBool(player, KeyHide, out bool hidden)) SetShown(!hidden);
    }

#if VVBC_PROFILING
    public void _ShownToggled() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ShownToggled(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_ShownToggled()
#else
    public void _ShownToggled()
#endif
    {
        if (_movingSwitch || shownToggle.isOn == shown) return;
        if (_settingRestored) PlayerData.SetBool(KeyHide, shown);
        SetShown(!shown);
    }

    public void SetShown(bool on)
    {
        if (shown == on) return;
        shown = on;
        // The picture being loaded waits again.
        if (!on && _loading >= 0) EndLoading();
        MoveSwitch();
        Plan();
        Notify();
    }

    public void _OnPageShown() { MoveSwitch(); }

    public void MoveSwitch()
    {
        if (shownToggle == null) return;
        _movingSwitch = true;
        shownToggle.isOn = shown;
        _movingSwitch = false;
    }

    // ---- The players (PlayerPictureBehaviour) ----

    public void Register(PlayerPictureBehaviour player)
    {
        int at = Nobody;
        for (int i = 0; i < _playerCount && at < 0; i++) if (_players[i] == null || _players[i] == player) at = i;
        if (at < 0)
        {
            if (_playerCount == _players.Length) Grow();
            at = _playerCount++;
        }
        else Forget(at);
        _players[at] = player;
        _urls[at] = "";
        _states[at] = StateNone;
        _slots[at] = Nobody;
        if (player.ownedLocally) _own = at;
        OnUrlChanged(player);
    }

    private void Grow()
    {
        int n = _playerCount * 2;
        PlayerPictureBehaviour[] players = new PlayerPictureBehaviour[n];
        string[] urls = new string[n];
        int[] states = new int[n];
        int[] slots = new int[n];
        bool[] retried = new bool[n];
        float[] retryAt = new float[n];
        for (int i = 0; i < _playerCount; i++)
        {
            players[i] = _players[i];
            urls[i] = _urls[i];
            states[i] = _states[i];
            slots[i] = _slots[i];
            retried[i] = _retried[i];
            retryAt[i] = _retryAt[i];
        }
        _players = players;
        _urls = urls;
        _states = states;
        _slots = slots;
        _retried = retried;
        _retryAt = retryAt;
    }

    private int PlaceOf(PlayerPictureBehaviour player)
    {
        for (int i = 0; i < _playerCount; i++) if (_players[i] == player) return i;
        return Nobody;
    }

    private int PlaceOfPlayer(int playerId)
    {
        if (playerId <= 0) return Nobody;
        for (int i = 0; i < _playerCount; i++) if (_players[i] != null && _players[i].ownerId == playerId) return i;
        return Nobody;
    }

    // A published address arrived, changed or went; the local player's saved one arrived.
    public void OnUrlChanged(PlayerPictureBehaviour player)
    {
        int at = PlaceOf(player);
        if (at < 0) return;
        if (at == _own && checkState == CheckRestoring && player.restored) checkState = CheckIdle;
        string url = player.UrlText();
        if (url != _urls[at])
        {
            Forget(at);
            _urls[at] = url;
            _retried[at] = false;
            _states[at] = CheckFormat(url) ? StateWaiting : url.Length > 0 ? StateFailed : StateNone;
            Plan();
        }
        Notify();
    }

    // Its picture and its download are not wanted any more.
    private void Forget(int at)
    {
        if (_slots[at] >= 0) _pictureOf[_slots[at]] = Nobody;
        _slots[at] = Nobody;
        if (_loading == at) EndLoading();
    }

    // ---- The pictures ----

    // The picture to show beside a player's name, or null: none published, not loaded (yet), or switched off.
    public Texture PictureOf(int playerId) { return shown ? PictureAt(PlaceOfPlayer(playerId)) : null; }

    private Texture PictureAt(int at)
    {
        if (at < 0 || _states[at] != StateLoaded) return null;
        int slot = _slots[at];
        RenderTexture picture = _pictures[slot];
        if (!picture.IsCreated())
        {
            // The graphics device let go of it: load it again.
            Forget(at);
            _states[at] = StateWaiting;
            Plan();
            return null;
        }
        _usedAt[slot] = ++_stamp;
        return picture;
    }

    // A place for one more picture: a free one, or that of the picture not asked for for the longest.
    private int TakeSlot(int at)
    {
        if (_pictures == null)
        {
            _pictures = new RenderTexture[maxPictures];
            _pictureOf = new int[maxPictures];
            _usedAt = new int[maxPictures];
            for (int i = 0; i < maxPictures; i++) _pictureOf[i] = Nobody;
        }
        int slot = SlotToTake();
        int before = _pictureOf[slot];
        if (before >= 0)
        {
            _slots[before] = Nobody;
            _states[before] = StateWaiting;
        }
        _pictureOf[slot] = at;
        _slots[at] = slot;
        _usedAt[slot] = ++_stamp;
        return slot;
    }

    public int SlotToTake()
    {
        int oldest = 0;
        for (int i = 0; i < _pictureOf.Length; i++)
        {
            if (_pictureOf[i] < 0) return i;
            if (_usedAt[i] < _usedAt[oldest]) oldest = i;
        }
        return oldest;
    }

    private static RenderTexture NewPicture()
    {
        // No depth: Blit does nothing on Quest with one.
        RenderTexture picture = new RenderTexture(Side, Side, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        picture.useMipMap = true;
        picture.wrapMode = TextureWrapMode.Clamp;
        picture.filterMode = FilterMode.Trilinear;
        return picture;
    }

    // ---- The order ----

    private bool AnyWaiting()
    {
        for (int i = 0; i < _playerCount; i++) if (_states[i] == StateWaiting || _states[i] == StateRetry) return true;
        return false;
    }

    // Asks for a turn with the rank of the best picture still to load, or gives the place back.
    private void Plan()
    {
        if (_loading != Nobody || queue == null) return;
        int rank = FindBest(Time.realtimeSinceStartup);
        if (rank == _askedRank) return;
        _askedRank = rank;
        Ask();
    }

    // Kept small: the queue runs on the spot.
    public void Ask()
    {
        queue.askBy = (UdonBehaviour)(Component)this;
        queue.askRank = _askedRank;
        if (_askedRank < 0) queue._Leave();
        else queue._Ask();
    }

    // The next picture to load (_best) and its rank, -1 without one: the private check, the player's own while
    // the page shows it, the pitcher, the batter and who is up next, then everyone else registered.
    public int FindBest(float now)
    {
        _best = Nobody;
        if (checkState == CheckQueued)
        {
            _best = Preview;
            return ImageQueueBehaviour.RankPreview;
        }
        if (!shown || !AnyWaiting()) return -1;
        if (_pageShown && Wants(_own, now))
        {
            _best = _own;
            return ImageQueueBehaviour.RankPreview;
        }
        if (roster == null || !roster.IsRosterReady()) return -1;
        FindNext();
        for (int i = 0; i < _next.Length; i++)
        {
            int at = PlaceOfPlayer(_next[i]);
            if (!Wants(at, now)) continue;
            _best = at;
            return ImageQueueBehaviour.RankNext;
        }
        for (int i = 0; i < _playerCount; i++)
        {
            if (!Wants(i, now) || !RosterRules.ValidTeam(roster.GetTeamOfPlayer(_players[i].ownerId))) continue;
            _best = i;
            return ImageQueueBehaviour.RankRegistered;
        }
        return -1;
    }

    private bool Wants(int at, float now)
    {
        if (at < 0 || _players[at] == null) return false;
        return _states[at] == StateWaiting || (_states[at] == StateRetry && now >= _retryAt[at]);
    }

    // The pitcher, the batter and the next three.
    private void FindNext()
    {
        for (int i = 0; i < _next.Length; i++) _next[i] = 0;
        if (match == null) return;
        if (_state == null) _state = new int[MatchRules.Length];
        if (!match.CopyEffectiveState(_state)) return;
        _next[0] = roster.GetPlayerAtRole(MatchRules.DefenseTeam(_state), RosterRules.RoleP);
        int batter = _state[MatchRules.PaBatter];
        _next[1] = batter;
        int team = MatchRules.OffenseTeam(_state);
        int row = _state[MatchRules.Cursor + team];
        if (!RosterRules.ValidRow(row)) return;
        int found = 2;
        for (int i = 0; i < RosterRules.OrderCount && found < _next.Length; i++)
        {
            int player = roster.GetPlayerAtOrder(team, (row + i) % RosterRules.OrderCount + RosterRules.FirstOrder);
            if (player > 0 && player != batter) _next[found++] = player;
        }
    }

    // ---- Downloads ----

#if VVBC_PROFILING
    public void _OnImageTurn() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnImageTurn(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnImageTurn()
#else
    public void _OnImageTurn()
#endif
    {
        _askedRank = -1;
        if (FindBest(Time.realtimeSinceStartup) < 0)
        {
            Ask();
            return;
        }
        _loading = _best;
        VRCUrl url = _loading == Preview ? _checkUrl : _players[_loading].pictureUrl;
        _loadingUrl = url.Get();
        if (_loading == Preview) checkState = CheckLoading;
        Download(url);
        Notify();
    }

    private void Download(VRCUrl url)
    {
        TextureInfo info = new TextureInfo();
        // For the way down to 512.
        info.GenerateMipMaps = true;
        _downloader = new VRCImageDownloader();
        _downloader.DownloadImage(url, null, (IUdonEventReceiver)this, info);
    }

    // Lets go of the download and gives the turn back.
    private void EndLoading()
    {
        _loading = Nobody;
        _loadingUrl = "";
        if (_downloader != null) _downloader.Dispose();
        _downloader = null;
        _askedRank = -1;
        Ask();
    }

#if VVBC_PROFILING
    public override void OnImageLoadSuccess(IVRCImageDownload result) { double vvbcStart = VvbcBegin(false); VvbcBody_OnImageLoadSuccess(result); VvbcEnd(vvbcStart); }
    private void VvbcBody_OnImageLoadSuccess(IVRCImageDownload result)
#else
    public override void OnImageLoadSuccess(IVRCImageDownload result)
#endif
    {
        if (_loading == Nobody || result.Url.Get() != _loadingUrl) return;
        Texture2D picture = result.Result;
        if (_loading == Preview)
        {
            if (_preview == null) _preview = NewPicture();
            VRCGraphics.Blit(picture, _preview);
            checkState = HostListed(_loadingUrl) ? CheckReady : CheckReadyUnlisted;
        }
        else
        {
            int slot = TakeSlot(_loading);
            if (_pictures[slot] == null) _pictures[slot] = NewPicture();
            VRCGraphics.Blit(picture, _pictures[slot]);
            _states[_loading] = StateLoaded;
        }
        EndLoading();
        Plan();
        Notify();
    }

#if VVBC_PROFILING
    public override void OnImageLoadError(IVRCImageDownload result) { double vvbcStart = VvbcBegin(false); VvbcBody_OnImageLoadError(result); VvbcEnd(vvbcStart); }
    private void VvbcBody_OnImageLoadError(IVRCImageDownload result)
#else
    public override void OnImageLoadError(IVRCImageDownload result)
#endif
    {
        if (_loading == Nobody || result.Url.Get() != _loadingUrl) return;
        Failed(result.Error);
        EndLoading();
        Plan();
        Notify();
    }

    // Only what could not be fetched is tried again, once.
    private void Failed(VRCImageDownloadError error)
    {
        if (_loading == Preview)
        {
            checkState = CheckOf(error);
            return;
        }
        if (_retried[_loading] || CheckOf(error) != CheckFailed)
        {
            _states[_loading] = StateFailed;
            return;
        }
        _retried[_loading] = true;
        _states[_loading] = StateRetry;
        _retryAt[_loading] = Time.realtimeSinceStartup + RetrySeconds;
        SendCustomEventDelayedSeconds(nameof(_OnRetryTime), RetrySeconds + 0.1f);
    }

    public static int CheckOf(VRCImageDownloadError error)
    {
        if (error == VRCImageDownloadError.AccessDenied) return CheckBlocked;
        if (error == VRCImageDownloadError.InvalidImage) return CheckNotPicture;
        return error == VRCImageDownloadError.InvalidURL ? CheckBadFormat : CheckFailed;
    }

    // ---- The menu ----

    // The profile page is open: the player's own picture is loaded for it, registered or not.
    public void SetPageShown(bool on)
    {
        _pageShown = on;
        Plan();
    }

    // Loads an address for the local player only; an empty one ends the check.
    public void CheckUrl(VRCUrl url)
    {
        if (checkState == CheckRestoring) return;
        string text = url != null ? url.Get() : "";
        if (string.IsNullOrEmpty(text))
        {
            CancelCheck();
            return;
        }
        if (_loading == Preview) EndLoading();
        _checkUrl = url;
        checkState = CheckFormat(text) ? CheckQueued : CheckBadFormat;
        Plan();
        Notify();
    }

    public void CancelCheck()
    {
        if (checkState == CheckRestoring) return;
        if (_loading == Preview) EndLoading();
        _checkUrl = null;
        checkState = CheckIdle;
        Plan();
        Notify();
    }

    public bool CanPublish() { return checkState == CheckReady || checkState == CheckReadyUnlisted; }

    // Makes the checked picture public. It is loaded already: it goes to the pictures as it is.
    public bool Publish()
    {
        if (!CanPublish() || _own < 0) return false;
        if (!_players[_own].Publish(_checkUrl)) return false;
        Forget(_own);
        _urls[_own] = _checkUrl.Get();
        int slot = TakeSlot(_own);
        RenderTexture free = _pictures[slot];
        _pictures[slot] = _preview;
        _preview = free;
        _states[_own] = StateLoaded;
        CancelCheck();
        return true;
    }

    public bool RemovePicture()
    {
        if (_own < 0 || _urls[_own].Length == 0 || !_players[_own].Publish(VRCUrl.Empty)) return false;
        OnUrlChanged(_players[_own]);
        return true;
    }

    // The picture being checked, null without one.
    public Texture CheckedPicture() { return CanPublish() && _preview != null && _preview.IsCreated() ? _preview : null; }

    public string OwnUrl() { return _own < 0 ? "" : _urls[_own]; }
    // Also while the pictures are switched off.
    public Texture OwnPicture() { return PictureAt(_own); }

    public int OwnState()
    {
        if (_own < 0 || _states[_own] == StateNone) return OwnNone;
        if (_states[_own] == StateLoaded) return OwnInUse;
        return _states[_own] == StateFailed ? OwnFailed : OwnLoading;
    }

    // ---- Addresses ----

    public static bool CheckFormat(string url)
    {
        if (url == null || !url.ToLowerInvariant().StartsWith("https://") || url.IndexOf(' ') >= 0) return false;
        string host = HostOf(url);
        int dot = host.IndexOf('.');
        return dot > 0 && dot < host.Length - 1;
    }

    private static string HostOf(string url)
    {
        string host = url.Substring(8).ToLowerInvariant();
        int end = host.IndexOf('/');
        return end >= 0 ? host.Substring(0, end) : host;
    }

    public static bool HostListed(string url)
    {
        string host = HostOf(url);
        for (int i = 0; i < ListedHosts.Length; i++)
        {
            string listed = ListedHosts[i];
            if (listed[0] == '.' ? host.EndsWith(listed) : host == listed) return true;
        }
        return false;
    }
}
