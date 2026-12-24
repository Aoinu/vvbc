using UnityEngine;
using VRC.SDKBase;

// The value of the FPS page (docs/development/fps-page.md): one player's platform, average and
// lowest frame rate in one int, 0 while nothing is measured; and the lookup of a player's
// PlayerFpsBehaviour among their PlayerObjects.
public static class PlayerFpsRules
{
    public const int PlatformPcVr = 1;
    public const int PlatformDesktop = 2;
    public const int PlatformQuest = 3;
    public const int PlatformAndroid = 4;
    public const int PlatformIos = 5;

    // A window is sent when it differs this much from the value sent last.
    public const int AverageStep = 5;
    public const int LowestStep = 10;
    public const int MaxFps = 999;

    // platform (3 bits) | average (10 bits) | lowest (10 bits). Never 0 for a real platform.
    public static int Pack(int platform, int average, int lowest)
    {
        return (platform << 20) | (Clamp(average) << 10) | Clamp(lowest);
    }

    public static int Platform(int value) { return (value >> 20) & 7; }
    public static int Average(int value) { return (value >> 10) & 1023; }
    public static int Lowest(int value) { return value & 1023; }

    private static int Clamp(int fps)
    {
        if (fps < 0) return 0;
        return fps > MaxFps ? MaxFps : fps;
    }

    // Frames over a time as a whole rate.
    public static int Rate(int frames, float seconds)
    {
        if (seconds <= 0f) return 0;
        float rate = frames / seconds;
        return rate >= MaxFps ? MaxFps : (int)(rate + 0.5f);
    }

    public static bool ShouldSend(int sent, int value)
    {
        if (value == sent) return false;
        if (sent == 0 || value == 0 || Platform(sent) != Platform(value)) return true;
        int average = Average(value) - Average(sent);
        int lowest = Lowest(value) - Lowest(sent);
        return average >= AverageStep || average <= -AverageStep || lowest >= LowestStep || lowest <= -LowestStep;
    }

    public static string PlatformName(int platform)
    {
        switch (platform)
        {
            case PlatformPcVr: return "PC VR";
            case PlatformDesktop: return "Desktop";
            case PlatformQuest: return "Quest";
            case PlatformAndroid: return "Android";
            case PlatformIos: return "iOS";
        }
        return "";
    }

    public static PlayerFpsBehaviour ForPlayer(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player)) return null;
        GameObject[] objects = Networking.GetPlayerObjects(player);
        if (objects == null) return null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            PlayerFpsBehaviour found = objects[i].GetComponentInChildren<PlayerFpsBehaviour>(true);
            if (found != null) return found;
        }
        return null;
    }
}
