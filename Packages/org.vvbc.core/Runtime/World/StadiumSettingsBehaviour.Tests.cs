using Tsukimi;
using UnityEngine;

namespace VVBC.World
{
    // The behaviour's own object stands in for a stadium object: a test can read back no other. The page's
    // buttons with the real models and crowds are in the simulation (BallparkTests.Stadium.cs).
    public partial class StadiumSettingsBehaviour
    {
#if UNITY_ANDROID || UNITY_IOS
        [TsukimiTest]
        public void AHeadsetOrPhoneStartsWithTheLightModelAndAStillCrowd()
        {
            Assert.AreEqual(ModelLight, ShownModel());
            Assert.AreEqual(CrowdStill, Crowd());
        }
#else
        [TsukimiTest]
        public void APcStartsWithTheHighQualityModelAndAMovingCrowd()
        {
            Assert.AreEqual(ModelHigh, ShownModel());
            Assert.AreEqual(CrowdMoving, Crowd());
        }
#endif

        [TsukimiTest]
        public void EveryModelCanHaveEveryCrowd()
        {
            for (int model = 0; model < ModelCount; model++)
            {
                for (int crowd = 0; crowd < CrowdCount; crowd++)
                {
                    SetModel(model);
                    SetCrowd(crowd);
                    Assert.AreEqual(model, ShownModel());
                    Assert.AreEqual(crowd, Crowd());
                }
            }
        }

        [TsukimiTest]
        public void OnlyTheChosenCrowdOfEachModelIsActive()
        {
            for (int index = 0; index < ModelCount * CrowdCount; index++)
            {
                crowds = new GameObject[ModelCount * CrowdCount];
                crowds[index] = gameObject;
                for (int crowd = 0; crowd < CrowdCount; crowd++)
                {
                    SetCrowd(crowd);
                    _Apply();
                    Assert.AreEqual(index == crowd || index == CrowdCount + crowd, gameObject.activeSelf);
                }
            }
        }

        [TsukimiTest]
        public void ABuildWithoutTheHighQualityModelDrawsTheLightOne()
        {
            models = new GameObject[] { null, gameObject };
            gameObject.SetActive(false);
            SetModel(ModelHigh);
            _Apply();
            Assert.AreEqual(ModelLight, ShownModel());
            Assert.IsTrue(gameObject.activeSelf);
        }
    }
}
