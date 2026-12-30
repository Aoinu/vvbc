using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Menu
{
    // The language of the menus (docs/development/menu.md, "Languages"): the player's choice, or
    // VRChat's own language while the choice is Auto. Local only, kept in PlayerData. Every
    // MenuTextsBehaviour finds this object by name, registers once and is told when the language changes.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class MenuLanguageBehaviour : TsukimiBehaviour
    {
#if VVBC_PROFILING
        // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
        // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
        // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
        // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
        // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
        // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
        private string[] _vvbcNames = { "MenuLanguageBehaviour", "none" };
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
        public const string SettingsName = "VVBCMenuLanguage";
        private const string KeyChoice = "vvbc.menu.language";

        // What is shown, and the columns of MenuTextsBehaviour.
        public const int English = 0;
        public const int Japanese = 1;
        public const int Korean = 2;
        // What is chosen and saved.
        public const int ChoiceAuto = 0;
        public const int ChoiceJapanese = 1;
        public const int ChoiceEnglish = 2;
        public const int ChoiceKorean = 3;
        public const int ChoiceCount = 4;

        [Tooltip("The flags in the menu's header: Japanese, English, Korean (each sends _ChoiceToggled). The language shown is on, chosen or not.")]
        public Toggle[] choiceToggles = new Toggle[0];
        [Tooltip("The picture of each flag: the ones not shown are dimmed.")]
        public Graphic[] flags = new Graphic[0];
        public float dimmed = 0.62f;

        [HideInInspector] public int language = English;
        // Set by a MenuTextsBehaviour just before it sends _Register.
        [HideInInspector] public UdonBehaviour registering;

        private int _choice = ChoiceAuto;
        private bool _restored;
        private bool _applying;
        private UdonBehaviour[] _listeners = new UdonBehaviour[4];
        private int _listenerCount;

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
            Apply();
        }

        public int Choice() { return _choice; }
        public int ListenerCount() { return _listenerCount; }

#if VVBC_PROFILING
        public void _Register()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_Register();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_Register()
#else
        public void _Register()
#endif
        {
            if (registering == null) return;
            if (_listenerCount == _listeners.Length)
            {
                UdonBehaviour[] larger = new UdonBehaviour[_listenerCount * 2];
                for (int i = 0; i < _listenerCount; i++) larger[i] = _listeners[i];
                _listeners = larger;
            }
            _listeners[_listenerCount] = registering;
            _listenerCount++;
            registering = null;
        }

        // Before the stored choice is read a change applies here only: the stored choice replaces it.
        public void SetChoice(int choice)
        {
            if (choice < 0 || choice >= ChoiceCount) return;
            if (choice != _choice)
            {
                _choice = choice;
                if (_restored) PlayerData.SetInt(KeyChoice, choice);
            }
            Apply();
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
            if (PlayerData.TryGetInt(player, KeyChoice, out int choice) && choice >= 0 && choice < ChoiceCount) _choice = choice;
            Apply();
        }

#if VVBC_PROFILING
        public override void OnLanguageChanged(string code)
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_OnLanguageChanged(code);
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_OnLanguageChanged(string code)
#else
        public override void OnLanguageChanged(string code)
#endif
        {
            if (_choice == ChoiceAuto) SetLanguage(LanguageOf(code));
        }

        public static int LanguageOf(string code)
        {
            if (code == null) return English;
            string lower = code.ToLower();
            if (lower.StartsWith("ja")) return Japanese;
            if (lower.StartsWith("ko")) return Korean;
            return English;
        }

        public static int LanguageFor(int choice, string code)
        {
            if (choice == ChoiceJapanese) return Japanese;
            if (choice == ChoiceEnglish) return English;
            if (choice == ChoiceKorean) return Korean;
            return LanguageOf(code);
        }

        private void Apply()
        {
            SetLanguage(LanguageFor(_choice, _choice == ChoiceAuto ? VRCPlayerApi.GetCurrentLanguage() : ""));
            Refresh();
        }

        private void SetLanguage(int value)
        {
            if (value == language) return;
            language = value;
            Refresh();
            Notify();
        }

        // Kept small: a call into another Behaviour saves only this method's locals.
        public void Notify()
        {
            for (int i = 0; i < _listenerCount; i++)
                if (_listeners[i] != null) _listeners[i].SendCustomEvent("_OnLanguageSet");
        }

        // ---- Flags (the menu's header) ----

        public static int FlagOf(int shown)
        {
            return shown == Japanese ? 0 : shown == Korean ? 2 : 1;
        }


#if VVBC_PROFILING
        public void _ChoiceToggled()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_ChoiceToggled();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_ChoiceToggled()
#else
        public void _ChoiceToggled()
#endif
        {
            if (_applying) return;
            for (int i = 0; i < choiceToggles.Length; i++)
                if (i != FlagOf(language) && choiceToggles[i] != null && choiceToggles[i].isOn) { SetChoice(i + ChoiceJapanese); return; }
            Refresh();
        }

        private void Refresh()
        {
            _applying = true;
            for (int i = 0; i < choiceToggles.Length; i++)
                if (choiceToggles[i] != null && choiceToggles[i].isOn != (i == FlagOf(language))) choiceToggles[i].isOn = i == FlagOf(language);
            for (int i = 0; i < flags.Length; i++)
                if (flags[i] != null) flags[i].color = new Color(1f, 1f, 1f, i == FlagOf(language) ? 1f : dimmed);
            _applying = false;
        }
    }
}
