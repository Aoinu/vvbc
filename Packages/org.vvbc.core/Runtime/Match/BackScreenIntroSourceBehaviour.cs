using Tsukimi;

// Who is up and who pitches, on the lower screen in centre field (docs/development/back-screen-movies.md#introductions).
// BackScreenMovieBehaviour decides when; Match/ does not see the players' pictures, the day's record and the career
// statistics, so BackScreenIntroBehaviour in Runtime/ writes what is shown.
public abstract class BackScreenIntroSourceBehaviour : TsukimiBehaviour
{
    // Writes the introduction of a player in the match (MatchRules.MatchSerial); false = he is not here.
    public abstract bool Show(int player, bool pitching, int matchSerial);
}
