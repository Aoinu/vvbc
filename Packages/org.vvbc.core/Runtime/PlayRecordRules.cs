using UnityEngine;
using VRC.SDKBase;

// The binary form of a play record (docs/development/play-record.md) and the choices around it.
// A record is a row of ints: Header words, the head of the swing trace, its frames, the events.
// Read back by play_record.py: change both together, and Format.
public static class PlayRecordRules
{
    public const int Format = 1;
    // [0] format | flags * 256, [1] head words, [2] frames | first row * 65536, [3] events,
    // [4] server ms when it was written, [5] rows of the trace.
    public const int HeaderWords = 6;
    public const int FlagSwing = 1;         // a trace of the pitch is in the record
    public const int FlagJudgeStopped = 2;  // the swing judge had stopped
    public const int FlagClogged = 4;       // the sender's network was clogged
    public const int FlagOverwritten = 8;   // the trace was replaced by a newer pitch while it was read
    public const int FrameWords = 13;
    public const int MaxFrames = 300;
    public const int EventWords = 6;
    public const int PartWords = 225;       // 900 bytes of one network event
    public const int MaxParts = 30;         // one bit each
    public const int AgeUnknown = 32767;

    // A correction means a pitch released at least this long before its button was pressed.
    public const double CorrectionLag = 1.5;
    // The events of a record start this long before the release, or go back this far by hand.
    public const double EventsBefore = 2.0;
    public const double EventsBack = 60.0;
    // A manual collection asks for the swing of a pitch at most this old.
    public const double ManualPitchAge = 180.0;

    // Rounded value * scale; int.MinValue for a value that is not a number or does not fit (a cast
    // past the int range stops a Behaviour).
    public static int Scaled(float value, float scale)
    {
        float scaled = value * scale;
        if (!(scaled > -2000000000f && scaled < 2000000000f)) return int.MinValue;
        return Mathf.RoundToInt(scaled);
    }

    // Server time as whole milliseconds, which wrap as the server clock does.
    public static int Milliseconds(double serverTime)
    {
        if (!ServerTimeRules.Finite(serverTime)) return int.MinValue;
        double ms = ServerTimeRules.Fold(serverTime) * 1000.0;
        if (ms >= 2147483000.0) return 2147483000;
        if (ms <= -2147483000.0) return -2147483000;
        return (int)ms;
    }

    public static int Pair(int high, int low) { return (high << 16) | (low & 0xFFFF); }

    private static int Short(float value)
    {
        if (!(value > -32767f)) return -32767;
        return value < 32767f ? Mathf.RoundToInt(value) : 32767;
    }

    // Two values of 16 bits, each clamped.
    public static int Shorts(float high, float low) { return Pair(Short(high), Short(low)); }

    // A position kept to 0.2 mm within 6.5 m of the plate.
    public const float PoseScale = 5000f;
    public static bool PoseFits(Vector3 p)
    {
        return Mathf.Abs(p.x) < 6.5f && Mathf.Abs(p.y) < 6.5f && Mathf.Abs(p.z) < 6.5f;
    }

    // Three words: x|y, z|a (15 bits)|bit 0 of the index, b (15)|c (15)|bit 1 of the index.
    // a, b and c are the quaternion's other components in order, with the largest one positive.
    public static void WritePose(int[] into, int at, Vector3 p, Quaternion q)
    {
        float x = q.x, y = q.y, z = q.z, w = q.w;
        float ax = Mathf.Abs(x), ay = Mathf.Abs(y), az = Mathf.Abs(z), aw = Mathf.Abs(w);
        int index = 0;
        float largest = x, a = y, b = z, c = w, size = ax;
        if (ay > size) { index = 1; size = ay; largest = y; a = x; b = z; c = w; }
        if (az > size) { index = 2; size = az; largest = z; a = x; b = y; c = w; }
        if (aw > size) { index = 3; size = aw; largest = w; a = x; b = y; c = z; }
        // 16383 at 1/sqrt(2), the most a component can be that is not the largest.
        float scale = 23169f / Mathf.Sqrt(Mathf.Max(0.000001f, x * x + y * y + z * z + w * w));
        if (largest < 0f) scale = -scale;
        into[at] = Shorts(p.x * PoseScale, p.y * PoseScale);
        into[at + 1] = (Short(p.z * PoseScale) << 16) | ((Component15(a * scale) & 0x7FFF) << 1) | (index & 1);
        into[at + 2] = (Component15(b * scale) << 17) | ((Component15(c * scale) & 0x7FFF) << 2) | (index >> 1);
    }

    private static int Component15(float value)
    {
        if (!(value > -16383f)) return -16383;
        return value < 16383f ? Mathf.RoundToInt(value) : 16383;
    }

    // The first row sent of a trace with `rows` rows: all of a short one, else MaxFrames around the
    // passing of the bat (passRow), or its end when the bat did not pass.
    public static int FirstRow(int rows, int passRow)
    {
        if (rows <= MaxFrames) return 0;
        int last = rows - MaxFrames;
        if (passRow < 0) return last;
        int first = passRow - MaxFrames / 2;
        return first < 0 ? 0 : first > last ? last : first;
    }

    // Which of the pitches (release times on the server clock, any order, 0 numbers unused) a
    // correction pressed at `pressed` is about: the newest that had time to be judged, -1 none.
    public static int CorrectedPitch(double[] releases, int[] numbers, double pressed)
    {
        int found = -1;
        double youngest = 0.0;
        for (int i = 0; i < releases.Length; i++)
        {
            if (numbers[i] <= 0) continue;
            double age = ServerTimeRules.Delta(releases[i], pressed);
            if (age < CorrectionLag || (found >= 0 && age >= youngest)) continue;
            found = i;
            youngest = age;
        }
        return found;
    }

    public static PlayRecordBehaviour ForPlayer(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player)) return null;
        GameObject[] objects = Networking.GetPlayerObjects(player);
        if (objects == null) return null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            PlayRecordBehaviour found = objects[i].GetComponentInChildren<PlayRecordBehaviour>(true);
            if (found != null) return found;
        }
        return null;
    }
}
