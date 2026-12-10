using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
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
        // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
        // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
        // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
        // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
        // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
        // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
        private string[] _vvbcNames = { "MainMenuSummonBehaviour", "none" };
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
        [Tooltip("The scene's VVBC Main Menu.")]
        public MainMenuBehaviour mainMenu;

        [Header("VR: right stick up and down")]
        [Tooltip("Stick deflection (0..1) that counts as reaching an end.")]
        public float flickThreshold = 0.65f;
        [Tooltip("Deflection below which the stick is back at neutral.")]
        public float neutralThreshold = 0.3f;
        [Tooltip("Seconds allowed between reaching one end and reaching the opposite end.")]
        public float flickSeconds = 0.75f;
        [Tooltip("Behaviours that may take the right stick (the mounds' pitch types, the catcher lead), each with a bool rightStickInUse. While one of them holds it, a flick summons nothing. Wired by Connect Unified Menu In Open Scene.")]
        public UdonBehaviour[] stickUsers;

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
            double vvbcStart = VvbcBegin(false);
            VvbcBody_Start();
            VvbcEnd(vvbcStart);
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
            double vvbcStart = VvbcBegin(true);
            VvbcBody_InputLookVertical(value, args);
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_InputLookVertical(float value, UdonInputEventArgs args)
#else
        public override void InputLookVertical(float value, UdonInputEventArgs args)
#endif
        {
            if (!_vr) return;
            if (AcceptStick(value, Time.time) && !StickInUse()) Summon();
        }

#if VVBC_PROFILING
        private void Update()
        {
            double vvbcStart = VvbcBegin(true);
            VvbcBody_Update();
            VvbcEnd(vvbcStart);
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

        // In pitcher mode and in catcher mode the right stick selects the pitch type.
        private bool StickInUse()
        {
            if (stickUsers == null) return false;
            for (int i = 0; i < stickUsers.Length; i++)
            {
                if (stickUsers[i] == null) continue;
                object value = stickUsers[i].GetProgramVariable("rightStickInUse");
                if (value != null && (bool)value) return true;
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
