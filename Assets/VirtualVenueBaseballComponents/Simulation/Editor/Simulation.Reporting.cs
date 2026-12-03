using System;
using System.Collections.Generic;
using ClientSimNet;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    public partial class SimulationTests
    {
        [Serializable] class Event
        {
            public double serverTime;
            public int[] fields;
            public Vector3 position;
        }

        [Serializable] class ClientState
        {
            public int playerId, ballOwner, holder, balls, strikes, outs, playId, lastCall;
            public int matchPhase, matchRevision, committedPlayId, nextBatter, lateEvents;
            public int[] occupiedBases;
            public Vector3 ballPosition;
            public List<Event> ballHistory = new List<Event>();
            public List<Event> contacts = new List<Event>();
            public List<Event> rulings = new List<Event>();
        }

        ClientState Capture(int id)
        {
            UdonBehaviour View(string name)
            {
                var original = Find(name);
                return id == Networking.LocalPlayer.playerId ? original : NetSim.Instance.UbIn(original, id);
            }
            var ball = View("BallBehaviour");
            var practice = View("PracticeGameStateBehaviour");
            var match = View("MatchControllerBehaviour");
            bool isPractice = Equals(Call(practice, "IsActive"), true);
            var state = isPractice ? practice : match;
            var receiver = View("MatchEventReceiverBehaviour");
            var client = new ClientState
            {
                playerId = id, playId = (int)Call(state, "GetPlayId"),
                ballOwner = Networking.GetOwner(ball.gameObject)?.playerId ?? 0,
                ballPosition = ball.transform.position, holder = (int)Call(ball, "ConfirmedHolderId"),
                balls = (int)Call(state, isPractice ? "GetShownBalls" : "GetBalls"),
                strikes = (int)Call(state, isPractice ? "GetShownStrikes" : "GetStrikes"),
                outs = (int)Call(state, isPractice ? "GetShownOuts" : "GetOuts"),
                lastCall = (int)Call(View("UmpireCallBehaviour"), "GetLastCall"),
                matchPhase = (int)Call(match, "GetPhase"), matchRevision = (int)Call(match, "GetMatchRevision"),
                committedPlayId = (int)Call(match, "GetLastCommittedPlayId"), nextBatter = (int)Call(match, "GetBatterId"),
                lateEvents = (int)Call(match, "GetLateEventCount"), occupiedBases = new int[3]
            };
            for (int i = 0; i < client.occupiedBases.Length; i++)
                client.occupiedBases[i] = (int)Call(state, isPractice ? "GetShownRunner" : "GetRunnerOnBase", i + 1);
            int count = (int)Call(ball, "GetPossessionHistoryCount");
            for (int i = count - 1; i >= 0; i--)
            {
                var e = new Event { fields = new int[9], position = (Vector3)Call(ball, "GetPossessionHistoryPosition", i),
                    serverTime = (double)Call(ball, "GetPossessionHistoryTime", i) };
                for (int k = 0; k < e.fields.Length; k++) e.fields[k] = (int)Call(ball, "GetPossessionHistoryField", i, k);
                client.ballHistory.Add(e);
            }
            count = (int)Call(receiver, "GetLogCount");
            for (int i = count - 1; i >= 0; i--)
            {
                var e = new Event { fields = new int[8], position = (Vector3)Call(receiver, "GetLogPosition", i),
                    serverTime = (double)Call(receiver, "GetLogTime", i) };
                for (int k = 0; k < e.fields.Length; k++) e.fields[k] = (int)Call(receiver, "GetLogEntry", i, k);
                client.contacts.Add(e);
            }
            count = (int)Call(state, "GetHistoryEntryCount", 0);
            for (int i = count - 1; i >= 0; i--)
            {
                var e = new Event { fields = new int[8], serverTime = (double)Call(state, "GetHistoryEntryTime", 0, i) };
                for (int k = 0; k < e.fields.Length; k++) e.fields[k] = (int)Call(state, "GetHistoryEntry", 0, i, k);
                client.rulings.Add(e);
            }
            return client;
        }
    }
}
