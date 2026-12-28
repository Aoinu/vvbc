using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace VVBC.Simulation
{
    // Runs test actions at the start of each fixed step, before any FixedUpdate. A simulation
    // frame can span several fixed steps (a pitch moves metres per frame): what a client does
    // inside the physics, such as a bat meeting the ball before the ball reaches the plate, has
    // to happen on the step it belongs to. Each action returns true once it is done; the hook
    // leaves the player loop when none is left.
    //
    // AddBeforePhysics runs its action later in the step: after every FixedUpdate and right before
    // the physics. VRChat hands a client its network events there (device logs, issue #125), where
    // ClientSim Net delivers them in Update.
    internal static class FixedStepHook
    {
        // Marks the second hook's place in the player loop.
        sealed class BeforePhysics { }

        static readonly List<Func<bool>> actions = new List<Func<bool>>();
        static readonly List<Func<bool>> beforePhysics = new List<Func<bool>>();
        static bool installed;

        public static void Add(Func<bool> action)
        {
            actions.Add(action);
            if (!installed) Install();
        }

        public static void AddBeforePhysics(Func<bool> action)
        {
            beforePhysics.Add(action);
            if (!installed) Install();
        }

        public static void Clear()
        {
            actions.Clear();
            beforePhysics.Clear();
            if (installed) Uninstall();
        }

        static bool Idle => actions.Count == 0 && beforePhysics.Count == 0;

        static void RunStart() => Run(actions);
        static void RunBeforePhysics() => Run(beforePhysics);

        static void Run(List<Func<bool>> actions)
        {
            foreach (var action in actions.ToArray())
            {
                bool done;
                try { done = action(); }
                catch (Exception e) { UnityEngine.Debug.LogException(e); done = true; }
                if (done) actions.Remove(action);
            }
            // The player loop is not changed while it runs this system.
            if (Idle) UnityEditor.EditorApplication.delayCall += () => { if (Idle && installed) Uninstall(); };
        }

        static void Install()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            for (int i = 0; i < loop.subSystemList.Length; i++)
            {
                if (loop.subSystemList[i].type != typeof(FixedUpdate)) continue;
                var fixedUpdate = loop.subSystemList[i];
                var systems = (fixedUpdate.subSystemList ?? new PlayerLoopSystem[0]).ToList();
                int physics = systems.FindIndex(s => s.type == typeof(FixedUpdate.PhysicsFixedUpdate));
                if (physics < 0) throw new InvalidOperationException("The player loop has no PhysicsFixedUpdate.");
                systems.Insert(physics, new PlayerLoopSystem { type = typeof(BeforePhysics), updateDelegate = RunBeforePhysics });
                systems.Insert(0, new PlayerLoopSystem { type = typeof(FixedStepHook), updateDelegate = RunStart });
                fixedUpdate.subSystemList = systems.ToArray();
                loop.subSystemList[i] = fixedUpdate;
                PlayerLoop.SetPlayerLoop(loop);
                installed = true;
                return;
            }
        }

        static void Uninstall()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            for (int i = 0; i < loop.subSystemList.Length; i++)
            {
                if (loop.subSystemList[i].type != typeof(FixedUpdate)) continue;
                var fixedUpdate = loop.subSystemList[i];
                fixedUpdate.subSystemList = fixedUpdate.subSystemList.Where(s => s.type != typeof(FixedStepHook) && s.type != typeof(BeforePhysics)).ToArray();
                loop.subSystemList[i] = fixedUpdate;
                PlayerLoop.SetPlayerLoop(loop);
            }
            installed = false;
        }
    }
}
