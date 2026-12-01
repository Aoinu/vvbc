using Tsukimi;

namespace VVBC.Menu
{
    public partial class MainMenuSummonBehaviour
    {
        [TsukimiTest]
        public void UpThenDownWithinTheWindowSummons()
        {
            Assert.IsFalse(AcceptStick(0.9f, 1f), "up alone");
            Assert.IsTrue(AcceptStick(-0.9f, 1.3f), "then down");
        }

        [TsukimiTest]
        public void DownThenUpSummonsToo()
        {
            Assert.IsFalse(AcceptStick(-0.8f, 1f));
            Assert.IsTrue(AcceptStick(0.8f, 1.5f));
        }

        [TsukimiTest]
        public void ASinglePushEitherWayNeverSummons()
        {
            Assert.IsFalse(AcceptStick(1f, 1f));
            Assert.IsFalse(AcceptStick(1f, 1.1f), "held up");
            Assert.IsFalse(AcceptStick(0f, 1.2f), "back to neutral");
            Assert.IsFalse(AcceptStick(1f, 1.3f), "up again");
            Assert.IsFalse(AcceptStick(-0.5f, 1.4f), "a small push down is not an end");
        }

        [TsukimiTest]
        public void TheOppositeEndAfterTheWindowStartsAFreshFlick()
        {
            AcceptStick(0.9f, 1f);
            Assert.IsFalse(AcceptStick(-0.9f, 1.8f), "0.8 s later is too slow");
            Assert.IsTrue(AcceptStick(0.9f, 2.2f), "but it starts a new flick");
        }

        [TsukimiTest]
        public void TheStickMustReturnToNeutralAfterASummon()
        {
            AcceptStick(0.9f, 1f);
            Assert.IsTrue(AcceptStick(-0.9f, 1.2f));
            Assert.IsFalse(AcceptStick(0.9f, 1.3f), "swinging on without neutral");
            Assert.IsFalse(AcceptStick(-0.9f, 1.4f));
            Assert.IsFalse(AcceptStick(0.1f, 1.5f), "neutral");
            Assert.IsFalse(AcceptStick(0.9f, 1.6f));
            Assert.IsTrue(AcceptStick(-0.9f, 1.7f), "a new flick after neutral");
        }

        [TsukimiTest]
        public void DefaultsFollowTheReferenceGesture()
        {
            Assert.AreEqual(0.65f, flickThreshold);
            Assert.AreEqual(0.75f, flickSeconds);
            Assert.AreEqual(UnityEngine.KeyCode.Tab, desktopKey);
        }
    }
}
