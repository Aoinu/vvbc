using UnityEngine;
using VRC.SDKBase;

// The local player's own glove and bat, for the tutorial's Behaviours (docs/development/tutorial.md).
// They keep what they found; null until the PlayerObjects are there.
public static class TutorialPlayer
{
    public static GloveBehaviour Glove()
    {
        GameObject[] objects = Objects();
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            GloveBehaviour found = objects[i].GetComponentInChildren<GloveBehaviour>(true);
            if (found != null) return found;
        }
        return null;
    }

    public static BatBehaviour Bat()
    {
        GameObject[] objects = Objects();
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            BatBehaviour found = objects[i].GetComponentInChildren<BatBehaviour>(true);
            if (found != null) return found;
        }
        return null;
    }

    // The glove on or off once, as a lesson begins. True when nothing is left to do: it is so, or the
    // roster decides. False while it cannot be done yet (the ball is in it, or it is being fitted).
    public static bool SetGlove(GloveBehaviour glove, bool on)
    {
        if (glove == null) return false;
        if (glove.IsAutomaticEquipment() || glove.equipped == on) return true;
        glove.SetEquipped(on);
        return glove.equipped == on;
    }

    public static bool InVr()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        return Utilities.IsValid(local) && local.IsUserInVR();
    }

    private static GameObject[] Objects()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return new GameObject[0];
        GameObject[] objects = Networking.GetPlayerObjects(local);
        return objects != null ? objects : new GameObject[0];
    }
}
