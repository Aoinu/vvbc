using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Menu
{
    // The VVBC Main Menu (docs/development/menu.md): a portable World Space panel placed in the
    // world, local to each player. Nothing of it is synced: every client moves its own copy.
    //
    // States: Placed (kinematic, where it was put), Held (in a VRC Pickup), Flying (thrown: a
    // non-kinematic Rigidbody with gravity, not pickupable), Resetting (the disappear effect has
    // played, the panel is hidden at its start pose until it reappears), Closed (the header's
    // Close: hidden where it is until summoned). Summon and Reset Position work from every
    // state and supersede any flight, pending reset or close.
    //
    // Runs on the pickup object itself (VRChat sends OnPickup / OnDrop there). Per-frame work
    // (velocity sampling, the launch one frame after the release) runs only while needed;
    // flight and reappearance use delayed events that check their own deadline, so an event
    // left over from an earlier throw does nothing.
    //
    // The release velocity is the frame-to-frame change of this object's pose while held.
    // VRCVelocityTracker (SDK 3.10.6) is exposed to Udon, but TsukimiSharp 0.10.2 has no type
    // information for it, so T# code cannot reference it (see the design document).
    //
    // Each transition is a decision (state and deadlines only, tested) followed by applying it
    // to the Transform, Rigidbody, Pickup and visuals.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class MainMenuBehaviour : TsukimiBehaviour
    {
#if VVBC_PROFILING
        // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
        // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
        // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
        // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
        // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
        // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
        private string[] _vvbcNames = { "MainMenuBehaviour", "none" };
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
        public const int StatePlaced = 0;
        public const int StateHeld = 1;
        public const int StateFlying = 2;
        public const int StateResetting = 3;
        public const int StateClosed = 4;

        [Header("References")]
        [Tooltip("The VRC Pickup on this object.")]
        public VRC_Pickup pickup;
        [Tooltip("The Rigidbody on this object.")]
        public Rigidbody body;
        [Tooltip("The grab collider (handle) on this object.")]
        public Collider handleCollider;
        [Tooltip("A collider covering the panel, enabled only while flying so the thrown menu hits the world.")]
        public Collider flightCollider;
        [Tooltip("Everything shown (handle visual and the Canvas); hidden while resetting.")]
        public GameObject visual;
        [Tooltip("Where the disappear effect plays (the panel's centre).")]
        public Transform effectAnchor;
        [Tooltip("The Canvas. Built under a kinematic Rigidbody of its own (UiBody), which keeps its UI colliders out of the grab shape (desktop: a click presses buttons). In VR Start moves it under `visual`, so the whole panel is grabbable (grip grabs, trigger presses).")]
        public Transform uiScreen;
        [Tooltip("On the Close button, the key that opens and closes the menu: the right stick, or a desktop's key.")]
        public GameObject vrKey;
        public GameObject desktopKey;
        [Tooltip("The disappear effect: not a child of this object, so it keeps playing where the flight ended.")]
        public ParticleSystem disappearEffect;
        [Tooltip("Told when the panel is shown (_OnMenuShown) or hidden (_OnMenuHidden): the content stops drawing while hidden. Also told _OnMenuSummoned on the summon gesture (it picks the page).")]
        public UdonBehaviour contentListener;

        [Header("Summon (from the view; height is relative to the view)")]
        public float summonDistanceVr = 1.5f;
        public float summonHeightVr = -0.15f;
        public float summonDistanceDesktop = 1.5f;
        public float summonHeightDesktop = -0.15f;

        [Header("Throw")]
        [Tooltip("Release speed relative to the player (m/s) at or above which a drop is a throw.")]
        public float throwSpeedThreshold = 2.5f;
        [Tooltip("Frames before the release averaged into the release velocity.")]
        public int velocityFrames = 5;
        [Tooltip("A frame faster than this (m/s) is a teleport or a hitch, not a throw, and is not sampled.")]
        public float maxSampleSpeed = 25f;
        [Tooltip("Seconds the thrown menu flies before it disappears (collisions do not shorten it).")]
        public float flightSeconds = 0.6f;
        [Tooltip("Seconds between the disappear effect and the menu reappearing at its start pose.")]
        public float reappearSeconds = 0.3f;

        private const int RingSize = 16;
        private const float DeadlineSlack = 0.02f;

        private int _state = StatePlaced;
        private bool _hasStart;
        private Vector3 _startPosition;
        private Quaternion _startRotation = Quaternion.identity;

        private readonly Vector3[] _velocities = new Vector3[RingSize];
        private readonly Vector3[] _worldVelocities = new Vector3[RingSize];
        private readonly Vector3[] _angularVelocities = new Vector3[RingSize];
        private int _stored;
        private int _next;
        private Vector3 _lastPosition;
        private Quaternion _lastRotation = Quaternion.identity;
        private bool _hasLastPose;

        private Vector3 _launchVelocity;
        private Vector3 _launchAngularVelocity;
        private bool _launchPending;
        private float _flightEndsAt;
        private float _reappearAt;
        private bool _shown = true;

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
            CaptureStart();
            VRCPlayerApi player = Networking.LocalPlayer;
            bool vr = Utilities.IsValid(player) && player.IsUserInVR();
            if (vr) JoinScreenToGrab();
            ShowKey(vr);
            ApplyPlaced();
            enabled = false;
        }

        public void ShowKey(bool vr)
        {
            if (vrKey != null) vrKey.SetActive(vr);
            if (desktopKey != null) desktopKey.SetActive(!vr);
        }

        // VR: the Screen's colliders join the pickup's grab shape (the Menu's Rigidbody). Once,
        // at Start: a client is VR or desktop for the whole session. The world pose is kept.
        private void JoinScreenToGrab()
        {
            if (uiScreen == null || visual == null) return;
            uiScreen.SetParent(visual.transform, true);
        }

        // The world start pose, read once at world start (or the first time it is needed).
        private void CaptureStart()
        {
            if (_hasStart) return;
            SetStartPose(transform.position, transform.rotation);
        }

        public void SetStartPose(Vector3 position, Quaternion rotation)
        {
            _hasStart = true;
            _startPosition = position;
            _startRotation = rotation;
        }

        public int State() { return _state; }

        // ---- Summon and reset (any state) ----

        // MainMenuSummonBehaviour (right-stick flick / desktop key): in front of the local player's view.
        public void _SummonToPlayer()
        {
            VRCPlayerApi player = Networking.LocalPlayer;
            if (!Utilities.IsValid(player)) return;
            VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
            bool vr = player.IsUserInVR();
            // Only the summon picks the page (where the player is, the field mode).
            if (contentListener != null) contentListener.SendCustomEvent("_OnMenuSummoned");
            PlaceAt(SummonPosition(head.position, head.rotation, vr), MenuMath.SummonRotation(head.rotation));
        }

        public Vector3 SummonPosition(Vector3 viewPosition, Quaternion viewRotation, bool vr)
        {
            return MenuMath.SummonPosition(viewPosition, viewRotation,
                vr ? summonDistanceVr : summonDistanceDesktop, vr ? summonHeightVr : summonHeightDesktop);
        }

        // Reset Position button: back to the start pose, without the disappear effect.
#if VVBC_PROFILING
        public void _ResetPosition()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_ResetPosition();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_ResetPosition()
#else
        public void _ResetPosition()
#endif
        {
            CaptureStart();
            PlaceAt(_startPosition, _startRotation);
        }

        // Close button: hidden where it is until the next summon or Reset Position. Any hold,
        // flight or pending reset ends; the content keeps its selection.
#if VVBC_PROFILING
        public void _Close()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_Close();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_Close()
#else
        public void _Close()
#endif
        {
            if (CloseNow() && pickup != null) pickup.Drop();
            StopBody();
            if (handleCollider != null) handleCollider.enabled = false;
            if (flightCollider != null) flightCollider.enabled = false;
            if (pickup != null) pickup.pickupable = false;
            SetShown(false);
        }

        // Decision: the menu is Closed. True when it was held, so the caller releases the pickup.
        public bool CloseNow()
        {
            bool wasHeld = CancelActivity();
            _state = StateClosed;
            return wasHeld;
        }

        // Decision: whatever was going on (hold, flight, pending reset) is over; the menu is
        // Placed. True when it was held, so the caller releases the pickup.
        public bool CancelActivity()
        {
            bool wasHeld = _state == StateHeld;
            _state = StatePlaced;
            _launchPending = false;
            return wasHeld;
        }

        private void PlaceAt(Vector3 position, Quaternion rotation)
        {
            // Placed before Drop: the OnDrop that Drop raises sees no hold to end.
            if (CancelActivity() && pickup != null) pickup.Drop();
            StopBody();
            MoveTo(position, rotation);
            ApplyPlaced();
        }

        // ---- Hold ----

#if VVBC_PROFILING
        public override void OnPickup()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_OnPickup();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_OnPickup()
#else
        public override void OnPickup()
#endif
        {
            BeginHold();
            enabled = true;
        }

        public void BeginHold()
        {
            // A pickup during a flight or reset can only come from reordered events: it wins.
            _state = StateHeld;
            _launchPending = false;
            _stored = 0;
            _next = 0;
            _hasLastPose = false;
            if (flightCollider != null) flightCollider.enabled = false;
        }

        // While held: one velocity sample per frame, and recovery from a missed OnDrop. After a
        // throw: the launch, one frame after VRChat finished its own drop.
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
            if (_state == StateFlying && _launchPending)
            {
                Launch();
                return;
            }
            if (_state != StateHeld) { enabled = false; return; }
            if (pickup != null && !pickup.IsHeld)
            {
                // The drop event never came: the menu stays where it is.
                CancelActivity();
                Settle();
                return;
            }
            Vector3 position = transform.position;
            Quaternion rotation = transform.rotation;
            float dt = Time.deltaTime;
            bool first = !_hasLastPose;
            Vector3 lastPosition = _lastPosition;
            Quaternion lastRotation = _lastRotation;
            _lastPosition = position;
            _lastRotation = rotation;
            _hasLastPose = true;
            if (first || dt <= 0f) return;
            Vector3 linear = (position - lastPosition) / dt;
            if (linear.sqrMagnitude > maxSampleSpeed * maxSampleSpeed) return;
            float angle;
            Vector3 axis;
            (rotation * Quaternion.Inverse(lastRotation)).ToAngleAxis(out angle, out axis);
            if (angle > 180f) angle -= 360f;
            Vector3 angular = axis * (angle * Mathf.Deg2Rad / dt);
            VRCPlayerApi player = Networking.LocalPlayer;
            Vector3 playerVelocity = Utilities.IsValid(player) ? player.GetVelocity() : Vector3.zero;
            RecordVelocity(linear, angular, playerVelocity);
        }

        // Stores the velocity relative to the player (the thrower's own movement is not a throw)
        // beside the world velocity the flight starts with.
        public void RecordVelocity(Vector3 worldVelocity, Vector3 angularVelocity, Vector3 playerVelocity)
        {
            _velocities[_next] = worldVelocity - playerVelocity;
            _worldVelocities[_next] = worldVelocity;
            _angularVelocities[_next] = angularVelocity;
            _next = (_next + 1) % RingSize;
            if (_stored < RingSize) _stored++;
        }

        public Vector3 ReleaseRelativeVelocity()
        {
            return MenuMath.RecentMean(_velocities, _stored, _next, Mathf.Max(1, velocityFrames));
        }

        // ---- Drop and throw ----

#if VVBC_PROFILING
        public override void OnDrop()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_OnDrop();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_OnDrop()
#else
        public override void OnDrop()
#endif
        {
            if (_state != StateHeld) return;
            // A throw needs Update for its launch next frame; otherwise Update switches itself off.
            if (EndHoldAt(Time.time)) enabled = true;
        }

        // Decides the drop from the samples taken before it (never from the release frame).
        // True when it became a throw.
        public bool EndHoldAt(float now)
        {
            if (_state != StateHeld) return false;
            if (!MenuMath.IsThrow(ReleaseRelativeVelocity(), throwSpeedThreshold))
            {
                // Already released by VRChat: stays where it was let go.
                CancelActivity();
                Settle();
                return false;
            }
            int n = Mathf.Max(1, velocityFrames);
            _launchVelocity = MenuMath.RecentMean(_worldVelocities, _stored, _next, n);
            _launchAngularVelocity = MenuMath.RecentMean(_angularVelocities, _stored, _next, n);
            _state = StateFlying;
            _flightEndsAt = now + Mathf.Max(0f, flightSeconds);
            if (pickup != null) pickup.pickupable = false;
            // VRChat finishes its own drop handling this frame; the launch is applied next frame.
            _launchPending = true;
            SendCustomEventDelayedSeconds(nameof(_FlightEnded), Mathf.Max(0f, flightSeconds));
            return true;
        }

        public Vector3 LaunchVelocity() { return _launchVelocity; }
        public bool LaunchPending() { return _launchPending; }

        private void Launch()
        {
            _launchPending = false;
            enabled = false;
            if (flightCollider != null) flightCollider.enabled = true;
            if (body == null) return;
            body.isKinematic = false;
            body.useGravity = true;
            body.velocity = _launchVelocity;
            body.angularVelocity = _launchAngularVelocity;
        }

#if VVBC_PROFILING
        public void _FlightEnded()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_FlightEnded();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_FlightEnded()
#else
        public void _FlightEnded()
#endif
        {
            if (!BeginResetAt(Time.time)) return;
            // The effect where the flight ended, then the menu hides and goes back.
            PlayEffect();
            StopBody();
            SetShown(false);
            if (handleCollider != null) handleCollider.enabled = false;
            if (flightCollider != null) flightCollider.enabled = false;
            CaptureStart();
            MoveTo(_startPosition, _startRotation);
            SendCustomEventDelayedSeconds(nameof(_Reappear), Mathf.Max(0f, reappearSeconds));
        }

        // Decision: the current flight is over. A call before its deadline (an earlier throw's
        // event) or outside a flight does nothing.
        public bool BeginResetAt(float now)
        {
            if (_state != StateFlying || now < _flightEndsAt - DeadlineSlack) return false;
            _launchPending = false;
            _state = StateResetting;
            _reappearAt = now + Mathf.Max(0f, reappearSeconds);
            return true;
        }

#if VVBC_PROFILING
        public void _Reappear()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_Reappear();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_Reappear()
#else
        public void _Reappear()
#endif
        {
            ReappearAt(Time.time);
        }

        public bool ReappearAt(float now)
        {
            if (_state != StateResetting || now < _reappearAt - DeadlineSlack) return false;
            _state = StatePlaced;
            ApplyPlaced();
            return true;
        }

#if VVBC_PROFILING
        private void PlayEffect()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_PlayEffect();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_PlayEffect()
#else
        private void PlayEffect()
#endif
        {
            if (disappearEffect == null) return;
            Transform anchor = effectAnchor != null ? effectAnchor : transform;
            disappearEffect.transform.SetPositionAndRotation(anchor.position, anchor.rotation);
            disappearEffect.Play(true);
        }

        // ---- Body ----

        // Placed where it is: no motion, shown, pickupable.
        private void Settle()
        {
            StopBody();
            ApplyPlaced();
        }

        private void StopBody()
        {
            if (body == null) return;
            if (!body.isKinematic)
            {
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
            body.useGravity = false;
        }

        private void MoveTo(Vector3 position, Quaternion rotation)
        {
            transform.SetPositionAndRotation(position, rotation);
            if (body != null)
            {
                body.position = position;
                body.rotation = rotation;
            }
        }

        // Placed: shown, pickupable, only the handle collides.
        private void ApplyPlaced()
        {
            SetShown(true);
            if (handleCollider != null) handleCollider.enabled = true;
            if (flightCollider != null) flightCollider.enabled = false;
            if (pickup != null) pickup.pickupable = true;
        }

        // Shows or hides the panel and tells the content (only on a change).
        private void SetShown(bool shown)
        {
            if (visual != null && visual.activeSelf != shown) visual.SetActive(shown);
            if (_shown == shown) return;
            _shown = shown;
            if (contentListener != null) contentListener.SendCustomEvent(shown ? "_OnMenuShown" : "_OnMenuHidden");
        }

        public bool Shown() { return _shown; }
    }
}
