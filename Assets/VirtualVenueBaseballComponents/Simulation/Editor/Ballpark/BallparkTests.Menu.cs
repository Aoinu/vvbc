using System.Collections;
using System.Linq;
using ClientSimNet;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // Operating the VVBC Main Menu the way a player does: the summon gesture's entry point, then the
    // uGUI Toggles and Buttons themselves (their onValueChanged / onClick reach the menu's Logic
    // Behaviours through the scene's wiring). Everything runs on the operator's own client.
    public partial class BallparkTests
    {
        // ClientSim is a desktop client: the Screen stays under UiBody (in VR it moves to Visual).
        protected const string MenuScreen = "VVBCMainMenu/Menu/Visual/UiBody/Screen";
        protected const string PracticeCategory = MenuScreen + "/CategoryNavigation/CategoryPractice";
        protected const string BattingTab = MenuScreen + "/ContentHost/TabNavigation/PracticeTabs/TabBatting";
        protected const string BattingPage = MenuScreen + "/ContentHost/PageHost/BattingPage/Content/Controls";
        protected const string BattingMainField = BattingPage + "/Machine/Place/Choices/Field";
        // Start here, without moving; the other button starts and moves, and stops a running practice.
        protected const string BattingStartHere = BattingPage + "/Bar/Side";
        protected const string BattingStop = BattingPage + "/Bar/Main";

        // The scene object as one player's client has it.
        protected static GameObject ObjectOf(string path, int playerId)
        {
            var original = Object(path);
            if (playerId == Networking.LocalPlayer.playerId) return original;
            var copy = NetSim.Instance.GoIn(original, playerId);
            Assert.That(copy, $"{path} on player {playerId}");
            return copy;
        }

        protected IEnumerator SummonMenu(int playerId)
        {
            Call(At("VVBCMainMenu/Menu", "MainMenuBehaviour", playerId), "_SummonToPlayer");
            Record("summon menu", "player " + playerId, "player " + playerId);
            yield return null;
        }

        // A tab or category Toggle: Udon's navigation reacts to it being turned on.
        protected IEnumerator Select(string togglePath, int playerId)
        {
            var toggle = ObjectOf(togglePath, playerId).GetComponent<Toggle>();
            Assert.That(toggle, "Toggle " + togglePath);
            toggle.isOn = true;
            Record("select " + togglePath.Substring(togglePath.LastIndexOf('/') + 1), "player " + playerId, "on " + toggle.isOn);
            yield return null;
        }

        protected IEnumerator SetToggle(string togglePath, bool on, int playerId)
        {
            var toggle = ObjectOf(togglePath, playerId).GetComponent<Toggle>();
            Assert.That(toggle, "Toggle " + togglePath);
            yield return Await(togglePath + " interactable", () => toggle.IsInteractable() && toggle.gameObject.activeInHierarchy);
            toggle.isOn = on;
            Record("toggle " + togglePath.Substring(togglePath.LastIndexOf('/') + 1), on.ToString(), "player " + playerId);
            yield return null;
        }

        protected IEnumerator Click(string buttonPath, int playerId)
        {
            var button = ObjectOf(buttonPath, playerId).GetComponent<Button>();
            Assert.That(button, "Button " + buttonPath);
            yield return Await(buttonPath + " interactable", () => button.IsInteractable() && button.gameObject.activeInHierarchy);
            button.onClick.Invoke();
            Record("click " + buttonPath.Substring(buttonPath.LastIndexOf('/') + 1), "player " + playerId, "clicked");
            yield return null;
        }

        protected IEnumerator OpenBattingPage(int playerId)
        {
            yield return SummonMenu(playerId);
            yield return Select(PracticeCategory, playerId);
            yield return Select(BattingTab, playerId);
            var page = ObjectOf(BattingPage, playerId);
            yield return Await("Batting page shown on player " + playerId, () => page.activeInHierarchy);
        }

        // The Practice pages show and start in one press. A case that checks the steps in between, or
        // that stops the machine with its last pitch in flight, sends the pages' own requests one by one.
        protected UdonBehaviour KnockSet(int id) => At("AutomaticKnock", "AutomaticKnockSetBehaviour", id);

        protected IEnumerator ShowMachine(bool on, int playerId)
        {
            Call(KnockSet(playerId), "RequestPitcherShown", on);
            Record("machine shown", on.ToString(), "player " + playerId);
            yield return null;
        }

        protected IEnumerator RunMachine(bool on, int playerId)
        {
            Call((UdonBehaviour)KnockSet(playerId).GetProgramVariable("lane"), "RequestMachineRunning", on);
            Record("machine running", on.ToString(), "player " + playerId);
            yield return null;
        }

        protected IEnumerator ShowKnock(bool on, int playerId)
        {
            Call(KnockSet(playerId), "RequestKnockShown", on);
            Record("knock shown", on.ToString(), "player " + playerId);
            yield return null;
        }
    }
}
