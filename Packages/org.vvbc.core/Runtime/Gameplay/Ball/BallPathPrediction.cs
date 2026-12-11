using UnityEngine;

// Where a free ball goes (docs/development/ai-fielders.md): the flight model in the air, a simple
// bounce and roll on a level floor. An estimate after the first bounce; its reader plans a ball
// on the ground again as it goes.
public static class BallPathPrediction
{
    // points[i] = the ball centre i * step seconds from `state`. Returns the number filled
    // (it ends early once the ball has all but stopped).
    public static int Fill(Vector3[] points, float step, Vector3 gravity, BallFlightState state, float floor, float drag, float magnus, float spinHalfLife,
        float spinRetention, float restitution, float friction, float rollingDecay, float rollBelowSpeed, bool rolling)
    {
        int count = 0;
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
            state = BallFlightModel.AdvanceDecayingSpin(state, state.spin, gravity, drag, magnus, step, step * 0.5f, spinHalfLife);
            if (state.position.y > floor || state.velocity.y >= 0f) continue;
            // A bounce: the vertical speed turns, friction takes from the horizontal one.
            float down = -state.velocity.y;
            Vector3 flat = state.velocity;
            flat.y = 0f;
            float speed = flat.magnitude;
            float loss = friction * (1f + restitution) * down;
            if (speed > 0.0001f) flat *= Mathf.Max(0f, speed - loss) / speed;
            float up = restitution * down;
            state.position.y = floor;
            state.spin *= spinRetention;
            if (up < rollBelowSpeed)
            {
                rolling = true;
                up = 0f;
            }
            state.velocity = new Vector3(flat.x, up, flat.z);
        }
        return count;
    }
}
