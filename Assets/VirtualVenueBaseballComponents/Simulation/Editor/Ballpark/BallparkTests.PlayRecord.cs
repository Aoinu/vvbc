using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ClientSimNet;
using NUnit.Framework;
using UnityEngine;
using VRC.Udon;

namespace VVBC.Simulation
{
    // Issue #101 (docs/development/play-record.md): what the clients saw of the last pitch reaches the
    // umpire's log, after a correction and by hand. The [VVBC-REC] lines this case leaves in the
    // editor's log are what Tools/VVBC.Toolchain/Diagnostics/play_record.py reads.
    public partial class BallparkTests
    {
        const string MatchSettingsPage = MenuScreen + "/ContentHost/PageHost/MatchSettingsPage/Content";
        const string UmpireCategory = MenuScreen + "/CategoryNavigation/CategoryUmpire";
        const string MatchSettingsTab = MenuScreen + "/ContentHost/TabNavigation/UmpireTabs/TabMatchSettings";
        const int RecordDone = 2, RecordHeader = 6, RecordSwing = 1;

        [Category("PlayRecord"), ScenarioSeconds(300)] public IEnumerator F10_S1_PlayRecord_ByHand() => PlayRecordByHand(Net.Agreement);
        [Category("PlayRecord"), ScenarioSeconds(420)] public IEnumerator F10_S2_PlayRecord_ByHand() => PlayRecordByHand(Net.Latency);
        [Category("PlayRecord"), ScenarioSeconds(600)] public IEnumerator F10_S1_PlayRecord_AfterACorrection() => PlayRecordAfterCorrection();

        UdonBehaviour PlayRecord(int id) => In(PlayerProgram(Player(id), "PlayRecordBehaviour"), id);

        readonly List<string> recordLines = new List<string>();
        void OnRecordLog(string text, string stack, LogType type) { if (text.Contains("[VVBC-REC]")) recordLines.Add(text); }

        // The remote player bats at a machine pitch of the master, the practice umpire, who then
        // presses COLLECT LAST PLAY: the swing comes from the remote client, events from both.
        IEnumerator PlayRecordByHand(Net net)
        {
            condition = net;
            Application.logMessageReceived += OnRecordLog;
            try
            {
                recordLines.Clear();
                yield return Connect(net);
                yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning && v.ballHolder == 0, Settle(net));
                ReadField();
                batterId = RemoteId;
                otherId = ownerId = LocalId;
                MovePlayer(LocalId, FielderBench, home);
                yield return EnterBox(batterId);
                yield return OpenBattingPage(ownerId);
                yield return ShowMachine(true, ownerId);
                yield return Agree("machine on: machine shown", v => v.machineShown && !v.pitcherRunning, Settle(net));
                yield return MachinePitch(1);
                yield return AwaitSeconds(4);

                var record = PlayRecord(LocalId);
                yield return Select(UmpireCategory, LocalId);
                yield return Select(MatchSettingsTab, LocalId);
                yield return Click(MatchSettingsPage + "/Record/Collect", LocalId);
                yield return Collected("by hand", record, new[] { LocalId, RemoteId });
                CheckSwing(RemoteId);
            }
            finally { Application.logMessageReceived -= OnRecordLog; }
            Pass();
        }

        // A called strike of an official match is taken back at the umpire's console.
        IEnumerator PlayRecordAfterCorrection()
        {
            Application.logMessageReceived += OnRecordLog;
            using (pose = new ScenarioPose())
            {
                try
                {
                    recordLines.Clear();
                    yield return SetUpMatch();
                    HomeFields(true);
                    ToBench(TeamAway, a2, a3, a4);
                    yield return Up(a1);
                    yield return ReturnByUmpire("Ball to P (H1)");
                    yield return PlayBall("PLAY");
                    yield return Take("pitch 1", true);
                    Assert.That(recordLines, Is.Empty, "nothing is collected without a correction");
                    // A live play refuses corrections.
                    yield return UmpireTime("TIME");
                    Call(UmpireConsole(LocalId), "Queue", OpSetCount, CountStrikes, 0, 0);
                    WantCount(want[St.Balls], 0);
                    yield return Collected("after a correction", PlayRecord(LocalId), new[] { a1, h1, h2 });
                    CheckSwing(a1);
                    yield return Await("every client shows the corrected count", () => Clients.All(c => StateOf(c)[St.Strikes] == 0), null, Settle(condition));
                }
                finally
                {
                    Application.logMessageReceived -= OnRecordLog;
                    StopRunners();
                    displayTracks = null;
                }
            }
            Finish();
        }

        // The collection asked exactly these players and has the whole answer of each.
        IEnumerator Collected(string label, UdonBehaviour record, int[] players)
        {
            int State() => (int)record.GetProgramVariable("collectState");
            yield return Await($"{label}: the collection started", () => State() != 0, null, Settle(condition));
            yield return Await($"{label}: the collection ended", () => State() == RecordDone,
                () => $"complete {record.GetProgramVariable("collectComplete")} of {record.GetProgramVariable("collectTargets")}, refused {record.GetProgramVariable("collectRefused")}", 90);
            Record($"{label}: pitch", "a pitch", $"{record.GetProgramVariable("collectPitcher")}#{record.GetProgramVariable("collectNumber")}");
            Assert.That((int)record.GetProgramVariable("collectNumber"), Is.GreaterThan(0), "the pitch it is about");
            string request = recordLines.Single(l => l.Contains("\"ev\":\"request\"")), end = recordLines.Single(l => l.Contains("\"ev\":\"end\""));
            Record($"{label}: request", string.Join(",", players), request);
            Record($"{label}: end", "nothing missing", end);
            var asked = Regex.Match(request, "\"targets\":\\[([0-9,]*)\\]").Groups[1].Value.Split(',').Select(int.Parse).OrderBy(i => i);
            Assert.That(asked, Is.EqualTo(players.OrderBy(i => i)), "the players asked");
            StringAssert.Contains("\"missing\":[]", end);
            foreach (int id in players)
            {
                int[] words = Answer(id);
                Record($"{label}: player {id}'s record", "-", $"{words.Length * 4} B, flags {words[0] >> 8}, frames {words[2] & 0xffff}, events {words[3]}");
                Assert.That(words[3], Is.GreaterThan(0), $"events of player {id}");
            }
        }

        // The words of one player's answer, joined from the log lines.
        int[] Answer(int id)
        {
            var parts = recordLines.Select(l => Regex.Match(l, "\"from\":" + id + ",.*\"part\":(\\d+),\"parts\":(\\d+),\"data\":\"([^\"]*)\""))
                .Where(m => m.Success).OrderBy(m => int.Parse(m.Groups[1].Value)).ToArray();
            Assert.That(parts, Is.Not.Empty, $"parts of player {id}");
            Assert.AreEqual(int.Parse(parts[0].Groups[2].Value), parts.Length, $"parts of player {id}");
            var bytes = parts.SelectMany(m => Convert.FromBase64String(m.Groups[3].Value)).ToArray();
            var words = new int[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, words, 0, bytes.Length);
            return words;
        }

        void CheckSwing(int id)
        {
            int[] words = Answer(id);
            Assert.That(words[0] >> 8 & RecordSwing, Is.EqualTo(RecordSwing), "the batter sends the swing trace");
            Assert.AreEqual(1, words[RecordHeader], "the trace is complete");
            // How many there are depends on how late the pitch reached the batter's client: the trace runs
            // from there to the ruling.
            Record($"player {id}'s trace", "every recorded frame", $"{words[2] & 0xffff} of {words[5]} from {words[2] >> 16}");
            Assert.That(words[5], Is.GreaterThan(0), "frames of the trace");
            Assert.AreEqual(words[5], words[2] & 0xffff, "every recorded frame was sent");
        }
    }
}
