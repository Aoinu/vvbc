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
            var state = View("PracticeGameStateBehaviour");
            var receiver = View("MatchEventReceiverBehaviour");
            var client = new ClientState
            {
                playerId = id, playId = (int)Call(state, "GetPlayId"),
                ballOwner = Networking.GetOwner(ball.gameObject)?.playerId ?? 0,
                ballPosition = ball.transform.position, holder = (int)Call(ball, "ConfirmedHolderId"),
                balls = (int)Call(state, "GetShownBalls"), strikes = (int)Call(state, "GetShownStrikes"),
                outs = (int)Call(state, "GetShownOuts"), lastCall = (int)Call(View("UmpireCallBehaviour"), "GetLastCall")
            };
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
