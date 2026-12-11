using Tsukimi;
using UnityEngine;

// Everything the AI director needs from outside Ball/Ai/ (docs/development/ai-fielders.md): the
// ball's state, its predicted path, the throw solver and the ball commands. Ball/Ai/ sees none of
// Ball/ or Match/ (parent and sibling folders); the root adapter (AiAdapterBehaviour) implements
// this. Values travel through the public fields, so a query is one call whatever it returns.
public abstract class AiGameSourceBehaviour : TsukimiBehaviour
{
    // ---- The ball (ReadBall) ----
    public const int BallNone = 0;     // no ball, staged or hidden
    public const int BallPitch = 1;    // a pitch flight (from its release until it is hit, held or staged)
    public const int BallBatted = 2;   // a batted flight (a knock shot too), in the air or on the ground
    public const int BallLoose = 3;    // any other free ball: a throw, a drop
    public const int BallHeld = 4;
    [HideInInspector] public int ballState;
    [HideInInspector] public int ballHolder;       // BallHeld: a playerId or an AI actor id
    [HideInInspector] public int ballSerial;       // changes with every new flight or hold
    [HideInInspector] public bool ballGrounded;    // the flight has touched the ground
    [HideInInspector] public Vector3 ballPosition;
    [HideInInspector] public Vector3 ballVelocity;
    public abstract void ReadBall();

    // ---- Its path from now (PredictPath): pathPoints[i] at i * PathStep seconds ----
    public const int PathCapacity = 200;
    public const float PathStep = 0.05f;
    [HideInInspector] public int pathCount;
    [HideInInspector] public Vector3[] pathPoints;
    [HideInInspector] public float pathGroundHeight;
    public abstract void PredictPath();

    // ---- A throw: throwFrom, throwTarget and throwSpeed in; the launch out ----
    [HideInInspector] public Vector3 throwFrom;
    [HideInInspector] public Vector3 throwTarget;
    [HideInInspector] public float throwSpeed;
    [HideInInspector] public Vector3 throwVelocity;
    [HideInInspector] public Vector3 throwSpin;
    public abstract void SolveThrow();

    // The AI actor throwActor releases the ball it holds at throwFrom with throwVelocity and
    // throwSpin (zero velocity: a drop). False when it does not hold the ball here.
    [HideInInspector] public int throwActor;
    public abstract bool ReleaseBall();

    // The AI actor tagActor, holding the ball, touched the runner tagTarget (a playerId) at
    // tagPosition now. tagRetry out: the tag could not be taken yet and may be handed in again.
    [HideInInspector] public int tagActor;
    [HideInInspector] public int tagTarget;
    [HideInInspector] public Vector3 tagPosition;
    [HideInInspector] public bool tagRetry;
    public abstract void TagRunner();

    // An AI actor's base contact that matters to a play began (the director's contact arrays).
    public abstract void ContactsChanged();
}
