using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.Udon;
using VRC.Udon.Common;

namespace VVBC.Toolchain
{
    // The AI fielders' avatar for the Ballpark (docs/development/ai-fielders.md, "Avatar and
    // animations"): the Animator Controller that the body's hooks drive, the catcher's override
    // of it, the body prefab with the avatar below it, and the swap of the bodies in the open scene.
    // Only the avatar prefab requires the local PUDDLE model.
    public static class AiFielderAvatarBuilder
    {
        const string CorePrefabPath = "Packages/org.vvbc.core/Runtime/Prefabs/AiActor.prefab";
        public const string ControllerPath = AiFielderAnimationBuilder.ClipFolder + "/AiFielder.controller";
        public const string CatcherControllerPath = AiFielderAnimationBuilder.ClipFolder + "/AiFielder Catcher.overrideController";
        public const string PrefabPath = "Assets/VirtualVenueBaseballComponents/Scene/Prefabs/AiActor Puddle.prefab";

        // The model is 1.17 m tall; the fielders stand about as tall as a player.
        public const float AvatarScale = 1.4f;
        // In-place cycles at the AI starting, running and maximum speeds (m/s).
        const float JogSpeed = 3f, RunSpeed = 5.46f, SprintSpeed = 7.2f;
        // Heights of the ball above the feet (m) at which each catch clip plays unblended.
        const float LowCatch = 0.25f, MidCatch = 0.95f, HighCatch = 1.7f;

        const string Speed = "Speed", Action = "Action", HasBall = "HasBall", Catch = "Catch", CatchHeight = "CatchHeight", ThrowStart = "ThrowStart";
        // AiPlanRules.Kind*.
        const int KindField = 3, KindCover = 4, KindThrow = 6, KindBackup = 8, KindRelay = 9;
        const int RoleCatcher = 1;
        // The bodies' names by role (AiFieldersBuilder finds them by these).
        // The uniform's materials: the team's body and, per team, the numbers 0 to 9.
        const string UniformPath = "Assets/VVBCPrivate/Anagura_Works/PUDDLE/Titans/Materials/PUDDLE_Titans_";
        static readonly string[] RoleNames = { "P", "C", "1B", "2B", "3B", "SS", "LF", "CF", "RF", "DH" };

        // ---------------------------------------------------------------- the controller

        static ChildMotion Child(AnimationClip clip, float threshold)
        {
            return new ChildMotion { motion = clip, threshold = threshold, timeScale = 1f, directBlendParameter = "Blend" };
        }

        [MenuItem("Tools/VVBC/AI/Build Fielder Animator Controller", true)]
        static bool CanBuildController() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem("Tools/VVBC/AI/Build Fielder Animator Controller")]
        public static void BuildController()
        {
            if (!CanBuildController()) throw new InvalidOperationException("Stop Play Mode before rebuilding fielder controllers.");

            // Resolve every input before editing either asset. Keep both controller GUIDs
            // and the existing state machine so the prefab and scene references stay valid.
            var clips = AiFielderAnimationBuilder.LoadClips();
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (!controller) controller = CreateController();

            var states = controller.layers[0].stateMachine.states.ToDictionary(child => child.state.name, child => child.state);
            var ready = states["Ready"];
            var thrown = states["Throw"];
            if (!(states["Move"].motion is BlendTree moveTree) || !(states["Catch"].motion is BlendTree catchTree))
                throw new InvalidOperationException("Restore the Move and Catch blend trees in " + ControllerPath);

            moveTree.blendType = BlendTreeType.Simple1D;
            moveTree.blendParameter = Speed;
            moveTree.useAutomaticThresholds = false;
            moveTree.children = new[]
            {
                Child(clips["AiFielder Idle"], 0f),
                Child(clips["AiFielder Jog"], JogSpeed),
                Child(clips["AiFielder Run"], RunSpeed),
                Child(clips["AiFielder Sprint"], SprintSpeed)
            };
            ready.motion = clips["AiFielder Ready"];
            catchTree.blendType = BlendTreeType.Simple1D;
            catchTree.blendParameter = CatchHeight;
            catchTree.useAutomaticThresholds = false;
            catchTree.children = new[]
            {
                Child(clips["AiFielder Catch Low"], LowCatch),
                Child(clips["AiFielder Catch Mid"], MidCatch),
                Child(clips["AiFielder Catch High"], HighCatch)
            };
            thrown.motion = clips["AiFielder Throw"];
            EditorUtility.SetDirty(ready);
            EditorUtility.SetDirty(thrown);
            EditorUtility.SetDirty(moveTree);
            EditorUtility.SetDirty(catchTree);
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);

            // Reassigning runtimeAnimatorController can leave obsolete keys serialized, even
            // when their source FBX is missing and GetOverrides no longer lists them.
            var overrides = new AnimatorOverrideController(controller) { name = "AiFielder Catcher" };
            overrides[clips["AiFielder Idle"]] = clips["AiFielder Catcher Squat"];
            overrides[clips["AiFielder Ready"]] = clips["AiFielder Catcher Squat"];
            overrides[clips["AiFielder Catch Low"]] = clips["AiFielder Catcher Catch"];
            overrides[clips["AiFielder Catch Mid"]] = clips["AiFielder Catcher Catch"];

            var catcher = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(CatcherControllerPath);
            if (!catcher) AssetDatabase.CreateAsset(overrides, CatcherControllerPath);
            else
            {
                try
                {
                    EditorUtility.CopySerializedIfDifferent(overrides, catcher);
                    AssetDatabase.SaveAssetIfDirty(catcher);
                }
                finally { UnityEngine.Object.DestroyImmediate(overrides); }
            }
            Debug.Log("[VVBC] AI fielder controllers written: " + ControllerPath);
        }

        static AnimatorController CreateController()
        {
            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter(Speed, AnimatorControllerParameterType.Float);
            controller.AddParameter(Action, AnimatorControllerParameterType.Int);
            controller.AddParameter(HasBall, AnimatorControllerParameterType.Bool);
            controller.AddParameter(Catch, AnimatorControllerParameterType.Trigger);
            controller.AddParameter(CatchHeight, AnimatorControllerParameterType.Float);
            controller.AddParameter(ThrowStart, AnimatorControllerParameterType.Trigger);
            var machine = controller.layers[0].stateMachine;

            // Standing and running: the body turns to where it runs, so only forward clips.
            var move = controller.CreateBlendTreeInController("Move", out _);
            machine.defaultState = move;

            // Waiting for the ball where it will come down or at a base.
            var ready = machine.AddState("Ready");
            foreach (int kind in new[] { KindField, KindCover, KindBackup, KindRelay })
            {
                var enter = move.AddTransition(ready);
                enter.hasExitTime = false; enter.duration = 0.2f;
                enter.AddCondition(AnimatorConditionMode.Equals, kind, Action);
                enter.AddCondition(AnimatorConditionMode.Less, 0.2f, Speed);
            }
            var run = ready.AddTransition(move);
            run.hasExitTime = false; run.duration = 0.15f;
            run.AddCondition(AnimatorConditionMode.Greater, 0.2f, Speed);
            var relax = ready.AddTransition(move);
            relax.hasExitTime = false; relax.duration = 0.3f;
            relax.AddCondition(AnimatorConditionMode.NotEqual, KindField, Action);
            relax.AddCondition(AnimatorConditionMode.NotEqual, KindCover, Action);
            relax.AddCondition(AnimatorConditionMode.NotEqual, KindBackup, Action);
            relax.AddCondition(AnimatorConditionMode.NotEqual, KindRelay, Action);

            // The catch, by the height the ball was caught at.
            var caught = controller.CreateBlendTreeInController("Catch", out _);
            var onCatch = machine.AddAnyStateTransition(caught);
            onCatch.hasExitTime = false; onCatch.duration = 0.06f; onCatch.canTransitionToSelf = true;
            onCatch.AddCondition(AnimatorConditionMode.If, 0f, Catch);
            var held = caught.AddTransition(move);
            held.hasExitTime = true; held.exitTime = 1f; held.duration = 0.25f;
            var carry = caught.AddTransition(move);
            carry.hasExitTime = false; carry.duration = 0.15f;
            carry.AddCondition(AnimatorConditionMode.Greater, 1f, Speed);

            // The throw: the body starts it once per throw (ThrowStart), AiFielderAnimationBuilder.ThrowRelease
            // seconds before the plan's release time, so the arm comes through as the ball leaves
            // however long the fielder waited first (a relay man, the return to the pitcher).
            var thrown = machine.AddState("Throw");
            var onThrow = machine.AddAnyStateTransition(thrown);
            onThrow.hasExitTime = false; onThrow.duration = 0.1f; onThrow.canTransitionToSelf = false;
            onThrow.AddCondition(AnimatorConditionMode.If, 0f, ThrowStart);
            var done = thrown.AddTransition(move);
            done.hasExitTime = true; done.exitTime = 0.95f; done.duration = 0.2f;
            // Running off after the release, once the arm has come through.
            var leave = thrown.AddTransition(move);
            leave.hasExitTime = true; leave.exitTime = 0.68f; leave.duration = 0.2f;
            leave.AddCondition(AnimatorConditionMode.Greater, 1f, Speed);
            leave.AddCondition(AnimatorConditionMode.NotEqual, KindThrow, Action);
            // The throw was called off (the plan changed with the ball still in the hand).
            var off = thrown.AddTransition(move);
            off.hasExitTime = false; off.duration = 0.15f;
            off.AddCondition(AnimatorConditionMode.NotEqual, KindThrow, Action);
            off.AddCondition(AnimatorConditionMode.If, 0f, HasBall);

            return controller;
        }

        // ---------------------------------------------------------------- the prefab

        static void SetVariable<T>(UdonBehaviour udon, string symbol, T value)
        {
            var table = udon.publicVariables;
            if (!table.TrySetVariableValue(symbol, value))
            {
                table.RemoveVariable(symbol);
                if (!table.TryAddVariable(new UdonVariable<T>(symbol, value))) throw new InvalidOperationException("Cannot set " + symbol + " on " + udon.name);
            }
            EditorUtility.SetDirty(udon);
        }

        static UdonBehaviour Actor(GameObject body)
        {
            return body.GetComponents<UdonBehaviour>().FirstOrDefault(u => u.programSource && u.programSource.name == "AiActorBehaviour");
        }

        static Transform Socket(Transform hand, string name, Vector3 restOffset, float scale)
        {
            var socket = hand.Find(name);
            if (!socket)
            {
                socket = new GameObject(name).transform;
                socket.SetParent(hand, false);
            }
            // The offset is given at rest (T-pose), in metres of the unscaled model.
            socket.position = hand.position + restOffset * scale;
            return socket;
        }

        // The avatar below a body, its sockets and the body's Animator hooks. The Udon variable
        // table of a scene instance replaces the prefab's whole table, so the same is done for
        // the prefab and for every body in a scene.
        static void Configure(GameObject body, RuntimeAnimatorController controller)
        {
            var actor = Actor(body);
            if (!actor) throw new InvalidOperationException(body.name + " has no AiActorBehaviour");
            var animator = body.GetComponentInChildren<Animator>(true);
            if (!animator || !animator.isHuman) throw new InvalidOperationException(body.name + " has no humanoid avatar below it");
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            EditorUtility.SetDirty(animator);
            float scale = animator.transform.lossyScale.y;
            var ball = Socket(animator.GetBoneTransform(HumanBodyBones.RightHand), "BallSocket", new Vector3(0.045f, -0.02f, 0f), scale);
            var glove = Socket(animator.GetBoneTransform(HumanBodyBones.LeftHand), "GloveSocket", new Vector3(-0.07f, -0.03f, 0f), scale);
            SetVariable(actor, "animator", animator);
            SetVariable(actor, "ballSocket", ball);
            SetVariable(actor, "gloveSocket", glove);
            SetVariable(actor, "speedParameter", Speed);
            SetVariable(actor, "actionParameter", Action);
            SetVariable(actor, "hasBallParameter", HasBall);
            SetVariable(actor, "catchTrigger", Catch);
            SetVariable(actor, "catchHeightParameter", CatchHeight);
            SetVariable(actor, "throwStartTrigger", ThrowStart);
            SetVariable(actor, "throwWindupSeconds", AiFielderAnimationBuilder.ThrowRelease);
            if (PrefabUtility.IsPartOfPrefabInstance(actor)) PrefabUtility.RecordPrefabInstancePropertyModifications(actor);
            if (PrefabUtility.IsPartOfPrefabInstance(animator)) PrefabUtility.RecordPrefabInstancePropertyModifications(animator);
        }

        // The bodies' slots are Away then Home, ten roles each. A body wears its team's uniform with
        // the fielding position as the number (P 1 to RF 9); the DH has none and wears 0.
        static void Dress(GameObject body, int slot)
        {
            string team = UniformPath + (slot < RoleNames.Length ? "Away" : "Home");
            var uniform = AssetDatabase.LoadAssetAtPath<Material>(team + ".mat");
            var number = AssetDatabase.LoadAssetAtPath<Material>(team + "_" + (slot + 1) % RoleNames.Length + ".mat");
            if (!uniform || !number) throw new InvalidOperationException("The uniform's materials are missing: " + team);
            var renderer = body.GetComponentInChildren<SkinnedMeshRenderer>(true);
            renderer.sharedMaterials = new[] { uniform, number };
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
        }

        [MenuItem("Tools/VVBC/AI/Build Puddle Fielder Prefab")]
        public static void BuildPrefab()
        {
            var core = AssetDatabase.LoadAssetAtPath<GameObject>(CorePrefabPath);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(AiFielderAnimationBuilder.ModelPath);
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (!core || !model || !controller) throw new InvalidOperationException("The core prefab, the model or the controller is missing");
            var root = (GameObject)PrefabUtility.InstantiatePrefab(core);
            try
            {
                var avatar = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
                avatar.name = "Avatar";
                avatar.transform.localPosition = Vector3.zero;
                avatar.transform.localRotation = Quaternion.identity;
                avatar.transform.localScale = Vector3.one * AvatarScale;
                Configure(root, controller);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            AssetDatabase.SaveAssets();
            Debug.Log("[VVBC] " + PrefabPath + " written");
        }

        // ---------------------------------------------------------------- the scene

        // Every AI body of the open scene becomes the avatar prefab; the catchers get the
        // catcher's controller, and each body its uniform.
        [MenuItem("Tools/VVBC/AI/Use Puddle Fielders In Open Scene")]
        public static string UseInOpenScene()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            var catcher = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(CatcherControllerPath);
            if (!prefab || !controller || !catcher) throw new InvalidOperationException("Build the controller and the prefab first");
            var scene = EditorSceneManager.GetActiveScene();
            var director = UnityEngine.Object.FindObjectsOfType<UdonBehaviour>(true)
                .FirstOrDefault(u => u.gameObject.scene == scene && u.programSource && u.programSource.name == "AiDirectorBehaviour");
            if (!director) throw new InvalidOperationException("No AiDirector in the open scene");
            if (!director.publicVariables.TryGetVariableValue("bodies", out Component[] bodies) || bodies == null)
                throw new InvalidOperationException("The director has no bodies");
            int replaced = 0;
            for (int slot = 0; slot < bodies.Length; slot++)
            {
                if (!bodies[slot]) continue;
                var body = bodies[slot].gameObject;
                if (PrefabUtility.GetCorrespondingObjectFromSource(body) != prefab)
                {
                    PrefabUtility.ReplacePrefabAssetOfPrefabInstance(body, prefab, InteractionMode.AutomatedAction);
                    replaced++;
                }
                // Replacing the prefab drops the instance's name.
                string name = RoleNames[slot % RoleNames.Length];
                if (body.name != name)
                {
                    body.name = name;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(body);
                }
                Configure(body, slot % RoleNames.Length == RoleCatcher ? (RuntimeAnimatorController)catcher : controller);
                Dress(body, slot);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            string result = bodies.Length + " bodies in " + scene.name + ", " + replaced + " replaced by " + prefab.name;
            Debug.Log("[VVBC] " + result);
            return result;
        }
    }
}
