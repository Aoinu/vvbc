using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // The back screen movies in the official match (F5, F8, back-screen-movies.md): every client's
    // BackScreenMovieBehaviour is watched every frame. A step's movies are compared as sets: each
    // one its state change or its ruling makes plays on every client, and nothing else does. A
    // movie's object is on exactly while the Behaviour says that it plays.
    public partial class BallparkTests
    {
        // BackScreenMovieBehaviour.Movie*.
        // The introductions (9, 10) come after everything else and are not compared: MovieCount leaves them out.
        const int MovieHit = 0, MovieStrikeout = 1, MovieRun = 2, MovieWalk = 3, MoviePlayBall = 4, MovieChange = 5, MovieHomeRun = 6,
            MovieFinal = 7, MovieDraw = 8, MovieCount = 9;
        // The change of sides and the end wait for the board (BackScreenMovieBehaviour.BreakDelaySeconds),
        // the runs for the hit before them.
        const double MovieWaitSeconds = 12;
        // BackScreenMovieBehaviour.Label*: the texts that count runs. The score and the ruling arrive in any order.
        const int MovieLabelRunGain = 6, MovieLabelHomeRunName = 27, MovieLabelHomeRunKind = 28;

        static readonly string[] MovieNames = { "Hit", "Strikeout", "Run", "Walk", "PlayBall", "Change", "HomeRun", "Final", "Draw", "Batter", "Pitcher" };
        // BackScreenMovieBehaviour.BandOf, by movie: what the LED bands show with it, 0 = nothing.
        static readonly int[] MovieBands = { 0, 4, 3, 0, 1, 5, 2, 6, 7 };
        static int MovieBand(int movie) => movie >= 0 && movie < MovieBands.Length ? MovieBands[movie] : 0;
        static string MovieName(int movie) => movie >= 0 && movie < MovieNames.Length ? MovieNames[movie] : $"movie {movie}";

        Dictionary<int, UdonBehaviour> movieScreens;
        Dictionary<int, List<(double serverTime, int movie, string texts)>> moviesShown;
        Dictionary<int, int[]> movieSeen;
        List<(double time, string finding)> movieFindings;

        void StartMovieObserving()
        {
            movieScreens = Clients.ToDictionary(id => id, id => UmpireCall(id).GetProgramVariable("movies") as UdonBehaviour);
            moviesShown = Clients.ToDictionary(id => id, id => new List<(double, int, string)>());
            movieSeen = Clients.ToDictionary(id => id, id => MovieCounts(movieScreens[id]));
            movieFindings = new List<(double, string)>();
        }

        // MatchRules.CorrectionRevision of the master's state.
        int CorrectionsNow() { var state = StateOf(LocalId); return state != null && state.Length > 19 ? state[19] : 0; }

        static int[] MovieCounts(UdonBehaviour screens) =>
            Enumerable.Range(0, MovieCount).Select(i => screens ? (int)Call(screens, "GetShownCount", i) : 0).ToArray();

        // The texts of a movie's object (TextMeshPro, which this assembly does not reference).
        static IEnumerable<string> MovieTexts(GameObject movie) =>
            movie.GetComponentsInChildren<MonoBehaviour>().Where(b => b && b.GetType().Name == "TextMeshPro")
                .Select(b => b.GetType().GetProperty("text").GetValue(b) as string).Where(t => !string.IsNullOrEmpty(t));

        static string MovieLabel(UdonBehaviour screens, int label) =>
            screens.GetProgramVariable("labels") is Component[] labels && label < labels.Length && labels[label]
                ? labels[label].GetType().GetProperty("text").GetValue(labels[label]) as string : null;

        // The home run movie names the batter who hit it, not the next one, who is up once the FAIR is ruled.
        static string HomeRunNameFinding(int id, UdonBehaviour screens, int batter)
        {
            string text = MovieLabel(screens, MovieLabelHomeRunName) ?? "", name = VRCPlayerApi.GetPlayerById(batter).displayName;
            return text.StartsWith($"<noparse>{name}</noparse>") ? null : $"player {id}'s home run movie names \"{text}\", expected \"{name}\"";
        }

        void TickMovies(int id, double now)
        {
            if (movieScreens == null || !movieScreens.TryGetValue(id, out var screens) || !screens) return;
            int lower = (int)Call(screens, "GetLowerMovie"), centre = (int)Call(screens, "GetCentreMovie");
            var objects = screens.GetProgramVariable("movies") as GameObject[];
            for (int i = 0; objects != null && i < objects.Length; i++)
                if (objects[i] && objects[i].activeSelf != (i == lower || i == centre))
                    movieFindings.Add((now, $"player {id}'s {MovieName(i)} movie is {(objects[i].activeSelf ? "on" : "off")} while {MovieName(lower)} / {MovieName(centre)} play"));
            // The bands show a movie that plays, the centre screen's before the lower one's.
            int band = (int)Call(screens, "GetBandEvent"), ofCentre = MovieBand(centre), ofLower = MovieBand(lower);
            if (ofCentre != 0 ? band != ofCentre : band != 0 && band != ofLower)
                movieFindings.Add((now, $"player {id}'s LED bands show event {band} while {MovieName(lower)} / {MovieName(centre)} play"));
            var counts = MovieCounts(screens);
            for (int i = 0; i < MovieCount; i++)
            {
                if (counts[i] == movieSeen[id][i]) continue;
                string texts = objects != null && i < objects.Length && objects[i]
                    ? string.Join(" / ", MovieTexts(objects[i])) : "";
                for (int n = movieSeen[id][i]; n < counts[i]; n++) moviesShown[id].Add((now, i, texts));
                Record($"player {id}'s back screen shows a movie", "-", $"{MovieName(i)} at {now:0.000}: {texts}");
            }
            movieSeen[id] = counts;
        }

        // The step's movies (back-screen-movies.md, What is shown): a hit counted, runs that are not a
        // home run's, a caught strikeout, a walk, the match's first live play, a change of sides, a home run, the end.
        HashSet<int> ExpectMovies(StepWindow w, StepOutcome o)
        {
            var e = new HashSet<int>();
            var before = w.wantBefore;
            // What the umpire corrects by hand is not shown.
            if (before != null && CorrectionsNow() == w.corrections)
            {
                bool playing = before[St.Phase] == St.InProgress;
                if (playing && want[St.Phase] == St.Ended)
                    e.Add(TeamRuns(want, TeamAway) == TeamRuns(want, TeamHome) ? MovieDraw : MovieFinal);
                if (playing && want[St.Phase] == St.InProgress && want[St.Inning] * 2 + want[St.Half] > before[St.Inning] * 2 + before[St.Half])
                    e.Add(MovieChange);
                if (playing && !o.homeRun)
                {
                    if (want[St.Hits] + want[St.Hits + 1] > before[St.Hits] + before[St.Hits + 1]) e.Add(MovieHit);
                    if (TotalRuns(want) > TotalRuns(before)) e.Add(MovieRun);
                }
            }
            if (o.calls.Any(c => c.call == CallPlayBall)) e.Add(MoviePlayBall);
            // A third strike the catcher did not catch is not shown as a strikeout.
            if (o.strikeoutOut) e.Add(MovieStrikeout);
            if (o.calls.Any(c => c.call == CallWalk)) e.Add(MovieWalk);
            if (o.homeRun) e.Add(MovieHomeRun);
            // What the step names itself (its expected state was written before it opened).
            if (o.movies != null) e.UnionWith(o.movies);
            return e;
        }

        // Practice shows the home run and nothing else.
        IEnumerable<string> CheckPracticeMovies(bool homeRun, Dictionary<int, int> before)
        {
            foreach (var id in Clients)
            {
                if (!movieScreens[id]) { yield return $"player {id} has no back screen movies"; continue; }
                var shown = moviesShown[id].Skip(before[id]).Select(x => x.movie).ToArray();
                if (homeRun ? shown.Length != 1 || shown[0] != MovieHomeRun : shown.Length > 0)
                    yield return $"player {id}'s back screen showed [{string.Join(" ", shown.Select(MovieName))}]{(homeRun ? ", expected the home run once" : " in practice")}";
                else if (homeRun && HomeRunNameFinding(id, movieScreens[id], batterId) is string finding) yield return finding;
            }
            foreach (var f in movieFindings.Select(f => f.finding).Distinct().Take(3).ToArray()) yield return f;
            movieFindings.Clear();
        }

        bool MoviesSeen(StepWindow w, HashSet<int> e) =>
            movieScreens == null || Clients.All(id => !movieScreens[id] || e.All(m => moviesShown[id].Skip(w.movies[id]).Any(x => x.movie == m)));

        IEnumerable<string> CheckMovies(StepWindow w, HashSet<int> e, int homeRunBatter, out string line)
        {
            var verdicts = new List<string>();
            line = "";
            if (movieScreens == null || Clients.All(id => !movieScreens[id]))
            {
                verdicts.Add("no client has back screen movies (UmpireCall.movies)");
                return verdicts;
            }
            string Names(IEnumerable<int> movies) => string.Join(" ", movies.OrderBy(m => m).Select(MovieName));
            line = $"; movies expect [{Names(e)}] " + string.Join(" | ", Clients.Select(id =>
                $"{id}: [{string.Join(", ", moviesShown[id].Skip(w.movies[id]).Select(x => $"{MovieName(x.movie)} {x.serverTime - w.opened:+0.0} \"{x.texts}\""))}]"));
            int gained = w.wantBefore != null ? TotalRuns(want) - TotalRuns(w.wantBefore) : 0;
            string homer = gained == 1 ? "SOLO HOMER" : gained == 4 ? "GRAND SLAM" : $"{gained}-RUN HOMER";
            foreach (var id in Clients)
            {
                if (!movieScreens[id]) { verdicts.Add($"player {id} has no back screen movies"); continue; }
                var shown = moviesShown[id].Skip(w.movies[id]).Select(x => x.movie).ToArray();
                if (gained > 0 && e.Contains(MovieRun) && shown.Contains(MovieRun) && MovieLabel(movieScreens[id], MovieLabelRunGain) != "+" + gained)
                    verdicts.Add($"player {id}'s run movie says \"{MovieLabel(movieScreens[id], MovieLabelRunGain)}\", expected \"+{gained}\"");
                if (gained > 0 && e.Contains(MovieHomeRun) && shown.Contains(MovieHomeRun) && MovieLabel(movieScreens[id], MovieLabelHomeRunKind) != homer)
                    verdicts.Add($"player {id}'s home run movie says \"{MovieLabel(movieScreens[id], MovieLabelHomeRunKind)}\", expected \"{homer}\"");
                if (homeRunBatter > 0 && shown.Contains(MovieHomeRun) && HomeRunNameFinding(id, movieScreens[id], homeRunBatter) is string finding)
                    verdicts.Add(finding);
                foreach (var m in e.Where(m => !shown.Contains(m))) verdicts.Add($"player {id}'s back screen did not show {MovieName(m)}");
                foreach (var m in shown.Where(m => !e.Contains(m)).Distinct()) verdicts.Add($"player {id}'s back screen showed {MovieName(m)}, not expected here");
                foreach (var m in shown.GroupBy(m => m).Where(g => g.Count() > 1 && e.Contains(g.Key)))
                    verdicts.Add($"player {id}'s back screen showed {MovieName(m.Key)} {m.Count()} times");
            }
            verdicts.AddRange(movieFindings.Where(f => f.time >= w.opened).Select(f => f.finding).Distinct().Take(6));
            return verdicts;
        }
    }
}
