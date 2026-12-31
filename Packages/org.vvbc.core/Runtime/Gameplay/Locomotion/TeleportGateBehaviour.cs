using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Locomotion
{
    // A teleport gate (docs/development/locomotion.md, Teleport gates): a collider on this
    // GameObject that moves the local player to the destination's position and facing when they
    // walk into it (a trigger collider, teleportOnEnter) or interact with it (teleportOnInteract).
    // Local only and event driven (no per-frame work); nothing is synced, since every client moves
    // its own player. Keep each destination outside every gate's collider, so an arrival never
    // sends the player straight back.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class TeleportGateBehaviour : TsukimiBehaviour
    {
#if VVBC_PROFILING
        // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
        // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
        // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
        // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
        // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
        // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
        private string[] _vvbcNames = { "TeleportGateBehaviour", "none" };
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
        [Tooltip("Where the local player is moved, with its facing. Keep it outside every gate's collider.")]
        public Transform destination;
        [Tooltip("Teleport when the local player walks into this GameObject's trigger collider.")]
        public bool teleportOnEnter;
        [Tooltip("Teleport when the local player interacts with this GameObject's collider. When off, the collider is not interactive.")]
        public bool teleportOnInteract;
        [Tooltip("Sent _LocalTeleported after a teleport (the scene's Dugout Voice). Optional.")]
        public UdonBehaviour teleportListener;
        [Tooltip("The gate that leads back out of the place this gate leads to. A teleport here sets its destination to Return Destination. Optional.")]
        public TeleportGateBehaviour returnGate;
        [Tooltip("Where Return Gate leads after the local player came in through this gate.")]
        public Transform returnDestination;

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
            if (!teleportOnInteract) DisableInteractive = true;
        }

#if VVBC_PROFILING
        public override void Interact()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_Interact();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_Interact()
#else
        public override void Interact()
#endif
        {
            if (Accepts(false)) TeleportLocalPlayer();
        }

#if VVBC_PROFILING
        public override void OnPlayerTriggerEnter(VRCPlayerApi player)
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_OnPlayerTriggerEnter(player);
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_OnPlayerTriggerEnter(VRCPlayerApi player)
#else
        public override void OnPlayerTriggerEnter(VRCPlayerApi player)
#endif
        {
            if (AcceptsEnter(Utilities.IsValid(player) && player.isLocal)) TeleportLocalPlayer();
        }

        // Whether this gate teleports when entered (true) or interacted with (false).
        public bool Accepts(bool entered)
        {
            if (destination == null) return false;
            return entered ? teleportOnEnter : teleportOnInteract;
        }

        // Only the local player is moved here; every other client moves its own player.
        public bool AcceptsEnter(bool localPlayer)
        {
            return localPlayer && Accepts(true);
        }

        // A place with several entrances and one exit: the exit leads back to the side the local player came in from.
        public void SetWayBack()
        {
            if (returnGate == null || returnDestination == null) return;
            returnGate.destination = returnDestination;
        }

        private void TeleportLocalPlayer()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (!Utilities.IsValid(local)) return;
            local.TeleportTo(destination.position, destination.rotation);
            SetWayBack();
            if (teleportListener != null) teleportListener.SendCustomEvent("_LocalTeleported");
        }
    }
}
