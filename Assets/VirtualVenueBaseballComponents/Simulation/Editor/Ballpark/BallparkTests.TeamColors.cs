using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Simulation
{
    // Team colours (team-colors.md): the umpire's choice reaches every client and its boards, a swap never
    // passes through two equal teams, nobody else can change them, and a late joiner sees them.
    public partial class BallparkTests
    {
        const int RolesPerPattern = 16, RolePanel = 3, RoleSide = 4, RoleAccent = 6;    // TeamColorRules.Role*
        const int FirstAway = 6, FirstHome = 0;                                       // TeamColorRules.Default*

        [Category("TeamColors")] public IEnumerator F9_S1_TeamColors_SameOnEveryScreen() => TeamColors(Net.Agreement);
        [Category("TeamColors")] public IEnumerator F9_S2_TeamColors_SameOnEveryScreen() => TeamColors(Net.Latency);

        UdonBehaviour TeamMetadata(int id) => At("MatchManager", "MatchTeamMetadataBehaviour", id);
        UdonBehaviour StadiumColors(int id) => At("MatchManager/TeamColors", "StadiumColorsBehaviour", id);
        UdonBehaviour CentreBoard(int id) => At("BackScreenCanvas/InningScoreboard", "InningScoreboardBehaviour", id);

        static Color32 PatternColor(UdonBehaviour colors, int pattern, int role)
        {
            int rgb = ((int[])colors.GetProgramVariable("table"))[pattern * RolesPerPattern + role];
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }

        static Color32 Shown(UdonBehaviour udon, string image, int index = -1)
        {
            object value = udon.GetProgramVariable(image);
            var part = (index < 0 ? value : ((System.Array)value).GetValue(index)) as Component;
            return part.GetComponent<Graphic>().color;
        }

        static bool Same(Color32 a, Color32 b) => Mathf.Abs(a.r - b.r) <= 1 && Mathf.Abs(a.g - b.g) <= 1 && Mathf.Abs(a.b - b.b) <= 1;

        // The synced patterns and what the boards made of them.
        bool Wears(int id, int away, int home)
        {
            var colors = StadiumColors(id);
            var board = CentreBoard(id);
            return (int)Call(colors, "GetPattern", TeamAway) == away && (int)Call(colors, "GetPattern", TeamHome) == home
                && Same(Shown(board, "currentInningBackground"), PatternColor(colors, home, RoleSide))
                && Same(Shown(board, "awayTotals", 0), PatternColor(colors, away, RoleAccent))
                && Same(Shown(board, "homeTotals", 0), PatternColor(colors, home, RoleAccent))
                && Enumerable.Range(0, ((System.Array)colors.GetProgramVariable("homePanels")).Length)
                    .All(i => Same(Shown(colors, "homePanels", i), PatternColor(colors, home, RolePanel)));
        }

        string WornLines() => string.Join(" | ", PlayerIds.Select(id => $"P{id}: {Call(StadiumColors(id), "GetPattern", TeamAway)} at "
            + $"{Call(StadiumColors(id), "GetPattern", TeamHome)}, inning {Shown(CentreBoard(id), "currentInningBackground")}"));

        IEnumerator EveryoneSees(string label, Net net, int away, int home) =>
            Await(label, () => PlayerIds.All(id => Wears(id, away, home)), WornLines, Settle(net));

        bool Choose(int id, int away, int home)
        {
            bool sent = false;
            var names = TeamMetadata(id);
            RunAs(id, names, () => sent = (bool)Call(names, "SubmitColors", away, home));
            return sent;
        }

        IEnumerator TeamColors(Net net)
        {
            yield return Connect(net);
            Assert.AreEqual(2, ((System.Array)StadiumColors(LocalId).GetProgramVariable("homePanels")).Length, "the stadium's name on both boards");
            yield return EveryoneSees("the first colours", net, FirstAway, FirstHome);

            Assert.IsTrue(Choose(LocalId, 12, 17), "the umpire's request");
            yield return EveryoneSees("the umpire chooses", net, 12, 17);

            Assert.IsTrue(Choose(LocalId, 17, 12), "a swap");
            yield return EveryoneSees("the umpire swaps", net, 17, 12);

            Assert.IsFalse(Choose(LocalId, 6, 8), "two blues are not even sent");
            int revision = (int)Call(TeamMetadata(LocalId), "GetRevision");
            Choose(RemoteId, 1, 2);
            yield return AwaitSeconds(Settle(net) * 0.5);
            Assert.AreEqual(revision, (int)Call(TeamMetadata(LocalId), "GetRevision"), "another player's request changes nothing");
            yield return EveryoneSees("after another player's request", net, 17, 12);

            yield return AddPuppet("VVBC Late");
            yield return EveryoneSees("a late joiner", net, 17, 12);
            Pass();
        }
    }
}
