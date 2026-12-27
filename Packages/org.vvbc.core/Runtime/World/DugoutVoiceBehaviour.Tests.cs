using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.World
{
    public partial class DugoutVoiceBehaviour
    {
        // The runner models neither the voice calls nor the log's clock. The players are given by id
        // (1 is the local one): a second Mimic.Join would run World Settings' voice calls.
        private void WithoutSdkCalls()
        {
            eventLogging = false;
            applyVoices = false;
        }

        private bool Move(int id, int zone)
        {
            return SetZoneOf(null, id, id == 1, zone, "test");
        }

        [TsukimiTest]
        public void OnlyTheSameZoneHearsAPlayerInAZone()
        {
            Assert.IsTrue(Heard(0, 0), "both outside");
            Assert.IsTrue(Heard(0, 1), "the field is heard in the dugout");
            Assert.IsTrue(Heard(1, 1), "the same dugout");
            Assert.IsFalse(Heard(1, 0), "outside does not hear the dugout");
            Assert.IsFalse(Heard(1, 2), "the other dugout does not either");
        }

        [TsukimiTest]
        public void APositionIsInsideUpToTheBoxAndItsMargin()
        {
            Vector3 size = new Vector3(4f, 3f, 16f);
            Assert.IsTrue(InsideBox(new Vector3(1.9f, -1.4f, 7.9f), size, 0f));
            Assert.IsFalse(InsideBox(new Vector3(2.3f, 0f, 0f), size, 0f), "past the side");
            Assert.IsFalse(InsideBox(new Vector3(0f, 1.8f, 0f), size, 0f), "above");
            Assert.IsFalse(InsideBox(new Vector3(0f, 0f, -8.3f), size, 0f), "past the end");
            Assert.IsTrue(InsideBox(new Vector3(2.3f, 0f, 0f), size, 0.5f), "within the margin");
            Assert.IsFalse(InsideBox(new Vector3(2.6f, 0f, 0f), size, 0.5f), "past the margin");
        }

        [TsukimiTest]
        public void EnteringAndLeavingIsRecorded()
        {
            WithoutSdkCalls();
            Move(2, 1);
            Assert.AreEqual(1, ZoneOf(2));
            Assert.AreEqual(NoZone, _localZone, "another player does not move the local one");
            ExitZone(null, 2, false, 1);
            Assert.AreEqual(NoZone, ZoneOf(2));
            Assert.AreEqual(0, _count);
        }

        [TsukimiTest]
        public void TheLocalPlayersZoneIsTheListeners()
        {
            WithoutSdkCalls();
            Move(2, 1);
            Move(1, 1);
            Assert.AreEqual(1, _localZone);
            ExitZone(null, 1, true, 1);
            Assert.AreEqual(NoZone, _localZone);
            Assert.AreEqual(1, ZoneOf(2), "the other player stays recorded");
        }

        [TsukimiTest]
        public void ALateExitOfTheOldZoneKeepsTheNewOne()
        {
            WithoutSdkCalls();
            Move(2, 1);
            Move(2, 2);
            ExitZone(null, 2, false, 1);
            Assert.AreEqual(2, ZoneOf(2));
        }

        [TsukimiTest]
        public void TheSameZoneAgainChangesNothing()
        {
            WithoutSdkCalls();
            Assert.IsFalse(Move(1, NoZone), "outside and never recorded");
            Assert.IsTrue(Move(1, 1));
            Assert.IsFalse(Move(1, 1));
            Assert.AreEqual(1, _count);
        }

        [TsukimiTest]
        public void MorePlayersThanTheFirstArraysHold()
        {
            WithoutSdkCalls();
            for (int id = 101; id <= 120; id++) Assert.IsTrue(Record(null, id, 1 + id % 2));
            Assert.AreEqual(20, _count);
            Assert.AreEqual(2, ZoneOf(101));
            Assert.AreEqual(1, ZoneOf(120));
            Assert.IsTrue(Record(null, 101, NoZone));
            Assert.AreEqual(19, _count);
            Assert.AreEqual(1, ZoneOf(120), "the entry moved into the gap");
        }

        [TsukimiTest]
        public void APlayerWhoLeftIsForgotten()
        {
            WithoutSdkCalls();
            Move(2, 1);
            OnPlayerLeft(null);
            Assert.AreEqual(0, _count);
        }

        [TsukimiTest]
        public void ATeleportRemembersThatItStartedInAZone()
        {
            WithoutSdkCalls();
            Move(1, 1);
            NoteTeleport();
            ExitZone(null, 1, true, 1);
            Assert.IsTrue(TellsTheOthers(NoZone), "the exit before the look does not hide it");
        }

        [TsukimiTest]
        public void OnlyATeleportThatTouchesAZoneIsSent()
        {
            WithoutSdkCalls();
            NoteTeleport();
            Assert.IsFalse(TellsTheOthers(NoZone), "from the field to the field");
            Assert.IsTrue(TellsTheOthers(1), "into a dugout");
            Move(1, 2);
            Assert.IsTrue(TellsTheOthers(NoZone), "out of one");
            Assert.IsTrue(TellsTheOthers(2), "within one");
        }

        [TsukimiTest]
        public void AZonesPanelIsItsPlaceInTheList()
        {
            Assert.AreEqual(-1, PanelIndex(NoZone, 2), "outside");
            Assert.AreEqual(0, PanelIndex(1, 2));
            Assert.AreEqual(1, PanelIndex(2, 2));
            Assert.AreEqual(-1, PanelIndex(2, 1), "a zone without a panel");
            Assert.AreEqual(-1, PanelIndex(1, 0), "a scene without panels");
        }

        [TsukimiTest]
        public void ThePanelShownFollowsTheLocalZone()
        {
            zonePanels = new UdonBehaviour[2];
            _localZone = 1;
            _SwitchPanels();
            Assert.AreEqual(1, _panelZone);
            _localZone = 2;
            _SwitchPanels();
            Assert.AreEqual(2, _panelZone, "to the other dugout");
            _localZone = NoZone;
            _SwitchPanels();
            Assert.AreEqual(NoZone, _panelZone);
        }

        [TsukimiTest]
        public void InvalidPlayersAreIgnored()
        {
            PlayerEntered(null, 1);
            PlayerExited(null, 1);
            OnPlayerJoined(null);
            OnPlayerRespawn(null);
            Assert.AreEqual(0, _count);
            Assert.AreEqual(0, _joinedCount);
            Assert.AreEqual(0, _teleportChecks);
        }
    }
}
