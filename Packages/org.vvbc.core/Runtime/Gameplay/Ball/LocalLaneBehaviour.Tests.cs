using Tsukimi;
using UnityEngine;
using VRC.Udon;

public partial class LocalLaneBehaviour
{
    [TsukimiTest]
    public void TheLaneStartsOffWithPitchingHeld()
    {
        Mimic.Join();
        // No parts: the machine reads the server time; its own tests cover Suspend and Resume.
        partsPrefab = null;
        pitcher = null;
        settingsPage = null;
        Start();
        Assert.AreEqual(StateOff, State());
        Assert.IsFalse(_machineActive, "the machine starts put away");
        Assert.IsTrue(IsPitchingHeld(), "the mound waits for Pitching");
        Assert.IsTrue(IsPracticeMode());
        Assert.IsFalse(IsMatchMode());
    }

    [TsukimiTest]
    public void EachSwitchTurnsItsStateOnAndBackOff()
    {
        Mimic.Join();
        // No parts: the machine reads the server time; its own tests cover Suspend and Resume.
        partsPrefab = null;
        pitcher = null;
        settingsPage = null;
        Start();
        RequestState(StateBatting);
        Assert.AreEqual(StateBatting, State());
        Assert.IsTrue(IsPitchingHeld());
        RequestState(StateBatting);
        Assert.AreEqual(StateOff, State(), "the same switch again ends the practice");
        RequestState(StatePitching);
        Assert.AreEqual(StatePitching, State());
        Assert.IsFalse(IsPitchingHeld(), "the mound pitches only in Pitching");
        RequestState(StateBatting);
        Assert.AreEqual(StateBatting, State(), "the other switch moves straight over");
        Assert.IsTrue(IsPitchingHeld());
    }

    [TsukimiTest]
    public void OnlyTheTwoPracticesCanBeRequested()
    {
        Mimic.Join();
        // No parts: the machine reads the server time; its own tests cover Suspend and Resume.
        partsPrefab = null;
        pitcher = null;
        settingsPage = null;
        Start();
        RequestState(StateBatting);
        RequestState(StateOff);
        Assert.AreEqual(StateBatting, State(), "Off is reached through the switch that is on");
        RequestState(7);
        RequestState(-1);
        Assert.AreEqual(StateBatting, State());
    }

    [TsukimiTest]
    public void TheMachineIsOutOnlyInBatting()
    {
        Mimic.Join();
        // No parts: the machine reads the server time; its own tests cover Suspend and Resume.
        partsPrefab = null;
        pitcher = null;
        settingsPage = null;
        Start();
        RequestState(StatePitching);
        Assert.IsFalse(_machineActive);
        RequestState(StateBatting);
        Assert.IsTrue(_machineActive);
        RequestState(StatePitching);
        Assert.IsFalse(_machineActive, "leaving Batting puts the machine away");
        RequestState(StatePitching);
        Assert.IsFalse(_machineActive, "Pitching -> Off leaves it away");
    }

    [TsukimiTest]
    public void APitchingHeldListenerIsKeptOnce()
    {
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        RegisterPitchingHeldListener(self);
        RegisterPitchingHeldListener(self);
        RegisterPitchingHeldListener(null);
        Assert.AreEqual(1, _heldListeners.Length);
    }

    [TsukimiTest]
    public void AFeedbackIsWiredOnlyWithTheMenuConnected()
    {
        // A scene without the menu, and a lane without parts: nothing is written.
        feedback = null;
        battingInfoPage = (UdonBehaviour)(Component)this;
        battingPanelSettings = (UdonBehaviour)(Component)this;
        _WireFeedback();
        Assert.IsTrue(feedback == null);
        feedback = (UdonBehaviour)(Component)this;
        battingInfoPage = null;
        battingPanelSettings = null;
        _WireFeedback();
        Assert.IsTrue(battingInfoPage == null);
        Assert.IsTrue(battingPanelSettings == null);
    }

    [TsukimiTest]
    public void NobodyStandsInTheBatterBoxWithoutAPlate()
    {
        Mimic.Join();
        homePlate = null;
        Assert.IsFalse(IsLocalInBatterBox());
    }

    [TsukimiTest]
    public void ALaneMadeOnRequestWaitsForIt()
    {
        Mimic.Join();
        partsPrefab = null;
        pitcher = null;
        settingsPage = null;
        createOnRequest = true;
        Start();
        Assert.IsFalse(_started, "nothing is made at Start");
        RequestState(StateBatting);
        Assert.IsFalse(_machineActive);
        RequestState(StateBatting);
        _EnsureParts();
        Assert.IsTrue(_started);
        Assert.AreEqual(StateOff, State());
        RequestState(StateBatting);
        Assert.IsTrue(_machineActive);
        _EnsureParts();
        Assert.IsTrue(_machineActive, "made once: a second request changes nothing");
    }
}
