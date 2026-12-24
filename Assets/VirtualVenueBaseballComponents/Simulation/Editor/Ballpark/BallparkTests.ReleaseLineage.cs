using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;

namespace VVBC.Simulation
{
    // D9, issue #77: the umpire engine of every client records the start of a hand pitch, the
    // pitcher's own included. On the pitcher's client the engine hears of the pitch while the ball is
    // being released, so it only sees the right pitch when the ball names it before it tells its
    // listeners. Nothing rules on that record of a pitch today, which is why no ruling shows the
    // fault; the case reads the record itself. It has a pass and a fail, unlike the measurements of
    // this category, and is run by name.
    public partial class BallparkTests
    {
        const int ObsPitchRow = 0;   // UmpireEngineBehaviour.ObsPitch

        [Category("Diagnostics"), ScenarioSeconds(600)] public IEnumerator D9_ReleaseLineage_PitcherObservesItsOwnPitch() => ReleaseLineage();

        IEnumerator ReleaseLineage()
        {
            var missing = new List<string>();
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
                    for (int i = 1; i <= 2; i++)
                    {
                        // Read once C has caught the pitch.
                        yield return Take($"pitch {i}", true);
                        var (thrower, number) = Lineage(MainBall(LocalId));
                        Assert.That(number > 0, $"pitch {i} has a number");
                        foreach (int id in Clients)
                        {
                            var engine = Engine(id);
                            int seenPitcher = ((int[])engine.GetProgramVariable("_obsPitcher"))[ObsPitchRow];
                            int seenNumber = ((int[])engine.GetProgramVariable("_obsNumber"))[ObsPitchRow];
                            bool startKnown = ((bool[])engine.GetProgramVariable("_obsStartKnown"))[ObsPitchRow];
                            string client = "player " + id + (id == thrower ? " (the pitcher)" : "");
                            Record($"pitch {i}: the start {client} recorded", $"{thrower}#{number}, start known",
                                $"{seenPitcher}#{seenNumber}, start {(startKnown ? "known" : "unknown")}");
                            if (seenPitcher != thrower || seenNumber != number || !startKnown) missing.Add($"pitch {i} on {client}");
                        }
                        yield return ReturnByThrow("C returns the ball to P", h2);
                    }
                }
                finally
                {
                    StopRunners();
                    displayTracks = null;
                }
            }
            Assert.That(missing.Count == 0, "every client recorded the start of the pitch; missing: " + string.Join(", ", missing));
            Finish();
        }
    }
}
