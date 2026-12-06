using Tsukimi;
using UnityEngine;

namespace VVBC.Locomotion
{
    public partial class TeleportGateBehaviour
    {
        [TsukimiTest]
        public void AGateAnswersOnlyTheWaysItIsSetUpFor()
        {
            destination = transform;
            teleportOnEnter = true;
            teleportOnInteract = false;
            Assert.IsTrue(Accepts(true), "walking in");
            Assert.IsFalse(Accepts(false), "an enter gate ignores interact");
            teleportOnEnter = false;
            teleportOnInteract = true;
            Assert.IsFalse(Accepts(true), "a door ignores walking into it");
            Assert.IsTrue(Accepts(false), "interacting");
        }

        [TsukimiTest]
        public void AGateWithoutADestinationNeverTeleports()
        {
            destination = null;
            teleportOnEnter = true;
            teleportOnInteract = true;
            Assert.IsFalse(Accepts(true));
            Assert.IsFalse(Accepts(false));
        }

        [TsukimiTest]
        public void OnlyTheLocalPlayerWalkingInIsTeleported()
        {
            destination = transform;
            teleportOnEnter = true;
            Assert.IsTrue(AcceptsEnter(true), "the local player");
            Assert.IsFalse(AcceptsEnter(false), "another player walking in is moved by their own client");
            teleportOnEnter = false;
            Assert.IsFalse(AcceptsEnter(true), "an interact-only gate");
        }
    }
}
