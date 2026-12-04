using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

namespace VVBC.World
{
    // Initial world settings, applied once per join notification and never re-applied
    // later, so a future locomotion or ability system may change them freely. Movement
    // applies to the local player only; voice distances are this client's hearing of each
    // remote player (VRChat sends OnPlayerJoined for players already present as well).
    // Replaces the SDK sample VRCWorldSettings; keep only one of the two enabled.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class WorldSettingsBehaviour : TsukimiBehaviour
    {
#if VVBC_PROFILING
        // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
        // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
        // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
        // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
        // then calls, samples, summed seconds and max seconds per event.
        private string[] _vvbcNames = { "WorldSettingsBehaviour", "none", "OnPlayerJoined" };
        private double[] _vvbcStats = new double[8 + 4 * 1];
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
        [Header("Movement (local player, m/s)")]
        [Tooltip("Walk speed, in m/s. Default 2.")] public float walkSpeed = 2f;
        [Tooltip("Run speed, in m/s. Default 4.")] public float runSpeed = 4f;
        [Tooltip("Strafe speed, in m/s. Default 2.")] public float strafeSpeed = 2f;
        [Tooltip("Jump impulse, in m/s. Default 3.")] public float jumpImpulse = 3f;

        [Header("Voice (remote players, m)")]
        [Tooltip("Distance where voice falloff begins, in metres. Default 0.")] public float voiceDistanceNear = 0f;
        [Tooltip("Distance where voice becomes silent, in metres. Default 25.")] public float voiceDistanceFar = 25f;

#if VVBC_PROFILING
        public override void OnPlayerJoined(VRCPlayerApi player)
        {
            double vvbcStart = VvbcBegin(0, false);
            VvbcBody_OnPlayerJoined(player);
            VvbcEnd(0, vvbcStart);
        }
        private void VvbcBody_OnPlayerJoined(VRCPlayerApi player)
#else
        public override void OnPlayerJoined(VRCPlayerApi player)
#endif
        {
            if (!Utilities.IsValid(player)) return;
            if (player.isLocal) ApplyMovement(player);
            else ApplyVoice(player);
        }

        // A negative or non-finite value is not passed to the SDK.
        private void ApplyMovement(VRCPlayerApi player)
        {
            if (ValidAmount(walkSpeed)) player.SetWalkSpeed(walkSpeed);
            if (ValidAmount(runSpeed)) player.SetRunSpeed(runSpeed);
            if (ValidAmount(strafeSpeed)) player.SetStrafeSpeed(strafeSpeed);
            if (ValidAmount(jumpImpulse)) player.SetJumpImpulse(jumpImpulse);
        }

        // Both distances are left at the SDK values unless Near <= Far and both are valid.
        private void ApplyVoice(VRCPlayerApi player)
        {
            if (!VoiceDistancesValid(voiceDistanceNear, voiceDistanceFar)) return;
            player.SetVoiceDistanceNear(voiceDistanceNear);
            player.SetVoiceDistanceFar(voiceDistanceFar);
        }

        private static bool ValidAmount(float value)
        {
            return value >= 0f && value <= float.MaxValue;
        }

        private static bool VoiceDistancesValid(float near, float far)
        {
            return ValidAmount(near) && ValidAmount(far) && near <= far;
        }
    }
}
