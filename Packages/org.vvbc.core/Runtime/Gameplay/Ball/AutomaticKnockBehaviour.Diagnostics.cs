using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;

// Diagnostic log lines of the knock (docs/development/diagnostic-logging.md, `knock`): what each
// client received, applied, played and launched, so the Owner's and the other clients' logs show
// where the knocker, its swing or its hit sound stopped. Always on, one line per event (never per
// frame), and only after Start (tests do not run Start, so they never read the clocks here).
public partial class AutomaticKnockBehaviour
{
    // The display last written to the log (-1 none yet), so a repeated refresh writes nothing.
    private int _diagShown = -1, _diagModelActive = -1;

    // The same events for the play record (PlayRecordEvents), read by PlayRecordBehaviour only when
    // an umpire asks. Local times (Time.timeAsDouble).
    [HideInInspector] public double[] recordSeen;
    [HideInInspector] public int[] recordData;
    [HideInInspector] public int recordCount;

    private void Record(int kind, int actor, int number, int value)
    {
        if (recordSeen == null || recordSeen.Length == 0)
        {
            recordSeen = new double[PlayRecordEvents.Capacity];
            recordData = new int[PlayRecordEvents.Capacity * PlayRecordEvents.Stride];
        }
        int at = recordCount % PlayRecordEvents.Capacity;
        recordSeen[at] = Time.timeAsDouble;
        int data = at * PlayRecordEvents.Stride;
        recordData[data] = kind;
        recordData[data + 1] = actor;
        recordData[data + 2] = number;
        recordData[data + 3] = value;
        recordCount++;
    }

    // The envelope up to and including "obs"; the caller appends its fields and the closing brace.
    private string KnockEvt(string ev)
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        return "[VVBC-EVT] {\"fmt\":1,\"comp\":\"knock\",\"ev\":\"" + ev + "\",\"sv\":1,\"rt\":" +
            KnockFixed(Time.realtimeSinceStartupAsDouble) + ",\"st\":" + KnockFixed(Networking.GetServerTimeInSeconds()) +
            ",\"obs\":" + (Utilities.IsValid(local) ? local.playerId : 0);
    }

    // The Owner this client sees (0 none).
    private int KnockOwnerId()
    {
        VRCPlayerApi owner = Networking.GetOwner(gameObject);
        return Utilities.IsValid(owner) ? owner.playerId : 0;
    }

    private static string KnockBool(bool value) { return value ? "true" : "false"; }

    // Culture-independent fixed point with three decimals.
    private static string KnockFixed(double value)
    {
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * 1000.0 + 0.5);
        long whole = scaled / 1000L;
        string fraction = ((int)(scaled - whole * 1000L)).ToString();
        while (fraction.Length < 3) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }

    private static string KnockVector(Vector3 v)
    {
        return "[" + KnockFixed(v.x) + "," + KnockFixed(v.y) + "," + KnockFixed(v.z) + "]";
    }

    // 1 active, 0 inactive, -1 no batter model.
    private int ModelActive()
    {
        if (batterModel == null) return -1;
        return batterModel.activeSelf ? 1 : 0;
    }

    // Start: the references this client runs with and the display it starts from.
    private void LogKnockStart()
    {
        Debug.Log(KnockEvt("knock.start") + ",\"owner\":" + KnockOwnerId() + ",\"shown\":" + KnockBool(_shown) +
            ",\"model\":" + ModelActive() + ",\"animator\":" + KnockBool(batterAnimator != null) +
            ",\"swingState\":\"" + (swingState != null ? swingState : "") + "\",\"sound\":" + KnockBool(playHitSound) + "}");
    }

    // OnOwnershipTransferred: the new Owner as reported, and what this client held when it came.
    private void LogKnockOwner(int to, bool awaiting, int ops)
    {
        if (!_initialized) return;
        Record(PlayRecordEvents.KnockOwner, to, _appliedShotId, IsController() ? 1 : 0);
        Debug.Log(KnockEvt("knock.owner") + ",\"to\":" + to + ",\"owner\":" + KnockOwnerId() +
            ",\"mine\":" + KnockBool(IsController()) + ",\"stateKnown\":" + KnockBool(_stateKnown) +
            ",\"awaiting\":" + KnockBool(awaiting) + ",\"ops\":" + ops + ",\"applied\":" + _appliedShotId + "}");
    }

    // A non-Owner edit: SetOwner (state in hand), AskState (first resend request), Waiting (already
    // asking), AskAgain (a retry of the request) or GiveUp (no state came; the edits are dropped).
    private void LogKnockRequest(string action)
    {
        if (!_initialized) return;
        Debug.Log(KnockEvt("knock.request") + ",\"action\":\"" + action + "\",\"owner\":" + KnockOwnerId() +
            ",\"ops\":" + _opCount + ",\"asks\":" + _stateRequests + "}");
    }

    // ResendState received: Sent (requested a send), NotOwner or NoState.
    private void LogKnockResend(string result)
    {
        if (!_initialized) return;
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        Debug.Log(KnockEvt("knock.resend") + ",\"by\":" + (Utilities.IsValid(caller) ? caller.playerId : 0) +
            ",\"result\":\"" + result + "\",\"owner\":" + KnockOwnerId() + "}");
    }

    // OnPostSerialization: what left this client. commit: the send confirmed a reservation.
    private void LogKnockSend(bool success, int bytes, bool commit)
    {
        if (!_initialized) return;
        Record(PlayRecordEvents.KnockSend, KnockOwnerId(), _shotId, (success ? 1 : 0) | (commit ? 2 : 0));
        Debug.Log(KnockEvt("knock.send") + ",\"success\":" + KnockBool(success) + ",\"bytes\":" + bytes +
            ",\"owner\":" + KnockOwnerId() + ",\"mine\":" + KnockBool(IsController()) + ",\"shown\":" + KnockBool(_shown) +
            ",\"running\":" + KnockBool(_running) + ",\"shot\":" + _shotId + ",\"launchIn\":" +
            KnockFixed(ServerDelta(_launchTime, ServerNow())) + ",\"cancelled\":" + KnockBool(_shotCancelled) +
            ",\"commit\":" + KnockBool(commit) + ",\"retries\":" + _serializationRetries + "}");
    }

    // OnDeserialization: the synced state as it arrived. launchIn: seconds from now to the synced
    // launch (negative: it arrived late). accepted: a new shot was taken from it.
    private void LogKnockState(bool firstState, bool accepted)
    {
        if (!_initialized) return;
        Record(PlayRecordEvents.KnockState, KnockOwnerId(), _shotId, (_shown ? 1 : 0) | (_running ? 2 : 0) | (_shotCancelled ? 4 : 0) |
            (accepted ? 8 : 0) | (firstState ? 16 : 0));
        Debug.Log(KnockEvt("knock.state") + ",\"owner\":" + KnockOwnerId() + ",\"mine\":" + KnockBool(IsController()) +
            ",\"first\":" + KnockBool(firstState) + ",\"shown\":" + KnockBool(_shown) + ",\"running\":" + KnockBool(_running) +
            ",\"shot\":" + _shotId + ",\"launchIn\":" + KnockFixed(ServerDelta(_launchTime, ServerNow())) +
            ",\"cancelled\":" + KnockBool(_shotCancelled) + ",\"accepted\":" + KnockBool(accepted) +
            ",\"applied\":" + _appliedShotId + "}");
    }

    // RefreshPresentation: the batter model after the display was applied, once per change.
    private void LogKnockDisplay()
    {
        if (!_initialized) return;
        int shown = _shown ? 1 : 0;
        int active = ModelActive();
        if (shown == _diagShown && active == _diagModelActive) return;
        _diagShown = shown;
        _diagModelActive = active;
        Record(PlayRecordEvents.KnockDisplay, 0, _appliedShotId, shown | (active == 1 ? 2 : 0));
        bool inHierarchy = batterModel != null && batterModel.activeInHierarchy;
        Vector3 position = batterModel != null ? batterModel.transform.position : Vector3.zero;
        Debug.Log(KnockEvt("knock.display") + ",\"shown\":" + KnockBool(_shown) + ",\"model\":" + active +
            ",\"inHierarchy\":" + KnockBool(inHierarchy) + ",\"pos\":" + KnockVector(position) +
            ",\"owner\":" + KnockOwnerId() + "}");
    }

    // _OnSwingDue's decision: Played, TooLate (joined past swingSeconds), AnimatorInactive or
    // Cancelled. late: seconds after the swing's start.
    private void LogKnockSwing(string result, float late)
    {
        if (!_initialized) return;
        Record(PlayRecordEvents.KnockSwing, 0, _appliedShotId, result == "Played" ? PlayRecordEvents.KnockPlayed :
            result == "TooLate" ? PlayRecordEvents.KnockLate : PlayRecordEvents.KnockInactive);
        bool animatorActive = batterAnimator != null && batterAnimator.isActiveAndEnabled;
        Debug.Log(KnockEvt("knock.swing") + ",\"shot\":" + _appliedShotId + ",\"result\":\"" + result +
            "\",\"late\":" + KnockFixed(late) + ",\"animatorActive\":" + KnockBool(animatorActive) +
            ",\"model\":" + ModelActive() + "}");
    }

    // TryLaunch's decision: Local (launched here), TooLate (past maximumLocalLaunchLateness; the
    // Ball's Hit snapshot shows the flight) or BallRefused (LaunchKnockLocal said no). sound: Played,
    // Off, NotLaunched or TooLate (past the Ball's maximumHitAudioAge).
    private void LogKnockLaunch(string result, string sound, float late)
    {
        if (!_initialized) return;
        Record(PlayRecordEvents.KnockLaunch, 0, _appliedShotId, result == "Local" ? PlayRecordEvents.KnockPlayed :
            result == "TooLate" ? PlayRecordEvents.KnockLate : PlayRecordEvents.KnockRefused);
        Debug.Log(KnockEvt("knock.launch") + ",\"shot\":" + _appliedShotId + ",\"result\":\"" + result +
            "\",\"sound\":\"" + sound + "\",\"late\":" + KnockFixed(late) + ",\"owner\":" + KnockOwnerId() +
            ",\"mine\":" + KnockBool(IsController()) + "}");
    }
}
