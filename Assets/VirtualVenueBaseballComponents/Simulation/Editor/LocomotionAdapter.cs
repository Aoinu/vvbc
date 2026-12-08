using System;
using System.Collections.Generic;
using VRC.SDKBase;

namespace VVBC.Simulation
{
    // ClientSim Net makes isLocal per world and lets a remote client Immobilize its own player, but
    // not read or set its locomotion: ClientSim throws there, as VRChat does for another player.
    // On the player's own client those calls are legal, so this keeps each remote client's own
    // values (starting from the local player's) and answers from them. A call for any other
    // player still reaches ClientSim and throws.
    internal sealed class LocomotionAdapter : IDisposable
    {
        enum Value { Walk, Run, Strafe, Jump, Gravity }

        readonly Dictionary<(int, Value), float> own = new Dictionary<(int, Value), float>();
        readonly List<Action> restore = new List<Action>();

        internal LocomotionAdapter()
        {
            Hook(Value.Walk, () => VRCPlayerApi._GetWalkSpeed, f => VRCPlayerApi._GetWalkSpeed = f,
                () => VRCPlayerApi._SetWalkSpeed, a => VRCPlayerApi._SetWalkSpeed = a);
            Hook(Value.Run, () => VRCPlayerApi._GetRunSpeed, f => VRCPlayerApi._GetRunSpeed = f,
                () => VRCPlayerApi._SetRunSpeed, a => VRCPlayerApi._SetRunSpeed = a);
            Hook(Value.Strafe, () => VRCPlayerApi._GetStrafeSpeed, f => VRCPlayerApi._GetStrafeSpeed = f,
                () => VRCPlayerApi._SetStrafeSpeed, a => VRCPlayerApi._SetStrafeSpeed = a);
            Hook(Value.Jump, () => VRCPlayerApi._GetJumpImpulse, f => VRCPlayerApi._GetJumpImpulse = f,
                () => VRCPlayerApi._SetJumpImpulse, a => VRCPlayerApi._SetJumpImpulse = a);
            Hook(Value.Gravity, () => VRCPlayerApi._GetGravityStrength, f => VRCPlayerApi._GetGravityStrength = f,
                () => VRCPlayerApi._SetGravityStrength, a => VRCPlayerApi._SetGravityStrength = a);
        }

        // The remote player's own client is running (ClientSim Net reports them as LocalPlayer there).
        static bool OwnRemote(VRCPlayerApi p) => p != null && !p.isLocal && Networking.LocalPlayer == p;

        void Hook(Value kind, Func<Func<VRCPlayerApi, float>> getGetter, Action<Func<VRCPlayerApi, float>> setGetter,
            Func<Action<VRCPlayerApi, float>> getSetter, Action<Action<VRCPlayerApi, float>> setSetter)
        {
            var get = getGetter();
            var set = getSetter();
            setGetter(p =>
            {
                if (!OwnRemote(p)) return get(p);
                if (own.TryGetValue((p.playerId, kind), out float value)) return value;
                var local = VRCPlayerApi.AllPlayers.Find(x => x.isLocal);
                return local != null ? get(local) : 0f;
            });
            setSetter((p, value) =>
            {
                if (OwnRemote(p)) own[(p.playerId, kind)] = value;
                else set?.Invoke(p, value);
            });
            restore.Add(() => { setGetter(get); setSetter(set); });
        }

        public void Dispose()
        {
            foreach (var r in restore) r();
            restore.Clear();
        }
    }
}
