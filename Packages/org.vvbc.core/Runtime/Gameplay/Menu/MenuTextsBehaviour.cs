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

        private void Start()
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

        public void _OnLanguageSet()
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
        public void _Step()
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
