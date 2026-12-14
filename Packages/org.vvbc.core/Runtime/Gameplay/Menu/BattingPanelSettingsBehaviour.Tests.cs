using Tsukimi;
using UnityEngine;
using VRC.Udon;

namespace VVBC.Menu
{
    // The settings the panels read. PlayerData is not modelled here: ApplyRestored is what
    // OnPlayerRestored hands the stored values to.
    public partial class BattingPanelSettingsBehaviour
    {
        [TsukimiTest]
        public void DefaultsShowThePanelAlsoOnAMiss()
        {
            Assert.IsTrue(panelEnabled);
            Assert.IsTrue(showMiss);
        }

        [TsukimiTest]
        public void EachSwitchChangesOnlyItsOwnSetting()
        {
            SetPanelEnabled(false);
            Assert.IsFalse(panelEnabled);
            Assert.IsTrue(showMiss);
            SetShowMiss(false);
            Assert.IsFalse(showMiss);
            Assert.IsFalse(panelEnabled);
            SetPanelEnabled(true);
            Assert.IsTrue(panelEnabled);
            Assert.IsFalse(showMiss);
        }

        [TsukimiTest]
        public void StoredValuesReplaceTheDefaults()
        {
            ApplyRestored(false, true);
            Assert.IsFalse(panelEnabled);
            Assert.IsTrue(showMiss);
            ApplyRestored(true, false);
            Assert.IsTrue(panelEnabled);
            Assert.IsFalse(showMiss);
        }

        [TsukimiTest]
        public void APanelIsRegisteredOnce()
        {
            UdonBehaviour self = (UdonBehaviour)(Component)this;
            RegisterPanel(null);
            Assert.IsTrue(PanelCount() == 0);
            RegisterPanel(self);
            RegisterPanel(self);
            Assert.IsTrue(PanelCount() == 1);
        }
    }
}
