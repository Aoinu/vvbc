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
    // (it ends early once the ball has all but stopped). ballStep: the physics step the ball itself
    // flies with. Both move with the velocity at the end of a step and take the air's force from its
    // start, so each is half a step of the velocity gained ahead in position and half a step of the
    // change of acceleration behind in velocity. With the longer steps here a high fly would come out
    // 0.4 to 0.6 m too low where it comes down: that difference is taken out again at every sample.
    public static int Fill(Vector3[] points, float step, Vector3 gravity, BallFlightState state, float floor, float drag, float magnus, float spinHalfLife,
        float spinRetention, float restitution, float friction, float rollingDecay, float rollBelowSpeed, bool rolling, float ballStep)
    {
        int count = 0;
        float flightStep = step / StepsPerSample;
        float excess = (flightStep - ballStep) * 0.5f;
        float perSecond = excess / step;
        Vector3 lastGain = Vector3.zero;
        bool hasLast = false;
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
            Vector3 before = state.velocity;
            state = BallFlightModel.AdvanceDecayingSpin(state, state.spin, gravity, drag, magnus, step, flightStep, spinHalfLife);
            Vector3 gain = state.velocity - before;
            state.position -= gain * excess;
            if (hasLast) state.velocity += (gain - lastGain) * perSecond;
            lastGain = gain;
            hasLast = true;
            if (state.position.y > floor || state.velocity.y >= 0f) continue;
            // A bounce, as the Ball computes it (the floor is one ball radius above the ground).
            hasLast = false;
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
