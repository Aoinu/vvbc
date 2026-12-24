using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Simulation
{
    // F9: the broadcast's pitch data (broadcast-camera.md, "Pitch panel"). A streamer is usually
    // neither the pitcher nor the batter, so the type, the speed, the throwing arm and the place on
    // the strike zone are each client's own measurement of its copy of the pitch. Three clients
    // (batter, pitcher, streamer) read hand pitches of different types and must get the same.
    public partial class BallparkTests
    {
        [Category("Broadcast"), ScenarioSeconds(240)] public IEnumerator F9_S1_BroadcastPitches_AgreeOnEveryClient() => BroadcastPitches(Net.Agreement);
        [Category("Broadcast"), ScenarioSeconds(360)] public IEnumerator F9_S2_BroadcastPitches_AgreeOnEveryClient() => BroadcastPitches(Net.Latency);

        // The places may differ by this part of the zone's width and height (about 3 cm).
        const float PlaceTolerance = 0.06f;
        // A pitch that arrives after its bounce starts there on that client, which then sees it pass
        // the plate in the air: under the zone as for the others, but not on the ground.
        const float LateBounceTolerance = 0.3f;

        UdonBehaviour PitchData(int id) => At("VVBCBroadcast/Logic/PitchAdapter", "BroadcastPitchAdapterBehaviour", id);
        UdonBehaviour PitchPanelOf(int id) => At("VVBCBroadcast/Graphics/PitchPanel", "BroadcastPitchPanelBehaviour", id);

        struct Thrown
        {
            public string name;
            // PitchType, and what makes it (PitchPropertiesCalculator): the clock angle in degrees the
            // spin breaks it to (0 up, 90 to the pitcher's right), the share of the spin that does so,
            // the rate, and the strength and clock angle of its Fixed wake.
            public int type;
            public float angle, share, rpm, wake, wakeAngle, kmh;
            // The release beside the plate's middle, along the plate's right (a right-hander: negative).
            public float side;
            // Where it crosses the front of the plate without spin: beside the middle and above the ground.
            public float x, height;
        }

        static readonly Thrown[] BroadcastPitchList =
        {
            new Thrown { name = "4-seam", type = 0, angle = 30f, share = 1f, rpm = 2200, wake = 0.02f, wakeAngle = -15f, kmh = 145, side = -0.5f, x = 0f, height = 0.9f },
            new Thrown { name = "slider", type = 4, angle = -135f, share = 0.475f, rpm = 2300, kmh = 128, side = -0.5f, x = -0.1f, height = 0.9f },
            new Thrown { name = "curve", type = 6, angle = -142.5f, share = 0.9f, rpm = 2500, kmh = 109, side = -0.5f, x = 0.1f, height = 1.1f },
            new Thrown { name = "left-hander's sweeper", type = 5, angle = 90f, share = 0.85f, rpm = 2500, wake = 0.045f, wakeAngle = 45f,
                kmh = 124, side = 0.5f, x = 0.2f, height = 0.8f },
            new Thrown { name = "change-up that bounces", type = 8, angle = 50f, share = 0.85f, rpm = 1700, wake = 0.012f, wakeAngle = 135f,
                kmh = 118, side = -0.5f, x = 0f, height = -0.3f },
        };

        IEnumerator BroadcastPitches(Net net)
        {
            condition = net;
            yield return Connect(net);
            yield return AddPuppet("VVBC Streamer");
            yield return Agree("initial state agrees", v => v.matchKnown && v.practiceMode && !v.pitcherRunning && !v.knockRunning, Settle(net));
            batterId = LocalId;
            otherId = ownerId = RemoteId;
            Record("roles", "-", $"batter {batterId}, pitcher {otherId}, streamer {extraPuppets[0].Player.playerId}");
            ReadField();
            MovePlayer(otherId, FielderBench, home);
            yield return EnterBox(batterId);
            foreach (int id in Clients) Call(PitchData(id), "Begin", PitchPanelOf(id));
            foreach (var pitch in BroadcastPitchList) yield return BroadcastPitch(pitch);
            foreach (int id in Clients) Call(PitchData(id), "End");
            Finish();
        }

        IEnumerator BroadcastPitch(Thrown pitch)
        {
            var plate = (Transform)Call(MainZone(otherId), "PlateTransform");
            const float distance = 17f, releaseHeight = 1.8f;
            float speed = pitch.kmh / 3.6f;
            var release = plate.position + plate.forward * distance + plate.right * pitch.side + Vector3.up * releaseHeight;
            var target = plate.position + plate.right * pitch.x + Vector3.up * pitch.height;
            float flight = distance / speed;
            var velocity = (target - release) / flight + Vector3.up * (0.5f * -Physics.gravity.y * flight);
            velocity = velocity.normalized * speed;
            // The Magnus force is spin x velocity: the axis is velocity x break, the rest of it along the flight.
            var forward = velocity.normalized;
            Vector3 Clock(float degrees) => Quaternion.AngleAxis(-degrees, forward) * Vector3.ProjectOnPlane(Vector3.up, forward).normalized;
            var axis = Vector3.Cross(forward, Clock(pitch.angle)) * pitch.share + forward * Mathf.Sqrt(1f - pitch.share * pitch.share);
            Pitch(MainBall(otherId), release, velocity, axis * (pitch.rpm * 2f * Mathf.PI / 60f), Networking.GetServerTimeInSeconds(),
                pitch.wake > 0f ? 1 : 0, pitch.wake, pitch.wake > 0f ? Clock(pitch.wakeAngle) : Vector3.zero, 0f, 0f, otherId, ++handNumber);

            int kmh = Mathf.RoundToInt(speed * 3.6f);
            bool Known(int id) => (int)PitchData(id).GetProgramVariable("kmh") == kmh && !(bool)PitchData(id).GetProgramVariable("_waiting");
            yield return Await($"{pitch.name}: every client has read the pitch", () => Clients.All(Known), null, Settle(condition));

            string Read(int id)
            {
                var data = PitchData(id);
                return $"type {data.GetProgramVariable("type")}, {data.GetProgramVariable("kmh")} km/h, left {data.GetProgramVariable("leftHanded")}, " +
                    $"located {data.GetProgramVariable("located")}";
            }
            Vector2 Place(int id) => (Vector2)PitchData(id).GetProgramVariable("spot");
            string expected = Read(otherId);
            Record(pitch.name, "the pitcher's client: " + expected, string.Join(" | ", Clients.Select(id => $"{id}: {Read(id)}, {Place(id):F3}, bounced {Bounced(id)}")));
            if (Clients.Any(id => Read(id) != expected)) failures.Add(pitch.name + ": the clients read different pitches");
            int type = (int)PitchData(otherId).GetProgramVariable("type");
            if (type != pitch.type) failures.Add($"{pitch.name}: read as type {type}");
            if ((bool)PitchData(otherId).GetProgramVariable("leftHanded") != pitch.side > 0f) failures.Add(pitch.name + ": wrong throwing arm");
            if (!(bool)PitchData(otherId).GetProgramVariable("located")) failures.Add(pitch.name + ": no place on the zone");
            bool Bounced(int id) => (bool)MainCrossing(id).GetProgramVariable("bounced");
            foreach (int id in Clients)
            {
                float apart = Mathf.Max(Mathf.Abs(Place(id).x - Place(otherId).x), Mathf.Abs(Place(id).y - Place(otherId).y));
                bool late = Bounced(otherId) && !Bounced(id);
                if (apart > (late ? LateBounceTolerance : PlaceTolerance)) failures.Add($"{pitch.name}: player {id}'s place is {apart:F3} off");
                if (late && Place(id).y <= 1f) failures.Add($"{pitch.name}: player {id} sees the bounced pitch in the zone's height");
            }
        }
    }
}
