using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

namespace VVBC.World
{
    // The local player's view of the stadium (docs/development/menu.md#config): which of its two models is drawn
    // and how the crowd is drawn. One per scene, on the menu's Logic object; it is also the view of the Config /
    // Stadium page. Local only, nothing synced: every choice is an object of its own in the stadium, and one model
    // with one crowd is active. The colliders are outside those objects, so play is the same in every choice. The
    // choices are kept in PlayerData.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class StadiumSettingsBehaviour : TsukimiBehaviour
    {
#if VVBC_PROFILING
        // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
        // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
        // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
        // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
        // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
        // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
        private string[] _vvbcNames = { "StadiumSettingsBehaviour", "none" };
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
        // Model ids.
        public const int ModelHigh = 0;
        public const int ModelLight = 1;
        public const int ModelCount = 2;

        // Crowd ids.
        public const int CrowdMoving = 0;
        public const int CrowdStill = 1;
        public const int CrowdNone = 2;
        public const int CrowdCount = 3;

        // Every platform offers every choice; only the first one differs. PlayerData is shared between a player's
        // devices, so a headset or phone keeps values of its own instead of drawing what was chosen on a PC.
#if UNITY_ANDROID || UNITY_IOS
        public const int DefaultModel = ModelLight;
        public const int DefaultCrowd = CrowdStill;
        private const string KeyModel = "vvbc.stadium.mobile.model";
        private const string KeyCrowd = "vvbc.stadium.mobile.crowd";
#else
        public const int DefaultModel = ModelHigh;
        public const int DefaultCrowd = CrowdMoving;
        private const string KeyModel = "vvbc.stadium.model";
        private const string KeyCrowd = "vvbc.stadium.crowd";
#endif

        [Header("Stadium (scene objects, set by Connect Unified Menu In Open Scene)")]
        [Tooltip("The models, by model id: high quality, light. An Android build leaves the first one out.")]
        public GameObject[] models = new GameObject[ModelCount];
        [Tooltip("The crowds, by model id x 3 + crowd id: moving, still, none.")]
        public GameObject[] crowds = new GameObject[ModelCount * CrowdCount];

        [Header("Page (Settings / Ballpark)")]
        [Tooltip("One toggle per model id (sends _ModelToggled).")]
        public Toggle[] modelToggles = new Toggle[ModelCount];
        [Tooltip("One toggle per crowd id (sends _CrowdToggled).")]
        public Toggle[] crowdToggles = new Toggle[CrowdCount];

        private int _model = DefaultModel;
        private int _crowd = DefaultCrowd;
        private bool _restored;
        private bool _visible;
        private bool _applying;

        // The model drawn: the chosen one, or the other one in a build without the chosen one.
        public int ShownModel()
        {
            return models[_model] == null && models[1 - _model] != null ? 1 - _model : _model;
        }

        public int Crowd() { return _crowd; }

        // The scene is saved with any of the choices active.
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
            _Apply();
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
            if (PlayerData.TryGetInt(player, KeyModel, out int model) && model >= 0 && model < ModelCount) _model = model;
            if (PlayerData.TryGetInt(player, KeyCrowd, out int crowd) && crowd >= 0 && crowd < CrowdCount) _crowd = crowd;
            Changed();
        }

        // ---- Settings ----

        // Before the stored values are read a change applies here only: the stored values replace it.
        public void SetModel(int model)
        {
            if (model == _model) return;
            _model = model;
            if (_restored) PlayerData.SetInt(KeyModel, model);
            Changed();
        }

        public void SetCrowd(int crowd)
        {
            if (crowd == _crowd) return;
            _crowd = crowd;
            if (_restored) PlayerData.SetInt(KeyCrowd, crowd);
            Changed();
        }

        private void Changed()
        {
            _Apply();
            Refresh();
        }

        // Activates one model with one crowd. The model not drawn goes off first and the drawn one on last, so no
        // crowd but the chosen one is switched on for a moment. Each SetActive can run other code: this holds only
        // the drawn model and a loop counter.
        public void _Apply()
        {
            int shown = ShownModel();
            if (models[1 - shown] != null) models[1 - shown].SetActive(false);
            for (int i = 0; i < crowds.Length; i++)
                if (crowds[i] != null) crowds[i].SetActive(i % CrowdCount == _crowd);
            if (models[shown] != null) models[shown].SetActive(true);
        }

        // ---- Page ----

        public void _OnPageShown()
        {
            _visible = true;
            Refresh();
        }

        public void _OnPageHidden() { _visible = false; }

        // Every toggle of a row sends its change here; the one that is on without being the choice is the press
        // (its group also turns the old one off, which finds the same).
#if VVBC_PROFILING
        public void _ModelToggled()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_ModelToggled();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_ModelToggled()
#else
        public void _ModelToggled()
#endif
        {
            if (_applying) return;
            int pressed = Pressed(modelToggles, ShownModel());
            if (pressed >= 0) SetModel(pressed);
        }

#if VVBC_PROFILING
        public void _CrowdToggled()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_CrowdToggled();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_CrowdToggled()
#else
        public void _CrowdToggled()
#endif
        {
            if (_applying) return;
            int pressed = Pressed(crowdToggles, _crowd);
            if (pressed >= 0) SetCrowd(pressed);
        }

        private static int Pressed(Toggle[] toggles, int current)
        {
            for (int i = 0; i < toggles.Length; i++)
                if (i != current && toggles[i] != null && toggles[i].isOn) return i;
            return -1;
        }

        // The toggles show the choices; one without an object in this scene or build cannot be pressed. _applying
        // keeps their notifications from coming back as presses.
        private void Refresh()
        {
            if (!_visible) return;
            _applying = true;
            int shown = ShownModel();
            for (int i = 0; i < modelToggles.Length; i++) Show(modelToggles[i], i == shown, models[i]);
            for (int i = 0; i < crowdToggles.Length; i++) Show(crowdToggles[i], i == _crowd, crowds[shown * CrowdCount + i]);
            _applying = false;
        }

        private static void Show(Toggle toggle, bool on, GameObject target)
        {
            if (toggle == null) return;
            if (toggle.isOn != on) toggle.isOn = on;
            toggle.interactable = target != null;
        }
    }
}
