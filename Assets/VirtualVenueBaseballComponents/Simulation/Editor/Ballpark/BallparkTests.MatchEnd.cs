using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace VVBC.Simulation
{
    // The umpire ends a match by hand (umpire-console.md#end-of-the-match-and-a-new-match): the button asks in a
    // window first, and the answer ends the match with its score on every client, presented like any other end.
    public partial class BallparkTests
    {
        const string UmpirePageContent = MenuScreen + "/ContentHost/PageHost/UmpirePage/Content";
        const string MatchButton = UmpirePageContent + "/Scoreboard/Match", MatchAskWindow = UmpirePageContent + "/MatchAsk";
        const int ResultAwayWin = 1;    // MatchRules.ResultAwayWin

        [Category("MatchEnd"), ScenarioSeconds(600)] public IEnumerator F11_S1_MatchEnd_ByTheUmpire()
        {
            using (pose = new ScenarioPose())
            {
                try
                {
                    yield return SetUpMatch();
                    HomeFields(true);
                    ToBench(TeamAway, a2, a3, a4);
                    yield return Up(a1);
                    yield return ReturnByUmpire("Ball to P (H1)");
                    yield return PlayBall("PLAY");
                    yield return UmpireTime("TIME");

                    Call(UmpireConsole(LocalId), "Queue", OpAddRuns, TeamAway, 1, 1);
                    want[St.InningRuns + TeamAway * St.MaxInnings]++;
                    yield return Await("every client shows the away team's run", () => Clients.All(c => TotalRuns(StateOf(c)) == 1), null, Settle(condition));

                    yield return SummonMenu(LocalId);
                    yield return Select(UmpireCategory, LocalId);
                    var ask = ObjectOf(MatchAskWindow, LocalId);
                    Assert.IsFalse(ask.activeInHierarchy, "nothing is asked before the press");
                    yield return Click(MatchButton, LocalId);
                    yield return Await("the window asks", () => ask.activeInHierarchy);
                    yield return Click(MatchAskWindow + "/Window/Cancel", LocalId);
                    yield return Await("the window closes on cancel", () => !ask.activeInHierarchy);
                    yield return AwaitSeconds(2);
                    Assert.IsTrue(Clients.All(c => StateOf(c)[St.Phase] == St.InProgress), "a cancelled end changes nothing");

                    var w = OpenStep();
                    yield return Click(MatchButton, LocalId);
                    yield return Click(MatchAskWindow + "/Window/Confirm", LocalId);
                    want[St.Phase] = St.Ended;
                    want[St.Result] = ResultAwayWin;
                    yield return Await("every client has the ended match", () => Clients.All(c => StateOf(c)[St.Phase] == St.Ended), null, Settle(condition));
                    // What the end shows (the movie, the crowd and its organ) follows from the change of phase.
                    yield return CloseStep("the umpire ends the match", w, new StepOutcome());
                    Assert.IsFalse(ask.activeInHierarchy, "the window closes on the answer");
                }
                finally
                {
                    StopRunners();
                    displayTracks = null;
                }
            }
            Finish();
        }
    }
}
