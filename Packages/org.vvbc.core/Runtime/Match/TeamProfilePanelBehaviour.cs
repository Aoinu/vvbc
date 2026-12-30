using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDK3.Image;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;

// The names and logos of both teams on the menu's Match settings (docs/development/umpire-console.md#team-names):
// the umpire types a name or an image URL, everyone else reads them. The names and URLs themselves are
// MatchTeamMetadataBehaviour's; each client loads the pictures for itself, only while the page is shown.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class TeamProfilePanelBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "TeamProfilePanelBehaviour", "none" };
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
    private const int Teams = 2;

    [Tooltip("The synced names and logos (MatchTeamMetadataBehaviour on the MatchManager).")]
    public MatchTeamMetadataBehaviour teamNames;
    [Tooltip("Says who the umpire is.")]
    public MatchControllerBehaviour match;

    [Header("Away, Home (set by the prefab)")]
    public TMP_InputField[] nameInputs = new TMP_InputField[Teams];
    public VRCUrlInputField[] logoInputs = new VRCUrlInputField[Teams];
    public RawImage[] logoImages = new RawImage[Teams];
    [Tooltip("In the logo's place without a picture: none, loading, or why there is none.")]
    public TextMeshProUGUI[] logoTexts = new TextMeshProUGUI[Teams];

    private bool _shown;
    private VRCImageDownloader[] _downloaders = new VRCImageDownloader[Teams];
    // The URL each team's picture or text belongs to ("" none).
    private string[] _urls = { "", "" };
    // The logos still to load, in the scene's one place where images wait for their turn
    // (ImageQueueBehaviour, not visible from here). Null = none.
    private VRCUrl[] _wanted = new VRCUrl[Teams];
    private UdonBehaviour _imageQueue;
    // The team whose logo is being downloaded, -1 = none.
    private int _loading = -1;

    void Start()
    {
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (teamNames != null) teamNames.AddChangeListener(self);
        if (match != null) match.AddChangeListener(self);
        GameObject queue = GameObject.Find("VVBCImageQueue");
        if (queue != null) _imageQueue = (UdonBehaviour)queue.GetComponent(typeof(UdonBehaviour));
    }

#if VVBC_PROFILING
    public void _OnPageShown() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnPageShown(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnPageShown() { _shown = true; Draw(); }
#else
    public void _OnPageShown() { _shown = true; Draw(); }
#endif
#if VVBC_PROFILING
    public void _OnPageHidden() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnPageHidden(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnPageHidden() { _shown = false; }
#else
    public void _OnPageHidden() { _shown = false; }
#endif
#if VVBC_PROFILING
    public void _OnTeamNamesChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnTeamNamesChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnTeamNamesChanged() { Draw(); }
#else
    public void _OnTeamNamesChanged() { Draw(); }
#endif
#if VVBC_PROFILING
    public void _OnMatchChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnMatchChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnMatchChanged() { if (_shown) DrawInputs(IsUmpire()); }
#else
    public void _OnMatchChanged() { if (_shown) DrawInputs(IsUmpire()); }
#endif
#if VVBC_PROFILING
    public void _OnTextsChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnTextsChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnTextsChanged() { Draw(); }
#else
    public void _OnTextsChanged() { Draw(); }
#endif

    private bool IsUmpire() { return match != null && match.IsMatchReady() && match.IsLocalUmpire(); }

#if VVBC_PROFILING
    public void _NameEdited0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_NameEdited0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_NameEdited0() { NameEdited(0); }
#else
    public void _NameEdited0() { NameEdited(0); }
#endif
#if VVBC_PROFILING
    public void _NameEdited1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_NameEdited1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_NameEdited1() { NameEdited(1); }
#else
    public void _NameEdited1() { NameEdited(1); }
#endif
#if VVBC_PROFILING
    public void _LogoEdited0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_LogoEdited0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_LogoEdited0() { LogoEdited(0); }
#else
    public void _LogoEdited0() { LogoEdited(0); }
#endif
#if VVBC_PROFILING
    public void _LogoEdited1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_LogoEdited1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_LogoEdited1() { LogoEdited(1); }
#else
    public void _LogoEdited1() { LogoEdited(1); }
#endif

    // The end of an entry: the request, or the field back to what is synced.
    private void NameEdited(int team)
    {
        if (IsUmpire() && teamNames != null && nameInputs[team] != null) teamNames.SubmitName(team, nameInputs[team].text);
        Draw();
    }

    private void LogoEdited(int team)
    {
        if (IsUmpire() && teamNames != null && logoInputs[team] != null) teamNames.SubmitLogo(team, logoInputs[team].GetUrl());
        Draw();
    }

    private void Draw()
    {
        if (!_shown || teamNames == null) return;
        DrawInputs(IsUmpire());
        for (int team = 0; team < Teams; team++)
        {
            VRCUrl url = teamNames.GetTeamLogo(team);
            string link = url != null ? url.Get() : "";
            if (link == null) link = "";
            if (link == _urls[team])
            {
                if (link.Length == 0) ShowText(team, texts[TextNone]);
                continue;
            }
            _urls[team] = link;
            LoadLogo(team, url);
        }
    }

    private void DrawInputs(bool umpire)
    {
        for (int team = 0; team < Teams; team++)
        {
            TMP_InputField input = nameInputs[team];
            if (input != null)
            {
                input.interactable = umpire;
                string name = teamNames != null ? teamNames.GetTeamName(team) : "";
                if (!input.isFocused && input.text != name) input.text = name;
            }
            VRCUrlInputField field = logoInputs[team];
            if (field == null) continue;
            field.interactable = umpire;
            VRCUrl url = teamNames != null ? teamNames.GetTeamLogo(team) : null;
            if (url != null && !field.isFocused && field.GetUrl().Get() != url.Get()) field.SetUrl(url);
        }
    }

    // One picture per team: a new one frees the one before.
    private void LoadLogo(int team, VRCUrl url)
    {
        if (_downloaders[team] != null) _downloaders[team].Dispose();
        _downloaders[team] = null;
        _wanted[team] = null;
        bool ended = _loading == team;
        if (ended) _loading = -1;
        if (logoImages[team] != null) logoImages[team].enabled = false;
        if (_urls[team].Length == 0)
        {
            ShowText(team, texts[TextNone]);
            if (ended) EndTurn();
            return;
        }
        ShowText(team, texts[TextLoading]);
        _wanted[team] = url;
        if (_imageQueue == null) _OnImageTurn();
        else if (_loading < 0) AskQueue("_Ask");
    }

    // Kept small: the queue runs on the spot. 3 = ImageQueueBehaviour.RankLogo.
    public void AskQueue(string what)
    {
        _imageQueue.SetProgramVariable("askBy", (UdonBehaviour)(Component)this);
        _imageQueue.SetProgramVariable("askRank", 3);
        _imageQueue.SendCustomEvent(what);
    }

#if VVBC_PROFILING
    public void _OnImageTurn() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnImageTurn(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnImageTurn()
#else
    public void _OnImageTurn()
#endif
    {
        int team = _wanted[0] != null ? 0 : 1;
        VRCUrl url = _wanted[team];
        if (url == null)
        {
            if (_imageQueue != null) AskQueue("_Leave");
            return;
        }
        _wanted[team] = null;
        _loading = team;
        TextureInfo info = new TextureInfo();
        info.GenerateMipMaps = true;
        VRCImageDownloader downloader = new VRCImageDownloader();
        _downloaders[team] = downloader;
        downloader.DownloadImage(url, null, (IUdonEventReceiver)this, info);
    }

    // The turn is over: the other logo asks again.
    private void EndTurn()
    {
        _loading = -1;
        if (_imageQueue != null) AskQueue(_wanted[0] != null || _wanted[1] != null ? "_Ask" : "_Leave");
    }

    private void ShowText(int team, string text)
    {
        if (logoTexts[team] != null) logoTexts[team].text = text;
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
        string link = result.Url.Get();
        for (int team = 0; team < Teams; team++)
        {
            if (_urls[team] != link || logoImages[team] == null) continue;
            Texture2D picture = result.Result;
            logoImages[team].texture = picture;
            // The whole picture, inside a square place.
            RectTransform place = logoImages[team].rectTransform;
            float side = Mathf.Max(place.sizeDelta.x, place.sizeDelta.y), longer = Mathf.Max(picture.width, picture.height);
            place.sizeDelta = new Vector2(side * picture.width / longer, side * picture.height / longer);
            logoImages[team].enabled = true;
            ShowText(team, "");
        }
        if (_loading >= 0 && _urls[_loading] == link) EndTurn();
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
        string link = result.Url.Get();
        string reason = texts[result.Error == VRCImageDownloadError.AccessDenied ? TextBlocked : TextFailed];
        for (int team = 0; team < Teams; team++) if (_urls[team] == link) ShowText(team, reason);
        if (_loading >= 0 && _urls[_loading] == link) EndTurn();
    }
}
