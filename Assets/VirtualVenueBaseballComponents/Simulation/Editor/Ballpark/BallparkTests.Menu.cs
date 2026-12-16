using System.Collections;
using System.Linq;
using ClientSimNet;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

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
        protected const string BattingPitcherTab = MenuScreen + "/ContentHost/TabNavigation/PracticeTabs/TabBattingPitcher";
        protected const string BattingPitcherPage = MenuScreen + "/ContentHost/PageHost/BattingPitcherPage/Content";
        protected const string PitcherDisplay = BattingPitcherPage + "/Display";
        protected const string PitcherStartStop = BattingPitcherPage + "/PitchSettingsPage/Header/StartStop";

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

        protected IEnumerator OpenBattingPitcherPage(int playerId)
        {
            yield return SummonMenu(playerId);
            yield return Select(PracticeCategory, playerId);
            yield return Select(BattingPitcherTab, playerId);
            var page = ObjectOf(BattingPitcherPage + "/PitchSettingsPage", playerId);
            yield return Await("BP page shown on player " + playerId, () => page.activeInHierarchy);
        }
    }
}
