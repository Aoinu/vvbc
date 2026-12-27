using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;

namespace VVBC.World
{
    // Dugout voice (docs/development/dugout-voice.md): a player inside a dugout zone is heard only by
    // the players in the same zone. Every client keeps its own record of who is in which zone and
    // sets how it hears each of them; nothing is synced. The record follows the zones' player
    // triggers. A teleport can skip those, and no client is told about another player's teleport, so
    // the teleported player looks up their own position once and sends the result as a network event.
    // No Update and no polling.
    [UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
    public partial class DugoutVoiceBehaviour : TsukimiBehaviour
    {
#if VVBC_PROFILING
        // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
        // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
        // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
        // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
        // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
        // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
        private string[] _vvbcNames = { "DugoutVoiceBehaviour", "novariablesync" };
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
        // Zone numbers: 0 = in no zone, n = zones[n - 1].
        public const int NoZone = 0;

        // Frames between a local teleport and the look at the position: after the team respawn, which
        // teleports one frame after VRChat's own respawn.
        private const int TeleportCheckFrames = 3;

        [Tooltip("The zones' trigger boxes, one per dugout, not overlapping. Zone n is element n - 1. Keep their scale at 1.")]
        public BoxCollider[] zones = new BoxCollider[0];
        [Tooltip("The scene's World Settings: the voice distances of a player who is heard normally.")]
        public WorldSettingsBehaviour worldSettings;
        [Tooltip("Seconds after a player joined before their position is looked up once (it has not arrived at the join itself).")]
        public float joinCheckSeconds = 3f;
        [Tooltip("A player already in a zone stays in it up to this far outside the box when their position is looked up, in metres (a trigger touches the capsule, the position is its centre).")]
        public float exitMargin = 0.5f;
        [Tooltip("Each zone's wall panel (same order as Zones): sent _OnPageShown when the local player comes into the zone and _OnPageHidden when they leave it (docs/development/dugout-roster-panel.md). Empty entries are allowed.")]
        public UdonBehaviour[] zonePanels = new UdonBehaviour[0];
        // [VVBC-EVT] lines (always on in the world; tests switch them off).
        [HideInInspector] public bool eventLogging = true;
        // Tests switch the SDK voice calls off too: the test runner does not model them.
        [HideInInspector] public bool applyVoices = true;

        // The players inside a zone, as this client knows them (the first _count entries).
        private VRCPlayerApi[] _players = new VRCPlayerApi[8];
        private int[] _ids = new int[8];
        private int[] _zoneOf = new int[8];
        private int _count;
        private int _localZone;
        // The zone whose panel is shown.
        private int _panelZone;

        // Players whose position is still to be looked up after their join, oldest first.
        private VRCPlayerApi[] _joined = new VRCPlayerApi[8];
        private int _joinedCount;

        // Local teleports not looked up yet, and whether one of them started inside a zone.
        private int _teleportChecks;
        private bool _teleportedFromZone;

        // ---- Zone triggers (DugoutVoiceZoneBehaviour), local and remote players ----

#if VVBC_PROFILING
        public void PlayerEntered(VRCPlayerApi player, int zone)
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_PlayerEntered(player, zone);
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_PlayerEntered(VRCPlayerApi player, int zone)
#else
        public void PlayerEntered(VRCPlayerApi player, int zone)
#endif
        {
            if (Utilities.IsValid(player)) SetZone(player, zone, "enter");
        }

        // A late exit of the zone a player already left for another one changes nothing.
#if VVBC_PROFILING
        public void PlayerExited(VRCPlayerApi player, int zone)
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_PlayerExited(player, zone);
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_PlayerExited(VRCPlayerApi player, int zone)
#else
        public void PlayerExited(VRCPlayerApi player, int zone)
#endif
        {
            if (Utilities.IsValid(player)) ExitZone(player, player.playerId, player.isLocal, zone);
        }

        private void ExitZone(VRCPlayerApi player, int id, bool local, int zone)
        {
            if (ZoneOf(id) == zone) SetZoneOf(player, id, local, NoZone, "exit");
        }

        // ---- Teleports ----

        // Sent by whatever has just teleported the local player (a teleport gate, the roster page).
#if VVBC_PROFILING
        public void _LocalTeleported()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_LocalTeleported();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_LocalTeleported()
#else
        public void _LocalTeleported()
#endif
        {
            NoteTeleport();
            SendCustomEventDelayedFrames(nameof(_CheckLocalTeleport), TeleportCheckFrames);
        }

#if VVBC_PROFILING
        public override void OnPlayerRespawn(VRCPlayerApi player)
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_OnPlayerRespawn(player);
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_OnPlayerRespawn(VRCPlayerApi player)
#else
        public override void OnPlayerRespawn(VRCPlayerApi player)
#endif
        {
            if (Utilities.IsValid(player) && player.isLocal) _LocalTeleported();
        }

        private void NoteTeleport()
        {
            if (_localZone != NoZone) _teleportedFromZone = true;
            _teleportChecks++;
        }

        // Only the last of several teleports is looked up.
#if VVBC_PROFILING
        public void _CheckLocalTeleport()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_CheckLocalTeleport();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_CheckLocalTeleport()
#else
        public void _CheckLocalTeleport()
#endif
        {
            _teleportChecks--;
            VRCPlayerApi local = Networking.LocalPlayer;
            if (_teleportChecks > 0 || !Utilities.IsValid(local)) return;
            int zone = ZoneAt(local.GetPosition(), _localZone);
            bool tell = TellsTheOthers(zone);
            _teleportedFromZone = false;
            SetZone(local, zone, "teleport");
            if (tell) SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(ReceiveTeleport), zone);
        }

        // The others are told only when the teleport started or ended in a zone.
        private bool TellsTheOthers(int zone)
        {
            return _teleportedFromZone || _localZone != NoZone || zone != NoZone;
        }

        // Another player teleported: the zone they are in now, as their own client found it.
        [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
        public void ReceiveTeleport(int zone)
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_ReceiveTeleport(zone);
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_ReceiveTeleport(int zone)
#else
        public void ReceiveTeleport(int zone)
#endif
        {
            VRCPlayerApi caller = NetworkCalling.CallingPlayer;
            if (!Utilities.IsValid(caller) || caller.isLocal || zone < NoZone || zone > zones.Length) return;
            SetZone(caller, zone, "remote");
        }

        // ---- Joining and leaving ----

        // Also sent for the players already here when the local player joins: their teleports were
        // sent before this client could receive them.
#if VVBC_PROFILING
        public override void OnPlayerJoined(VRCPlayerApi player)
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_OnPlayerJoined(player);
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_OnPlayerJoined(VRCPlayerApi player)
#else
        public override void OnPlayerJoined(VRCPlayerApi player)
#endif
        {
            // Without zones there is nothing to look up.
            if (!Utilities.IsValid(player) || zones.Length == 0) return;
            if (_joinedCount == _joined.Length)
            {
                VRCPlayerApi[] longer = new VRCPlayerApi[_joinedCount * 2];
                System.Array.Copy(_joined, longer, _joinedCount);
                _joined = longer;
            }
            _joined[_joinedCount] = player;
            _joinedCount++;
            SendCustomEventDelayedSeconds(nameof(_CheckJoined), joinCheckSeconds);
        }

#if VVBC_PROFILING
        public void _CheckJoined()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_CheckJoined();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_CheckJoined()
#else
        public void _CheckJoined()
#endif
        {
            if (_joinedCount == 0) return;
            VRCPlayerApi player = _joined[0];
            _joinedCount--;
            for (int i = 0; i < _joinedCount; i++) _joined[i] = _joined[i + 1];
            _joined[_joinedCount] = null;
            if (!Utilities.IsValid(player)) return;
            int zone = ZoneAt(player.GetPosition(), ZoneOf(player.playerId));
            // Unchanged since a trigger: World Settings may have set the normal distances after it.
            if (!SetZone(player, zone, "join") && zone != NoZone && !player.isLocal) ApplyVoice(player, zone);
        }

#if VVBC_PROFILING
        public override void OnPlayerLeft(VRCPlayerApi player)
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBody_OnPlayerLeft(player);
            VvbcEnd(vvbcStart);
        }
        private void VvbcBody_OnPlayerLeft(VRCPlayerApi player)
#else
        public override void OnPlayerLeft(VRCPlayerApi player)
#endif
        {
            // The id of a player who left may no longer be readable, so every invalid entry goes too.
            for (int i = _count - 1; i >= 0; i--)
                if (!Utilities.IsValid(_players[i]) || _players[i] == player) RemoveAt(i);
        }

        // ---- The record ----

        private bool SetZone(VRCPlayerApi player, int zone, string source)
        {
            return SetZoneOf(player, player.playerId, player.isLocal, zone, source);
        }

        // Records the player's zone and sets the voices it changes: the player's own, or everyone's
        // in a zone when the local player moved. False when the record already said so.
        private bool SetZoneOf(VRCPlayerApi player, int id, bool local, int zone, string source)
        {
            if (!Record(player, id, zone)) return false;
            if (local)
            {
                _localZone = zone;
                for (int i = 0; i < _count; i++)
                    if (Utilities.IsValid(_players[i]) && !_players[i].isLocal) ApplyVoice(_players[i], _zoneOf[i]);
            }
            else ApplyVoice(player, zone);
            if (eventLogging) LogZone(id, zone, source);
            if (local && zonePanels.Length > 0) SendCustomEventDelayedFrames(nameof(_SwitchPanels), 1);
            return true;
        }

        // Hides the panel of the zone the local player left and shows the one of the zone they are in now.
        // An event of the next frame, because the panels run on the spot: called from the record's own
        // methods, T# would save their whole frames around it, for remote players too.
#if VVBC_PROFILING
        public void _SwitchPanels()
        {
            double vvbcStart = VvbcBegin(false);
            VvbcBodyU_SwitchPanels();
            VvbcEnd(vvbcStart);
        }
        private void VvbcBodyU_SwitchPanels()
#else
        public void _SwitchPanels()
#endif
        {
            int left = PanelIndex(_panelZone, zonePanels.Length);
            int entered = PanelIndex(_localZone, zonePanels.Length);
            if (left == entered) return;
            _panelZone = _localZone;
            if (left >= 0 && zonePanels[left] != null) zonePanels[left].SendCustomEvent("_OnPageHidden");
            if (entered >= 0 && zonePanels[entered] != null) zonePanels[entered].SendCustomEvent("_OnPageShown");
        }

        // A zone's element of the panels, or -1 (outside, or no panel for it).
        private static int PanelIndex(int zone, int count)
        {
            return zone > NoZone && zone <= count ? zone - 1 : -1;
        }

        private bool Record(VRCPlayerApi player, int id, int zone)
        {
            int index = IndexOf(id);
            if (index < 0)
            {
                if (zone == NoZone) return false;
                if (_count == _ids.Length) Grow();
                _players[_count] = player;
                _ids[_count] = id;
                _zoneOf[_count] = zone;
                _count++;
                return true;
            }
            if (_zoneOf[index] == zone) return false;
            if (zone == NoZone) RemoveAt(index);
            else _zoneOf[index] = zone;
            return true;
        }

        private int IndexOf(int id)
        {
            for (int i = 0; i < _count; i++)
                if (_ids[i] == id) return i;
            return -1;
        }

        private int ZoneOf(int id)
        {
            int index = IndexOf(id);
            return index < 0 ? NoZone : _zoneOf[index];
        }

        private void RemoveAt(int index)
        {
            _count--;
            _players[index] = _players[_count];
            _ids[index] = _ids[_count];
            _zoneOf[index] = _zoneOf[_count];
            _players[_count] = null;
        }

        private void Grow()
        {
            VRCPlayerApi[] players = new VRCPlayerApi[_count * 2];
            int[] ids = new int[_count * 2];
            int[] zoneOf = new int[_count * 2];
            System.Array.Copy(_players, players, _count);
            System.Array.Copy(_ids, ids, _count);
            System.Array.Copy(_zoneOf, zoneOf, _count);
            _players = players;
            _ids = ids;
            _zoneOf = zoneOf;
        }

        // ---- Voice ----

        // Someone outside every zone is heard by everyone.
        private static bool Heard(int speakerZone, int listenerZone)
        {
            return speakerZone == NoZone || speakerZone == listenerZone;
        }

        // How this client hears another player. Far 0 is silence; gain 0 is not (it only adds no boost).
        private void ApplyVoice(VRCPlayerApi player, int zone)
        {
            if (!applyVoices) return;
            bool heard = Heard(zone, _localZone);
            float near = 0f;
            float far = heard ? 25f : 0f; // the SDK's own distances without World Settings
            if (heard && worldSettings != null)
            {
                near = worldSettings.voiceDistanceNear;
                far = worldSettings.voiceDistanceFar;
            }
            player.SetVoiceDistanceNear(near);
            player.SetVoiceDistanceFar(far);
        }

        // ---- Position ----

        // The zone a position is in; `current` keeps its player up to exitMargin outside its box.
        private int ZoneAt(Vector3 position, int current)
        {
            for (int i = 0; i < zones.Length; i++)
            {
                BoxCollider box = zones[i];
                if (box == null) continue;
                Vector3 offset = box.transform.InverseTransformPoint(position) - box.center;
                if (InsideBox(offset, box.size, i + 1 == current ? exitMargin : 0f)) return i + 1;
            }
            return NoZone;
        }

        private static bool InsideBox(Vector3 offset, Vector3 size, float margin)
        {
            return Mathf.Abs(offset.x) <= size.x * 0.5f + margin
                && Mathf.Abs(offset.y) <= size.y * 0.5f + margin
                && Mathf.Abs(offset.z) <= size.z * 0.5f + margin;
        }

        private void LogZone(int id, int zone, string source)
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            int observer = Utilities.IsValid(local) ? local.playerId : 0;
            Debug.Log("[VVBC-EVT] {\"fmt\":1,\"comp\":\"voice\",\"ev\":\"voice.dugout\",\"sv\":1,\"rt\":" +
                (int)Time.realtimeSinceStartup + ",\"obs\":" + observer + ",\"player\":" + id +
                ",\"zone\":" + zone + ",\"localZone\":" + _localZone + ",\"source\":\"" + source + "\"}");
        }
    }
}
