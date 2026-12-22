using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// Saved lock (docs/development/bat-system.md#saved-lock): the owner's last chosen lock offset per
// Lower hand, kept in PlayerData. A Bat released while Locked resumes that lock when its Lower
// proxy is picked up from Idle again; a Use unlock stops the resume.
public partial class BatBehaviour
{
    private const string KeyLockLeftPosition = "vvbc.bat.lock.left.position";
    private const string KeyLockLeftRotation = "vvbc.bat.lock.left.rotation";
    private const string KeyLockRightPosition = "vvbc.bat.lock.right.position";
    private const string KeyLockRightRotation = "vvbc.bat.lock.right.rotation";
    private const string KeyLockResume = "vvbc.bat.lock.resume";
    private const float MaxSavedLockDistance = 1f;

    // Writes start only after the local PlayerData is restored; the stored values then replace
    // whatever was chosen before.
    private bool _lockDataRestored;
    private bool _lockResume;
    private bool _hasLeftLock;
    private bool _hasRightLock;
    private Vector3 _leftLockPosition;
    private Quaternion _leftLockRotation = Quaternion.identity;
    private Vector3 _rightLockPosition;
    private Quaternion _rightLockRotation = Quaternion.identity;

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
        if (!Utilities.IsValid(player) || !player.isLocal || _lockDataRestored) return;
        _lockDataRestored = true;
        if (PlayerData.TryGetBool(player, KeyLockResume, out bool resume)) _lockResume = resume;
        if (PlayerData.TryGetVector3(player, KeyLockLeftPosition, out Vector3 leftPosition) &&
            PlayerData.TryGetQuaternion(player, KeyLockLeftRotation, out Quaternion leftRotation))
            KeepSavedLock(BatGripConstants.HandLeft, leftPosition, leftRotation);
        if (PlayerData.TryGetVector3(player, KeyLockRightPosition, out Vector3 rightPosition) &&
            PlayerData.TryGetQuaternion(player, KeyLockRightRotation, out Quaternion rightRotation))
            KeepSavedLock(BatGripConstants.HandRight, rightPosition, rightRotation);
    }

    // Owner, picking up the Lower proxy from Idle: hand Motion the saved offset to resume with.
    private bool TryResumeLock(int hand)
    {
        Vector3 position;
        Quaternion rotation;
        if (!SavedLockFor(hand, out position, out rotation)) return false;
        if (motion == null || !motion.gameObject.activeSelf) return false;
        motion.SetLockOffset(position, rotation);
        if (debugGripTransitions) Debug.Log("Bat saved lock resumed: hand=" + hand);
        return true;
    }

    private bool SavedLockFor(int hand, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (!_lockResume) return false;
        if (hand == BatGripConstants.HandLeft && _hasLeftLock)
        {
            position = _leftLockPosition;
            rotation = _leftLockRotation;
            return true;
        }
        if (hand == BatGripConstants.HandRight && _hasRightLock)
        {
            position = _rightLockPosition;
            rotation = _rightLockRotation;
            return true;
        }
        return false;
    }

    // A Use lock chose this offset for the Lower hand: keep it and resume it next time.
    private void RememberLock(int hand, Vector3 position, Quaternion rotation)
    {
        if (!KeepSavedLock(hand, position, rotation)) return;
        _lockResume = true;
        if (!_lockDataRestored) return;
        if (hand == BatGripConstants.HandLeft)
        {
            PlayerData.SetVector3(KeyLockLeftPosition, _leftLockPosition);
            PlayerData.SetQuaternion(KeyLockLeftRotation, _leftLockRotation);
        }
        else
        {
            PlayerData.SetVector3(KeyLockRightPosition, _rightLockPosition);
            PlayerData.SetQuaternion(KeyLockRightRotation, _rightLockRotation);
        }
        PlayerData.SetBool(KeyLockResume, true);
    }

    // A Use unlock: the next pickup starts free. The offsets stay for the next lock's overwrite.
    private void ForgetLockResume()
    {
        if (!_lockResume) return;
        _lockResume = false;
        if (_lockDataRestored) PlayerData.SetBool(KeyLockResume, false);
    }

    private bool KeepSavedLock(int hand, Vector3 position, Quaternion rotation)
    {
        if (!SavedLockValid(position, rotation)) return false;
        float norm = Mathf.Sqrt(rotation.x * rotation.x + rotation.y * rotation.y +
            rotation.z * rotation.z + rotation.w * rotation.w);
        rotation = new Quaternion(rotation.x / norm, rotation.y / norm, rotation.z / norm, rotation.w / norm);
        if (hand == BatGripConstants.HandLeft)
        {
            _leftLockPosition = position;
            _leftLockRotation = rotation;
            _hasLeftLock = true;
            return true;
        }
        if (hand == BatGripConstants.HandRight)
        {
            _rightLockPosition = position;
            _rightLockRotation = rotation;
            _hasRightLock = true;
            return true;
        }
        return false;
    }

    private bool SavedLockValid(Vector3 position, Quaternion rotation)
    {
        if (!IsFinite(position.x) || !IsFinite(position.y) || !IsFinite(position.z)) return false;
        if (!IsFinite(rotation.x) || !IsFinite(rotation.y) || !IsFinite(rotation.z) || !IsFinite(rotation.w)) return false;
        float norm = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
        if (Mathf.Abs(norm - 1f) >= 0.01f) return false;
        return position.sqrMagnitude <= MaxSavedLockDistance * MaxSavedLockDistance;
    }
}
