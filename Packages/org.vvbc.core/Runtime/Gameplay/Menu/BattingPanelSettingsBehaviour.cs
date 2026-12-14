using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Menu
{
    // The local player's batting result panel settings (docs/development/batting-result-panel.md#settings-main-menu):
    // the panel on or off, and whether a swing and miss shows it. One per scene, on the menu's Logic
    // object named VVBCBattingPanelSettings; local only, nothing synced. It is also the view of the
    // Player / Batting page's settings row.
    //
    // The settings are kept in PlayerData. The panels read panelEnabled and showMiss (field reads)
    // when a result arrives, and are told of every change (_OnSettingsChanged) so a shown panel
    // can hide at once.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class BattingPanelSettingsBehaviour : TsukimiBehaviour
    {
#if VVBC_PROFILING
        // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
        // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
        // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
        // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
        // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
        // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
        private string[] _vvbcNames = { "BattingPanelSettingsBehaviour", "none" };
        private double[] _vvbcStats = new double[14];
        private int _vvbcDepth;
        private double _vvbcWeight;
        // Counts an outermost call; returns the start time when it is timed (sampled events: one call in 16), else -1.
        private double VvbcBegin(bool sampled)
        {
            _vvbcDepth++;
            if (_vvbcDepth > 1) return -1.0;
            _vvbcStats[8] += 1.0;
            _vvbcWeight = 1.0;
            if (sampled)
            {
                double count = _vvbcStats[13] + 1.0;
                _vvbcStats[13] = count;
                if (((int)count & 15) != 1) return -1.0;
                _vvbcWeight = 16.0;
            }
            return Time.realtimeSinceStartupAsDouble;
        }
        private void VvbcEnd(double start)
        {
            _vvbcDepth--;
            if (start < 0.0) return;
            double now = Time.realtimeSinceStartupAsDouble;
            double elapsed = now - start;
            _vvbcStats[9] += 1.0;
            _vvbcStats[10] += elapsed;
            _vvbcStats[11] += elapsed * _vvbcWeight;
            if (elapsed > _vvbcStats[12]) _vvbcStats[12] = elapsed;
            if (_vvbcStats[1] == 0.0)
            {
                // First period: spread the flushes of Behaviours that start in the same frame.
                _vvbcStats[0] = start;
                _vvbcStats[1] = now + 10.0 + (now * 100000.0) % 10.0;
            }
            else if (now >= _vvbcStats[1])
            {
                // Log one frame later, outside every measured interval.
                _vvbcStats[1] = now + 10.0;
                SendCustomEventDelayedFrames(nameof(_VvbcFlush), 1);
            }
        }
        // Writes one CPU line for the component (and one NET line), then starts the next period.
        public void _VvbcFlush()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
                + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
            double calls = _vvbcStats[8];
            if (calls > 0.0)
            {
                Debug.Log("[VVBC-PROF] type=CPU" + head + " calls=" + (int)calls + " samples=" + (int)_vvbcStats[9]
                    + " total_ms=" + VvbcFixed(_vvbcStats[11] * 1000.0, 3)
                    + " avg_us=" + VvbcFixed(_vvbcStats[11] / calls * 1000000.0, 1)
                    + " max_us=" + VvbcFixed(_vvbcStats[12] * 1000000.0, 1));
                for (int k = 8; k < 13; k++) _vvbcStats[k] = 0.0;
            }
            _vvbcStats[0] = now;
            _vvbcStats[1] = now + 10.0;
        }
        // Culture-independent fixed-point text (a client locale may use a decimal comma).
        private static string VvbcFixed(double value, int digits)
        {
            long scale = digits >= 3 ? 1000L : digits == 2 ? 100L : 10L;
            bool negative = value < 0.0;
            long scaled = (long)((negative ? -value : value) * scale + 0.5);
            long whole = scaled / scale;
            string fraction = ((int)(scaled - whole * scale)).ToString();
            while (fraction.Length < digits) fraction = "0" + fraction;
            return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
        }
#endif
        public const string SettingsName = "VVBCBattingPanelSettings";
        public const bool DefaultPanelEnabled = true;
        public const bool DefaultShowMiss = true;
        public const string PanelChangedEvent = "_OnSettingsChanged";

        private const string KeyPanel = "vvbc.view.battingPanel";
        private const string KeyMiss = "vvbc.view.battingPanelMiss";

        [Header("Page (Player / Batting)")]
        [Tooltip("RESULT PANEL (sends _PanelToggled).")]
        public Toggle panelToggle;
        [Tooltip("SHOW ON MISS (sends _MissToggled).")]
        public Toggle missToggle;

        // Read by BattingResultPanelBehaviour.
        [HideInInspector] public bool panelEnabled = DefaultPanelEnabled;
        [HideInInspector] public bool showMiss = DefaultShowMiss;

        private UdonBehaviour[] _panels = new UdonBehaviour[0];
        private bool _restored;
        private bool _applying;

#if VVBC_PROFILING
        private void Start()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_Start();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_Start()
#else
        private void Start()
#endif
        {
            Refresh();
        }

        // ---- Panels ----

        // A panel registers itself at its Start; no fixed cap (Start order differs on device).
        public void RegisterPanel(UdonBehaviour panel)
        {
            if (panel == null) return;
            for (int i = 0; i < _panels.Length; i++) if (_panels[i] == panel) return;
            UdonBehaviour[] next = new UdonBehaviour[_panels.Length + 1];
            for (int i = 0; i < _panels.Length; i++) next[i] = _panels[i];
            next[next.Length - 1] = panel;
            _panels = next;
        }

        public int PanelCount() { return _panels.Length; }

        public void NotifyPanels()
        {
            for (int i = 0; i < _panels.Length; i++)
                if (_panels[i] != null) _panels[i].SendCustomEvent(PanelChangedEvent);
        }

        // ---- Settings ----

        // Before the stored values are read a change applies here only: the stored values replace it.
        public void SetPanelEnabled(bool value)
        {
            if (value == panelEnabled) return;
            panelEnabled = value;
            if (_restored) PlayerData.SetBool(KeyPanel, value);
            Refresh();
            NotifyPanels();
        }

        public void SetShowMiss(bool value)
        {
            if (value == showMiss) return;
            showMiss = value;
            if (_restored) PlayerData.SetBool(KeyMiss, value);
            Refresh();
            NotifyPanels();
        }

#if VVBC_PROFILING
        public override void OnPlayerRestored(VRCPlayerApi player)
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_OnPlayerRestored(player);
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_OnPlayerRestored(VRCPlayerApi player)
#else
        public override void OnPlayerRestored(VRCPlayerApi player)
#endif
        {
            if (!Utilities.IsValid(player) || !player.isLocal || _restored) return;
            _restored = true;
            bool panel = panelEnabled, miss = showMiss;
            if (PlayerData.TryGetBool(player, KeyPanel, out bool storedPanel)) panel = storedPanel;
            if (PlayerData.TryGetBool(player, KeyMiss, out bool storedMiss)) miss = storedMiss;
            ApplyRestored(panel, miss);
        }

        // The stored values replace the defaults (or a change made before they were read).
        public void ApplyRestored(bool panel, bool miss)
        {
            bool changed = panel != panelEnabled || miss != showMiss;
            panelEnabled = panel;
            showMiss = miss;
            Refresh();
            if (changed) NotifyPanels();
        }

        // ---- Page ----

        public void _OnPageShown() { Refresh(); }
        public void _OnPageHidden() { }

#if VVBC_PROFILING
        public void _PanelToggled()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_PanelToggled();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_PanelToggled()
#else
        public void _PanelToggled()
#endif
        {
            if (!_applying && panelToggle != null) SetPanelEnabled(panelToggle.isOn);
        }

#if VVBC_PROFILING
        public void _MissToggled()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_MissToggled();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_MissToggled()
#else
        public void _MissToggled()
#endif
        {
            if (!_applying && missToggle != null) SetShowMiss(missToggle.isOn);
        }

        // The switches show the saved settings.
        private void Refresh()
        {
            _applying = true;
            SetOn(panelToggle, panelEnabled);
            SetOn(missToggle, showMiss);
            _applying = false;
        }

        // Set with its notification, so the switch's own animation follows; _applying keeps the
        // notification from coming back here as a press.
        private static void SetOn(Toggle toggle, bool on)
        {
            if (toggle != null && toggle.isOn != on) toggle.isOn = on;
        }
    }
}
