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
    private static readonly int[] ShotCameras = { 1, 2, 2, 2, 1, 10, 3, 3, 3, 3, 4, 4, 5, 5, 5, 6, 7, 8, 11, 12, 9, 13, 14, 15, 1, 5, 5, 2, 2, 3 };

    public static int CameraOfShot(int shot) { return shot >= 0 && shot < ShotCameras.Length ? ShotCameras[shot] : 0; }

    // What the graphics show with a shot (docs/development/broadcast-camera.md#graphics): nothing in
    // a close-up, the pitches of the plate appearance on the center camera, the score bug alone on
    // the others, folded while a play runs.
    public const int ViewCloseUp = 0;
    public const int ViewPitch = 1;
    public const int ViewPlay = 2;
    public const int ViewOther = 3;

    // A close-up shows CloseUpFrame metres of height at the player (BroadcastBuilder's groups). Its
    // middle is this far below the eyes, which puts them on the upper third.
    public const float CloseUpFrame = 2f;
    private const float EyesAboveMiddle = 0.33f;

    // The height above the feet a close-up aims at; `fallback` without an eye height (an AI actor).
    public static float CloseUpHeight(float eyeHeight, float fallback)
    {
        return eyeHeight > 0f ? eyeHeight - EyesAboveMiddle : fallback;
    }

    // The view of each shot between plays, in the order of ShotCameras.
    private static readonly int[] ShotViews = { 1, 3, 3, 3, 0, 1, 0, 0, 3, 3, 0, 0, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 0, 0, 3, 3, 3, 3, 3 };

    public static int GraphicsView(int shot, bool play)
    {
        int view = shot >= 0 && shot < ShotViews.Length ? ShotViews[shot] : ViewOther;
        return play && view != ViewCloseUp ? ViewPlay : view;
    }

    // The board of a graphics mode (BroadcastDirectorBehaviour.Graphics*), None = a mode without one.
    public static int BoardOf(int mode)
    {
        if (mode == BroadcastDirectorBehaviour.GraphicsHomeRun) return BroadcastBoardsBehaviour.HomeRun;
        if (mode == BroadcastDirectorBehaviour.GraphicsScore) return BroadcastBoardsBehaviour.Score;
        if (mode == BroadcastDirectorBehaviour.GraphicsBreak) return BroadcastBoardsBehaviour.Break;
        if (mode == BroadcastDirectorBehaviour.GraphicsDueUp) return BroadcastBoardsBehaviour.DueUp;
        if (mode == BroadcastDirectorBehaviour.GraphicsLineups) return BroadcastBoardsBehaviour.Lineups;
        if (mode == BroadcastDirectorBehaviour.GraphicsFinal) return BroadcastBoardsBehaviour.Final;
        return BroadcastBoardsBehaviour.None;
    }

    // The card of a mode, as far as the shot on air allows it: the batters' belong to their close-ups,
    // the pitcher's to the center camera; GraphicsBug = none.
    public static int CardOf(int graphicsMode, int shotView)
    {
        bool close = shotView == BroadcastRules.ViewCloseUp;
        if (graphicsMode == BroadcastDirectorBehaviour.GraphicsHomeRunCard) return graphicsMode;
        if (close && (graphicsMode == BroadcastDirectorBehaviour.GraphicsBatter || graphicsMode == BroadcastDirectorBehaviour.GraphicsOut)) return graphicsMode;
        if (!close && graphicsMode == BroadcastDirectorBehaviour.GraphicsPitcher) return graphicsMode;
        return BroadcastDirectorBehaviour.GraphicsBug;
    }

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

    // `local` (from the box's centre, in its own axes) inside a box of this size.
    public static bool InBox(Vector3 local, Vector3 size)
    {
        return Mathf.Abs(local.x) <= size.x * 0.5f && Mathf.Abs(local.y) <= size.y * 0.5f && Mathf.Abs(local.z) <= size.z * 0.5f;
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

    // The middle of 1B (1), 2B (2), 3B (3) and home plate (0 or 4) on the ground: home at the
    // origin, center field toward -Z.
    public static Vector3 BasePoint(int at)
    {
        return at == 1 ? new Vector3(-19.07f, 0f, -19.4f) : at == 2 ? new Vector3(0f, 0f, -38.79f) : at == 3 ? new Vector3(19.07f, 0f, -19.4f) : new Vector3(0f, 0f, 0f);
    }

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

    public static string InningText(int inning, int half)
    {
        return (half == HalfTop ? "TOP " : "BOT ") + Ordinal(inning);
    }

    // The break board's title: the half inning that ended.
    public static string BreakTitle(int inning, int half)
    {
        return (half == HalfTop ? "MIDDLE OF " : "END OF ") + Ordinal(inning);
    }

    public static string Ordinal(int number)
    {
        int tens = number % 100;
        if (tens >= 11 && tens <= 13) return number + "TH";
        int ones = number % 10;
        return number + (ones == 1 ? "ST" : ones == 2 ? "ND" : ones == 3 ? "RD" : "TH");
    }

    // A position as the cards write it out, from the roster's short name.
    public static string PositionName(string position)
    {
        switch (position)
        {
            case "P": return "PITCHER";
            case "C": return "CATCHER";
            case "1B": return "FIRST BASE";
            case "2B": return "SECOND BASE";
            case "3B": return "THIRD BASE";
            case "SS": return "SHORTSTOP";
            case "LF": return "LEFT FIELD";
            case "CF": return "CENTER FIELD";
            case "RF": return "RIGHT FIELD";
            case "DH": return "DESIGNATED HITTER";
        }
        return position;
    }

    // ---- Results (docs/development/broadcast-camera.md#todays-results) ----

    public const int ResultNone = 0;
    public const int ResultSingle = 1;
    public const int ResultDouble = 2;
    public const int ResultTriple = 3;
    public const int ResultHomeRun = 4;
    public const int ResultWalk = 5;
    public const int ResultHitByPitch = 6;
    public const int ResultSacrificeFly = 7;
    public const int ResultStrikeout = 8;
    public const int ResultGroundOut = 9;
    public const int ResultFlyOut = 10;
    public const int ResultFieldersChoice = 11;

    public static bool IsHit(int result) { return result >= ResultSingle && result <= ResultHomeRun; }

    public static bool IsAtBat(int result) { return IsHit(result) || result >= ResultStrikeout; }

    public static string ResultText(int result)
    {
        switch (result)
        {
            case ResultSingle: return "SINGLE";
            case ResultDouble: return "DOUBLE";
            case ResultTriple: return "TRIPLE";
            case ResultHomeRun: return "HOME RUN";
            case ResultWalk: return "WALK";
            case ResultHitByPitch: return "HIT BY PITCH";
            case ResultSacrificeFly: return "SAC FLY";
            case ResultStrikeout: return "STRIKEOUT";
            case ResultGroundOut: return "GROUND OUT";
            case ResultFlyOut: return "FLY OUT";
            case ResultFieldersChoice: return "FIELDER'S CHOICE";
        }
        return "";
    }

    // The home run card's line; runs = 0: not known.
    public static string HomeRunText(int runs)
    {
        return runs == 1 ? "SOLO HOME RUN" : runs == 4 ? "GRAND SLAM" : runs > 1 ? runs + "-RUN HOME RUN" : "HOME RUN";
    }

    public const int StealStolen = 1;
    public const int StealCaught = 2;
    public const int StealPickedOff = 3;

    public static string StealTitle(int kind)
    {
        return kind == StealStolen ? "STOLEN BASE" : kind == StealCaught ? "CAUGHT STEALING" : "PICKED OFF";
    }

    public static string BaseText(int at) { return at == 1 ? "AT 1ST" : at == 2 ? "AT 2ND" : at == 3 ? "AT 3RD" : "AT HOME"; }

    // Advances of ' '..'~' in BarlowSemiCondensed-Bold per unit of font size (InningScoreboardBehaviour's table).
    private static readonly float[] Advances =
    {
        0.2f, 0.31094f, 0.35208f, 0.65104f, 0.50799f, 0.79497f, 0.65399f, 0.16892f, 0.32899f, 0.32899f, 0.38003f, 0.46198f, 0.23802f, 0.36997f, 0.24705f, 0.44392f,
        0.51094f, 0.31892f, 0.49896f, 0.48698f, 0.54392f, 0.48802f, 0.48802f, 0.45104f, 0.48993f, 0.48194f, 0.31892f, 0.27396f, 0.46198f, 0.46198f, 0.46198f, 0.47899f,
        0.78594f, 0.57708f, 0.54497f, 0.53594f, 0.54705f, 0.51094f, 0.48993f, 0.53993f, 0.55399f, 0.24601f, 0.51806f, 0.55799f, 0.49896f, 0.63108f, 0.58993f, 0.54705f,
        0.53108f, 0.52708f, 0.54306f, 0.51997f, 0.52604f, 0.55399f, 0.55503f, 0.78299f, 0.55295f, 0.54601f, 0.48507f, 0.38108f, 0.44392f, 0.38108f, 0.44792f, 0.47205f,
        0.22604f, 0.48698f, 0.50503f, 0.48594f, 0.50503f, 0.49201f, 0.34201f, 0.49792f, 0.49705f, 0.23698f, 0.23507f, 0.49097f, 0.22708f, 0.75503f, 0.49705f, 0.50295f,
        0.50799f, 0.50799f, 0.35399f, 0.45694f, 0.33507f, 0.49601f, 0.47795f, 0.69792f, 0.48802f, 0.46406f, 0.41597f, 0.36007f, 0.19392f, 0.36007f, 0.51198f
    };

    // The width of a line per unit of font size: other characters come from the fallback font, a
    // full em wide (half-width katakana: half). Udon cannot measure TextMeshPro.
    public static float TextWidth(string text)
    {
        if (text == null) return 0f;
        float width = 0f;
        for (int i = 0; i < text.Length; i++)
        {
            int c = text[i];
            width += c >= 32 && c < 127 ? Advances[c - 32] : c >= 0xFF61 && c <= 0xFF9F ? 0.5f : 1f;
        }
        return width;
    }

    // A line that needs more than its box is condensed, down to NarrowestText of its width ...
    public const float NarrowestText = 0.62f;

    public static float FitScale(float needed, float box)
    {
        return needed <= box ? 1f : Mathf.Max(NarrowestText, box / needed);
    }

    // ... and made smaller by this factor when that is not enough.
    public static float FitSize(float needed, float box)
    {
        return needed * NarrowestText <= box ? 1f : box / (needed * NarrowestText);
    }

    // Digits of one width, so that numbers in a column stand under each other.
    public static string Digits(int number) { return "<mspace=0.521em>" + number + "</mspace>"; }

    // ---- Pitch panel (docs/development/broadcast-camera.md#pitch-panel) ----
    // Pitch types are numbered as in PitchType (Gameplay/), UnknownPitch = not recognised. Positions
    // are design pixels in the zone's plate, from its top left, y down.

    public const int UnknownPitch = -1;
    public const int PitchTypes = 10;
    private const int Sweeper = 5;
    private const float ZonePlateWidth = 240f;
    private const float ZoneLeft = 57f, ZoneTop = 34f, ZoneWidth = 126f, ZoneHeight = 162f;
    private const float MarkMargin = 6f;
    public const int TrailDots = 9;

    // How far to the right a type's tip points (the way a right-hander's pitch breaks, seen from the
    // center camera), 0 = round or straight down; the last entry is the unknown type.
    private static readonly float[] TipSides = { 0f, 1f, 0.7071f, -1f, -1f, -1f, -0.7071f, 0f, 0.7071f, 0f, 0f };

    public static int PitchIndex(int type) { return type >= 0 && type < PitchTypes ? type : PitchTypes; }

    public static string PitchName(int type)
    {
        switch (type)
        {
            case 0: return "4-SEAM";
            case 1: return "2-SEAM";
            case 2: return "SINKER";
            case 3: return "CUTTER";
            case 4: return "SLIDER";
            case 5: return "SWEEPER";
            case 6: return "CURVE";
            case 7: return "SPLIT";
            case 8: return "CHANGE";
            case 9: return "KNUCKLE";
        }
        return "";
    }

    // The number on a yellow or light grey mark is dark.
    public static bool DarkNumber(int type) { return type == 1 || type == 2 || type == 3 || type == 9; }

    public static float TipSide(int type, bool leftHanded)
    {
        float side = TipSides[PitchIndex(type)];
        return leftHanded ? -side : side;
    }

    // A type with a round mark: its path keeps to the line from the hand.
    private static bool Straight(int type) { return type < 0 || type == 0 || type >= 9; }

    // Where a pitch passed the zone as the center camera sees it: 0..1 from the zone's left to its
    // right edge and from its top down. `right` is the zone's right for the catcher, so the camera's left.
    public static Vector2 ZoneSpot(Vector3 point, Vector3 origin, Vector3 right, float width, float bottom, float top)
    {
        if (width <= 0f || top <= bottom) return new Vector2(0.5f, 0.5f);
        return new Vector2(0.5f - Vector3.Dot(point - origin, right) / width, (top - (point.y - origin.y)) / (top - bottom));
    }

    // A pitch far off the zone is drawn nearer to it, the whole mark (its circle `size` wide) on the plate.
    public static Vector2 MarkPosition(Vector2 spot, int type, bool leftHanded, float size)
    {
        float radius = size * 0.5f;
        float tip = TipSide(type, leftHanded) * radius * (type == Sweeper ? 1.95f : 1.6f);
        float x = Mathf.Max(MarkMargin + Mathf.Max(radius, -tip), ZoneLeft + ZoneWidth * Nearer(spot.x, 0.8f));
        float y = Mathf.Max(MarkMargin + radius, ZoneTop + ZoneHeight * Nearer(spot.y, 0.55f));
        return new Vector2(Mathf.Min(ZonePlateWidth - MarkMargin - Mathf.Max(radius, tip), x), Mathf.Min(ZoneTop + ZoneHeight + 32f, y));
    }

    private static float Nearer(float value, float factor)
    {
        return value < 0f ? value * factor : value > 1f ? 1f + (value - 1f) * factor : value;
    }

    // Dot `i` of the newest pitch's path: from the pitcher's hand to the mark, bent as the type breaks.
    public static Vector2 TrailPoint(int i, Vector2 mark, int type, bool leftHanded)
    {
        float hand = leftHanded ? -1f : 1f;
        bool straight = Straight(type);
        float alongX = straight ? -0.25f * hand : TipSide(type, leftHanded) * 0.62f;
        float alongY = straight ? 0.97f : 0.78f;
        float q = i / (TrailDots + 1f);
        float a = (1f - q) * (1f - q), b = 2f * q * (1f - q), c = q * q;
        float controlX = Mathf.Clamp(mark.x - alongX * 92f, 14f, ZonePlateWidth - 14f);
        return new Vector2(a * (120f + 74f * hand) + b * controlX + c * mark.x,
            a * Mathf.Min(12f, mark.y - 74f) + b * (mark.y - alongY * 92f) + c * mark.y);
    }
}
