using TMPro;
using Tsukimi;
using UnityEngine;

namespace VVBC.Menu
{
    // Batting Info page of the VVBC Main Menu: the latest swing result measured by the batting
    // feedback (BattingFeedbackBehaviour), one result only, local, never synced.
    //
    // The feedback keeps measuring whether or not the menu is open and hands every new or
    // updated result here as formatted values (ShowResult). Only the latest one is kept; it is
    // drawn while the page is shown and once when the page is shown again. A value the feedback
    // does not measure for this result (a miss has no exit speed) arrives as Unmeasured.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class BattingInfoPageBehaviour : TsukimiBehaviour
    {
#if VVBC_PROFILING
        // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
        // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
        // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
        // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
        // then calls, samples, summed seconds and max seconds per event.
        private string[] _vvbcNames = { "BattingInfoPageBehaviour", "none", "Start" };
        private double[] _vvbcStats = new double[8 + 4 * 1];
        // Counts the call; returns the start time when it is timed (sampled events: one call in 16), else -1.
        private double VvbcBegin(int index, bool sampled)
        {
            int k = 8 + 4 * index;
            double calls = _vvbcStats[k] + 1.0;
            _vvbcStats[k] = calls;
            if (sampled && ((int)calls & 15) != 1) return -1.0;
            return Time.realtimeSinceStartupAsDouble;
        }
        private void VvbcEnd(int index, double start)
        {
            if (start < 0.0) return;
            double now = Time.realtimeSinceStartupAsDouble;
            double elapsed = now - start;
            int k = 8 + 4 * index;
            _vvbcStats[k + 1] += 1.0;
            _vvbcStats[k + 2] += elapsed;
            if (elapsed > _vvbcStats[k + 3]) _vvbcStats[k + 3] = elapsed;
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
        // Writes one CPU line per event called in the period (and one NET line), then starts the next period.
        public void _VvbcFlush()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
                + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
            for (int k = 8, i = 2; k < _vvbcStats.Length; k += 4, i++)
            {
                double calls = _vvbcStats[k];
                if (calls <= 0.0) continue;
                double samples = _vvbcStats[k + 1];
                Debug.Log("[VVBC-PROF] type=CPU" + head + " event=" + _vvbcNames[i] + " calls=" + (int)calls
                    + " samples=" + (int)samples
                    + " avg_us=" + (samples > 0.0 ? VvbcFixed(_vvbcStats[k + 2] / samples * 1000000.0, 1) : "0.0")
                    + " max_us=" + VvbcFixed(_vvbcStats[k + 3] * 1000000.0, 1));
                _vvbcStats[k] = 0.0; _vvbcStats[k + 1] = 0.0; _vvbcStats[k + 2] = 0.0; _vvbcStats[k + 3] = 0.0;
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
        public const string Unmeasured = "—";

        // Value slots (the order of valueTexts and of ShowResult's array).
        public const int SlotResult = 0;
        public const int SlotBatSpeed = 1;
        public const int SlotPeakSpeed = 2;
        public const int SlotAngularSpeed = 3;
        public const int SlotPeakAngular = 4;
        public const int SlotQuality = 5;
        public const int SlotSwingType = 6;
        public const int SlotImpactPoint = 7;
        public const int SlotImpactNormalized = 8;
        public const int SlotTiming = 9;
        public const int SlotContactTime = 10;
        public const int SlotClosest = 11;
        public const int SlotPowerRaw = 12;
        public const int SlotPowerCap = 13;
        public const int SlotPowerFinal = 14;
        public const int SlotExitSpeed = 15;
        public const int SlotLaunchAngle = 16;
        public const int SlotSprayAngle = 17;
        public const int SlotSpin = 18;
        public const int SlotCount = 19;

        [Tooltip("One text per value slot (SlotResult .. SlotSpin).")]
        public TextMeshProUGUI[] valueTexts = new TextMeshProUGUI[SlotCount];
        [Tooltip("Line above the values: no result yet, or the latest result's kind.")]
        public TextMeshProUGUI statusText;
        public string noResultText = "No swing measured yet. Results appear here after each pitch.";
        public string resultText = "Latest result";

        private readonly string[] _values = new string[SlotCount];
        private bool _hasResult;
        private int _resultCount;
        private bool _visible = true;

#if VVBC_PROFILING
        private void Start()
        {
            double vvbcStart = VvbcBegin(0, false);
            VvbcBody_Start();
            VvbcEnd(0, vvbcStart);
        }
        private void VvbcBody_Start()
#else
        private void Start()
#endif
        {
            Draw();
        }

        public bool HasResult() { return _hasResult; }
        public int ResultCount() { return _resultCount; }
        public bool IsVisible() { return _visible; }

        public string Value(int slot)
        {
            if (!_hasResult || slot < 0 || slot >= SlotCount) return Unmeasured;
            string value = _values[slot];
            return value == null || value.Length == 0 ? Unmeasured : value;
        }

        // The feedback's latest result (a new one, or the same one with later peaks). Only this
        // one is kept; missing entries are Unmeasured.
        public void ShowResult(string[] values)
        {
            if (values == null) return;
            for (int i = 0; i < SlotCount; i++) _values[i] = i < values.Length ? values[i] : "";
            _hasResult = true;
            _resultCount++;
            if (_visible) Draw();
        }

        public void _OnPageShown()
        {
            _visible = true;
            Draw();
        }

        public void _OnPageHidden()
        {
            _visible = false;
        }

        private void Draw()
        {
            if (statusText != null) SetText(statusText, _hasResult ? resultText : noResultText);
            for (int i = 0; i < valueTexts.Length && i < SlotCount; i++)
                if (valueTexts[i] != null) SetText(valueTexts[i], Value(i));
        }

        private static void SetText(TextMeshProUGUI text, string value)
        {
            if (text.text != value) text.text = value;
        }
    }
}
