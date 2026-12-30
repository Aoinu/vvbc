using Tsukimi;

namespace VVBC.Menu
{
    public partial class BattingInfoPageBehaviour
    {
        [TsukimiTest]
        public void BeforeAnyResultEveryValueIsUnmeasured()
        {
            Assert.IsFalse(HasResult());
            Assert.AreEqual(Unmeasured, Value(SlotBatSpeed));
            Assert.AreEqual(Unmeasured, Value(SlotSpin));
        }

        [TsukimiTest]
        public void OnlyTheLatestResultIsKept()
        {
            string[] first = new string[SlotCount];
            first[SlotResult] = "Contact";
            first[SlotExitSpeed] = "140.0 km/h";
            ShowResult(first);
            string[] second = new string[SlotCount];
            second[SlotResult] = "Miss";
            ShowResult(second);
            Assert.AreEqual(2, ResultCount());
            Assert.AreEqual("Miss", Value(SlotResult));
            Assert.AreEqual(Unmeasured, Value(SlotExitSpeed), "the miss has no exit speed: nothing of the earlier hit stays");
        }

        [TsukimiTest]
        public void AResultArrivingWhileHiddenIsKeptForTheNextShow()
        {
            _OnPageHidden();
            Assert.IsFalse(IsVisible());
            string[] values = new string[SlotCount];
            values[SlotBatSpeed] = "30.5 m/s";
            ShowResult(values);
            Assert.AreEqual("30.5 m/s", Value(SlotBatSpeed), "measured while hidden");
            _OnPageShown();
            Assert.IsTrue(IsVisible());
            Assert.AreEqual("30.5 m/s", Value(SlotBatSpeed));
        }

        [TsukimiTest]
        public void AShortOrMissingArrayLeavesTheRestUnmeasured()
        {
            ShowResult(null);
            Assert.IsFalse(HasResult(), "nothing to show");
            string[] values = new string[2];
            values[SlotResult] = "Contact";
            values[SlotBatSpeed] = "28.0 m/s";
            ShowResult(values);
            Assert.AreEqual("28.0 m/s", Value(SlotBatSpeed));
            Assert.AreEqual(Unmeasured, Value(SlotQuality));
            Assert.AreEqual(Unmeasured, Value(-1));
            Assert.AreEqual(Unmeasured, Value(SlotCount));
        }

        [TsukimiTest]
        public void TimingAndDirectionAreSaidInWords()
        {
            string[] values = new string[SlotCount];
            values[SlotTiming] = "8";
            values[SlotSprayAngle] = "-12";
            values[SlotSpin] = "1650 rpm";
            ShowResult(values);
            Assert.AreEqual("8 ms early", Shown(SlotTiming));
            Assert.AreEqual("12\u00b0 left", Shown(SlotSprayAngle));
            Assert.AreEqual("1650 rpm", Shown(SlotSpin));
            values[SlotTiming] = "-0";
            values[SlotSprayAngle] = "";
            ShowResult(values);
            Assert.AreEqual("0 ms", Shown(SlotTiming));
            Assert.AreEqual(Unmeasured, Shown(SlotSprayAngle));
        }
    }
}
