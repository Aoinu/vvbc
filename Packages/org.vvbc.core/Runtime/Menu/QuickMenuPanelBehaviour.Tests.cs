using Tsukimi;
using UnityEngine;

namespace VVBC.Menu
{
    public partial class QuickMenuPanelBehaviour
    {
        private const int Quick = 17;
        private const int Main = 10;
        private const int Closed = 0;

        [TsukimiTest]
        public void TheCountBandsTellTheMenusApart()
        {
            Assert.AreEqual(MenuMath.MenuClosed, MenuMath.ClassifyMenu(6, 15, 20, 7, 14));
            Assert.AreEqual(MenuMath.MenuMain, MenuMath.ClassifyMenu(7, 15, 20, 7, 14));
            Assert.AreEqual(MenuMath.MenuMain, MenuMath.ClassifyMenu(14, 15, 20, 7, 14));
            Assert.AreEqual(MenuMath.MenuQuick, MenuMath.ClassifyMenu(15, 15, 20, 7, 14));
            Assert.AreEqual(MenuMath.MenuQuick, MenuMath.ClassifyMenu(20, 15, 20, 7, 14));
            Assert.AreEqual(MenuMath.MenuClosed, MenuMath.ClassifyMenu(21, 15, 20, 7, 14));
            Assert.AreEqual(MenuMath.MenuQuick, MenuMath.ClassifyMenu(12, 10, 20, 7, 14), "overlapping bands favour the Quick Menu");
        }

        [TsukimiTest]
        public void ThePanelOpensAfterTwoQuickMenuSamples()
        {
            Assert.IsFalse(PanelShown(), "hidden at start");
            Assert.IsFalse(AcceptSample(Quick));
            Assert.IsFalse(PanelShown());
            Assert.IsTrue(AcceptSample(Quick));
            Assert.IsTrue(PanelShown());
            Assert.IsFalse(AcceptSample(Quick), "no change while it stays open");
        }

        [TsukimiTest]
        public void ASingleWrongSampleNeverFlickers()
        {
            AcceptSample(Quick);
            AcceptSample(Quick);
            Assert.IsFalse(AcceptSample(Closed), "one closed sample");
            Assert.IsFalse(AcceptSample(Quick));
            Assert.IsTrue(PanelShown(), "still open");
            Assert.IsFalse(AcceptSample(Quick));
            Assert.IsFalse(AcceptSample(Closed));
            Assert.IsTrue(AcceptSample(Closed), "two closed samples in a row");
            Assert.IsFalse(PanelShown());
        }

        [TsukimiTest]
        public void AnInterruptedRunStartsAgain()
        {
            AcceptSample(Quick);
            AcceptSample(Closed);
            Assert.IsFalse(AcceptSample(Quick), "the run restarted");
            Assert.IsTrue(AcceptSample(Quick));
        }

        [TsukimiTest]
        public void SwitchingToTheMainMenuHidesThePanel()
        {
            AcceptSample(Quick);
            AcceptSample(Quick);
            Assert.IsFalse(AcceptSample(Main));
            Assert.IsTrue(AcceptSample(Main));
            Assert.IsFalse(PanelShown());
            Assert.AreEqual(MenuMath.MenuMain, ConfirmedMenu());
            AcceptSample(Closed);
            Assert.IsFalse(AcceptSample(Closed), "Main Menu to closed: the panel was hidden already");
            AcceptSample(Quick);
            Assert.IsTrue(AcceptSample(Quick), "and the Quick Menu again shows it");
        }

        [TsukimiTest]
        public void ThePanelSitsInTheViewsOwnAxes()
        {
            Quaternion view = Quaternion.Euler(0f, 90f, 0f);
            Vector3 p = MenuMath.PanelPosition(new Vector3(0f, 1.6f, 0f), view, 0.5f, 0.1f, 0.2f);
            Assert.IsTrue((p - new Vector3(0.5f, 1.8f, -0.1f)).magnitude < 1e-4f, "ahead is +x, right is -z");
            Vector3 facing = MenuMath.PanelRotation(view, Vector3.zero) * Vector3.forward;
            Assert.IsTrue((facing - new Vector3(1f, 0f, 0f)).magnitude < 1e-4f, "the canvas faces away from the viewer");
            Vector3 tilted = MenuMath.PanelRotation(view, new Vector3(-90f, 0f, 0f)) * Vector3.forward;
            Assert.IsTrue((tilted - Vector3.up).magnitude < 1e-4f, "the offset turns about the view's own axes");
        }

        [TsukimiTest]
        public void TheFollowIgnoresTremorAndCatchesUpWithMovement()
        {
            Vector3 here = new Vector3(0f, 1f, 0f);
            Assert.AreEqual(here, MenuMath.FollowPosition(here, here + new Vector3(0.003f, 0f, 0f), 0.5f, 0.004f), "3 mm tremor");
            Vector3 moved = MenuMath.FollowPosition(here, here + new Vector3(1f, 0f, 0f), 0.5f, 0.004f);
            Assert.IsTrue((moved - new Vector3(0.5f, 1f, 0f)).magnitude < 1e-4f, "half way this frame");
            Assert.IsTrue(MenuMath.FollowFactor(0.016f, 0f) == 1f, "no smoothing follows at once");
            float f = MenuMath.FollowFactor(0.1f, 0.1f);
            Assert.IsTrue(f > 0.63f && f < 0.64f, "one time constant: 1 - 1/e");
        }
    }
}
