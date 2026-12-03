using Tsukimi;
using UnityEngine;

namespace VVBC.Menu
{
    public partial class MainMenuBehaviour
    {
        // The pose is applied to the Transform (rotation is not modelled by the test runner), so
        // these tests check the decisions; ClientSim checks the poses.

        private void HoldAndMove(Vector3 worldVelocity, Vector3 playerVelocity, int frames)
        {
            BeginHold();
            MoveMore(worldVelocity, playerVelocity, frames);
        }

        private void MoveMore(Vector3 worldVelocity, Vector3 playerVelocity, int frames)
        {
            for (int i = 0; i < frames; i++) RecordVelocity(worldVelocity, Vector3.zero, playerVelocity);
        }

        [TsukimiTest]
        public void ASlowDropStaysWhereItWasPut()
        {
            transform.position = new Vector3(2f, 1.2f, 3f);
            HoldAndMove(new Vector3(1f, 0f, 0f), Vector3.zero, 6);
            Assert.AreEqual(StateHeld, State());
            Assert.IsFalse(EndHoldAt(10f), "1 m/s is below 2.5 m/s");
            Assert.AreEqual(StatePlaced, State());
            Assert.AreEqual(new Vector3(2f, 1.2f, 3f), transform.position, "not moved by the drop");
        }

        [TsukimiTest]
        public void AFastReleaseIsAThrowThatFliesWithTheMeanOfTheLastFrames()
        {
            HoldAndMove(new Vector3(0f, 0f, 1f), Vector3.zero, 3);
            MoveMore(new Vector3(0f, 0f, 4f), Vector3.zero, 5);
            Assert.IsTrue(EndHoldAt(10f));
            Assert.AreEqual(StateFlying, State());
            Assert.IsTrue(LaunchPending(), "launched next frame, after VRChat's own drop");
            Assert.AreEqual(new Vector3(0f, 0f, 4f), LaunchVelocity(), "the slow early frames are not in the mean");
        }

        [TsukimiTest]
        public void TheReleaseVelocityIsAMeanSoOneFastFrameIsNoThrow()
        {
            HoldAndMove(new Vector3(0f, 0f, 1f), Vector3.zero, 4);
            MoveMore(new Vector3(0f, 0f, 6f), Vector3.zero, 1);
            Assert.IsFalse(EndHoldAt(10f), "(4 x 1 + 6) / 5 = 2 m/s");
        }

        [TsukimiTest]
        public void ThePlayersOwnMovementIsNotAThrow()
        {
            HoldAndMove(new Vector3(4f, 0f, 0f), new Vector3(3.5f, 0f, 0f), 6);
            Assert.IsFalse(EndHoldAt(10f), "running at 3.5 m/s with the menu in hand");
            Assert.AreEqual(StatePlaced, State());
        }

        [TsukimiTest]
        public void ADropWithoutHoldDoesNothing()
        {
            Assert.IsFalse(EndHoldAt(1f));
            Assert.AreEqual(StatePlaced, State());
        }

        [TsukimiTest]
        public void TheFlightEndsOnlyAtItsDeadlineThenReappears()
        {
            HoldAndMove(new Vector3(0f, 0f, 5f), Vector3.zero, 6);
            Assert.IsTrue(EndHoldAt(10f));
            Assert.IsFalse(BeginResetAt(10.3f), "0.3 s into a 0.6 s flight, a collision does not end it");
            Assert.AreEqual(StateFlying, State());
            Assert.IsTrue(BeginResetAt(10.6f));
            Assert.AreEqual(StateResetting, State());
            Assert.IsFalse(LaunchPending());
            Assert.IsFalse(ReappearAt(10.7f), "0.1 s of the 0.3 s gap");
            Assert.IsTrue(ReappearAt(10.9f));
            Assert.AreEqual(StatePlaced, State());
        }

        [TsukimiTest]
        public void SummoningDuringAFlightCancelsItsReset()
        {
            HoldAndMove(new Vector3(0f, 0f, 5f), Vector3.zero, 6);
            Assert.IsTrue(EndHoldAt(10f));
            Assert.IsFalse(CancelActivity(), "a flight is not a hold: nothing to drop");
            Assert.AreEqual(StatePlaced, State());
            Assert.IsFalse(LaunchPending(), "the pending launch is cancelled too");
            Assert.IsFalse(BeginResetAt(10.6f), "the cancelled flight's event does nothing");
            Assert.AreEqual(StatePlaced, State());
        }

        [TsukimiTest]
        public void SummoningWhileHeldReleasesThePickupFirst()
        {
            BeginHold();
            Assert.IsTrue(CancelActivity());
            Assert.AreEqual(StatePlaced, State());
            Assert.IsFalse(EndHoldAt(10f), "the OnDrop the release raises finds no hold");
        }

        [TsukimiTest]
        public void AnEarlierThrowsEventCannotEndALaterFlight()
        {
            HoldAndMove(new Vector3(0f, 0f, 5f), Vector3.zero, 6);
            Assert.IsTrue(EndHoldAt(10f));
            CancelActivity();
            HoldAndMove(new Vector3(0f, 0f, 5f), Vector3.zero, 6);
            Assert.IsTrue(EndHoldAt(10.4f));
            Assert.IsFalse(BeginResetAt(10.6f), "the first throw's deadline");
            Assert.AreEqual(StateFlying, State());
            Assert.IsTrue(BeginResetAt(11.0f));
        }

        [TsukimiTest]
        public void AResetDuringTheResetIgnoresTheLateReappear()
        {
            HoldAndMove(new Vector3(0f, 0f, 5f), Vector3.zero, 6);
            EndHoldAt(10f);
            BeginResetAt(10.6f);
            CancelActivity();
            Assert.AreEqual(StatePlaced, State());
            Assert.IsFalse(ReappearAt(10.9f), "nothing left to reappear");
        }

        [TsukimiTest]
        public void APickupDuringAFlightWinsOverIt()
        {
            HoldAndMove(new Vector3(0f, 0f, 5f), Vector3.zero, 6);
            EndHoldAt(10f);
            BeginHold();
            Assert.AreEqual(StateHeld, State());
            Assert.IsFalse(LaunchPending());
            Assert.IsFalse(BeginResetAt(10.6f), "the earlier flight's event does not hide a held menu");
            Assert.AreEqual(new Vector3(0f, 0f, 0f), ReleaseRelativeVelocity(), "samples start again");
        }

        [TsukimiTest]
        public void SummonPutsTheMenuLevelInFrontOfTheView()
        {
            Quaternion view = Quaternion.Euler(30f, 90f, 0f);
            Vector3 p = SummonPosition(new Vector3(1f, 1.6f, 2f), view, true);
            Assert.IsTrue((p - new Vector3(2.5f, 1.45f, 2f)).magnitude < 1e-4f, "1.5 m ahead on the level, 0.15 m below");
            Vector3 forward = MenuMath.SummonRotation(view) * Vector3.forward;
            Assert.IsTrue((forward - new Vector3(1f, 0f, 0f)).magnitude < 1e-4f, "faces away from the viewer, level");
            Vector3 up = MenuMath.SummonRotation(Quaternion.Euler(-89.9f, 0f, 0f)) * Vector3.up;
            Assert.IsTrue((up - Vector3.up).magnitude < 1e-4f, "upright even when looking straight up");
        }

        [TsukimiTest]
        public void DesktopAndVrHaveTheirOwnSummonDistances()
        {
            summonDistanceDesktop = 1f;
            summonHeightDesktop = 0f;
            Vector3 p = SummonPosition(Vector3.zero, Quaternion.identity, false);
            Assert.IsTrue((p - new Vector3(0f, 0f, 1f)).magnitude < 1e-4f);
            p = SummonPosition(Vector3.zero, Quaternion.identity, true);
            Assert.IsTrue((p - new Vector3(0f, -0.15f, 1.5f)).magnitude < 1e-4f);
        }

        [TsukimiTest]
        public void ClosingEndsAHoldAndASummonOpensItAgain()
        {
            BeginHold();
            Assert.IsTrue(CloseNow(), "held: the caller drops the pickup");
            Assert.AreEqual(StateClosed, State());
            Assert.IsFalse(EndHoldAt(10f), "the OnDrop the release raises finds no hold");
            Assert.AreEqual(StateClosed, State());
            Assert.IsFalse(CancelActivity(), "a closed menu is not held");
            Assert.AreEqual(StatePlaced, State(), "summon and Reset Position place it again");
        }

        [TsukimiTest]
        public void ClosingDuringAFlightCancelsItsReset()
        {
            HoldAndMove(new Vector3(0f, 0f, 5f), Vector3.zero, 6);
            Assert.IsTrue(EndHoldAt(10f));
            Assert.IsFalse(CloseNow(), "a flight is not a hold");
            Assert.IsFalse(LaunchPending());
            Assert.IsFalse(BeginResetAt(10.6f), "the flight's event does nothing to a closed menu");
            Assert.IsFalse(ReappearAt(11f));
            Assert.AreEqual(StateClosed, State());
        }

        [TsukimiTest]
        public void RecentMeanUsesOnlyTheNewestSamples()
        {
            Vector3[] ring = new Vector3[4];
            ring[0] = new Vector3(9f, 0f, 0f);
            ring[1] = new Vector3(1f, 0f, 0f);
            ring[2] = new Vector3(3f, 0f, 0f);
            ring[3] = new Vector3(5f, 0f, 0f);
            // Written in order 0,1,2,3 then 0 again (next = 1): the newest three are [0], [3], [2].
            Assert.AreEqual(new Vector3(17f / 3f, 0f, 0f), MenuMath.RecentMean(ring, 4, 1, 3));
            Assert.AreEqual(Vector3.zero, MenuMath.RecentMean(ring, 0, 0, 3), "nothing sampled");
            Assert.AreEqual(new Vector3(9f, 0f, 0f), MenuMath.RecentMean(ring, 1, 1, 5), "fewer samples than asked");
        }
    }
}
