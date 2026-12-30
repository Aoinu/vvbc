using Tsukimi;
using UnityEngine;

// Today's results as the broadcast's cards and boards show them (docs/development/broadcast-camera.md#todays-results).
// Broadcast/ does not see Match/, so the displays ask this abstract source; its implementation
// (BroadcastStatsAdapterBehaviour in Runtime/) reads the match's record. Nothing here is synced: `complete`
// tells whether the record goes back to the match's first plate appearance, and without it no numbers of
// the day are given (they would be wrong).
//
// A Prepare call fills the fields under it; the display reads them right after the call.
public abstract class BroadcastStatsSourceBehaviour : TsukimiBehaviour
{
    [HideInInspector] public bool complete;

    // ---- Batters ----
    // One entry per card: the batter (also the one who is out, or who hit the home run) and up to
    // three batters due up.
    public const int CardBatter = 0;
    public const int CardDueUp = 1;
    public const int DueUpCount = 3;
    public const int CardCount = CardDueUp + DueUpCount;
    // The pitcher's card has a picture and career values only.
    public const int CardPitcher = CardCount;
    public const int MaxTiles = 7;
    // The player's picture (null = none: the card keeps the form it has without), and up to CareerValues career
    // statistics, each a caption and a text.
    public const int CareerValues = 4;
    [HideInInspector] public Texture[] cardPicture = new Texture[CardCount + 1];
    [HideInInspector] public int[] cardCareerCount = new int[CardCount + 1];
    [HideInInspector] public string[] cardCareerCaptions = new string[(CardCount + 1) * CareerValues];
    [HideInInspector] public string[] cardCareerValues = new string[(CardCount + 1) * CareerValues];
    // The team (0 = away, 1 = home), the batting order (0 = none), the name ("" = no card) and the position as the roster writes it.
    [HideInInspector] public int[] cardTeam = new int[CardCount];
    [HideInInspector] public int[] cardOrder = new int[CardCount];
    [HideInInspector] public string[] cardName = new string[CardCount];
    [HideInInspector] public string[] cardPosition = new string[CardCount];
    // "2-3" (hits - at-bats), "" when not known, and up to two totals: "1 HR", "3 RBI", "1 SB".
    [HideInInspector] public string[] cardAverage = new string[CardCount];
    [HideInInspector] public string[] cardFirstTotal = new string[CardCount];
    [HideInInspector] public string[] cardSecondTotal = new string[CardCount];
    // The plate appearances of the day, the last MaxTiles (BroadcastRules.Result*), and the number of
    // the first one shown.
    [HideInInspector] public int[] cardTiles = new int[CardCount * MaxTiles];
    [HideInInspector] public int[] cardTileCount = new int[CardCount];
    [HideInInspector] public int[] cardFirstTile = new int[CardCount];
    // How the plate appearance of the card ended (BroadcastRules.Result*): the out, the home run.
    [HideInInspector] public int cardResult;
    [HideInInspector] public int cardRuns;
    // The home run's flight as if nothing stood in its way (0 = not known).
    [HideInInspector] public int homeRunMetres;
    [HideInInspector] public int homeRunKmh;
    [HideInInspector] public int homeRunDegrees;

    public abstract void PrepareBatter();
    public abstract void PrepareOut();
    public abstract void PrepareHomeRun(int batter);
    // The next batters of the team at bat (after a half inning ended: of the team coming up).
    public abstract void PrepareDueUp();

    // ---- Pitcher ----
    [HideInInspector] public string pitcherName = "";
    [HideInInspector] public int pitcherStrikeouts;
    [HideInInspector] public int pitcherWalks;
    [HideInInspector] public int pitcherHits;
    [HideInInspector] public int pitcherRuns;
    [HideInInspector] public int pitcherTopKmh;

    public abstract void PreparePitcher();

    // ---- Boards ----
    // The half inning that ended last; breakLeft and breakHits are -1 when not known.
    [HideInInspector] public int breakInning;
    [HideInInspector] public int breakHalf;
    [HideInInspector] public int breakRuns;
    [HideInInspector] public int breakHits = -1;
    [HideInInspector] public int breakLeft = -1;
    // Runs by inning, away then home, from inning lineFirst on: LineBlank = not played, LineUnneeded = X.
    public const int LineInnings = 9;
    public const int LineBlank = -1;
    public const int LineUnneeded = -2;
    [HideInInspector] public int lineFirst = 1;
    [HideInInspector] public int lineCurrent = -1;
    [HideInInspector] public int[] lineRuns = new int[LineInnings * 2];
    // Hits and errors: away, home.
    [HideInInspector] public int[] lineHits = new int[2];
    [HideInInspector] public int[] lineErrors = new int[2];
    // 0 = away won, 1 = home won, -1 = a tie or no result.
    [HideInInspector] public int winner = -1;

    // `final`: the game is over; otherwise a half inning just ended.
    public abstract void PrepareLineScore(bool final);

    // Both batting orders (away 0-8, home 9-17) and the starting pitchers (LineupPitcher + team), each with his
    // picture and one career value ("" = none).
    public const int LineupRows = 9;
    public const int LineupPitcher = LineupRows * 2;
    public const int LineupCount = LineupPitcher + 2;
    [HideInInspector] public string[] lineupNames = new string[LineupCount];
    [HideInInspector] public string[] lineupPositions = new string[LineupRows * 2];
    [HideInInspector] public Texture[] lineupPictures = new Texture[LineupCount];
    [HideInInspector] public string[] lineupCareerValues = new string[LineupCount];

    public abstract void PrepareLineups();

    // ---- Steals ----
    // Counts up with every steal, caught runner and pick-off; the fields describe the last one.
    [HideInInspector] public int stealSerial;
    [HideInInspector] public int stealKind;
    [HideInInspector] public string stealName = "";
    // The base he reached or was put out at (1..4), and his steals of the day (0 = not known).
    [HideInInspector] public int stealBase;
    [HideInInspector] public int stealTotal;

    // Called by the match source before it tells its listeners; `state` is the effective match state.
    public abstract void Listen();
    public abstract void Refresh(int[] state);
}
