using Tsukimi;
using UnityEngine;

// One course for every fixed step (docs/development/batted-ball-agreement.md#part-1-one-course-for-every-fixed-step).
public partial class BallBehaviour
{
    private static readonly Vector3 StepGravity = new Vector3(0f, -9.81f, 0f);
    private const float StepDrag = 0.00622f, StepMagnus = 0.00055f;

    // The height where the course passes `reach`. asBody: as the Ball flies its Rigidbody (the
    // launch velocity and the force of FixedUpdate, integrated as PhysX does), else the flight model.
    private float HeightAtForStepTest(Vector3 velocity, Vector3 spin, float step, float reach, bool asBody)
    {
        BallFlightState state = new BallFlightState();
        state.position = new Vector3(0f, 1f, 0f);
        state.velocity = asBody ? BallFlightModel.BodyVelocity(velocity, spin, StepGravity, StepDrag, StepMagnus, step) : velocity;
        for (int i = 0; i < 1000; i++)
        {
            Vector3 from = state.position;
            if (asBody)
            {
                Vector3 sampled = BallFlightModel.ReferenceVelocity(state.velocity, spin, StepGravity, StepDrag, StepMagnus, step);
                state.velocity += (StepGravity + BallFlightModel.AerodynamicAcceleration(sampled, spin, StepDrag, StepMagnus)) * step;
                state.position += state.velocity * step;
            }
            else state = BallFlightModel.Step(state, spin, StepGravity, StepDrag, StepMagnus, step);
            if (state.position.z >= reach) return Mathf.Lerp(from.y, state.position.y, (reach - from.z) / (state.position.z - from.z));
        }
        return -1000f;
    }

    [TsukimiTest(maxSteps: 60000000)]
    public void TheCourseDoesNotDependOnTheFixedStep()
    {
        Vector3 shot = new Vector3(0f, 23.78f, 43.98f);   // 50 m/s, 28.4 degrees (issue #125)
        Vector3 spin = new Vector3(-150f, 40f, 0f);
        float expected = HeightAtForStepTest(shot, spin, BallFlightModel.ReferenceStep, 112f, false);
        Assert.IsTrue(expected > 1f, "it reaches the fence in the air");
        float[] rates = { 50f, 72f, 120f, 144f };
        for (int i = 0; i < rates.Length; i++)
        {
            Assert.IsTrue(Mathf.Abs(HeightAtForStepTest(shot, spin, 1f / rates[i], 112f, false) - expected) < 0.01f, "the model");
            Assert.IsTrue(Mathf.Abs(HeightAtForStepTest(shot, spin, 1f / rates[i], 112f, true) - expected) < 0.01f, "the Rigidbody");
        }
        Assert.IsTrue(Mathf.Abs(HeightAtForStepTest(shot, spin, BallFlightModel.ReferenceStep, 112f, true) - expected) < 0.001f, "the Rigidbody at the reference step");
    }

    [TsukimiTest]
    public void TheReferenceStepIsThePlainStep()
    {
        BallFlightState state = new BallFlightState();
        state.velocity = new Vector3(3f, 10f, 40f);
        float dt = BallFlightModel.ReferenceStep;
        Vector3 v = state.velocity + (StepGravity - StepDrag * state.velocity.magnitude * state.velocity) * dt;
        state = BallFlightModel.Step(state, Vector3.zero, StepGravity, StepDrag, StepMagnus, dt);
        Assert.IsTrue((state.velocity - v).magnitude < 0.0001f);
        Assert.IsTrue((state.position - v * dt).magnitude < 0.00001f, "flights at 90 Hz are as before");
        Assert.IsTrue((BallFlightModel.BodyVelocity(v, Vector3.up, StepGravity, StepDrag, StepMagnus, dt) - v).magnitude < 0.00001f);
    }
}
