using System;
using System.Collections;
using System.Linq;
using VRC.Udon;

namespace VVBC.Simulation
{
    // Today's record (player-profile.md#todays-record) at the end of a match that began with everyone in it: every
    // client has the same results, and they come to the hits, walks and runs of the match itself. The introductions,
    // which show them, came on every client's back screen.
    public partial class BallparkTests
    {
        // TodayRecordBehaviour.PaStride, CountStride, CountRuns; BroadcastRules.Result*.
        const int RecordPaStride = 3, RecordCountStride = 3, RecordCountRuns = 1, RecordHomeRun = 4, RecordWalk = 5;
        // BackScreenMovieBehaviour.Movie*; BackScreenIntroBehaviour.Label*: the names' first places, the last batter's day.
        const int IntroBatter = 9, IntroPitcher = 10, IntroLabelBatterName = 4, IntroLabelAverage = 7, IntroLabelPitcherName = 9;

        UdonBehaviour TodayRecord(int id) => At("MatchManager/TodayRecord", "TodayRecordBehaviour", id);

        // Batter, pitcher and result * 16 + runs driven in of each plate appearance that is over, by player id.
        string RecordOf(int id)
        {
            var record = TodayRecord(id);
            var pas = (byte[])record.GetProgramVariable("pas");
            var people = (int[])record.GetProgramVariable("personId");
            Func<int, int> player = key => key > 0 ? people[key - 1] : 0;
            var ended = Enumerable.Range(0, pas.Length / RecordPaStride).Where(i => pas[i * RecordPaStride + 2] != 0)
                .Select(i => $"{i}:{player(pas[i * RecordPaStride])}-{player(pas[i * RecordPaStride + 1])}={pas[i * RecordPaStride + 2] >> 4}+{pas[i * RecordPaStride + 2] & 15}");
            return $"{record.GetProgramVariable("serial")} {record.GetProgramVariable("complete")} {string.Join(" ", ended)}";
        }

        string RecordTotals(int id)
        {
            var record = TodayRecord(id);
            var pas = (byte[])record.GetProgramVariable("pas");
            var counts = (byte[])record.GetProgramVariable("counts");
            var results = Enumerable.Range(0, pas.Length / RecordPaStride).Select(i => pas[i * RecordPaStride + 2] >> 4).ToArray();
            int runs = Enumerable.Range(0, counts.Length / RecordCountStride).Sum(i => counts[i * RecordCountStride + RecordCountRuns]);
            return $"H {results.Count(r => r > 0 && r <= RecordHomeRun)} BB {results.Count(r => r == RecordWalk)} R {runs}";
        }

        IEnumerator TodayRecordAgrees()
        {
            var state = StateOf(LocalId);
            string want = $"H {state[St.Hits] + state[St.Hits + 1]} BB {state[St.Walks] + state[St.Walks + 1]} R {state.Skip(St.InningRuns).Take(2 * St.MaxInnings).Sum()}";
            // The last plate appearance is sent once its play is over.
            yield return SoftAwait(() => Clients.All(id => RecordOf(id) == RecordOf(LocalId) && RecordTotals(id) == want), Settle(condition));
            foreach (var id in Clients)
            {
                Record($"player {id}'s record of the day", $"{want}; {RecordOf(LocalId)}", $"{RecordTotals(id)}; {RecordOf(id)}");
                if (RecordTotals(id) != want) failures.Add($"player {id}'s record of the day has {RecordTotals(id)}, the match {want}");
                if (RecordOf(id) != RecordOf(LocalId)) failures.Add($"player {id}'s record of the day is another than the master's: {RecordOf(id)} / {RecordOf(LocalId)}");
            }
            foreach (var id in Clients)
            {
                var intro = At("BackScreenMovies/Introductions", "BackScreenIntroBehaviour", id);
                int batters = (int)Call(movieScreens[id], "GetShownCount", IntroBatter), pitchers = (int)Call(movieScreens[id], "GetShownCount", IntroPitcher);
                string batter = MovieLabel(intro, IntroLabelBatterName), pitcher = MovieLabel(intro, IntroLabelPitcherName), average = MovieLabel(intro, IntroLabelAverage);
                Record($"player {id}'s introductions", "batters and pitchers, each with a name, the batter with his day", $"{batters} batters (last {batter} {average}), {pitchers} pitchers (last {pitcher})");
                if (batters == 0 || pitchers == 0) failures.Add($"player {id}'s back screen introduced {batters} batters and {pitchers} pitchers");
                else if (string.IsNullOrEmpty(batter) || string.IsNullOrEmpty(pitcher) || string.IsNullOrEmpty(average))
                    failures.Add($"player {id}'s introductions lack a text: batter \"{batter}\" {average}, pitcher \"{pitcher}\"");
            }
        }
    }
}
