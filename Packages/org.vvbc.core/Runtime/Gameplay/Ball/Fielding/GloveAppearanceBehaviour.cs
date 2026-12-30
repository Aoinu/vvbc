using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Image;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;

// A player's glove skins (docs/development/glove-variants.md): per glove type, a preset texture or
// a custom image from a URL. The owner chooses; the choice is synced (and kept by PlayerObject
// persistence where its template has it). Every client draws the skin of the visual its glove
// shows, with a MaterialPropertyBlock (no material copies), and downloads a custom image only for
// a glove it shows. It lives on its own PlayerObject and binds to the owner's GloveBehaviour.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class GloveAppearanceBehaviour : TsukimiBehaviour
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
    private string[] _vvbcNames = { "GloveAppearanceBehaviour", "manual" };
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
    public const int StatusNone = 0;
    public const int StatusLoading = 1;
    public const int StatusLoaded = 2;
    public const int StatusBlocked = 3;
    public const int StatusFailed = 4;
    public const int StatusDropped = 5;

    [Header("Skins (by glove type id; 0 = the base glove)")]
    [Tooltip("Preset skin textures of every type, one after another: type t uses Skin Counts[t] textures from Skin Starts[t]. Skin 0 of a type is usually its model's own texture.")]
    public Texture[] skinTextures = new Texture[0];
    [Tooltip("Index in Skin Textures of each type's first skin.")]
    public int[] skinStarts = new int[0];
    [Tooltip("Number of preset skins of each type. 0 or missing = only the model's own texture.")]
    public int[] skinCounts = new int[0];
    [Tooltip("Name of each preset skin (the same order as Skin Textures).")]
    public string[] skinNames = new string[0];
    [Tooltip("Texture property the skins and custom images are written to (every glove shader uses the same).")]
    public string textureProperty = "_MainTex";

    [Header("Binding")]
    [Tooltip("The same player's glove. Empty = found among the owner's PlayerObjects.")]
    public GloveBehaviour glove;
    [Tooltip("The scene's glove display settings. Empty = found by name (VVBCGloveDisplay).")]
    public GloveDisplaySettingsBehaviour display;
    [Tooltip("Retries, one second apart, while the owner's glove is not available yet. Default 30.")]
    public int gloveSearchRetries = 30;

    // Synced (and kept by PlayerObject persistence when its template has it): the owner's choice
    // per glove type. Written only by the owner, sent only on change.
    [UdonSynced, HideInInspector] public int[] skinIndices = new int[GloveBehaviour.MaxTypes];
    [UdonSynced, HideInInspector] public bool[] customSkins = new bool[GloveBehaviour.MaxTypes];
    [UdonSynced, HideInInspector] public VRCUrl[] customSkinUrls;

    // Read as fields by the display settings (custom skin budget) and the menu.
    [HideInInspector] public bool customLoaded;
    [HideInInspector] public bool ownedLocally;
    [HideInInspector] public int shownStamp;
    [HideInInspector] public int status;
    [HideInInspector] public string statusMessage = "";
    // Told (_OnAppearanceChanged) when the status or the choice changes (the menu's glove page).
    [HideInInspector] public GloveStylePageBehaviour listener;

    private bool _initialized;
    private int _retriesLeft;
    private bool _retryScheduled;
    private VRCImageDownloader _downloader;
    private Texture2D _customTexture;
    private string _loadedUrl = "";
    private string _loadingUrl = "";
    private int _loadingType;
    // The scene's one place where images wait for their turn (ImageQueueBehaviour, not visible from here). Null = none.
    private UdonBehaviour _imageQueue;
    private string _failedUrl = "";
    // Dropped by the budget: not loaded again until the glove is shown again.
    private bool _dropped;
    private GameObject _renderersOf;
    private Renderer[] _renderers;
    private MaterialPropertyBlock _block;
    private Texture _pendingTexture;
    private Texture _appliedTexture;
    private bool _textureApplied;

#if VVBC_PROFILING
    private void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        Initialize();
    }

    private void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        _retriesLeft = gloveSearchRetries;
        EnsureArrays();
        RefreshOwner();
        if (display == null)
        {
            GameObject found = GameObject.Find(GloveDisplaySettingsBehaviour.SettingsName);
            if (found != null) display = found.GetComponent<GloveDisplaySettingsBehaviour>();
        }
        GameObject queue = GameObject.Find("VVBCImageQueue");
        if (queue != null) _imageQueue = (UdonBehaviour)queue.GetComponent(typeof(UdonBehaviour));
        BindGlove();
    }

    // Received or restored arrays may be missing or short.
    private void EnsureArrays()
    {
        int n = GloveBehaviour.MaxTypes;
        if (skinIndices == null || skinIndices.Length != n) skinIndices = CopyInts(skinIndices, n);
        if (customSkins == null || customSkins.Length != n) customSkins = CopyBools(customSkins, n);
        if (customSkinUrls == null || customSkinUrls.Length != n)
        {
            VRCUrl[] urls = new VRCUrl[n];
            for (int i = 0; i < n; i++) urls[i] = customSkinUrls != null && i < customSkinUrls.Length ? customSkinUrls[i] : null;
            customSkinUrls = urls;
        }
    }

    // A null VRCUrl cannot be sent: the owner fills the empty entries before each send.
    private void FillEmptyUrls()
    {
        for (int i = 0; i < customSkinUrls.Length; i++) if (customSkinUrls[i] == null) customSkinUrls[i] = VRCUrl.Empty;
    }

    private static int[] CopyInts(int[] from, int n)
    {
        int[] to = new int[n];
        if (from != null) for (int i = 0; i < n && i < from.Length; i++) to[i] = from[i];
        return to;
    }

    private static bool[] CopyBools(bool[] from, int n)
    {
        bool[] to = new bool[n];
        if (from != null) for (int i = 0; i < n && i < from.Length; i++) to[i] = from[i];
        return to;
    }

    private void RefreshOwner()
    {
        VRCPlayerApi owner = Networking.GetOwner(gameObject);
        ownedLocally = Utilities.IsValid(owner) && owner.isLocal;
    }

    // ---- The owner's glove ----

    private void BindGlove()
    {
        if (glove == null) glove = FindGlove();
        if (glove == null)
        {
            if (!_retryScheduled && _retriesLeft-- > 0)
            {
                _retryScheduled = true;
                SendCustomEventDelayedSeconds(nameof(_RetryGlove), 1f);
            }
            return;
        }
        glove.appearance = this;
        Refresh();
    }

#if VVBC_PROFILING
    public void _RetryGlove() { double vvbcStart = VvbcBegin(false); VvbcBodyU_RetryGlove(); VvbcEnd(vvbcStart); } private void VvbcBodyU_RetryGlove() { _retryScheduled = false; BindGlove(); }
#else
    public void _RetryGlove() { _retryScheduled = false; BindGlove(); }
#endif

    private GloveBehaviour FindGlove()
    {
        VRCPlayerApi owner = Networking.GetOwner(gameObject);
        if (!Utilities.IsValid(owner)) return null;
        GameObject[] objects = Networking.GetPlayerObjects(owner);
        if (objects == null) return null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            GloveBehaviour candidate = objects[i].GetComponentInChildren<GloveBehaviour>(true);
            if (candidate != null) return candidate;
        }
        return null;
    }

    // ---- Choices (owner) ----

    public int SkinCount(int type)
    {
        if (type < 0 || type >= skinCounts.Length) return 0;
        int count = skinCounts[type];
        int start = type < skinStarts.Length ? skinStarts[type] : 0;
        if (count < 0 || start < 0) return 0;
        if (start + count > skinTextures.Length) count = skinTextures.Length - start;
        return count < 0 ? 0 : count;
    }

    public string SkinName(int type, int index)
    {
        int at = SkinAt(type, index);
        if (at >= 0 && at < skinNames.Length && !string.IsNullOrEmpty(skinNames[at])) return skinNames[at];
        return "Skin " + (index + 1);
    }

    public Texture SkinTexture(int type, int index)
    {
        int at = SkinAt(type, index);
        return at >= 0 ? skinTextures[at] : null;
    }

    private int SkinAt(int type, int index)
    {
        if (index < 0 || index >= SkinCount(type)) return -1;
        return (type < skinStarts.Length ? skinStarts[type] : 0) + index;
    }

    public int SkinIndexOf(int type)
    {
        if (type < 0 || type >= skinIndices.Length) return 0;
        int index = skinIndices[type];
        return index >= 0 && index < SkinCount(type) ? index : 0;
    }

    public bool CustomChosen(int type) { return type >= 0 && type < customSkins.Length && customSkins[type] && HasUrl(type); }

    public bool HasUrl(int type) { return UrlText(type).Length > 0; }

    public string UrlText(int type)
    {
        if (customSkinUrls == null || type < 0 || type >= customSkinUrls.Length || customSkinUrls[type] == null) return "";
        string text = customSkinUrls[type].Get();
        return text == null ? "" : text;
    }

    // A preset skin of a type (turns the custom skin of that type off).
    public bool SelectSkin(int type, int index)
    {
        Initialize();
        if (!ownedLocally || type < 0 || type >= GloveBehaviour.MaxTypes) return false;
        if (index < 0 || (index >= SkinCount(type) && index != 0)) return false;
        skinIndices[type] = index;
        customSkins[type] = false;
        Send();
        return true;
    }

    // The custom image of a type, from the menu's URL field; an empty URL turns it off.
    public bool SetCustomUrl(int type, VRCUrl url)
    {
        Initialize();
        if (!ownedLocally || type < 0 || type >= GloveBehaviour.MaxTypes) return false;
        customSkinUrls[type] = url;
        customSkins[type] = HasUrl(type);
        _failedUrl = "";
        Send();
        return true;
    }

    public bool UseCustom(int type, bool on)
    {
        Initialize();
        if (!ownedLocally || type < 0 || type >= GloveBehaviour.MaxTypes) return false;
        if (on && !HasUrl(type)) return false;
        customSkins[type] = on;
        _failedUrl = "";
        Send();
        return true;
    }

    private void Send()
    {
        FillEmptyUrls();
        RequestSerialization();
        Refresh();
        Notify();
    }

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
        Initialize();
        EnsureArrays();
        Refresh();
        Notify();
    }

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
        RefreshOwner();
    }

    // Persisted values arrive for the local player before this (PlayerObject persistence).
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
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        Initialize();
        EnsureArrays();
        Refresh();
        Notify();
    }

    // ---- Presentation (every client) ----

    // The glove shows another visual or type, or the display settings changed.
    public void _OnGloveVisualChanged()
    {
        Initialize();
        Refresh();
        Notify();
    }

    // Custom skins are wanted for the type: chosen by the owner, and shown here (others' only
    // when this client shows others' custom skins).
    public bool CustomWanted(int type)
    {
        if (!CustomChosen(type)) return false;
        return ownedLocally || display == null || !display.hideOthersCustomSkins;
    }

    private void Refresh()
    {
        if (glove == null) return;
        GameObject shown = glove.shownVisual;
        int type = glove.shownType;
        if (shown != _renderersOf)
        {
            _renderersOf = shown;
            _renderers = shown != null ? shown.GetComponentsInChildren<Renderer>(true) : null;
            _textureApplied = false;
            if (shown != null)
            {
                _dropped = false;
                shownStamp = display != null ? display.NextUseStamp() : shownStamp + 1;
            }
        }
        // Hidden or not worn: nothing is drawn and nothing is downloaded.
        if (shown == null) return;
        Texture texture = null;
        bool custom = CustomWanted(type);
        if (custom)
        {
            string url = UrlText(type);
            if (customLoaded && url == _loadedUrl) texture = _customTexture;
            else if (!_dropped && url != _loadingUrl && url != _failedUrl) StartDownload(type, url);
        }
        if (texture == null) texture = SkinTexture(type, SkinIndexOf(type));
        _pendingTexture = texture;
        if (!_textureApplied || _appliedTexture != texture) _ApplyTexture();
        if (!custom && status != StatusNone && status != StatusLoading) SetStatus(StatusNone, "");
    }

    // Writes the texture to the shown visual's renderers (null = the material's own). Holds only
    // its loop counter.
    public void _ApplyTexture()
    {
        if (_renderers == null) return;
        if (_block == null) _block = new MaterialPropertyBlock();
        _block.Clear();
        if (_pendingTexture != null) _block.SetTexture(textureProperty, _pendingTexture);
        for (int i = 0; i < _renderers.Length; i++) if (_renderers[i] != null) _renderers[i].SetPropertyBlock(_block);
        _appliedTexture = _pendingTexture;
        _textureApplied = true;
    }

    // ---- Downloads ----

    // One image at a time per glove; a new download drops the previous image (Dispose frees it). It starts when
    // the image queue says so, after the pictures of the players (docs/development/player-profile.md#loading).
    private void StartDownload(int type, string url)
    {
        ReleaseDownload();
        _loadingUrl = url;
        _loadingType = type;
        if (_imageQueue != null) AskQueue("_Ask");
        else Download();
        SetStatus(StatusLoading, "");
    }

    // Kept small: the queue runs on the spot. 4 = ImageQueueBehaviour.RankGlove.
    public void AskQueue(string what)
    {
        _imageQueue.SetProgramVariable("askBy", (UdonBehaviour)(Component)this);
        _imageQueue.SetProgramVariable("askRank", 4);
        _imageQueue.SendCustomEvent(what);
    }

#if VVBC_PROFILING
    public void _OnImageTurn() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnImageTurn(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnImageTurn()
#else
    public void _OnImageTurn()
#endif
    {
        if (_loadingUrl.Length > 0) Download();
        else AskQueue("_Leave");
    }

    private void Download()
    {
        _downloader = new VRCImageDownloader();
        TextureInfo info = new TextureInfo();
        info.GenerateMipMaps = true;
        _downloader.DownloadImage(customSkinUrls[_loadingType], null, (IUdonEventReceiver)this, info);
    }

    private void ReleaseDownload()
    {
        if (_loadingUrl.Length > 0 && _imageQueue != null) AskQueue("_Leave");
        if (_downloader != null) _downloader.Dispose();
        _downloader = null;
        _customTexture = null;
        customLoaded = false;
        _loadedUrl = "";
        _loadingUrl = "";
    }

#if VVBC_PROFILING
    public override void OnImageLoadSuccess(IVRCImageDownload result)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnImageLoadSuccess(result);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnImageLoadSuccess(IVRCImageDownload result)
#else
    public override void OnImageLoadSuccess(IVRCImageDownload result)
#endif
    {
        string url = result.Url != null ? result.Url.Get() : "";
        if (url != _loadingUrl) return;
        _customTexture = result.Result;
        _loadedUrl = url;
        _loadingUrl = "";
        if (_imageQueue != null) AskQueue("_Leave");
        customLoaded = _customTexture != null;
        SetStatus(customLoaded ? StatusLoaded : StatusFailed, "");
        if (customLoaded && display != null) display.NoteCustomSkinLoaded(this);
        Refresh();
    }

#if VVBC_PROFILING
    public override void OnImageLoadError(IVRCImageDownload result)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnImageLoadError(result);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnImageLoadError(IVRCImageDownload result)
#else
    public override void OnImageLoadError(IVRCImageDownload result)
#endif
    {
        string url = result.Url != null ? result.Url.Get() : "";
        if (url != _loadingUrl) return;
        _failedUrl = url;
        ReleaseDownload();
        bool blocked = result.Error == VRCImageDownloadError.AccessDenied;
        SetStatus(blocked ? StatusBlocked : StatusFailed, result.ErrorMessage);
        Refresh();
    }

    // The display settings' budget drops this image; the preset skin is shown until the glove is
    // shown again.
    public void _EvictCustomSkin()
    {
        ReleaseDownload();
        _dropped = true;
        SetStatus(StatusDropped, "");
        Refresh();
    }

    private void SetStatus(int value, string message)
    {
        if (status == value && statusMessage == message) return;
        status = value;
        statusMessage = message == null ? "" : message;
        Notify();
    }

    private void Notify()
    {
        if (listener != null && ownedLocally) listener._OnAppearanceChanged();
    }
}
