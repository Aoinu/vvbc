using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using VRC.Udon;

namespace VVBC.Simulation
{
    // F1 with the screens' CountDisplays started last. VRChat runs the Behaviours' Start in another
    // order than ClientSim; on a device the count lamps stayed unchanged while the umpire's calls
    // and the count itself were right (reported 2026-12-08). The case keeps both CountDisplays
    // inactive from Play Mode entry until every other Behaviour has started on every client, then
    // starts them and plays a few pitches, checking their lamps as the plate-appearance case does.
    public partial class BallparkTests
    {
        static readonly Step[] LateDisplaySteps = { Step.Strike, Step.Ball, Step.Strike, Step.Ball };

        [Category("Displays"), ScenarioSeconds(400), BeforeStart(nameof(HoldCountDisplays))]
        public IEnumerator F1_S1_CountDisplaysStartedLast() => CountDisplaysStartedLast(Net.Agreement);

        // Every CountDisplay of a scene as loaded stays inactive, so its Start waits for the case.
        static void HoldCountDisplays(Scene scene)
        {
            foreach (var display in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<UdonBehaviour>(true))
                         .Where(u => u.programSource && u.programSource.name == "CountDisplayBehaviour"))
                display.gameObject.SetActive(false);
        }

        IEnumerator CountDisplaysStartedLast(Net net)
        {
            yield return SetUpRoles(net, Batter.Master, Owner.Batter);
            foreach (var id in Clients)
            {
                // Start shows the first count; until then the shown count keeps its initial -1.
                foreach (var display in displays)
                    Assert.AreEqual(-1, (int)In(display, id).GetProgramVariable("_balls"),
                        $"player {id} {display.transform.parent.name} CountDisplay started before the case started it");
                Record($"player {id} match listeners before the CountDisplays", "-", Listeners(id));
            }
            foreach (var id in Clients)
                foreach (var display in displays) In(display, id).gameObject.SetActive(true);
            yield return null;
            yield return null;
            foreach (var id in Clients)
            {
                Record($"player {id} match listeners after the CountDisplays", "-", Listeners(id));
                var listeners = RuntimeListeners(Match(id));
                foreach (var display in displays)
                    Record($"player {id} {display.transform.parent.name} CountDisplay listens to the match", "True",
                        listeners.Contains(In(display, id)).ToString());
            }
            using (pose = new ScenarioPose())
            {
                for (int i = 0; i < LateDisplaySteps.Length; i++)
                    yield return PlayStep(i + 1, LateDisplaySteps[i], false, NormalLead);
            }
            Finish();
        }

        // The MatchController's runtime listeners (AddChangeListener) on one client.
        static UdonBehaviour[] RuntimeListeners(UdonBehaviour match)
        {
            int count = (int)match.GetProgramVariable("_runtimeListenerCount");
            return ListenerSlots(match).Take(count).ToArray();
        }

        // Udon keeps the typed array as an array of its own element type (Component[], object[]).
        static UdonBehaviour[] ListenerSlots(UdonBehaviour match) =>
            ((System.Array)match.GetProgramVariable("_runtimeListeners")).Cast<object>().Select(o => o as UdonBehaviour).ToArray();

        string Listeners(int id)
        {
            var match = Match(id);
            var listeners = RuntimeListeners(match);
            return $"{listeners.Length} of {ListenerSlots(match).Length}: " + string.Join(", ", listeners.Select(u => u
                ? (u.transform.parent ? u.transform.parent.name + "/" : "") + u.name + " " + (u.programSource ? u.programSource.name : "?")
                : "null"));
        }
    }
}
