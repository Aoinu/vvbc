using TMPro;
using Tsukimi;
using UnityEngine;
using VRC.Udon;

namespace VVBC.Menu
{
    // The texts of one prefab's screens in every language (docs/development/menu.md, "Languages"),
    // written by the menu builders from MenuTexts.tsv: the labels that never change, and the texts
    // each view puts together itself (its `texts` array, by the view's own Text... numbers).
    // On a change the shown labels are written first and the rest a few at a time, so that no
    // single frame takes the whole menu. The prefab itself is saved in English.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class MenuTextsBehaviour : TsukimiBehaviour
    {
#if VVBC_PROFILING
        // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
        // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
        // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
        // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
        // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
        // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
        private string[] _vvbcNames = { "MenuTextsBehaviour", "none" };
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
        // MenuLanguageBehaviour's object name and languages.
        private const string LanguageName = "VVBCMenuLanguage";
        private const int English = 0;
        private const int Japanese = 1;
        private const int Korean = 2;
        private const int LabelsPerStep = 32;

        [Header("Texts (by text number)")]
        public string[] english = new string[0];
        public string[] japanese = new string[0];
        public string[] korean = new string[0];

        [Header("Labels that never change")]
        public TextMeshProUGUI[] labels = new TextMeshProUGUI[0];
        [Tooltip("The text number of each label (same length as Labels).")]
        public int[] labelTexts = new int[0];

        [Header("Views (each has a texts array and _OnTextsChanged)")]
        public UdonBehaviour[] views = new UdonBehaviour[0];
        [Tooltip("Where each view's text numbers start in View Texts; one more entry than Views.")]
        public int[] viewStarts = new int[0];
        public int[] viewTexts = new int[0];

        private UdonBehaviour _source;
        private int _language = English;
        private bool[] _written = new bool[0];
        private int _nextLabel;
        private int _nextView;
        private bool _stepping;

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
            GameObject found = GameObject.Find(LanguageName);
            if (found == null) return;
            _source = (UdonBehaviour)found.GetComponent(typeof(UdonBehaviour));
            if (_source == null) return;
            Register();
            _OnLanguageSet();
        }

        public void Register()
        {
            _source.SetProgramVariable("registering", (UdonBehaviour)(Component)this);
            _source.SendCustomEvent("_Register");
        }

#if VVBC_PROFILING
        public void _OnLanguageSet()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_OnLanguageSet();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_OnLanguageSet()
#else
        public void _OnLanguageSet()
#endif
        {
            object value = _source.GetProgramVariable("language");
            if (value != null) SetLanguage((int)value);
        }

        public int Language() { return _language; }
        public bool IsWriting() { return _stepping; }

        public void SetLanguage(int language)
        {
            if (language == _language) return;
            _language = language;
            _written = new bool[labels.Length];
            _nextLabel = 0;
            _nextView = 0;
            // The page in sight at once; the rest from the next frame on.
            WriteShownLabels();
            if (_stepping) return;
            _stepping = true;
            SendCustomEventDelayedFrames(nameof(_Step), 1);
        }

        // A missing translation shows the English text.
        public string TextOf(int id)
        {
            string text = _language == Japanese ? japanese[id] : _language == Korean ? korean[id] : english[id];
            return text != null && text.Length > 0 ? text : english[id];
        }

        private void WriteShownLabels()
        {
            for (int i = 0; i < labels.Length; i++)
            {
                TextMeshProUGUI label = labels[i];
                if (label == null || !label.isActiveAndEnabled) continue;
                label.text = TextOf(labelTexts[i]);
                _written[i] = true;
            }
        }

        // One view, or a batch of labels, per frame: the views first (the shown one draws again).
#if VVBC_PROFILING
        public void _Step()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_Step();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_Step()
#else
        public void _Step()
#endif
        {
            if (_nextView < views.Length)
            {
                int view = _nextView;
                _nextView++;
                GiveTexts(view);
                SendCustomEventDelayedFrames(nameof(_Step), 1);
                return;
            }
            int left = LabelsPerStep;
            while (_nextLabel < labels.Length && left > 0)
            {
                int i = _nextLabel;
                _nextLabel++;
                if (_written[i] || labels[i] == null) continue;
                labels[i].text = TextOf(labelTexts[i]);
                left--;
            }
            if (_nextLabel < labels.Length) SendCustomEventDelayedFrames(nameof(_Step), 1);
            else _stepping = false;
        }

        private string[] TextsOfView(int view)
        {
            int start = viewStarts[view];
            int count = viewStarts[view + 1] - start;
            string[] texts = new string[count];
            for (int i = 0; i < count; i++) texts[i] = TextOf(viewTexts[start + i]);
            return texts;
        }

        public void GiveTexts(int view)
        {
            UdonBehaviour target = views[view];
            if (target == null) return;
            target.SetProgramVariable("texts", TextsOfView(view));
            target.SendCustomEvent("_OnTextsChanged");
        }
    }
}
