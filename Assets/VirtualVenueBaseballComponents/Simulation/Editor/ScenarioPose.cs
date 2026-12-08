using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.SDKBase;

namespace VVBC.Simulation
{
    // Supply only the avatar measurements missing from ClientSim. BaseTouchDetector reads
    // these through the normal SDK externs and combines them with the player-trigger capsule.
    internal sealed class ScenarioPose : IDisposable
    {
        readonly Dictionary<(int, HumanBodyBones), Pose> bones = new Dictionary<(int, HumanBodyBones), Pose>();
        // A bone that moves with time: evaluated at every read, so each sample a Behaviour takes
        // (e.g. in PostLateUpdate) sees the pose of its own frame time.
        readonly Dictionary<(int, HumanBodyBones), Func<Pose>> motions = new Dictionary<(int, HumanBodyBones), Func<Pose>>();
        readonly Action restore;

        internal ScenarioPose()
        {
            var position = VRCPlayerApi._GetBonePosition;
            var rotation = VRCPlayerApi._GetBoneRotation;
            var tracking = VRCPlayerApi._GetTrackingData;
            VRCPlayerApi._GetTrackingData = (p, t) =>
            {
                HumanBodyBones bone = t == VRCPlayerApi.TrackingDataType.Head ? HumanBodyBones.Head
                    : t == VRCPlayerApi.TrackingDataType.LeftHand ? HumanBodyBones.LeftHand
                    : t == VRCPlayerApi.TrackingDataType.RightHand ? HumanBodyBones.RightHand : HumanBodyBones.LastBone;
                return TryGet(p.playerId, bone, out var pose)
                    ? new VRCPlayerApi.TrackingData(pose.position, pose.rotation)
                    : tracking(p, t);
            };
            VRCPlayerApi._GetBonePosition = (p, b) =>
                TryGet(p.playerId, b, out var pose) ? pose.position : position(p, b);
            VRCPlayerApi._GetBoneRotation = (p, b) =>
                TryGet(p.playerId, b, out var pose) ? pose.rotation : rotation(p, b);
            restore = () =>
            {
                VRCPlayerApi._GetTrackingData = tracking;
                VRCPlayerApi._GetBonePosition = position;
                VRCPlayerApi._GetBoneRotation = rotation;
            };
        }

        bool TryGet(int player, HumanBodyBones bone, out Pose pose)
        {
            if (motions.TryGetValue((player, bone), out var motion)) { pose = motion(); return true; }
            return bones.TryGetValue((player, bone), out pose);
        }

        internal void Set(VRCPlayerApi player, HumanBodyBones bone, Vector3 position, Quaternion rotation)
        {
            motions.Remove((player.playerId, bone));
            bones[(player.playerId, bone)] = new Pose(position, rotation);
        }

        // The bone follows the motion (read at every access) until the next Set or Clear.
        internal void Move(VRCPlayerApi player, HumanBodyBones bone, Func<Pose> motion) =>
            motions[(player.playerId, bone)] = motion;

        // The player's measured bones again (nothing supplied for it).
        internal void Clear(VRCPlayerApi player)
        {
            foreach (var key in new List<(int, HumanBodyBones)>(bones.Keys))
                if (key.Item1 == player.playerId) bones.Remove(key);
            foreach (var key in new List<(int, HumanBodyBones)>(motions.Keys))
                if (key.Item1 == player.playerId) motions.Remove(key);
        }

        public void Dispose() => restore();
    }
}
