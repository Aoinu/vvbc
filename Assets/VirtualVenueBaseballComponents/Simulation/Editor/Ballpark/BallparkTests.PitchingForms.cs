using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using VRC.Udon;

namespace VVBC.Simulation
{
    // F1: the pitching forms of the main field's batting pitcher, chosen on the details of the Batting
    // page (batting-pitcher.md, "Pitching forms"). Every client shows the chosen form and plays it.
    public partial class BallparkTests
    {
        const string DetailsRow = BattingPage + "/More/ToDetails";
        const string DetailsPage = MenuScreen + "/ContentHost/PageHost/BattingPage/Content/Details";
        const string FormRow = DetailsPage + "/All/Form/Forms";

        // Each form once, chosen and thrown by the two clients in turn, one chosen while a pitch is in
        // motion, and a player who joins at the end.
        [Category("Pitcher"), ScenarioSeconds(420)]
        public IEnumerator F1_S2_PitchingForms_SameOnEveryClient()
        {
            yield return Connect(Net.Latency);
            double settle = Settle(Net.Latency);
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning, settle);
            var states = (string[])MainPitcher(LocalId).GetProgramVariable("formStates");
            var leftHanded = (bool[])MainPitcher(LocalId).GetProgramVariable("formLeftHanded");
            Record("forms", "two or more, of both hands", string.Join(", ", states.Zip(leftHanded, (s, l) => s + (l ? " (left)" : ""))));
            Assert.That(states.Length > 1 && leftHanded.Distinct().Count() == 2, "the main pitcher has forms of both hands");
            yield return ShowMachine(true, LocalId);
            yield return Agree("machine shown", v => v.machineShown, settle);
            yield return FormEverywhere(0, settle);

            foreach (var id in PlayerIds.ToArray())
            {
                yield return OpenBattingPage(id);
                // The page opens with the nearest bullpen, whose machine has no forms.
                yield return Click(BattingMainField, id);
                yield return Click(DetailsRow, id);
                var row = ObjectOf(FormRow, id);
                yield return Await($"the forms are shown to player {id}", () => row.activeInHierarchy);
            }

            // Each form once: the last one first, so that the pitcher changes every time.
            var order = Enumerable.Range(0, states.Length).Reverse().ToArray();
            for (int i = 0; i < order.Length; i++)
            {
                int form = order[i], operatorId = PlayerIds.ElementAt(i % 2);
                yield return Click(FormButton(form, states), operatorId);
                yield return FormEverywhere(form, settle);
                yield return OnePitch(form, states[form], operatorId, settle);
            }

            // Chosen while a pitch is on its way: that pitch keeps its form, the next one has the new.
            int first = order[order.Length - 1], next = order[0];
            yield return RunMachine(true, LocalId);
            yield return Await("a pitch is in motion on every client", () => Clients.All(id => Motion(id) == first), FormLines, settle + 15);
            int running = (int)MainPitcher(LocalId).GetProgramVariable("_appliedId");
            yield return Click(FormButton(next, states), RemoteId);
            yield return Await("the new form is known to every client", () => Clients.All(id => Equals(Call(MainPitcher(id), "SelectedForm"), next)), FormLines, settle);
            Assert.That(Clients.All(id => (int)MainPitcher(id).GetProgramVariable("_appliedId") == running && Motion(id) == first),
                "the pitch in motion keeps its form: " + FormLines());
            yield return Await("the next pitch has the new form", () => Clients.All(id => Motion(id) == next), FormLines, settle + 20);
            yield return RunMachine(false, LocalId);
            yield return Agree("stopped", v => !v.pitcherRunning, settle);

            // A player who joins now sees the chosen form.
            yield return AddPuppet("VVBC Late Visitor");
            yield return FormEverywhere(next, settle + 15);
            Pass();
        }

        static string FormButton(int form, string[] states) =>
            FormRow + "/Line" + (form / 5 + 1) + "/Choices/" + states[form].Replace(" ", "");

        // One pitch: on every client the motion of the form, and the ball let go at its own point.
        IEnumerator OnePitch(int form, string state, int operatorId, double settle)
        {
            var released = new Dictionary<int, Vector3>();
            var before = Clients.ToDictionary(id => id, id => View(id).releasedStart);
            yield return RunMachine(true, operatorId);
            yield return Await(state + ": released on every client", () =>
            {
                foreach (var id in Clients)
                    if (!released.ContainsKey(id) && View(id).releasedStart != 0 && !SameTime(View(id).releasedStart, before[id]))
                    {
                        Assert.AreEqual(form, MainPitcher(id).GetProgramVariable("_appliedForm"), $"the form of the pitch on player {id}");
                        released[id] = (Vector3)MainPitcher(id).GetProgramVariable("_releasePosition");
                        HandsAre(id, form, false);
                    }
                return released.Count == Clients.Count();
            }, () => FormLines() + " released " + released.Count, settle + 15);
            yield return RunMachine(false, operatorId);
            foreach (var id in Clients)
            {
                var pitcher = MainPitcher(id);
                var expected = pitcher.transform.TransformPoint(((Vector3[])pitcher.GetProgramVariable("formReleasePositions"))[form]);
                Record($"{state}: release point on player {id}", expected.ToString("F3"), released[id].ToString("F3"));
                Assert.That(Vector3.Distance(expected, released[id]) < 0.01f, $"{state}: the ball starts at the form's own point on player {id}");
            }
            // After the follow-through the model stands in its end pose, then goes back to the set pose.
            yield return Await(state + ": back in the set pose on every client", () => Clients.All(id => Motion(id) < 0 && InSetPose(id, form)), FormLines, settle + 15);
        }

        // The form is chosen on every client, marked on the open pages, and the model stands in its set pose.
        IEnumerator FormEverywhere(int form, double timeoutSeconds)
        {
            yield return Await("form " + form + " on every client", () => Clients.All(id =>
                Equals(Call(MainPitcher(id), "SelectedForm"), form) && Motion(id) < 0 && InSetPose(id, form)), FormLines, timeoutSeconds);
            foreach (var id in Clients)
            {
                HandsAre(id, form, null);
                var page = At("VVBCMainMenu/Menu/Logic/PitchSettings", "PitchSettingsBehaviour", id);
                if (!(bool)page.GetProgramVariable("pageShown")) continue;
                yield return Await($"form {form} marked for player {id}", () => Equals(page.GetProgramVariable("shownForm"), form), () => "shown " + page.GetProgramVariable("shownForm"));
            }
        }

        // The licensed model is not part of a clone: without it there is nothing of it to look at.
        static Animator ModelOf(UdonBehaviour pitcher)
        {
            var animator = pitcher.GetProgramVariable("animator") as Animator;
            return animator && animator.runtimeAnimatorController ? animator : null;
        }

        // The form whose motion a client plays, or -1.
        int Motion(int id)
        {
            var pitcher = MainPitcher(id);
            var states = (string[])pitcher.GetProgramVariable("formStates");
            bool playing = (int)pitcher.GetProgramVariable("_poseForm") < 0;
            int form = (int)pitcher.GetProgramVariable("_appliedForm");
            var model = ModelOf(pitcher);
            if (!model || !playing) return playing ? form : -1;
            var now = model.GetCurrentAnimatorStateInfo(0);
            return now.IsName(states[form]) ? form : -1;
        }

        bool InSetPose(int id, int form)
        {
            var pitcher = MainPitcher(id);
            if ((int)pitcher.GetProgramVariable("_poseForm") != form) return false;
            var model = ModelOf(pitcher);
            return !model || !model.IsInTransition(0) &&
                model.GetCurrentAnimatorStateInfo(0).IsName(((string[])pitcher.GetProgramVariable("formStates"))[form] + " Idle");
        }

        // The glove is on the hand that does not throw, and the ball (if the model shows one) in the other.
        void HandsAre(int id, int form, bool? ballInHand)
        {
            var pitcher = MainPitcher(id);
            if (!ModelOf(pitcher)) return;
            bool left = ((bool[])pitcher.GetProgramVariable("formLeftHanded"))[form];
            bool Shown(string name) => pitcher.GetProgramVariable(name) is GameObject part && part && part.activeSelf;
            string actual = $"gloves {Shown("rightHanderGlove")}/{Shown("leftHanderGlove")}, balls {Shown("animationBall")}/{Shown("leftAnimationBall")}";
            Record($"hands of form {form} on player {id}", left ? "left-hander" : "right-hander", actual);
            Assert.That(Shown("rightHanderGlove") == !left && Shown("leftHanderGlove") == left, $"player {id}: glove of form {form}: {actual}");
            Assert.That(!Shown(left ? "animationBall" : "leftAnimationBall"), $"player {id}: no ball in the glove hand of form {form}: {actual}");
            if (ballInHand.HasValue)
                Assert.AreEqual(ballInHand.Value, Shown(left ? "leftAnimationBall" : "animationBall"), $"player {id}: ball in the throwing hand of form {form}");
        }

        string FormLines() => string.Join(" | ", Clients.Select(id =>
        {
            var pitcher = MainPitcher(id);
            var model = ModelOf(pitcher);
            return $"{id}: selected {Call(pitcher, "SelectedForm")}, pitch {pitcher.GetProgramVariable("_appliedId")} of form {pitcher.GetProgramVariable("_appliedForm")}, " +
                $"pose {pitcher.GetProgramVariable("_poseForm")}, model {(model ? model.GetCurrentAnimatorStateInfo(0).normalizedTime.ToString("F2") + (model.IsInTransition(0) ? " in transition" : "") : "none")}";
        }));
    }
}
