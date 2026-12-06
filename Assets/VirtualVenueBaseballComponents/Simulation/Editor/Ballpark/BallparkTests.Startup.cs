using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.SceneManagement;
using VRC.Udon;

namespace VVBC.Simulation
{
    // F0: the world starts. Every object the cases use resolves, no Udon program is missing, and a
    // second player who joins sees the same initial state as the first.
    public partial class BallparkTests
    {
        [Category("Startup")] public IEnumerator F0_S1_WorldStartsAndClientsAgree() => WorldStarts(Net.Agreement);
        [Category("Startup")] public IEnumerator F0_S2_WorldStartsUnderLatency() => WorldStarts(Net.Latency);

        IEnumerator WorldStarts(Net condition)
        {
            CheckScene();
            yield return Connect(condition);
            foreach (var (path, program) in Inventory) At(path, program, RemoteId);
            Record("remote VMs", Inventory.Length.ToString(), Inventory.Length.ToString());

            // The initial state (match-state.md: the field starts in practice mode, not started;
            // automatic-knock.md: the knock display starts off), the same on both clients.
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.matchMode &&
                v.rosterReady && !v.knockShown && !v.knockRunning && !v.pitcherRunning && v.ballHolder == 0, Settle(condition));
            Pass();
        }

        // The scene as loaded: the inventory resolves, every UdonBehaviour has its program. Missing
        // MonoBehaviour scripts belong to assets outside the repository and are only reported.
        void CheckScene()
        {
            foreach (var (path, program) in Inventory) At(path, program);
            Record("inventory", Inventory.Length.ToString(), Inventory.Length.ToString());
            var roots = SceneManager.GetActiveScene().GetRootGameObjects();
            var withoutProgram = roots.SelectMany(r => r.GetComponentsInChildren<UdonBehaviour>(true))
                .Where(u => !u.programSource).Select(u => u.name).ToArray();
            Record("UdonBehaviours without a program", "none", withoutProgram.Length == 0 ? "none" : string.Join(", ", withoutProgram));
            Assert.IsEmpty(withoutProgram, "UdonBehaviours without a program");
            // The Bat's own reference check is allowed to fail in the remote copies (KnownLogs), so
            // the scene's Bats are checked here: the template and the local player's instance.
            string[] batFields = { "body", "objectSync", "lowerGrip", "upperGrip", "visualRoot", "gripA", "gripB" };
            var bats = roots.SelectMany(r => r.GetComponentsInChildren<UdonBehaviour>(true))
                .Where(u => u.programSource.name == "BatBehaviour").ToArray();
            var unready = bats.SelectMany(b => batFields.Where(f => !(b.GetProgramVariable(f) as UnityEngine.Object))
                .Select(f => b.transform.parent.name + "/" + b.name + "." + f)).ToArray();
            Record("scene Bats with every reference", bats.Length.ToString(), unready.Length == 0 ? bats.Length.ToString() : string.Join(", ", unready));
            Assert.IsEmpty(unready, "scene Bat references");
            var missing = roots.SelectMany(r => r.GetComponentsInChildren<UnityEngine.Transform>(true))
                .Where(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) > 0)
                .Select(t => t.name).ToArray();
            if (missing.Length > 0) result.diagnostics.Add("Missing scripts (outside the repository): " + string.Join(", ", missing));
        }
    }
}
