using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

namespace VVBC.Menu
{
    // Summons the VVBC Main Menu (docs/development/menu.md) in front of the local player.
    //
    // VR: a quick up-and-down flick of the right stick (InputLookVertical): one end, then the
    // opposite end within `flickSeconds`, in either order. A single push either way never summons,
    // and after a summon the stick has to come back to neutral before the next flick counts.
    // The gesture follows the right-stick flick of SylanTroh's GMMenu (GMMenuToggle, MIT); the
    // window is a deadline compared on each input instead of a delayed reset event, so nothing
    // left over from an earlier flick can cancel a later one.
    //
    // Desktop: `desktopKey` (Tab). Udon has no input event for an arbitrary key, so Update polls
    // it; in VR Update returns at once. VRChat sends no Udon input while its own menus are open.
    // Local only: nothing is synced.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class MainMenuSummonBehaviour : TsukimiBehaviour
    {
#if VVBC_PROFILING
        // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
        // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
        // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
        // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
        // then calls, samples, summed seconds and max seconds per event.
        private string[] _vvbcNames = { "MainMenuSummonBehaviour", "none", "Start", "InputLookVertical", "Update" };
        private double[] _vvbcStats = new double[8 + 4 * 3];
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
        [Tooltip("The scene's VVBC Main Menu.")]
        public MainMenuBehaviour mainMenu;

        [Header("VR: right stick up and down")]
        [Tooltip("Stick deflection (0..1) that counts as reaching an end.")]
        public float flickThreshold = 0.65f;
        [Tooltip("Deflection below which the stick is back at neutral.")]
        public float neutralThreshold = 0.3f;
        [Tooltip("Seconds allowed between reaching one end and reaching the opposite end.")]
        public float flickSeconds = 0.75f;

        [Header("Desktop")]
        public KeyCode desktopKey = KeyCode.Tab;

        // The end reached first (+1 up, -1 down, 0 none) and when; whether a neutral stick is
        // required before the next flick (set after a summon).
        private int _firstEnd;
        private float _firstAt;
        private bool _needNeutral;
        private bool _vr;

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
            VRCPlayerApi player = Networking.LocalPlayer;
            _vr = Utilities.IsValid(player) && player.IsUserInVR();
        }

#if VVBC_PROFILING
        public override void InputLookVertical(float value, UdonInputEventArgs args)
        {
            double vvbcStart = VvbcBegin(1, true);
            VvbcBody_InputLookVertical(value, args);
            VvbcEnd(1, vvbcStart);
        }
        private void VvbcBody_InputLookVertical(float value, UdonInputEventArgs args)
#else
        public override void InputLookVertical(float value, UdonInputEventArgs args)
#endif
        {
            if (!_vr) return;
            if (AcceptStick(value, Time.time)) Summon();
        }

#if VVBC_PROFILING
        private void Update()
        {
            double vvbcStart = VvbcBegin(2, true);
            VvbcBody_Update();
            VvbcEnd(2, vvbcStart);
        }
        private void VvbcBody_Update()
#else
        private void Update()
#endif
        {
            if (_vr) return;
            if (Input.GetKeyDown(desktopKey)) Summon();
        }

        // Feeds one vertical stick value at time `now`. True when it completes a flick.
        public bool AcceptStick(float value, float now)
        {
            float magnitude = Mathf.Abs(value);
            if (_needNeutral)
            {
                if (magnitude < neutralThreshold) _needNeutral = false;
                return false;
            }
            int end = magnitude >= flickThreshold ? (value > 0f ? 1 : -1) : 0;
            if (end == 0) return false;
            if (_firstEnd != 0 && now - _firstAt <= flickSeconds && end == -_firstEnd)
            {
                _firstEnd = 0;
                _needNeutral = true;
                return true;
            }
            // First end, an expired window or the same end again: (re)start from this end.
            if (_firstEnd != end || now - _firstAt > flickSeconds)
            {
                _firstEnd = end;
                _firstAt = now;
            }
            return false;
        }

        private void Summon()
        {
            if (mainMenu == null)
            {
                Debug.LogError("[VVBC] MainMenuSummon: no Main Menu is assigned");
                return;
            }
            mainMenu._SummonToPlayer();
        }
    }
}
