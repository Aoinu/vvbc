using Tsukimi;
using UnityEngine;

// The place where career statistics come in (docs/development/player-profile.md#career-statistics). The stadium
// screen and the broadcast ask it for each player they show; without one, or when it knows nothing of a player, they
// leave no gap. Whoever keeps the statistics implements it and decides which values come and in what order: a screen
// with room for fewer takes the first ones.
public abstract class CareerStatsSourceBehaviour : TsukimiBehaviour
{
    public const int MaxValues = 4;

    // How many values Fill found (0 = nothing is shown), and each one's caption ("AVG") and text (".312").
    [HideInInspector] public int valueCount;
    [HideInInspector] public string[] captions = new string[MaxValues];
    [HideInInspector] public string[] values = new string[MaxValues];

    // Writes the fields above for the player: his numbers as a pitcher, or as a batter. Read right after the call.
    public abstract void Fill(int playerId, bool pitching);
}
