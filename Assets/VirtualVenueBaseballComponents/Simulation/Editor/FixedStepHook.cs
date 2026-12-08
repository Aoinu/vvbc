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
    internal static class FixedStepHook
    {
        static readonly List<Func<bool>> actions = new List<Func<bool>>();
        static bool installed;

        public static void Add(Func<bool> action)
        {
            actions.Add(action);
            if (!installed) Install();
        }

        public static void Clear()
        {
            actions.Clear();
            if (installed) Uninstall();
        }

        static void Run()
        {
            foreach (var action in actions.ToArray())
            {
                bool done;
                try { done = action(); }
                catch (Exception e) { UnityEngine.Debug.LogException(e); done = true; }
                if (done) actions.Remove(action);
            }
            // The player loop is not changed while it runs this system.
            if (actions.Count == 0) UnityEditor.EditorApplication.delayCall += () => { if (actions.Count == 0 && installed) Uninstall(); };
        }

        static void Install()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            for (int i = 0; i < loop.subSystemList.Length; i++)
            {
                if (loop.subSystemList[i].type != typeof(FixedUpdate)) continue;
                var fixedUpdate = loop.subSystemList[i];
                var hook = new PlayerLoopSystem { type = typeof(FixedStepHook), updateDelegate = Run };
                fixedUpdate.subSystemList = new[] { hook }.Concat(fixedUpdate.subSystemList ?? new PlayerLoopSystem[0]).ToArray();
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
                fixedUpdate.subSystemList = fixedUpdate.subSystemList.Where(s => s.type != typeof(FixedStepHook)).ToArray();
                loop.subSystemList[i] = fixedUpdate;
                PlayerLoop.SetPlayerLoop(loop);
            }
            installed = false;
        }
    }
}
