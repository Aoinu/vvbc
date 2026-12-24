using UnityEngine;

// Pure rules of the broadcast camera (docs/development/broadcast-camera.md): the RenderTexture
// sizes of the resolution setting, the batted-ball class, the nearest fielder a follow shot frames
// with the ball, the play-over and fit-volume tests and the graphics' texts. No state; tested from
// BroadcastDirectorBehaviour.Rules.Tests.cs.
public static class BroadcastRules
{
    public const int Resolution720 = 0;
    public const int Resolution1080 = 1;
    public const int Resolution4K = 2;
    public const int DefaultResolution = Resolution1080;

    // Match phases and halves as the source copies them (MatchRules' values).
    public const int MatchNotStarted = 0;
    public const int MatchInProgress = 1;
    public const int MatchEnded = 2;
    public const int HalfTop = 0;

    // Batted-ball classes (docs/development/broadcast-camera.md#batted-ball-class).
    public const int ClassGround = 0;
    public const int ClassLine = 1;
    public const int ClassFly = 2;
    public const int ClassPopUp = 3;
    public const int ClassFoul = 4;
    public const int ClassBunt = 5;
    public const float BuntSpeed = 15f;
    public const float FoulSprayDegrees = 50f;
    public const float GroundAngle = 10f;
    public const float LineAngle = 25f;
    public const float FlyAngle = 50f;

    // The camera each shot (BroadcastDirectorBehaviour.Shot*) belongs to, as the desk lights it
    // (BroadcastDirectorBehaviour.Camera*); 0 (Auto) for no shot.
    private static readonly int[] ShotCameras = { 1, 2, 2, 2, 1, 10, 3, 3, 3, 3, 4, 4, 5, 5, 5, 6, 7, 8, 11, 12, 9, 13, 14, 15, 1 };

    public static int CameraOfShot(int shot) { return shot >= 0 && shot < ShotCameras.Length ? ShotCameras[shot] : 0; }

    // A stored value outside the three settings falls back to the default.
    public static int ClampResolution(int resolution)
    {
        return resolution < Resolution720 || resolution > Resolution4K ? DefaultResolution : resolution;
    }

    public static int Width(int resolution)
    {
        return resolution == Resolution720 ? 1280 : resolution == Resolution4K ? 3840 : 1920;
    }

    public static int Height(int resolution)
    {
        return resolution == Resolution720 ? 720 : resolution == Resolution4K ? 2160 : 1080;
    }

    // The class of a batted ball from its velocity as the flight starts (home plate at the origin,
    // center field toward -Z, first base toward -X). Foul first (spray beyond 50° or toward the
    // backstop), then weak contact, then by launch angle. No velocity: a ground ball.
    public static int BattedClass(Vector3 v)
    {
        float speed = v.magnitude;
        if (speed < 0.01f) return ClassGround;
        float spray = Mathf.Atan2(-v.x, -v.z) * Mathf.Rad2Deg;
        if (v.z > 0f || spray > FoulSprayDegrees || spray < -FoulSprayDegrees) return ClassFoul;
        if (speed < BuntSpeed) return ClassBunt;
        float launch = Mathf.Asin(Mathf.Clamp(v.y / speed, -1f, 1f)) * Mathf.Rad2Deg;
        if (launch < GroundAngle) return ClassGround;
        if (launch < LineAngle) return ClassLine;
        if (launch < FlyAngle) return ClassFly;
        return ClassPopUp;
    }

    // The key of the candidate nearest to `target` on the ground plane. The current one is kept
    // unless another is nearer by more than `hysteresis` metres, so the framing does not flip
    // between two fielders at about the same distance. Keys are never 0; 0 = no candidate.
    public static int PickNearest(Vector3[] positions, int[] keys, int count, Vector3 target, int current, float hysteresis)
    {
        int best = 0;
        float bestDistance = float.MaxValue;
        float currentDistance = -1f;
        for (int i = 0; i < count; i++)
        {
            float dx = positions[i].x - target.x;
            float dz = positions[i].z - target.z;
            float distance = Mathf.Sqrt(dx * dx + dz * dz);
            if (keys[i] == current) currentDistance = distance;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = keys[i];
            }
        }
        if (current != 0 && currentDistance >= 0f && best != current && currentDistance - bestDistance <= hysteresis) return current;
        return best;
    }

    // `point` within `radius` of `centre` on the ground plane (the pitching plate, home plate).
    public static bool AtPlate(Vector3 point, Vector3 centre, float radius)
    {
        float dx = point.x - centre.x;
        float dz = point.z - centre.z;
        return dx * dx + dz * dz <= radius * radius;
    }

    // ---- Follow framing (docs/development/broadcast-camera.md#follow-framing) ----

    // Ease in and out of a cross-fade's 0..1; Smooth(1 - t) = 1 - Smooth(t), so a fade turned
    // round goes on from the same weights.
    public static float Smooth(float t)
    {
        float x = Mathf.Clamp01(t);
        return x * x * (3f - 2f * x);
    }

    // Where a fielder of this weight counts in the framing: from the ball (0) toward him (1),
    // pulled back until the ball and that point are at most `limit` degrees apart as seen from
    // the camera, so that both fit into the widest zoom.
    public static Vector3 FramedPoint(Vector3 camera, Vector3 ball, Vector3 fielder, float weight, float limit)
    {
        Vector3 toBall = ball - camera;
        Vector3 away = (fielder - ball) * weight;
        if (Vector3.Angle(toBall, toBall + away) > limit)
        {
            // The triangle camera, ball, point with `limit` at the camera (law of sines).
            float atBall = Vector3.Angle(-toBall, away);
            float length = toBall.magnitude * Mathf.Sin(limit * Mathf.Deg2Rad) / Mathf.Sin((limit + atBall) * Mathf.Deg2Rad);
            away *= length / away.magnitude;
        }
        return ball + away;
    }

    // Where the ball will be after `seconds`, at most `max` metres ahead and not below the field.
    public static Vector3 BallLead(Vector3 ball, Vector3 velocity, float seconds, float max)
    {
        Vector3 ahead = velocity * seconds;
        float length = ahead.magnitude;
        if (length > max) ahead *= max / length;
        Vector3 lead = ball + ahead;
        if (lead.y < 0f) lead.y = 0f;
        return lead;
    }

    // The batter-runner has rounded second base: past it toward third, in the outfield half of
    // the diamond (first base toward -X, third base toward +X).
    public static bool PastSecond(Vector3 runner) { return runner.x > 1f && runner.z < -19.4f; }

    // A point in the local space of the fit volume (a unit cube scaled by its transform) is inside it.
    public static bool InsideUnitBox(Vector3 local)
    {
        return local.x >= -0.5f && local.x <= 0.5f && local.y >= -0.5f && local.y <= 0.5f && local.z >= -0.5f && local.z <= 0.5f;
    }

    // The desktop player's place is judged this far above the feet: the fit volume starts above the
    // floor, and the avatar's eye height must not matter.
    public const float ViewerLift = 1f;

    // The feed fills the player's own screen: on desktop, with the VRChat camera off (it has
    // priority) and the player's point (local to the fit volume) inside.
    public static bool FillsScreen(bool inVr, bool cameraActive, Vector3 local)
    {
        return !inVr && !cameraActive && InsideUnitBox(local);
    }

    // A batter standing on the first-base side of the plate (x < 0) bats left-handed.
    public static bool BatsLeft(Vector3 batter) { return batter.x < 0f; }

    // ---- Graphics texts ----

    // A team's score-bug label: its name's first three characters, upper case; the default when empty.
    public static string Abbreviation(string name, string fallback)
    {
        if (name == null) return fallback;
        string trimmed = name.Trim();
        if (trimmed.Length == 0) return fallback;
        return (trimmed.Length > 3 ? trimmed.Substring(0, 3) : trimmed).ToUpperInvariant();
    }

    public static string InningText(int inning, int half)
    {
        return (half == HalfTop ? "TOP " : "BOT ") + inning;
    }

    // The full form's title: FINAL after the game, PLAY BALL before the first pitch, otherwise the
    // half inning that just ended (the state has already moved on to the next one).
    public static string FullTitle(int phase, int inning, int half)
    {
        if (phase == MatchEnded) return "FINAL";
        if (inning <= 1 && half == HalfTop) return "PLAY BALL";
        if (half == HalfTop) return "END OF " + InningText(inning - 1, 1);
        return "END OF " + InningText(inning, HalfTop);
    }

    // "3  SS  Name": batting order and position when the roster knows them.
    public static string CaptionText(int order, string position, string name)
    {
        string head = order > 0 ? order.ToString() : "";
        if (position != null && position.Length > 0) head = head.Length > 0 ? head + "  " + position : position;
        if (name == null) name = "";
        return head.Length > 0 ? head + "   " + name : name;
    }

    public static string PitchCountText(int count) { return count >= 0 ? "P " + count : ""; }

    public static string SpeedText(int kmh) { return kmh > 0 ? kmh + " km/h" : ""; }
}
