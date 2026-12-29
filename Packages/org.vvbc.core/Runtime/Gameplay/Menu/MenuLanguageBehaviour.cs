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

        [Tooltip("Auto, Japanese, English, Korean (each sends _ChoiceToggled).")]
        public Toggle[] choiceToggles = new Toggle[0];

        [HideInInspector] public int language = English;
        // Set by a MenuTextsBehaviour just before it sends _Register.
        [HideInInspector] public UdonBehaviour registering;

        private int _choice = ChoiceAuto;
        private bool _restored;
        private bool _applying;
        private UdonBehaviour[] _listeners = new UdonBehaviour[4];
        private int _listenerCount;

        private void Start()
        {
            Apply();
        }

        public int Choice() { return _choice; }
        public int ListenerCount() { return _listenerCount; }

        public void _Register()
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

        public override void OnPlayerRestored(VRCPlayerApi player)
        {
            if (!Utilities.IsValid(player) || !player.isLocal || _restored) return;
            _restored = true;
            if (PlayerData.TryGetInt(player, KeyChoice, out int choice) && choice >= 0 && choice < ChoiceCount) _choice = choice;
            Apply();
        }

        public override void OnLanguageChanged(string code)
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
            Notify();
        }

        // Kept small: a call into another Behaviour saves only this method's locals.
        public void Notify()
        {
            for (int i = 0; i < _listenerCount; i++)
                if (_listeners[i] != null) _listeners[i].SendCustomEvent("_OnLanguageSet");
        }

        // ---- Page (Settings / Language) ----

        public void _OnPageShown() { Refresh(); }
        public void _OnPageHidden() { }

        public void _ChoiceToggled()
        {
            if (_applying) return;
            for (int i = 0; i < choiceToggles.Length; i++)
                if (i != _choice && choiceToggles[i] != null && choiceToggles[i].isOn) { SetChoice(i); return; }
            Refresh();
        }

        private void Refresh()
        {
            _applying = true;
            for (int i = 0; i < choiceToggles.Length; i++)
                if (choiceToggles[i] != null && choiceToggles[i].isOn != (i == _choice)) choiceToggles[i].isOn = i == _choice;
            _applying = false;
        }
    }
}
