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

        private void Start()
        {
            VRCPlayerApi player = Networking.LocalPlayer;
            _vr = Utilities.IsValid(player) && player.IsUserInVR();
        }

        public override void InputLookVertical(float value, UdonInputEventArgs args)
        {
            if (!_vr) return;
            if (AcceptStick(value, Time.time)) Summon();
        }

        private void Update()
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
