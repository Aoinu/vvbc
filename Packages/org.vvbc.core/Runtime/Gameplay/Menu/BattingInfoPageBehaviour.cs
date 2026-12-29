using TMPro;
using Tsukimi;
using UnityEngine;

namespace VVBC.Menu
{
    // Batting result page of the VVBC Main Menu: the latest swing result measured by the batting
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
        // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
        // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
        // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
        // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
        // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
        // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
        private string[] _vvbcNames = { "BattingInfoPageBehaviour", "none" };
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

        private readonly string[] _values = new string[SlotCount];
        private bool _hasResult;
        private int _resultCount;
        private bool _visible = true;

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

        public void _OnTextsChanged() { Draw(); }

        public void _OnPageHidden()
        {
            _visible = false;
        }

        private void Draw()
        {
            for (int i = 0; i < valueTexts.Length && i < SlotCount; i++)
                if (valueTexts[i] != null) SetText(valueTexts[i], Shown(i));
        }

        // A value in the menu's language: the feedback sends the timing in milliseconds (early is
        // positive) and the direction in degrees (right is positive) without words.
        private string Shown(int slot)
        {
            string value = Value(slot);
            if (value == Unmeasured || (slot != SlotTiming && slot != SlotSprayAngle)) return value;
            bool negative = value[0] == '-';
            string size = negative ? value.Substring(1) : value;
            if (size == "0") return value.Substring(negative ? 1 : 0) + (slot == SlotTiming ? " ms" : "\u00b0");
            if (slot == SlotTiming) return string.Format(texts[negative ? TextLate : TextEarly], size);
            return string.Format(texts[negative ? TextLeft : TextRight], size);
        }

        private static void SetText(TextMeshProUGUI text, string value)
        {
            if (text.text != value) text.text = value;
        }
    }
}
