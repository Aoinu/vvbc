using System.Collections;
using System.Linq;
using ClientSimNet;
using NUnit.Framework;
using TMPro;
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
        // One button starts, without moving the player, and stops a running practice.
        protected const string BattingStart = BattingPage + "/Bar/Main";
        protected const string BattingStop = BattingStart;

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

        // The Perks page's upgrade slots (perk-build.md 6.1, issue #178): opened, stages pressed on and off, the
        // rules changed and the build switched, the marks, the number and the list agree with the paid upgrades.
        [Category("Displays")]
        public IEnumerator F0_S1_Menu_PerkSlots()
        {
            // PerkCards.AllCards' card numbers and slots, PerkCatalog's ids.
            const int power = 2, contactRange = 4, timing = 5, spin = 7, maxSpeed = 10, jump = 12, stages = 5, weaker = 0, normal = 1, one = 2;
            const int jumpI = 3041, jumpSeries = 9, powerI = 1031;
            yield return Connect(Net.Agreement);
            var page = At("VVBCMainMenu/Menu/Logic/Perks", "PerkPageBehaviour");
            var perks = PerksOf(LocalId);
            var rules = (UdonBehaviour)perks.GetProgramVariable("instanceRules");
            T Of<T>(string name) => (T)page.GetProgramVariable(name);
            var sections = Of<Toggle[]>("sectionToggles");
            IEnumerator Press(int section, int card, int slot)
            {
                sections[section].isOn = true;
                yield return null;
                var toggle = Of<Toggle[]>("stageToggles")[card * stages + slot];
                Assert.That(toggle.IsInteractable() && toggle.gameObject.activeInHierarchy, "stage " + card + "/" + slot + " can be pressed");
                toggle.isOn = true;
                yield return null;
            }
            // `rows`: S a perk that uses a slot, - one that does not, in the list's order.
            void Shows(string label, int used, string colour, string rows)
            {
                var text = Of<TextMeshProUGUI>("slotsText");
                var marks = Of<Image[]>("slotMarks");
                var rowMarks = Of<Image[]>("chosenSlotMarks");
                string shown = string.Concat(Of<GameObject[]>("chosenRows").Select((row, i) => !row.activeSelf ? "" : rowMarks[i].color.a > 0f ? "S" : "-"));
                Record(label, used + " / 4 " + rows, text.text + " " + shown);
                Assert.That(text.gameObject.activeInHierarchy, label + ": in sight");
                Assert.AreEqual(used + " / 4", text.text, label);
                Assert.AreEqual(Of<Color>(colour), text.color, label + ": colour");
                Assert.AreEqual(4, marks.Length, label);
                for (int i = 0; i < marks.Length; i++)
                    Assert.AreEqual(Of<Color>(i < used ? colour : "slotFreeColor"), marks[i].color, label + ": mark " + (i + 1));
                Assert.AreEqual(rows, shown, label + ": the list");
            }

            yield return Await("the saved builds are read", () => Equals(Call(perks, "AreBuildsRestored"), true));
            yield return SummonMenu(LocalId);
            At("VVBCMainMenu/Menu/Logic/Navigation", "UnifiedMenuNavigationBehaviour").SendCustomEvent("_SelectPerks");
            yield return null;
            // The instance's two grants use no slot.
            Shows("opened", 0, "buffColor", "--");
            yield return Press(1, spin, weaker);
            Shows("a weaker perk", 0, "buffColor", "---");
            yield return Press(0, power, one);
            yield return Press(0, contactRange, one);
            Shows("two upgrades, listed before the weaker perk", 2, "buffColor", "SS---");
            yield return Press(0, timing, one);
            yield return Press(2, maxSpeed, one);
            Shows("every slot used", 4, "slotsFullColor", "SSSS---");
            yield return Press(2, jump, one);
            Shows("a fifth is refused", 4, "slotsFullColor", "SSSS---");

            Assert.AreEqual(0, Call(rules, "TrySetGrant", jumpSeries, jumpI), "FREE is set");
            yield return null;
            Shows("one more FREE perk", 4, "slotsFullColor", "SSSS----");
            Assert.AreEqual(0, Call(rules, "TrySetBanned", powerI, true), "BAN is set");
            yield return null;
            Shows("a chosen perk is banned: it keeps its slot until it is taken off", 4, "slotsFullColor", "SSSS----");
            yield return Press(0, power, normal);
            Shows("taken off", 3, "buffColor", "SSS----");

            var builds = Of<Toggle[]>("buildToggles");
            builds[1].isOn = true;
            yield return null;
            Shows("the empty second build", 0, "buffColor", "---");
            builds[0].isOn = true;
            yield return null;
            Shows("the first build again", 3, "buffColor", "SSS----");
            Pass();
        }
    }
}
