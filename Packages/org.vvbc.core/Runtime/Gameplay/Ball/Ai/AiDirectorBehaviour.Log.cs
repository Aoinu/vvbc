using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// The diagnostic log of the host's decisions (docs/development/diagnostic-logging.md): who goes for
// a batted ball, one line per flight and one more when an AI takes a fly over from a player.
public partial class AiDirectorBehaviour
{
    // Set by Start, so a test that never runs it reads no clock.
    private bool _evtOn;
    private int _notedSerial = -1;
    // The fields of the line this decision wants, empty = none. _Decide writes it.
    private string _chaseNote = "";

    // role: the AI that goes (-1: none); seconds: from now until the ball is at _playAt; react:
    // the players' reaction time left; tookOver: the fly had been left to a player.
    private void NoteChase(int role, float seconds, float react, bool tookOver)
    {
        if (_notedSerial == _ballSerial && !(tookOver && role >= 0)) return;
        _notedSerial = _ballSerial;
        // The player nearest to that point, and the time they would have to spare there.
        int player = -1;
        float nearest = 0f;
        for (int i = 0; i <= LastRole; i++)
        {
            if (!_fielderHere[i]) continue;
            float d = Flat(_fielderAt[i], _playAt);
            if (player >= 0 && d >= nearest) continue;
            nearest = d;
            player = i;
        }
        string fields = "\"why\":\"" + (tookOver ? "takeover" : "hit") + "\",\"serial\":" + _ballSerial
            + ",\"role\":" + role + ",\"by\":" + (role >= 0 ? viewFielders[role] : 0)
            + ",\"yield\":" + _yieldRole + ",\"yieldTo\":" + (_yieldRole >= 0 ? viewFielders[_yieldRole] : 0)
            + ",\"x\":" + EvtFixed(_playAt.x) + ",\"z\":" + EvtFixed(_playAt.z) + ",\"h\":" + EvtFixed(_playAt.y - _pathGround)
            + ",\"in\":" + EvtFixed(seconds) + ",\"ground\":" + (_ballGrounded ? 1 : 0);
        if (player >= 0)
            fields += ",\"player\":" + viewFielders[player] + ",\"dist\":" + EvtFixed(nearest) + ",\"spare\":"
                + EvtFixed(seconds - react - AiPlanRules.RunTime(nearest - catchRadius * 0.6f, maximumSpeed, acceleration, initialSpeed));
        _chaseNote = fields;
    }

    private void WriteChaseNote()
    {
        string fields = _chaseNote;
        _chaseNote = "";
        if (!_evtOn) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        Debug.Log("[VVBC-EVT] {\"fmt\":1,\"comp\":\"ai\",\"ev\":\"ai.chase\",\"sv\":1,\"rt\":" + EvtFixed(Time.realtimeSinceStartupAsDouble)
            + ",\"st\":" + EvtFixed(Networking.GetServerTimeInSeconds()) + ",\"obs\":" + (Utilities.IsValid(local) ? local.playerId : 0) + "," + fields + "}");
    }

    // Culture-independent fixed point with three decimals.
    private static string EvtFixed(double value)
    {
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * 1000.0 + 0.5);
        long whole = scaled / 1000L;
        string fraction = ((int)(scaled - whole * 1000L)).ToString();
        while (fraction.Length < 3) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }
}
