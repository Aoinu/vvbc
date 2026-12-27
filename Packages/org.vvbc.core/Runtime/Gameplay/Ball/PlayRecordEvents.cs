// The events a client keeps for the play record (docs/development/play-record.md): what this client
// saw of the ball and of the automatic knock. Each Behaviour writes its own ring with plain array
// writes; PlayRecordBehaviour only reads the rings, and only when an umpire asks. Nothing is synced.
public static class PlayRecordEvents
{
    public const int Capacity = 64;
    // data: kind, actor, number, value.
    public const int Stride = 4;

    // Accepted states of the ball: the kind is the state's (BallBehaviour.HistoryKind*).
    // number: the state's sequence, or the pitch number of a hand pitch. value: speed in 0.1 m/s, or
    // of a possession the hold and its catch code * 16.
    public const int GroundContact = 7;     // the first of a flight; value: speed in 0.1 m/s
    public const int LateHit = 8;           // a hit was refused: it arrived too late (actor pitcher, number pitch)
    public const int CatchWithdrawn = 9;    // catches taken back by a hit of the same pitch (value: how many)
    public const int PitchShown = 10;       // a pitch started here (actor pitcher, number pitch, value speed)
    public const int LocalHit = 11;         // the local bat's contact (number: the Hit's sequence, value speed)
    public const int LocalCatch = 12;       // a catch made on this client, before anyone accepted it (value speed)

    // The automatic knock. number: the shot id.
    public const int KnockState = 20;       // synced state received (actor owner; value: 1 shown, 2 running, 4 cancelled, 8 taken, 16 first)
    public const int KnockSwing = 21;       // value: KnockPlayed, KnockLate or KnockInactive
    public const int KnockLaunch = 22;      // value: KnockPlayed, KnockLate or KnockRefused
    public const int KnockDisplay = 23;     // the batter model (value: 1 shown, 2 active)
    public const int KnockSend = 24;        // a send left this client (actor owner; value: 1 success, 2 reservation)
    public const int KnockOwner = 25;       // ownership moved (actor: the new owner)

    public const int KnockPlayed = 1;
    public const int KnockLate = 2;
    public const int KnockInactive = 3;
    public const int KnockRefused = 4;

    // PlayRecordBehaviour's own.
    public const int Clogged = 40;          // this client's sends were held back at a pitch
    public const int JudgeStopped = 41;     // the swing judge did not notice a pitch
}
