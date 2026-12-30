using Tsukimi;
using UnityEngine;
using VRC.SDK3.Image;

public partial class PlayerPicturesBehaviour
{
    [TsukimiTest]
    public void AnAddressStartsWithHttpsAndHasAHost()
    {
        Assert.IsTrue(CheckFormat("https://i.imgur.com/a.png"));
        Assert.IsTrue(CheckFormat("HTTPS://i.imgur.com/a.png"));
        Assert.IsFalse(CheckFormat("http://i.imgur.com/a.png"));
        Assert.IsFalse(CheckFormat("https://"));
        Assert.IsFalse(CheckFormat("https://localhost/a.png"));
        Assert.IsFalse(CheckFormat("https://i.imgur.com/a b.png"));
        Assert.IsFalse(CheckFormat(""));
        Assert.IsFalse(CheckFormat(null));
    }

    [TsukimiTest]
    public void OnlyVRChatsOwnHostsAreListed()
    {
        Assert.IsTrue(HostListed("https://i.imgur.com/a.png"));
        Assert.IsTrue(HostListed("https://I.IMGUR.com/a.png"));
        Assert.IsTrue(HostListed("https://someone.github.io/a.png"));
        Assert.IsFalse(HostListed("https://imgur.com/a"), "the page, not the picture");
        Assert.IsFalse(HostListed("https://cdn.discordapp.com/a.png"));
        Assert.IsFalse(HostListed("https://i.imgur.com.example.com/a.png"));
    }

    [TsukimiTest]
    public void SwitchedOffNoPictureIsHandedOut()
    {
        SetShown(false);
        Assert.IsFalse(shown);
        Assert.IsNull(PictureOf(1));
        SetShown(true);
        Assert.IsTrue(shown);
    }

    [TsukimiTest]
    public void ErrorsAreToldApart()
    {
        Assert.AreEqual(CheckBlocked, CheckOf(VRCImageDownloadError.AccessDenied));
        Assert.AreEqual(CheckNotPicture, CheckOf(VRCImageDownloadError.InvalidImage));
        Assert.AreEqual(CheckBadFormat, CheckOf(VRCImageDownloadError.InvalidURL));
        Assert.AreEqual(CheckFailed, CheckOf(VRCImageDownloadError.DownloadError));
        Assert.AreEqual(CheckFailed, CheckOf(VRCImageDownloadError.TooManyRequests));
    }

    [TsukimiTest]
    public void OnlyWhatCouldNotBeFetchedIsTriedAgainOnce()
    {
        _loading = 0;
        Failed(VRCImageDownloadError.DownloadError);
        Assert.AreEqual(StateRetry, _states[0]);
        Failed(VRCImageDownloadError.DownloadError);
        Assert.AreEqual(StateFailed, _states[0], "once");
        _loading = 1;
        Failed(VRCImageDownloadError.AccessDenied);
        Assert.AreEqual(StateFailed, _states[1], "asking again would not help");
        _loading = Nobody;
    }

    [TsukimiTest]
    public void NothingCanBePublishedUnchecked()
    {
        Assert.AreEqual(CheckRestoring, checkState);
        CancelCheck();
        Assert.AreEqual(CheckRestoring, checkState, "nothing before the saved picture arrived");
        Assert.IsFalse(Publish());
        Assert.IsFalse(RemovePicture());
        Assert.AreEqual(OwnNone, OwnState());
        Assert.IsNull(PictureOf(1));
        Assert.IsNull(PictureOf(0));
    }

    [TsukimiTest]
    public void TheCheckGoesFirstAndNothingLoadsWhileOff()
    {
        Assert.AreEqual(-1, FindBest(0f));
        checkState = CheckQueued;
        Assert.AreEqual(ImageQueueBehaviour.RankPreview, FindBest(0f));
        Assert.AreEqual(Preview, _best);
        shown = false;
        Assert.AreEqual(ImageQueueBehaviour.RankPreview, FindBest(0f), "a check works while the pictures are off");
        checkState = CheckIdle;
        Assert.AreEqual(-1, FindBest(0f));
    }

    [TsukimiTest]
    public void ThePictureNotUsedForTheLongestGoes()
    {
        _pictureOf = new int[] { 4, 5, 6 };
        _usedAt = new int[] { 9, 3, 7 };
        Assert.AreEqual(1, SlotToTake());
        _pictureOf[2] = Nobody;
        Assert.AreEqual(2, SlotToTake(), "a free one first");
    }
}
