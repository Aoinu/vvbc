using UnityEngine;

// Where a free ball goes (docs/development/ai-fielders.md): the flight model in the air, the
// ball's own ground bounce (BallFlightModel.GroundBounce) and a roll on a level floor. An estimate
// after the first bounce; its reader plans a ball on the ground again as it goes.
public static class BallPathPrediction
{
    private const float BallRadius = 0.0366f;
    // The flight is computed in steps of half a sample.
    private const float StepsPerSample = 2f;

    // points[i] = the ball centre i * step seconds from `state`. Returns the number filled
    // (it ends early once the ball has all but stopped).
    public static int Fill(Vector3[] points, float step, Vector3 gravity, BallFlightState state, float floor, float drag, float magnus, float spinHalfLife,
        float spinRetention, float restitution, float friction, float rollingDecay, float rollBelowSpeed, bool rolling)
    {
        int count = 0;
        float flightStep = step / StepsPerSample;
        float keep = Mathf.Exp(-Mathf.Max(0f, rollingDecay) * step);
        while (count < points.Length)
        {
            points[count] = state.position;
            count++;
            if (rolling)
            {
                Vector3 v = state.velocity;
                v.y = 0f;
                if (v.sqrMagnitude < 0.04f) break;
                state.position += v * step;
                state.position.y = floor;
                state.velocity = v * keep;
                continue;
            }
            state = BallFlightModel.AdvanceDecayingSpin(state, state.spin, gravity, drag, magnus, step, flightStep, spinHalfLife);
            if (state.position.y > floor || state.velocity.y >= 0f) continue;
            // A bounce, as the Ball computes it (the floor is one ball radius above the ground).
            state = BallFlightModel.GroundBounce(state, Vector3.up, BallRadius, restitution, friction, spinRetention);
            state.position.y = floor;
            if (state.velocity.y < rollBelowSpeed)
            {
                rolling = true;
                state.velocity.y = 0f;
            }
        }
        return count;
    }
}
