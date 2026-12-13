using UnityEngine;
using VRC.SDKBase;

// Diagnostic log lines of the match (docs/development/diagnostic-logging.md, comp "match" and
// roster.snapshot). Written only after Start (Udon runs Start before any other event), so tests
// that never run Start read no clock. Local output only: nothing here is synced.
public partial class MatchControllerBehaviour
{
    private bool _evtOn;
    private int _evtLivePlay;

    private void Evt(string component, string ev, string fields)
    {
        if (!_evtOn) return;
        Debug.Log("[VVBC-EVT] {\"fmt\":1,\"comp\":\"" + component + "\",\"ev\":\"" + component + "." + ev
            + "\",\"sv\":1,\"rt\":" + EvtFixed(Time.realtimeSinceStartupAsDouble) + ",\"st\":" + EvtFixed(Networking.GetServerTimeInSeconds())
            + ",\"obs\":" + LocalId() + (fields.Length > 0 ? "," + fields : "") + "}");
    }

    // Culture-independent fixed point with three decimals.
    public static string EvtFixed(double value)
    {
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * 1000.0 + 0.5);
        long whole = scaled / 1000L;
        string fraction = ((int)(scaled - whole * 1000L)).ToString();
        while (fraction.Length < 3) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }

    public static string CommandName(int command)
    {
        switch (command)
        {
            case CommandInitialize: return "Initialize";
            case CommandStartMatch: return "StartMatch";
            case CommandEndMatch: return "EndMatch";
            case CommandStartLive: return "StartLive";
            case CommandTime: return "Time";
            case CommandForceTime: return "ForceTime";
            case CommandCorrection: return "Correction";
            case CommandRuling: return "Ruling";
            case CommandEdit: return "Edit";
        }
        return "Command" + command;
    }

    // The name of a command's result: rulings answer with PlayRules codes, Time with TimeRules
    // codes, the rest with this controller's.
    public static string ResultName(int command, int result)
    {
        if (command == CommandRuling) return RulingResultName(result);
        if (command == CommandTime)
        {
            switch (result)
            {
                case TimeRules.Accepted: return "Accepted";
                case TimeRules.RejectedNotLive: return "NotLive";
                case TimeRules.RejectedNoConfirmedHold: return "NoConfirmedHold";
                case TimeRules.RejectedHolderNotFielder: return "HolderNotFielder";
                case TimeRules.RejectedRunnerAway: return "RunnerAway";
                case TimeRules.RejectedRunnerUnknown: return "RunnerUnknown";
                case TimeRules.RejectedDenied: return "Denied";
                case TimeRules.RejectedWrongPlay: return "WrongPlay";
                case TimeRules.RejectedNotReady: return "NotReady";
            }
            return "Result" + result;
        }
        switch (result)
        {
            case Applied: return "Applied";
            case EditUnchanged: return "Unchanged";
            case RejectedNotReady: return "NotReady";
            case RejectedDenied: return "Denied";
            case RejectedStale: return "Stale";
            case RejectedLive: return "Live";
            case RejectedNotLive: return "NotLive";
            case RejectedPhase: return "Phase";
            case RejectedAttention: return "Attention";
            case RejectedInvalid: return "Invalid";
            case RejectedRoster: return "Roster";
            case RejectedNoBatter: return "NoBatter";
            case RejectedRunnerConflict: return "RunnerConflict";
            case RejectedLockTimeout: return "LockTimeout";
            case RejectedBatterChanged: return "BatterChanged";
            case RejectedRecoveryFailed: return "RecoveryFailed";
            case RejectedGeneration: return "Generation";
            case RejectedDuplicate: return "Duplicate";
            case RejectedNoPitcher: return "NoPitcher";
            case RejectedNoBatterInRow: return "NoBatterInRow";
            case RejectedBatterOnBase: return "BatterOnBase";
            case RejectedNotInOrder: return "NotInOrder";
            case RejectedFieldMode: return "FieldMode";
        }
        return "Result" + result;
    }

    public static string RulingResultName(int result)
    {
        switch (result)
        {
            case PlayRules.ResultDuplicate: return "Duplicate";
            case PlayRules.ResultEndsLive: return "EndsLive";
            case PlayRules.ResultStashed: return "Stashed";
            case PlayRules.ResultSuperseded: return "Superseded";
            case PlayRules.RejectedNotLive: return "NotLive";
            case PlayRules.RejectedWrongPlay: return "WrongPlay";
            case PlayRules.RejectedBeforePlay: return "BeforePlay";
            case PlayRules.RejectedNotAccepting: return "NotAccepting";
            case PlayRules.RejectedInvalid: return "Invalid";
            case PlayRules.RejectedUnknownRunner: return "UnknownRunner";
            case PlayRules.RejectedDenied: return "Denied";
            case PlayRules.RejectedNotReady: return "NotReady";
            case PlayRules.RejectedFull: return "Full";
            case PlayRules.RejectedContradiction: return "Contradiction";
        }
        return result > 0 ? "Applied" : "Result" + result;
    }

    public static string DeadCauseName(int cause)
    {
        switch (cause)
        {
            case PlayRules.DeadNone: return "None";
            case PlayRules.DeadTime: return "Time";
            case PlayRules.DeadForcedTime: return "ForcedTime";
            case PlayRules.DeadHitByPitch: return "HitByPitch";
            case PlayRules.DeadFoul: return "Foul";
            case PlayRules.DeadOutOfPlay: return "OutOfPlay";
            case PlayRules.DeadOther: return "Other";
            case PlayRules.DeadThreeOuts: return "ThreeOuts";
            case PlayRules.DeadHomeRun: return "HomeRun";
        }
        return "Cause" + cause;
    }

    // Owner: an immediate send made while the network is clogged (net.clogged, never held back).
    private void LogCloggedSend()
    {
        Evt("net", "clogged", "\"obj\":\"match\",\"action\":\"send\",\"play\":" + _play[PlayRules.PlayId]);
    }

    // Requester: a command sent to the Owner.
    private void LogRequest(int command, string fields)
    {
        if (!_evtOn) return;
        if (command == CommandEdit || command == CommandCorrection || command == CommandRuling) fields += PitchLink();
        Evt("match", "request", "\"cmd\":\"" + CommandName(command) + "\",\"rev\":" + _match[MatchRules.Revision]
            + ",\"play\":" + _play[PlayRules.PlayId] + (fields.Length > 0 ? "," + fields : ""));
    }

    // Owner: the answer to a command.
    private void LogResult(int requester, int command, int result, string fields)
    {
        if (!_evtOn) return;
        // EndManual already emitted the result with the pre-operation pitch context.
        if (command == CommandEdit || command == CommandCorrection || command == CommandRuling) return;
        Evt("match", "result", "\"cmd\":\"" + CommandName(command) + "\",\"by\":" + requester + ",\"result\":\"" + ResultName(command, result)
            + "\",\"code\":" + result + ",\"attention\":" + _match[MatchRules.Attention] + (fields.Length > 0 ? "," + fields : ""));
    }

    // Owner: the live start ended without a live play (a lock timeout, a blocked begin).
    private void LogStartCancelled(int playId, int reason)
    {
        if (!_evtOn) return;
        Evt("match", "live", "\"action\":\"startCancelled\",\"play\":" + playId + ",\"reason\":\"" + ResultName(CommandStartLive, reason) + "\"");
    }

    // Owner: the live play began, with the roster it took (who may report and rule).
    private void LogStartLive()
    {
        if (!_evtOn) return;
        int playId = _play[PlayRules.PlayId];
        Evt("match", "live", "\"action\":\"start\",\"play\":" + playId + ",\"rev\":" + _match[MatchRules.Revision]);
        string roles = "";
        for (int i = 0; i < _snapRoles.Length; i++) roles += (i > 0 ? "," : "") + _snapRoles[i];
        string order = "";
        for (int i = 0; i < _snapBatters.Length; i++) order += (i > 0 ? "," : "") + _snapBatters[i];
        Evt("roster", "snapshot", "\"play\":" + playId + ",\"roleCount\":" + RosterRules.RoleCount + ",\"roles\":[" + roles + "],\"order\":[" + order + "]");
    }

    // Owner: the live play's roster lock (requested after the start, asked again, held), with the
    // seconds since the play started and the roster revisions of the snapshot and now (a change
    // accepted before the lock counts from the next play).
    private void LogLock(string action)
    {
        if (!_evtOn) return;
        double now = Networking.GetServerTimeInSeconds();
        int revision = roster != null ? roster.GetRevision() : 0;
        Evt("match", "lock", "\"action\":\"" + action + "\",\"play\":" + _lockPlayId + ",\"requests\":" + _lockRequests
            + ",\"sinceStart\":" + EvtFixed(ServerTimeRules.Delta(_playTimes[PlayRules.TimeStart], now)) + ",\"snapRev\":" + _lockSnapRevision
            + ",\"rosterRev\":" + revision);
    }

    // Owner: a ruling that was not applied (the automatic umpire's or the umpire's).
    private void LogRulingRefused(int playId, int code, int source, int result)
    {
        if (!_evtOn || result > 0) return;
        Evt("match", "ruling", "\"play\":" + playId + ",\"livePlay\":" + _play[PlayRules.PlayId] + ",\"code\":" + code
            + ",\"source\":" + source + ",\"result\":\"" + RulingResultName(result) + "\"");
    }

    // Owner: the live play was committed.
    private void LogCommit(int playId, int cause)
    {
        if (!_evtOn) return;
        Evt("match", "commit", "\"play\":" + playId + ",\"cause\":\"" + DeadCauseName(cause) + "\",\"rev\":" + _match[MatchRules.Revision]
            + ",\"outs\":" + _match[MatchRules.Outs] + ",\"attention\":" + _match[MatchRules.Attention]);
    }

    // Every client but the Owner: a live play received, shown or not (and why not), and its end.
    private void LogLiveSeen(bool live, bool valid)
    {
        if (!_evtOn) return;
        int playId = _play[PlayRules.PlayId];
        if (live)
        {
            if (playId == _evtLivePlay) return;
            _evtLivePlay = playId;
            Evt("match", "live", "\"action\":\"" + (valid ? "adopted" : "rejected") + "\",\"play\":" + playId
                + ",\"rev\":" + _match[MatchRules.Revision] + ",\"sinceStart\":" + EvtFixed(ServerTimeRules.Delta(_playTimes[PlayRules.TimeStart], Networking.GetServerTimeInSeconds())) + ",\"violation\":" + (valid ? 0 : PlayRules.FindViolation(_play, _playTimes, _match)));
            return;
        }
        if (_evtLivePlay == 0) return;
        Evt("match", "live", "\"action\":\"ended\",\"play\":" + _evtLivePlay + ",\"rev\":" + _match[MatchRules.Revision]);
        _evtLivePlay = 0;
    }
}
