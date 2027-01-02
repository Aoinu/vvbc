using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // The pitching forms of the batting pitcher (docs/development/batting-pitcher.md, "Pitching forms").
    // This table is their only list: the settings page draws a button for each, and the menu command
    // writes them into the pitchers of the open scenes.
    internal static class PitchingForms
    {
        private const string MenuPath = "Tools/VVBC/Pitcher/Set Up Pitching Forms";

        internal sealed class Form
        {
            // Key: the name in MenuTexts.tsv ("pitchForm."), in the same order as here. State: the controller state;
            // its clip is Pitch<State without spaces>.anim beside the controller. Release: seconds from the clip's start.
            internal string Key, State;
            internal bool LeftHanded;
            internal float Release;
        }

        internal static readonly Form[] All =
        {
            new Form { Key = "overR1", State = "Overhand R1", Release = 2.25f },
            new Form { Key = "overR2", State = "Overhand R2", Release = 2.35f },
            new Form { Key = "overR3", State = "Overhand R3", Release = 1.2f },
            new Form { Key = "overR4", State = "Overhand R4", Release = 4.95f },
            new Form { Key = "overR5", State = "Overhand R5", Release = 1.8f },
            new Form { Key = "overL1", State = "Overhand L1", Release = 2.25f, LeftHanded = true },
            new Form { Key = "overL2", State = "Overhand L2", Release = 1.6f, LeftHanded = true },
            new Form { Key = "overL3", State = "Overhand L3", Release = 1.98f, LeftHanded = true },
            new Form { Key = "overL4", State = "Overhand L4", Release = 1.8f, LeftHanded = true },
            new Form { Key = "underR1", State = "Underhand R1", Release = 1.75f },
        };

        private static string SetPose(Form form) { return form.State + BattingPitcherBehaviour.SetPoseSuffix; }

        [MenuItem(MenuPath)]
        private static void SetUpOpenScenes()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("Set up the pitching forms outside Play Mode."); return; }
            var pitchers = Object.FindObjectsByType<UdonBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(b => HomePlateConnections.IsProgram(b, "BattingPitcherBehaviour") && Model(b) != null).ToArray();
            if (pitchers.Length == 0) Debug.LogWarning("No batting pitcher with a Humanoid model is open.");
            foreach (var pitcher in pitchers) SetUp(pitcher);
        }

        // A machine has no forms; a pitcher whose model is a person has.
        private static Animator Model(UdonBehaviour pitcher)
        {
            var animator = UdonFields.Read<Animator>(pitcher, "animator");
            return animator != null && animator.isHuman && animator.runtimeAnimatorController is AnimatorController ? animator : null;
        }

        // Adds the states that the controller lacks and writes every form's states, times and release point.
        internal static void SetUp(UdonBehaviour pitcher)
        {
            var animator = Model(pitcher);
            var controller = (AnimatorController)animator.runtimeAnimatorController;
            foreach (var form in All) AddStates(controller, form);
            var machine = controller.layers[0].stateMachine;
            machine.defaultState = State(controller, SetPose(All[0]));
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);

            bool changed = Write(pitcher, "formStates", All.Select(f => f.State).ToArray());
            changed |= Write(pitcher, "formLeftHanded", All.Select(f => f.LeftHanded).ToArray());
            changed |= Write(pitcher, "formReleaseSeconds", All.Select(f => f.Release).ToArray());
            changed |= Write(pitcher, "formMotionSeconds", All.Select(f => Clip(controller, f).length).ToArray());
            changed |= Write(pitcher, "formReleasePositions", ReleasePositions(pitcher, animator));
            Debug.Log("[VVBC] " + pitcher.name + ": " + All.Length + " pitching forms" + (changed ? " written." : ", nothing to change."), pitcher);
        }

        private static bool Write<T>(UdonBehaviour pitcher, string symbol, T value)
        {
            return UdonFields.Write(pitcher, symbol, typeof(T), value, "Set up pitching forms");
        }

        private static void AddStates(AnimatorController controller, Form form)
        {
            var machine = controller.layers[0].stateMachine;
            var motion = State(controller, form.State);
            if (motion == null)
            {
                string path = Path.GetDirectoryName(AssetDatabase.GetAssetPath(controller)).Replace('\\', '/') + "/Pitch" + form.State.Replace(" ", "") + ".anim";
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                if (clip == null) throw new InvalidOperationException("No clip " + path + " for the pitching form " + form.State + ".");
                motion = machine.AddState(form.State);
                motion.motion = clip;
            }
            // The set pose is the first moment of the same clip, held.
            var pose = State(controller, SetPose(form)) ?? machine.AddState(SetPose(form));
            pose.motion = motion.motion;
            pose.speed = 0f;
        }

        private static AnimatorState State(AnimatorController controller, string name)
        {
            return controller.layers[0].stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == name);
        }

        private static AnimationClip Clip(AnimatorController controller, Form form)
        {
            var state = State(controller, form.State);
            return state != null ? state.motion as AnimationClip : null;
        }

        // Where each form's hand holds the ball at the release, measured on a copy of the model.
        private static Vector3[] ReleasePositions(UdonBehaviour pitcher, Animator animator)
        {
            var right = UdonFields.Read<GameObject>(pitcher, "animationBall");
            var left = UdonFields.Read<GameObject>(pitcher, "leftAnimationBall");
            var copy = Object.Instantiate(animator.gameObject);
            copy.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                copy.transform.SetPositionAndRotation(animator.transform.position, animator.transform.rotation);
                copy.SetActive(true);
                var model = copy.GetComponent<Animator>();
                // No camera sees the copy, and a culled model keeps its bind pose.
                model.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                var controller = (AnimatorController)animator.runtimeAnimatorController;
                return All.Select(form =>
                {
                    var ball = form.LeftHanded ? left : right;
                    if (ball == null) throw new InvalidOperationException(pitcher.name + " has no ball in the hand of " + form.State + ".");
                    model.Play(form.State, 0, form.Release / Clip(controller, form).length);
                    model.Update(0f);
                    return pitcher.transform.InverseTransformPoint(
                        copy.transform.Find(AnimationUtility.CalculateTransformPath(ball.transform, animator.transform)).position);
                }).ToArray();
            }
            finally { Object.DestroyImmediate(copy); }
        }

        // The pitcher has the forms of the table, and its model can play them.
        internal static string Check(UdonBehaviour pitcher)
        {
            var states = UdonFields.Read<string[]>(pitcher, "formStates");
            if (states == null || states.Length == 0) return null;
            var animator = Model(pitcher);
            if (animator == null) return "the pitching forms need a Humanoid model with an AnimatorController.";
            if (!states.SequenceEqual(All.Select(f => f.State))) return "the pitching forms are not those of the table. Run " + MenuPath + ".";
            var controller = (AnimatorController)animator.runtimeAnimatorController;
            var lengths = UdonFields.Read<float[]>(pitcher, "formMotionSeconds");
            for (int i = 0; i < All.Length; i++)
            {
                var clip = Clip(controller, All[i]);
                if (clip == null || State(controller, SetPose(All[i])) == null)
                    return "the controller has no states for the pitching form " + All[i].State + ". Run " + MenuPath + ".";
                if (lengths == null || lengths.Length != All.Length || Mathf.Abs(lengths[i] - clip.length) > 0.001f)
                    return "the length of the pitching form " + All[i].State + " has changed. Run " + MenuPath + ".";
                // The model never leaves its place: a clip that moves its root would walk off with every pitch.
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                if (!settings.loopBlendOrientation || !settings.loopBlendPositionY || !settings.loopBlendPositionXZ)
                    return "the clip of the pitching form " + All[i].State + " must bake its root transform into the pose.";
            }
            return null;
        }
    }
}
