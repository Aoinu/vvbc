using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VVBC.Toolchain
{
    // Builds the AI fielders' own animation clips (docs/development/ai-fielders.md, "Avatar and
    // animations"): key poses written as numbers below are posed on a humanoid model, read back as
    // humanoid muscles and written as humanoid clips, so the clips play on any humanoid avatar.
    //
    // A pose is given in the character's frame (+Z the way it faces, +X its right, +Y up):
    // the hips' place and lean, the bends of spine and chest, where the head looks, each foot's
    // place on the ground (legs are solved to reach them) and each arm as two directions (upper
    // arm, forearm) with the hand's fingers and palm. Lengths are in units of the standing hip
    // height, so the same numbers fit a model of any size.
    //
    // Sources for the key poses: the phases and joint angles of an infielder's throw (stride,
    // arm cocking, acceleration, follow-through; elbow about 90 degrees and shoulder abducted
    // about 90 degrees at foot contact and release, stride 67-83 % of height), the infielder's
    // fielding position (feet wider than the shoulders, hips low, glove out in front on the
    // ground, bare hand above it, then funnelled to the belly), the catcher's primary stance
    // (feet shoulder width or wider with toes out, hips below the knees, glove elbow in front of
    // the knee, bare hand behind) and a fly caught above the forehead with both hands.
    public static class AiFielderAnimationBuilder
    {
        public const string ModelPath = "Assets/Anagura_Works/PUDDLE/PUDDLE Baseball.prefab";
        public const string ClipFolder = "Assets/VirtualVenueBaseballComponents/Animations/AiFielder";
        const float FrameRate = 60f;

        public class Arm
        {
            public Vector3 upper, fore, fingers, palm;
            public bool chest;   // directions in the chest's frame instead of the character's
        }

        public class Foot
        {
            public Vector3 at;       // x, z in hip heights; y = lift of the ankle
            public float yaw, pitch; // toes out (+ = to the right), heel up (+)
            public Vector3 knee = new Vector3(0f, 0f, 1f);
        }

        public class Pose
        {
            public float time;
            public Vector3 hips = new Vector3(0f, 1f, 0f);   // x, z offsets and height, in hip heights
            public Vector3 hipsTurn, spine, chest, head;     // Euler degrees: x forward lean, y turn right, z roll
            public Foot left = new Foot(), right = new Foot();
            public Arm leftArm, rightArm;
            public float glove = 0.3f;   // curl of the glove hand's fingers, 0 open .. 1 closed
            public float grip = 0.5f;    // curl of the throwing hand's fingers
        }

        static Vector3 V(float x, float y, float z) { return new Vector3(x, y, z); }
        static Arm A(Vector3 upper, Vector3 fore, Vector3 fingers, Vector3 palm, bool chest = false) { return new Arm { upper = upper, fore = fore, fingers = fingers, palm = palm, chest = chest }; }
        static Foot F(float x, float y, float z, float yaw, float pitch = 0f, float kneeOut = 0f) { return new Foot { at = V(x, y, z), yaw = yaw, pitch = pitch, knee = V(kneeOut, 0f, 1f) }; }

        // ---------------------------------------------------------------- the poses

        // Hands together in front of the belly, the ball in the glove.
        static Arm GloveAtBelly() { return A(V(-0.45f, -0.85f, 0.25f), V(0.75f, 0.25f, 0.6f), V(0.8f, 0.3f, 0.5f), V(0f, 0.3f, -1f)); }
        static Arm HandAtBelly() { return A(V(0.45f, -0.85f, 0.25f), V(-0.75f, 0.25f, 0.6f), V(-0.8f, 0.3f, 0.5f), V(0f, 0.3f, -1f)); }
        static Arm GloveDown() { return A(V(-0.25f, -0.95f, 0.1f), V(-0.1f, -0.9f, 0.4f), V(0f, -0.9f, 0.4f), V(1f, 0f, 0f)); }
        static Arm HandDown() { return A(V(0.25f, -0.95f, 0.1f), V(0.1f, -0.9f, 0.4f), V(0f, -0.9f, 0.4f), V(-1f, 0f, 0f)); }

        static Pose Stand(float time)
        {
            return new Pose
            {
                time = time, hips = V(0f, 0.95f, 0f), hipsTurn = V(5f, 0f, 0f), spine = V(3f, 0f, 0f),
                left = F(-0.3f, 0f, 0f, -10f, 0f, -0.2f), right = F(0.3f, 0f, 0f, 10f, 0f, 0.2f),
                leftArm = GloveDown(), rightArm = HandDown(),
            };
        }

        // The infielder's ready position: wide base, hips low, the glove open in front of the knees.
        static Pose ReadyPose(float time, float breath)
        {
            return new Pose
            {
                time = time, hips = V(0f, 0.72f - breath * 0.01f, -0.1f), hipsTurn = V(28f, 0f, 0f), spine = V(12f + breath, 0f, 0f), chest = V(8f, 0f, 0f), head = V(-5f, 0f, 0f),
                left = F(-0.55f, 0f, 0.05f, -18f, 0f, -0.45f), right = F(0.55f, 0f, -0.05f, 18f, 0f, 0.45f),
                leftArm = A(V(-0.3f, -0.75f, 0.6f), V(0.1f, -0.55f, 0.85f), V(0f, -0.75f, 0.65f), V(0f, 0.65f, 0.75f)),
                rightArm = A(V(0.3f, -0.75f, 0.6f), V(-0.1f, -0.55f, 0.85f), V(0f, -0.6f, 0.8f), V(-1f, 0f, 0f)),
                glove = 0.05f, grip = 0.2f,
            };
        }

        static Pose[] Ready() { return new[] { ReadyPose(0f, 0f), ReadyPose(1f, 1.5f), ReadyPose(2f, 0f) }; }

        // A grounder: the glove on the ground out in front, the bare hand above it, then the ball
        // is brought up to the belly.
        static Pose[] CatchLow()
        {
            Func<float, float, Pose> down = (time, close) => new Pose
            {
                time = time, hips = V(0f, 0.5f, -0.25f), hipsTurn = V(48f, 0f, 0f), spine = V(16f, 0f, 0f), chest = V(10f, 0f, 0f), head = V(30f, 0f, 0f),
                left = F(-0.65f, 0f, 0.1f, -20f, 0f, -0.6f), right = F(0.65f, 0f, -0.05f, 20f, 0f, 0.6f),
                leftArm = A(V(-0.1f, -0.75f, 0.65f), V(0.1f, -0.8f, 0.6f), V(0f, -0.9f, 0.45f), V(0f, 0.45f, 0.9f)),
                rightArm = A(V(0.15f, -0.6f, 0.8f), V(-0.15f - close * 0.1f, -0.65f - close * 0.15f, 0.75f), V(-0.2f, -0.5f, 0.85f), V(0f, -0.85f, -0.5f)),
                glove = 0.05f + close * 0.6f, grip = 0.2f,
            };
            var up = Stand(0.55f);
            up.hips = V(0f, 0.8f, -0.05f); up.hipsTurn = V(18f, 0f, 0f); up.spine = V(8f, 0f, 0f); up.head = V(5f, 0f, 0f);
            up.left = F(-0.55f, 0f, 0.05f, -18f, 0f, -0.4f); up.right = F(0.55f, 0f, -0.05f, 18f, 0f, 0.4f);
            up.leftArm = GloveAtBelly(); up.rightArm = HandAtBelly(); up.glove = 0.7f;
            return new[] { down(0f, 0f), down(0.15f, 1f), up };
        }

        // A throw or a liner at the chest: the glove out in front, then pulled in.
        static Pose[] CatchMid()
        {
            var reach = Stand(0f);
            reach.hips = V(0f, 0.88f, 0f); reach.hipsTurn = V(10f, 0f, 0f);
            reach.left = F(-0.4f, 0f, 0.1f, -12f, 0f, -0.3f); reach.right = F(0.4f, 0f, -0.05f, 12f, 0f, 0.3f);
            reach.leftArm = A(V(-0.15f, -0.25f, 0.95f), V(0.05f, 0.35f, 0.95f), V(0f, 1f, 0.15f), V(0f, -0.15f, 1f));
            reach.rightArm = A(V(0.3f, -0.6f, 0.7f), V(-0.25f, 0.45f, 0.85f), V(-0.2f, 0.9f, 0.3f), V(-0.9f, -0.2f, 0.3f));
            reach.glove = 0.05f; reach.grip = 0.2f;
            var closed = Stand(0.12f);
            closed.hips = reach.hips; closed.hipsTurn = reach.hipsTurn; closed.left = reach.left; closed.right = reach.right;
            closed.leftArm = A(V(-0.2f, -0.45f, 0.85f), V(0.1f, 0.4f, 0.9f), V(0f, 1f, 0.15f), V(0f, -0.15f, 1f));
            closed.rightArm = reach.rightArm; closed.glove = 0.7f;
            var held = Stand(0.45f);
            held.hips = V(0f, 0.9f, 0f); held.left = reach.left; held.right = reach.right;
            held.leftArm = GloveAtBelly(); held.rightArm = HandAtBelly(); held.glove = 0.7f;
            return new[] { reach, closed, held };
        }

        // A fly: the glove above the forehead with the bare hand beside it, then brought down.
        static Pose[] CatchHigh()
        {
            var reach = Stand(0f);
            reach.hips = V(0f, 0.93f, -0.03f); reach.hipsTurn = V(-4f, 0f, 0f); reach.spine = V(-4f, 0f, 0f); reach.head = V(-30f, 0f, 0f);
            reach.left = F(-0.4f, 0f, 0.15f, -12f, 0f, -0.3f); reach.right = F(0.4f, 0f, -0.1f, 15f, 0f, 0.3f);
            reach.leftArm = A(V(-0.35f, 0.75f, 0.55f), V(0.3f, 0.85f, 0.4f), V(0.1f, 0.95f, -0.2f), V(0f, 0.2f, 1f));
            reach.rightArm = A(V(0.35f, 0.75f, 0.55f), V(-0.3f, 0.85f, 0.4f), V(-0.1f, 0.95f, -0.2f), V(0f, 0.2f, 1f));
            reach.glove = 0.05f; reach.grip = 0.2f;
            var closed = Stand(0.12f);
            closed.hips = reach.hips; closed.hipsTurn = reach.hipsTurn; closed.spine = reach.spine; closed.head = V(-25f, 0f, 0f); closed.left = reach.left; closed.right = reach.right;
            closed.leftArm = A(V(-0.35f, 0.65f, 0.65f), V(0.3f, 0.8f, 0.5f), V(0.1f, 0.95f, -0.2f), V(0f, 0.2f, 1f));
            closed.rightArm = A(V(0.35f, 0.65f, 0.65f), V(-0.35f, 0.8f, 0.5f), V(-0.1f, 0.95f, -0.2f), V(0f, 0.2f, 1f));
            closed.glove = 0.7f;
            var held = Stand(0.5f);
            held.left = reach.left; held.right = reach.right;
            held.leftArm = GloveAtBelly(); held.rightArm = HandAtBelly(); held.glove = 0.7f;
            return new[] { reach, closed, held };
        }

        // A right-handed overhand throw to where the character faces. The release is at
        // ThrowRelease seconds; the stride is centred on the character's place (the body does not
        // travel: the plan moves it, never an animation).
        public const float ThrowRelease = 0.7f;

        static Pose[] Throw()
        {
            // The ball in the glove at the belly.
            var gather = Stand(0f);
            gather.hips = V(0f, 0.88f, 0f); gather.hipsTurn = V(10f, 0f, 0f);
            gather.left = F(-0.4f, 0f, 0.05f, -12f, 0f, -0.3f); gather.right = F(0.4f, 0f, -0.05f, 12f, 0f, 0.3f);
            gather.leftArm = GloveAtBelly(); gather.rightArm = HandAtBelly(); gather.glove = 0.7f; gather.grip = 0.3f;
            // The right foot turns square to the target, the body turns side-on, the hands part.
            var pivot = new Pose
            {
                time = 0.22f, hips = V(0.05f, 0.85f, -0.15f), hipsTurn = V(4f, 60f, 0f), spine = V(2f, 8f, 0f), chest = V(0f, 8f, 0f), head = V(0f, 5f, 0f),
                left = F(-0.25f, 0.2f, 0.25f, 30f, 15f, -0.3f), right = F(0.15f, 0f, -0.3f, 80f, 0f, 0.6f),
                leftArm = A(V(-0.5f, -0.7f, 0.5f), V(0.3f, 0.5f, 0.8f), V(0.3f, 0.8f, 0.5f), V(0.8f, -0.2f, -0.5f), true),
                rightArm = A(V(0.6f, -0.7f, 0.3f), V(-0.2f, 0.3f, 0.9f), V(-0.2f, 0.5f, 0.8f), V(-0.8f, -0.2f, -0.5f), true),
                glove = 0.5f, grip = 0.9f,
            };
            // Front foot contact: side-on, the glove toward the target, the elbow at shoulder
            // height bent about 90 degrees, the forearm up.
            var contact = new Pose
            {
                time = 0.45f, hips = V(0f, 0.74f, 0f), hipsTurn = V(0f, 78f, -4f), spine = V(0f, 6f, 0f), chest = V(0f, 6f, 0f), head = V(0f, 10f, 0f),
                left = F(-0.1f, 0f, 0.62f, 15f, 0f, -0.2f), right = F(0.1f, 0f, -0.6f, 85f, 0f, 0.7f),
                leftArm = A(V(-1f, -0.05f, 0.15f), V(-0.9f, -0.2f, 0.4f), V(-0.9f, -0.3f, 0.3f), V(0f, -1f, 0f), true),
                rightArm = A(V(1f, 0.05f, -0.2f), V(0.15f, 0.85f, 0.5f), V(0.1f, 0.9f, 0.4f), V(0.3f, -0.4f, 0.85f), true),
                glove = 0.5f, grip = 0.9f,
            };
            // The hips and chest open to the target, the forearm lies back (maximum external rotation).
            var cocked = new Pose
            {
                time = 0.6f, hips = V(0f, 0.72f, 0.2f), hipsTurn = V(8f, 25f, -6f), spine = V(-4f, 2f, -4f), chest = V(-4f, 2f, -4f), head = V(0f, 0f, 0f),
                left = F(-0.1f, 0f, 0.62f, 10f, 0f, -0.2f), right = F(0.12f, 0.05f, -0.58f, 60f, 35f, 0.5f),
                leftArm = A(V(-0.6f, -0.75f, 0.25f), V(0.4f, 0.6f, 0.7f), V(0.5f, 0.7f, 0.5f), V(0.7f, -0.3f, -0.6f), true),
                rightArm = A(V(1f, 0.15f, -0.1f), V(0.1f, 0.35f, -0.93f), V(0.1f, 0.2f, -1f), V(0f, 1f, 0.2f), true),
                glove = 0.6f, grip = 0.9f,
            };
            // The release: the trunk over the front leg, the arm long toward the target at
            // three-quarter height, the glove tucked at the chest.
            var release = new Pose
            {
                time = ThrowRelease, hips = V(0f, 0.72f, 0.32f), hipsTurn = V(14f, -8f, -8f), spine = V(7f, -8f, -6f), chest = V(6f, -8f, -6f), head = V(0f, 0f, 0f),
                left = F(-0.1f, 0f, 0.62f, 8f, 0f, -0.15f), right = F(0.15f, 0.12f, -0.5f, 30f, 60f, 0.3f),
                leftArm = A(V(-0.55f, -0.8f, 0.2f), V(0.5f, 0.65f, 0.55f), V(0.5f, 0.7f, 0.5f), V(0.7f, -0.3f, -0.6f), true),
                rightArm = A(V(0.5f, 0.4f, 0.77f), V(0.25f, 0.4f, 0.88f), V(0.15f, 0.2f, 0.97f), V(0f, -0.97f, 0.2f)),
                glove = 0.6f, grip = 0.1f,
            };
            // The follow-through: the arm across the body to the outside of the front knee, the
            // back foot coming round.
            var follow = new Pose
            {
                time = 0.92f, hips = V(-0.03f, 0.7f, 0.38f), hipsTurn = V(40f, -45f, -6f), spine = V(14f, -12f, 0f), chest = V(10f, -12f, 0f), head = V(-35f, 30f, 0f),
                left = F(-0.1f, 0f, 0.62f, 5f, 0f, -0.15f), right = F(0.45f, 0.1f, 0.1f, 10f, 30f, 0.3f),
                leftArm = A(V(-0.6f, -0.75f, -0.1f), V(0.3f, 0.5f, 0.8f), V(0.4f, 0.6f, 0.6f), V(0.7f, -0.3f, -0.6f), true),
                rightArm = A(V(0.1f, -0.75f, 0.65f), V(-0.6f, -0.75f, 0.25f), V(-0.6f, -0.8f, 0.1f), V(0.6f, -0.5f, 0.6f), true),
                glove = 0.5f, grip = 0.2f,
            };
            var recover = Stand(1.3f);
            return new[] { gather, pivot, contact, cocked, release, follow, recover };
        }

        // The catcher's primary stance: a deep squat on the balls of the feet, toes out, the mitt
        // held out as a target with its elbow in front of the knee, the bare hand behind the leg.
        static Pose SquatPose(float time, float reach, float close, float breath)
        {
            return new Pose
            {
                time = time, hips = V(0f, 0.42f - breath * 0.008f, -0.2f), hipsTurn = V(22f, 0f, 0f), spine = V(8f + breath, 0f, 0f), chest = V(4f, 0f, 0f), head = V(-8f, 0f, 0f),
                left = F(-0.6f, 0.03f, 0.05f, -38f, 12f, -0.9f), right = F(0.6f, 0.03f, 0f, 38f, 12f, 0.9f),
                leftArm = A(V(-0.2f, -0.35f + reach * 0.1f, 0.9f), V(0.15f, 0.3f, 0.95f), V(0f, 1f, 0.2f), V(0f, -0.2f, 1f)),
                rightArm = A(V(0.45f, -0.85f, -0.2f), V(0.2f, -0.75f, -0.6f), V(0f, -0.9f, -0.4f), V(-1f, 0f, 0f)),
                glove = 0.05f + close * 0.65f, grip = 0.4f,
            };
        }

        static Pose[] Squat() { return new[] { SquatPose(0f, 0f, 0f, 0f), SquatPose(1.2f, 0f, 0f, 1.5f), SquatPose(2.4f, 0f, 0f, 0f) }; }

        // The catcher receives in the squat: the mitt meets the ball, closes and gives a little.
        static Pose[] SquatCatch() { return new[] { SquatPose(0f, 1f, 0f, 0f), SquatPose(0.1f, 0.3f, 1f, 0f), SquatPose(0.5f, 0f, 1f, 0f) }; }

        public static readonly string[] ClipNames = { "AiFielder Ready", "AiFielder Catch Low", "AiFielder Catch Mid", "AiFielder Catch High", "AiFielder Throw", "AiFielder Catcher Squat", "AiFielder Catcher Catch" };

        static Pose[] Keys(string name)
        {
            switch (name)
            {
                case "AiFielder Ready": return Ready();
                case "AiFielder Catch Low": return CatchLow();
                case "AiFielder Catch Mid": return CatchMid();
                case "AiFielder Catch High": return CatchHigh();
                case "AiFielder Throw": return Throw();
                case "AiFielder Catcher Squat": return Squat();
                default: return SquatCatch();
            }
        }

        static bool Loops(string name) { return name == "AiFielder Ready" || name == "AiFielder Catcher Squat"; }

        // ---------------------------------------------------------------- posing the model

        class Rig
        {
            public GameObject root;
            public Animator animator;
            public Dictionary<HumanBodyBones, Transform> bone = new Dictionary<HumanBodyBones, Transform>();
            public Dictionary<Transform, Quaternion> restRotation = new Dictionary<Transform, Quaternion>();
            public Dictionary<Transform, Vector3> restPosition = new Dictionary<Transform, Vector3>();
            public float hipHeight;

            public Transform B(HumanBodyBones b) { return bone[b]; }
        }

        static Rig Open()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (!prefab) throw new InvalidOperationException("The model to pose is missing: " + ModelPath);
            var rig = new Rig { root = UnityEngine.Object.Instantiate(prefab) };
            rig.root.hideFlags = HideFlags.HideAndDontSave;
            rig.root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            rig.animator = rig.root.GetComponent<Animator>();
            foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (b == HumanBodyBones.LastBone) continue;
                var t = rig.animator.GetBoneTransform(b);
                if (t) rig.bone[b] = t;
            }
            foreach (var t in rig.root.GetComponentsInChildren<Transform>(true))
            {
                rig.restRotation[t] = t.rotation;
                rig.restPosition[t] = t.position;
            }
            rig.hipHeight = rig.B(HumanBodyBones.Hips).position.y - rig.B(HumanBodyBones.LeftFoot).position.y;
            return rig;
        }

        static Quaternion Frame(Vector3 forward, Vector3 up)
        {
            forward = forward.normalized;
            up = Vector3.ProjectOnPlane(up, forward).normalized;
            return Quaternion.LookRotation(forward, up);
        }

        // Turns a bone so that the line to its child points along a direction.
        static void Aim(Transform bone, Transform child, Vector3 direction)
        {
            bone.rotation = Quaternion.FromToRotation(child.position - bone.position, direction) * bone.rotation;
        }

        static void Apply(Rig rig, Pose pose)
        {
            foreach (var kv in rig.restRotation) kv.Key.rotation = kv.Value;
            float h = rig.hipHeight;
            var hips = rig.B(HumanBodyBones.Hips);
            float ankle = rig.restPosition[rig.B(HumanBodyBones.LeftFoot)].y;
            Vector3 hipsRest = rig.restPosition[hips];
            hips.position = new Vector3(hipsRest.x + pose.hips.x * h, ankle + pose.hips.y * h, hipsRest.z + pose.hips.z * h);
            Quaternion hipsFrame = Quaternion.Euler(0f, pose.hipsTurn.y, 0f) * Quaternion.Euler(pose.hipsTurn.x, 0f, pose.hipsTurn.z);
            hips.rotation = hipsFrame * rig.restRotation[hips];
            Quaternion spineFrame = hipsFrame * Quaternion.Euler(pose.spine);
            rig.B(HumanBodyBones.Spine).rotation = spineFrame * rig.restRotation[rig.B(HumanBodyBones.Spine)];
            Quaternion chestFrame = spineFrame * Quaternion.Euler(pose.chest);
            rig.B(HumanBodyBones.Chest).rotation = chestFrame * rig.restRotation[rig.B(HumanBodyBones.Chest)];
            // The head looks where the pose says, in the character's frame.
            Quaternion headFrame = Quaternion.Euler(0f, pose.head.y, 0f) * Quaternion.Euler(pose.head.x, 0f, pose.head.z);
            var neck = rig.B(HumanBodyBones.Neck);
            neck.rotation = Quaternion.Slerp(chestFrame, headFrame, 0.5f) * rig.restRotation[neck];
            rig.B(HumanBodyBones.Head).rotation = headFrame * rig.restRotation[rig.B(HumanBodyBones.Head)];

            Leg(rig, pose.left, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, hipsRest, ankle);
            Leg(rig, pose.right, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, hipsRest, ankle);
            ArmPose(rig, pose.leftArm, chestFrame, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, Vector3.left);
            ArmPose(rig, pose.rightArm, chestFrame, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, Vector3.right);
        }

        static void Leg(Rig rig, Foot foot, HumanBodyBones upperBone, HumanBodyBones lowerBone, HumanBodyBones footBone, Vector3 hipsRest, float ankle)
        {
            float h = rig.hipHeight;
            var upper = rig.B(upperBone);
            var lower = rig.B(lowerBone);
            var end = rig.B(footBone);
            float a = Vector3.Distance(rig.restPosition[upper], rig.restPosition[lower]);
            float b = Vector3.Distance(rig.restPosition[lower], rig.restPosition[end]);
            Vector3 target = new Vector3(hipsRest.x + foot.at.x * h, ankle + foot.at.y * h, hipsRest.z + foot.at.z * h);
            Vector3 toTarget = target - upper.position;
            float d = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(a - b) + 0.001f, a + b - 0.001f);
            Vector3 axis = toTarget.normalized;
            // The knee lies off the hip-ankle line toward the pose's knee direction.
            Vector3 pole = Vector3.ProjectOnPlane(foot.knee.normalized, axis).normalized;
            float along = (a * a - b * b + d * d) / (2f * d);
            float off = Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
            Vector3 knee = upper.position + axis * along + pole * off;
            Aim(upper, lower, knee - upper.position);
            Aim(lower, end, upper.position + axis * d - lower.position);
            // Toes out by the yaw; heel up: the foot pitches about its own right axis, toes down.
            end.rotation = Quaternion.Euler(0f, foot.yaw, 0f) * Quaternion.Euler(foot.pitch, 0f, 0f) * rig.restRotation[end];
        }

        static void ArmPose(Rig rig, Arm arm, Quaternion chestFrame, HumanBodyBones upperBone, HumanBodyBones lowerBone, HumanBodyBones handBone, Vector3 restFingers)
        {
            if (arm == null) return;
            Quaternion frame = arm.chest ? chestFrame : Quaternion.identity;
            var upper = rig.B(upperBone);
            var lower = rig.B(lowerBone);
            var hand = rig.B(handBone);
            Aim(upper, lower, frame * arm.upper);
            Aim(lower, hand, frame * arm.fore);
            // At rest (T-pose) the fingers point along the arm and the palm faces down.
            Quaternion rest = Frame(restFingers, Vector3.up);
            Quaternion now = Frame(frame * arm.fingers, -(frame * arm.palm));
            hand.rotation = now * Quaternion.Inverse(rest) * rig.restRotation[hand];
        }

        // ---------------------------------------------------------------- baking

        static string CurveName(string muscle)
        {
            foreach (var side in new[] { "Left", "Right" })
                foreach (var finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
                {
                    string prefix = side + " " + finger + " ";
                    if (muscle.StartsWith(prefix)) return side + "Hand." + finger + "." + muscle.Substring(prefix.Length);
                }
            return muscle;
        }

        static void Fingers(float[] muscles, string side, float curl, float thumb)
        {
            for (int i = 0; i < HumanTrait.MuscleCount; i++)
            {
                string name = HumanTrait.MuscleName[i];
                if (!name.StartsWith(side + " ")) continue;
                bool finger = name.Contains("Index") || name.Contains("Middle") || name.Contains("Ring") || name.Contains("Little");
                bool isThumb = name.Contains("Thumb");
                if (!finger && !isThumb) continue;
                if (name.EndsWith("Spread")) muscles[i] = isThumb ? 0.2f : Mathf.Lerp(0.3f, -0.2f, curl);
                else muscles[i] = Mathf.Lerp(0.7f, -0.9f, isThumb ? thumb : curl);   // 1 = stretched open, -1 = curled
            }
        }

        static AnimationClip Bake(Rig rig, string name)
        {
            var keys = Keys(name);
            var handler = new HumanPoseHandler(rig.animator.avatar, rig.root.transform);
            var human = new HumanPose();
            int count = HumanTrait.MuscleCount;
            var muscle = new AnimationCurve[count];
            for (int i = 0; i < count; i++) muscle[i] = new AnimationCurve();
            var rootT = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };
            var rootQ = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };
            Quaternion last = Quaternion.identity;
            Vector3 rest = rig.restPosition[rig.B(HumanBodyBones.Hips)];
            for (int k = 0; k < keys.Length; k++)
            {
                Apply(rig, keys[k]);
                handler.GetHumanPose(ref human);
                Fingers(human.muscles, "Left", keys[k].glove, keys[k].glove * 0.6f);
                Fingers(human.muscles, "Right", keys[k].grip, keys[k].grip * 0.8f);
                float time = keys[k].time;
                for (int i = 0; i < count; i++) muscle[i].AddKey(time, human.muscles[i]);
                Quaternion q = human.bodyRotation;
                if (k > 0 && Quaternion.Dot(last, q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                last = q;
                // The model stands off its own origin; the clip is centred on the character's place.
                Vector3 centred = human.bodyPosition - new Vector3(rest.x, 0f, rest.z) / rig.animator.humanScale;
                for (int i = 0; i < 3; i++) rootT[i].AddKey(time, centred[i]);
                for (int i = 0; i < 4; i++) rootQ[i].AddKey(time, q[i]);
            }
            handler.Dispose();
            string path = ClipFolder + "/" + name + ".anim";
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            bool created = !clip;
            if (created) clip = new AnimationClip();
            clip.ClearCurves();
            clip.frameRate = FrameRate;
            Action<string, AnimationCurve> set = (property, curve) =>
            {
                for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
                // A pose held at the ends: no overshoot before the first key or after the last.
                if (curve.length > 1 && !Loops(name))
                {
                    var first = curve[0]; first.outTangent = 0f; curve.MoveKey(0, first);
                    var end = curve[curve.length - 1]; end.inTangent = 0f; curve.MoveKey(curve.length - 1, end);
                }
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), property), curve);
            };
            for (int i = 0; i < count; i++) set(CurveName(HumanTrait.MuscleName[i]), muscle[i]);
            string[] axes = { "x", "y", "z", "w" };
            for (int i = 0; i < 3; i++) set("RootT." + axes[i], rootT[i]);
            for (int i = 0; i < 4; i++) set("RootQ." + axes[i], rootQ[i]);
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = Loops(name);
            // The pose as written: the body's place and turn are part of the pose, never root motion.
            settings.loopBlendOrientation = true; settings.keepOriginalOrientation = true;
            settings.loopBlendPositionY = true; settings.keepOriginalPositionY = true;
            settings.loopBlendPositionXZ = true; settings.keepOriginalPositionXZ = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            if (created) AssetDatabase.CreateAsset(clip, path);
            else EditorUtility.SetDirty(clip);
            return clip;
        }

        [MenuItem("Tools/VVBC/AI/Build Fielder Animation Clips")]
        public static void BuildClips()
        {
            Directory.CreateDirectory(ClipFolder);
            AssetDatabase.Refresh();
            var rig = Open();
            try { foreach (var name in ClipNames) Bake(rig, name); }
            finally { UnityEngine.Object.DestroyImmediate(rig.root); }
            AssetDatabase.SaveAssets();
            Debug.Log("[VVBC] Built " + ClipNames.Length + " AI fielder clips in " + ClipFolder);
        }

        static void Sample(Rig rig, AnimationClip clip, float time)
        {
            foreach (var kv in rig.restRotation) kv.Key.rotation = kv.Value;
            clip.SampleAnimation(rig.root, time);
        }

        // Where the hands and feet are at each key, as posed and as the baked clip plays them.
        public static string Report(string name)
        {
            var text = new System.Text.StringBuilder();
            var rig = Open();
            try
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipFolder + "/" + name + ".anim");
                HumanBodyBones[] bones = { HumanBodyBones.Hips, HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.RightLowerArm, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot };
                foreach (var key in Keys(name))
                {
                    Apply(rig, key);
                    var posed = bones.Select(b => rig.B(b).position).ToArray();
                    Sample(rig, clip, key.time);
                    text.AppendLine(name + " " + key.time.ToString("0.00") + ": " + string.Join(" ", bones.Select((b, i) => b + " " + posed[i].ToString("0.00") + "/" + rig.B(b).position.ToString("0.00"))));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(rig.root); }
            return text.ToString();
        }

        // ---------------------------------------------------------------- preview sheets

        // Renders a clip at several times, from the front quarter and from the side, into one PNG.
        public static string RenderSheet(string clipPath, float[] times, string outPath, float modelScale = 1f, int cell = 448, Vector3[] views = null)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            if (!clip) clip = AssetDatabase.LoadAllAssetsAtPath(clipPath).OfType<AnimationClip>().First(c => !c.name.StartsWith("__"));
            var rig = Open();

            // A sampled humanoid clip places the body in the world, so the model stays at the origin
            // and the camera sees only its layer.
            const int layer = 31;
            Vector3 origin = Vector3.zero;
            rig.root.transform.position = origin;
            rig.root.transform.localScale = Vector3.one * modelScale;
            foreach (var t in rig.root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            var ground = GameObject.CreatePrimitive(PrimitiveType.Quad);
            ground.hideFlags = HideFlags.HideAndDontSave;
            ground.layer = layer;
            var groundMaterial = new Material(Shader.Find("Unlit/Color")) { color = new Color(0.25f, 0.45f, 0.3f), hideFlags = HideFlags.HideAndDontSave };
            ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;
            ground.transform.SetPositionAndRotation(origin, Quaternion.Euler(90f, 0f, 0f));
            ground.transform.localScale = Vector3.one * 6f;
            var lightObject = new GameObject("sheet light") { hideFlags = HideFlags.HideAndDontSave };
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.cullingMask = 1 << layer;
            lightObject.transform.rotation = Quaternion.Euler(45f, 150f, 0f);
            var cameraObject = new GameObject("sheet camera") { hideFlags = HideFlags.HideAndDontSave };
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.35f, 0.4f, 0.5f);
            camera.orthographic = true;
            camera.cullingMask = 1 << layer;
            camera.orthographicSize = 0.8f * modelScale;
            camera.nearClipPlane = 0.1f; camera.farClipPlane = 20f;
            var target = new RenderTexture(cell, cell, 24);
            camera.targetTexture = target;
            // A skinned mesh is skinned once per editor frame unless told to follow its bones at
            // every render.
            foreach (var skin in rig.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                skin.forceMatrixRecalculationPerRender = true;
                skin.updateWhenOffscreen = true;
            }
            if (views == null) views = new[] { new Vector3(-0.6f, 0.25f, 1f), new Vector3(1f, 0.1f, 0f) };
            var sheet = new Texture2D(cell * times.Length, cell * views.Length, TextureFormat.RGB24, false);
            Vector3 centre = origin + new Vector3(0f, 0.7f * modelScale, 0f);
            try
            {
                for (int i = 0; i < times.Length; i++)
                {
                    Sample(rig, clip, Mathf.Min(times[i], clip.length));
                    for (int v = 0; v < views.Length; v++)
                    {
                        cameraObject.transform.position = centre + views[v].normalized * 5f;
                        cameraObject.transform.LookAt(centre);
                        camera.Render();
                        RenderTexture.active = target;
                        sheet.ReadPixels(new Rect(0, 0, cell, cell), i * cell, (views.Length - 1 - v) * cell);
                    }
                }
                RenderTexture.active = null;
                sheet.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                File.WriteAllBytes(outPath, sheet.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(sheet);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(lightObject);
                UnityEngine.Object.DestroyImmediate(ground);
                UnityEngine.Object.DestroyImmediate(rig.root);
            }
            return outPath;
        }
    }
}
