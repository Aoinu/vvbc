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

    void Start()
    {
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (teamNames != null) teamNames.AddChangeListener(self);
        if (match != null) match.AddChangeListener(self);
    }

    public void _OnPageShown() { _shown = true; Draw(); }
    public void _OnPageHidden() { _shown = false; }
    public void _OnTeamNamesChanged() { Draw(); }
    public void _OnMatchChanged() { if (_shown) DrawInputs(IsUmpire()); }
    public void _OnTextsChanged() { Draw(); }

    private bool IsUmpire() { return match != null && match.IsMatchReady() && match.IsLocalUmpire(); }

    public void _NameEdited0() { NameEdited(0); }
    public void _NameEdited1() { NameEdited(1); }
    public void _LogoEdited0() { LogoEdited(0); }
    public void _LogoEdited1() { LogoEdited(1); }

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
            string link = url.Get();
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
            VRCUrl url = teamNames != null ? teamNames.GetTeamLogo(team) : VRCUrl.Empty;
            if (!field.isFocused && field.GetUrl().Get() != url.Get()) field.SetUrl(url);
        }
    }

    // One picture per team: a new one frees the one before.
    private void LoadLogo(int team, VRCUrl url)
    {
        if (_downloaders[team] != null) _downloaders[team].Dispose();
        _downloaders[team] = null;
        if (logoImages[team] != null) logoImages[team].enabled = false;
        if (_urls[team].Length == 0)
        {
            ShowText(team, texts[TextNone]);
            return;
        }
        ShowText(team, texts[TextLoading]);
        TextureInfo info = new TextureInfo();
        info.GenerateMipMaps = true;
        VRCImageDownloader downloader = new VRCImageDownloader();
        _downloaders[team] = downloader;
        downloader.DownloadImage(url, null, (IUdonEventReceiver)this, info);
    }

    private void ShowText(int team, string text)
    {
        if (logoTexts[team] != null) logoTexts[team].text = text;
    }

    public override void OnImageLoadSuccess(IVRCImageDownload result)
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
    }

    public override void OnImageLoadError(IVRCImageDownload result)
    {
        string link = result.Url.Get();
        string reason = texts[result.Error == VRCImageDownloadError.AccessDenied ? TextBlocked : TextFailed];
        for (int team = 0; team < Teams; team++) if (_urls[team] == link) ShowText(team, reason);
    }
}
