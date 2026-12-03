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

        private void Start()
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
