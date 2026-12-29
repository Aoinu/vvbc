using UnityEngine;

// Gravity is included in prediction; Rigidbody applies it separately at runtime.
//
// The course of a flight is the one semi-implicit Euler steps of ReferenceStep give; Step returns
// that course for any step, so clients whose physics run at different rates fly the same one
// (docs/development/batted-ball-agreement.md). state.velocity is the reference velocity: the
// velocity a Rigidbody stepped at ReferenceStep has. With another step the Rigidbody holds
// BodyVelocity of it.
public static class BallFlightModel
{
    public const float ReferenceStep = 1f / 90f;
    // A step this close to ReferenceStep needs no correction, in seconds.
    private const float SameStep = 0.00001f;

    // The Rigidbody velocity that flies the reference course with fixed steps of `step`.
    public static Vector3 BodyVelocity(Vector3 velocity, Vector3 spin, Vector3 gravity, float drag, float magnus, float step)
    {
        return velocity + (gravity + BallAerodynamics.Acceleration(velocity, spin, drag, magnus)) * ((ReferenceStep - step) * 0.5f);
    }

    // The reference velocity of a flying Rigidbody stepped by `step`.
    public static Vector3 ReferenceVelocity(Vector3 body, Vector3 spin, Vector3 gravity, float drag, float magnus, float step)
    {
        return body + (gravity + BallAerodynamics.Acceleration(body, spin, drag, magnus)) * ((step - ReferenceStep) * 0.5f);
    }

    // Rigidbody applies gravity itself, so this returns only the aerodynamic force per unit mass.
    public static Vector3 AerodynamicAcceleration(Vector3 velocity, Vector3 spin, float drag, float magnus)
    {
        return BallAerodynamics.Acceleration(velocity, spin, drag, magnus);
    }

    public static Vector3 AerodynamicAcceleration(Vector3 velocity, Vector3 spin, float drag, float magnus,
        BallWake wake, float time)
    {
        return BallAerodynamics.Acceleration(velocity, spin, drag, magnus, wake, time);
    }

    public static BallFlightState Step(BallFlightState state, Vector3 spin, Vector3 gravity,
        float drag, float magnus, float dt)
    {
        return Step(state, spin, gravity, drag, magnus, new BallWake(), dt);
    }

    // The wake is evaluated at state.time, the start of the step, as the Ball's FixedUpdate
    // does before PhysX integrates; state.time then advances by dt. The wake struct is read
    // here directly rather than passed down another call, so None costs one comparison.
    public static BallFlightState Step(BallFlightState state, Vector3 spin, Vector3 gravity,
        float drag, float magnus, BallWake wake, float dt)
    {
        Vector3 acceleration = gravity + BallAerodynamics.Acceleration(state.velocity, spin, drag, magnus);
        if (wake.mode != BallAerodynamics.WakeNone)
            acceleration += BallAerodynamics.WakeAcceleration(wake, state.velocity, state.time);
        float shift = (dt - ReferenceStep) * 0.5f;
        if (shift < SameStep && shift > -SameStep)
        {
            state.velocity += acceleration * dt;
            state.position += state.velocity * dt;
            state.time += dt;
            return state;
        }
        Vector3 sampled = state.velocity + acceleration * shift;
        acceleration = gravity + BallAerodynamics.Acceleration(sampled, spin, drag, magnus);
        if (wake.mode != BallAerodynamics.WakeNone)
            acceleration += BallAerodynamics.WakeAcceleration(wake, sampled, state.time);
        state.velocity += acceleration * dt;
        state.position += (state.velocity - acceleration * shift) * dt;
        state.time += dt;
        return state;
    }

    // Whole steps of fixedStep and a final partial one.
    public static BallFlightState Advance(BallFlightState state, Vector3 spin, Vector3 gravity,
        float drag, float magnus, float duration, float fixedStep)
    {
        return Advance(state, spin, gravity, drag, magnus, new BallWake(), duration, fixedStep);
    }

    public static BallFlightState Advance(BallFlightState state, Vector3 spin, Vector3 gravity,
        float drag, float magnus, BallWake wake, float duration, float fixedStep)
    {
        if (duration <= 0f || fixedStep <= 0f) return state;
        float remaining = duration;
        while (remaining > 0.000001f)
        {
            float dt = Mathf.Min(remaining, fixedStep);
            state = Step(state, spin, gravity, drag, magnus, wake, dt);
            remaining -= dt;
        }
        return state;
    }

    // A bounce on the ground (docs/development/ball-flight-model.md#ground-bounce). state is the
    // ball just before the contact, the result the ball right after it (position and time
    // unchanged); normal is the ground's unit normal, pointing away from it. Along the normal the
    // closing speed turns and keeps `restitution` of itself. Along the ground, friction acts on the
    // slip of the contact point (the centre's velocity and the spin together): its impulse is at
    // most friction x (1 + restitution) x the closing speed, and never more than what ends the slip
    // (2/7 of it for a solid sphere), where the ball grips and leaves rolling. What the centre
    // loses becomes spin; spinRetention then scales the whole spin. A state moving away from the
    // ground is returned unchanged. The Ball and the AI's path prediction share this function.
    public static BallFlightState GroundBounce(BallFlightState state, Vector3 normal, float radius,
        float restitution, float friction, float spinRetention)
    {
        float closing = -Vector3.Dot(state.velocity, normal);
        if (!(closing > 0f)) return state;
        Vector3 along = state.velocity + normal * closing;
        Vector3 spin = state.spin;
        Vector3 slip = along - Vector3.Cross(spin, normal) * radius;
        float slipSpeed = slip.magnitude;
        float impulse = Mathf.Min(friction * (1f + restitution) * closing, slipSpeed * (2f / 7f));
        if (slipSpeed > 0.0001f && impulse > 0f)
        {
            Vector3 direction = slip / slipSpeed;
            along -= direction * impulse;
            if (radius > 0f) spin += Vector3.Cross(normal, direction) * (2.5f * impulse / radius);
        }
        state.velocity = along + normal * (restitution * closing);
        state.spin = spin * spinRetention;
        return state;
    }

    // Rigidbody.angularDrag that halves the spin every halfLife seconds; 0 means no damping.
    public static float AngularDragForHalfLife(float halfLife)
    {
        return halfLife > 0f ? Mathf.Log(2f) / halfLife : 0f;
    }

    // Spin remaining after dt with the given half-life; a non-positive half-life means no decay.
    public static Vector3 DecaySpin(Vector3 spin, float halfLife, float dt)
    {
        if (halfLife <= 0f || dt <= 0f) return spin;
        return spin * Mathf.Pow(0.5f, dt / halfLife);
    }

    // Same stepping as Advance, but the spin halves every halfLife seconds.
    // The final spin is returned in state.spin.
    public static BallFlightState AdvanceDecayingSpin(BallFlightState state, Vector3 spin, Vector3 gravity,
        float drag, float magnus, float duration, float fixedStep, float halfLife)
    {
        return AdvanceDecayingSpin(state, spin, gravity, drag, magnus, new BallWake(), duration, fixedStep, halfLife);
    }

    // Network catch-up: integrates from state.time with the flight's wake (None for anything
    // but a pitch). The time reached is returned in state.time.
    public static BallFlightState AdvanceDecayingSpin(BallFlightState state, Vector3 spin, Vector3 gravity,
        float drag, float magnus, BallWake wake, float duration, float fixedStep, float halfLife)
    {
        state.spin = spin;
        if (duration <= 0f || fixedStep <= 0f) return state;
        float remaining = duration;
        while (remaining > 0.000001f)
        {
            float dt = Mathf.Min(remaining, fixedStep);
            Vector3 stepSpin = state.spin;
            state = Step(state, stepSpin, gravity, drag, magnus, wake, dt);
            state.spin = DecaySpin(stepSpin, halfLife, dt);
            remaining -= dt;
        }
        return state;
    }
}
