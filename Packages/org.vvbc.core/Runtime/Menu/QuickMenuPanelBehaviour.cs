using Tsukimi;
using UnityEngine;
using VRC.SDK3.Rendering;
using VRC.SDKBase;

namespace VVBC.Menu
{
    // The VVBC Quick Menu (docs/development/menu.md): a small World Space panel shown above the
    // VRChat Quick Menu while that menu is open, local to each player (no sync).
    //
    // Detection follows the approach of TLP UdonUtils' VrcMenuDetector (MIT, Guribo): VRChat's
    // menus put colliders on the InternalUI layer around the view, and the count tells the Quick
    // Menu from the Main Menu. A sample runs every `sampleSeconds` from a delayed event; a state
    // is taken only after it was seen in `openSamples` (or `closeSamples`) samples in a row.
    //
    // Placement is an approximation from the view (VRCCameraSettings.ScreenCamera, else head
    // tracking), with VR and desktop parameters of its own. The per-frame follow runs only while
    // the panel is shown: this Behaviour is enabled only then.
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class QuickMenuPanelBehaviour : TsukimiBehaviour
    {
        [Header("References")]
        [Tooltip("The panel shown while the Quick Menu is open (a child Canvas). This object stays active.")]
        public GameObject panel;
        [Tooltip("The scene's VVBC Main Menu, summoned by Open Main Menu.")]
        public MainMenuBehaviour mainMenu;

        [Header("Detection")]
        [Tooltip("VRChat's InternalUI layer (19), where the VRChat menus keep their colliders.")]
        public int detectionLayer = 19;
        [Tooltip("Sphere radius around the view, in avatar eye heights (VRChat scales its menus with the avatar).")]
        public float radiusPerEyeHeight = 2f;
        [Tooltip("InternalUI collider count (inclusive) that means the Quick Menu is open.")]
        public int quickMenuMinColliders = 15;
        public int quickMenuMaxColliders = 20;
        [Tooltip("InternalUI collider count (inclusive) that means the Main Menu is open.")]
        public int mainMenuMinColliders = 7;
        public int mainMenuMaxColliders = 14;
        [Tooltip("Seconds between samples.")]
        public float sampleSeconds = 0.1f;
        [Tooltip("Samples in a row that must see the Quick Menu before the panel is shown.")]
        public int openSamples = 2;
        [Tooltip("Samples in a row that must see it gone (closed or Main Menu) before the panel is hidden.")]
        public int closeSamples = 2;
        [Tooltip("Log each sample's collider count (for calibrating the bands in a real client).")]
        public bool logColliderCounts;

        [Header("VR placement (view axes: x right, y up, z ahead)")]
        public float vrDistance = 0.55f;
        public float vrUp = 0.24f;
        public float vrRight = 0f;
        public Vector3 vrRotationOffset = new Vector3(0f, 0f, 0f);
        public float vrScale = 1f;
        [Tooltip("Follow time constant in seconds (0: no smoothing).")]
        public float vrSmoothSeconds = 0.12f;

        [Header("Desktop placement (view axes: x right, y up, z ahead)")]
        public float desktopDistance = 0.6f;
        public float desktopUp = 0.2f;
        public float desktopRight = 0f;
        public Vector3 desktopRotationOffset = new Vector3(0f, 0f, 0f);
        public float desktopScale = 1f;
        public float desktopSmoothSeconds = 0.05f;

        [Header("Tremor filter")]
        [Tooltip("Target moves smaller than this (metres) are ignored.")]
        public float positionDeadzone = 0.004f;
        [Tooltip("Target turns smaller than this (degrees) are ignored.")]
        public float angleDeadzone = 0.8f;

        private const int ColliderBufferSize = 64;
        private readonly Collider[] _colliders = new Collider[ColliderBufferSize];

        // Confirmed VRChat menu state, the candidate being confirmed and its run length.
        private int _menu = MenuMath.MenuClosed;
        private int _candidate = MenuMath.MenuClosed;
        private int _candidateRuns;
        private bool _visible;
        private bool _started;
        private Vector3 _panelBaseScale = Vector3.one;

        private void Start()
        {
            if (panel != null)
            {
                _panelBaseScale = panel.transform.localScale;
                panel.SetActive(false);
            }
            _visible = false;
            enabled = false;
            if (_started) return;
            _started = true;
            SendCustomEventDelayedSeconds(nameof(_Sample), Mathf.Max(0.02f, sampleSeconds));
        }

        // The one sampling loop (started once in Start). Delayed events run while disabled.
        public void _Sample()
        {
            SendCustomEventDelayedSeconds(nameof(_Sample), Mathf.Max(0.02f, sampleSeconds));
            VRCPlayerApi player = Networking.LocalPlayer;
            if (!Utilities.IsValid(player)) return;
            Vector3 center = ViewPosition(player);
            float eye = player.GetAvatarEyeHeightAsMeters();
            float radius = Mathf.Max(0.5f, eye) * radiusPerEyeHeight;
            int count = Physics.OverlapSphereNonAlloc(center, radius, _colliders, 1 << detectionLayer, QueryTriggerInteraction.Collide);
            if (logColliderCounts) Debug.Log("[VVBC] QuickMenu: InternalUI colliders " + count);
            if (AcceptSample(count)) ApplyVisibility(player);
        }

        // Feeds one collider count into the debounce. True when the panel's visibility changed.
        public bool AcceptSample(int colliders)
        {
            int seen = MenuMath.ClassifyMenu(colliders, quickMenuMinColliders, quickMenuMaxColliders,
                mainMenuMinColliders, mainMenuMaxColliders);
            if (seen == _menu)
            {
                _candidate = seen;
                _candidateRuns = 0;
                return false;
            }
            if (seen != _candidate)
            {
                _candidate = seen;
                _candidateRuns = 0;
            }
            _candidateRuns++;
            int needed = seen == MenuMath.MenuQuick ? openSamples : closeSamples;
            if (_candidateRuns < Mathf.Max(1, needed)) return false;
            bool wasVisible = _menu == MenuMath.MenuQuick;
            _menu = seen;
            _candidateRuns = 0;
            return wasVisible != (_menu == MenuMath.MenuQuick);
        }

        public int ConfirmedMenu() { return _menu; }
        public bool PanelShown() { return _menu == MenuMath.MenuQuick; }

        private void ApplyVisibility(VRCPlayerApi player)
        {
            bool show = PanelShown();
            if (show == _visible) return;
            _visible = show;
            if (show) SnapToView(player);
            if (panel != null) panel.SetActive(show);
            enabled = show;
        }

        // Follows the view after VRChat has updated tracking and cameras for the frame.
        public override void PostLateUpdate()
        {
            if (!_visible) { enabled = false; return; }
            VRCPlayerApi player = Networking.LocalPlayer;
            if (!Utilities.IsValid(player)) return;
            bool vr = player.IsUserInVR();
            Vector3 targetPosition;
            Quaternion targetRotation;
            Target(player, vr, out targetPosition, out targetRotation);
            float factor = MenuMath.FollowFactor(Time.deltaTime, vr ? vrSmoothSeconds : desktopSmoothSeconds);
            Transform t = transform;
            t.SetPositionAndRotation(
                MenuMath.FollowPosition(t.position, targetPosition, factor, positionDeadzone),
                MenuMath.FollowRotation(t.rotation, targetRotation, factor, angleDeadzone));
        }

        private void SnapToView(VRCPlayerApi player)
        {
            bool vr = player.IsUserInVR();
            Vector3 position;
            Quaternion rotation;
            Target(player, vr, out position, out rotation);
            transform.SetPositionAndRotation(position, rotation);
            if (panel != null) panel.transform.localScale = _panelBaseScale * Mathf.Max(0.01f, vr ? vrScale : desktopScale);
        }

        private void Target(VRCPlayerApi player, bool vr, out Vector3 position, out Quaternion rotation)
        {
            Vector3 viewPosition = ViewPosition(player);
            Quaternion viewRotation = ViewRotation(player);
            position = vr
                ? MenuMath.PanelPosition(viewPosition, viewRotation, vrDistance, vrRight, vrUp)
                : MenuMath.PanelPosition(viewPosition, viewRotation, desktopDistance, desktopRight, desktopUp);
            rotation = MenuMath.PanelRotation(viewRotation, vr ? vrRotationOffset : desktopRotationOffset);
        }

        // The screen camera when VRChat provides one, else the head.
        private static Vector3 ViewPosition(VRCPlayerApi player)
        {
            VRCCameraSettings camera = VRCCameraSettings.ScreenCamera;
            if (camera != null) return camera.Position;
            return player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        }

        private static Quaternion ViewRotation(VRCPlayerApi player)
        {
            VRCCameraSettings camera = VRCCameraSettings.ScreenCamera;
            if (camera != null) return camera.Rotation;
            return player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).rotation;
        }

        // Open Main Menu button.
        public void _OpenMainMenu()
        {
            if (mainMenu == null)
            {
                Debug.LogError("[VVBC] QuickMenu: no Main Menu is assigned");
                return;
            }
            mainMenu._SummonToPlayer();
        }
    }
}
