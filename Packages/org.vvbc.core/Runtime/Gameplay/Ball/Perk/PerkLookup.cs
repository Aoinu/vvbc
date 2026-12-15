using UnityEngine;
using VRC.SDKBase;

// Finds a player's PlayerPerkBehaviour among their PlayerObjects (exactly one, else none).
// Scene Behaviours that follow the local player's perks call Local until it answers, then keep it;
// the catcher lead reads the lead-holding pitcher's with ForPlayer.
public static class PerkLookup
{
    public static PlayerPerkBehaviour Local()
    {
        return ForPlayer(Networking.LocalPlayer);
    }

    public static PlayerPerkBehaviour ForPlayer(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player)) return null;
        GameObject[] objects = Networking.GetPlayerObjects(player);
        if (objects == null) return null;
        PlayerPerkBehaviour found = null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            PlayerPerkBehaviour candidate = objects[i].GetComponentInChildren<PlayerPerkBehaviour>(true);
            if (candidate == null) continue;
            if (found != null && found != candidate) return null;
            found = candidate;
        }
        return found;
    }
}
