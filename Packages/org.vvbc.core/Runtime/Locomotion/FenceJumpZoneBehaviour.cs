using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

namespace VVBC.Locomotion
{
    // A fence jump zone (docs/development/player-perks.md, Jump): a trigger collider on this
    // GameObject, placed and sized in the scene, where a player with the Jump I perk jumps to
    // 1.30 m. It only tells the scene's Locomotion that the local player entered or left; what
    // the jump becomes is decided by whoever sets Locomotion's fence impulse (PerkEffects). Local
    // only, event driven (no per-frame work), any number of zones (overlaps are counted). The
    // collider is a trigger: ground, fences and batted balls are not affected.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class FenceJumpZoneBehaviour : TsukimiBehaviour
    {
#if VVBC_PROFILING
        // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
        // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
        // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
        // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
        // then calls, samples, summed seconds and max seconds per event.
        private string[] _vvbcNames = { "FenceJumpZoneBehaviour", "none", "OnPlayerTriggerEnter", "OnPlayerTriggerExit", "OnDisable" };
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
        [Tooltip("The scene's Locomotion.")]
        public LocomotionBehaviour locomotion;

        // This zone's own count of the local player, so an exit without an enter (a teleport or
        // a zone disabled while inside) never counts twice.
        private bool _inside;

#if VVBC_PROFILING
        public override void OnPlayerTriggerEnter(VRCPlayerApi player)
        {
            double vvbcStart = VvbcBegin(0, false);
            VvbcBody_OnPlayerTriggerEnter(player);
            VvbcEnd(0, vvbcStart);
        }
        private void VvbcBody_OnPlayerTriggerEnter(VRCPlayerApi player)
#else
        public override void OnPlayerTriggerEnter(VRCPlayerApi player)
#endif
        {
            if (!Utilities.IsValid(player) || !player.isLocal) return;
            Enter();
        }

#if VVBC_PROFILING
        public override void OnPlayerTriggerExit(VRCPlayerApi player)
        {
            double vvbcStart = VvbcBegin(1, false);
            VvbcBody_OnPlayerTriggerExit(player);
            VvbcEnd(1, vvbcStart);
        }
        private void VvbcBody_OnPlayerTriggerExit(VRCPlayerApi player)
#else
        public override void OnPlayerTriggerExit(VRCPlayerApi player)
#endif
        {
            if (!Utilities.IsValid(player) || !player.isLocal) return;
            Exit();
        }

        // A zone disabled (or destroyed) with the player inside lets go of its count.
#if VVBC_PROFILING
        private void OnDisable()
        {
            double vvbcStart = VvbcBegin(2, false);
            VvbcBody_OnDisable();
            VvbcEnd(2, vvbcStart);
        }
        private void VvbcBody_OnDisable()
#else
        private void OnDisable()
#endif
        {
            Exit();
        }

        public bool IsInside() { return _inside; }

        public void Enter()
        {
            if (_inside || locomotion == null) return;
            _inside = true;
            locomotion.EnterFenceZone();
        }

        public void Exit()
        {
            if (!_inside) return;
            _inside = false;
            if (locomotion != null) locomotion.ExitFenceZone();
        }
    }
}
