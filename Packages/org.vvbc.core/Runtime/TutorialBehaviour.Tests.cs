using Tsukimi;
using UnityEngine;

public partial class TutorialBehaviour
{
    [TsukimiTest]
    public void ThePlacesAreBetweenTheNetsBehindTheAisle()
    {
        Assert.AreEqual(PlaceFielding, PlaceAt(new Vector3(-6.95f, 0f, 6.5f), PlaceNone));
        Assert.AreEqual(PlaceBatting, PlaceAt(new Vector3(-2.45f, 0f, 7.4f), PlaceNone));
        Assert.AreEqual(PlacePitching, PlaceAt(new Vector3(2.05f, 0f, 7.7f), PlaceNone));
        Assert.AreEqual(PlacePerks, PlaceAt(new Vector3(6.75f, 0f, 6f), PlaceNone));
        Assert.AreEqual(PlacePerks, PlaceAt(new Vector3(6.75f, 0f, 1f), PlaceNone), "the perks have no net in front");
        Assert.AreEqual(PlaceNone, PlaceAt(new Vector3(-2.45f, 0f, 2f), PlaceNone), "the aisle");
    }

    [TsukimiTest]
    public void StandingOnALineDoesNotSwitch()
    {
        Vector3 before = new Vector3(-6.95f, 0f, aisleZ - 0.2f);
        Assert.AreEqual(PlaceNone, PlaceAt(before, PlaceNone));
        Assert.AreEqual(PlaceFielding, PlaceAt(before, PlaceFielding));
        Assert.AreEqual(PlaceNone, PlaceAt(new Vector3(-6.95f, 0f, aisleZ - 0.4f), PlaceFielding));
    }

    [TsukimiTest]
    public void TheRoomEndsAtItsWalls()
    {
        Assert.IsTrue(InRoom(new Vector3(0f, 0f, 1f)));
        Assert.IsFalse(InRoom(new Vector3(0f, 0f, 30f)));
        Assert.IsFalse(InRoom(new Vector3(-3000f, 0f, 1f)), "the clubhouse");
        Assert.IsFalse(InRoom(new Vector3(0f, -50f, 1f)), "the ballpark");
    }

    [TsukimiTest]
    public void TheAssistIsOnlyForAPlayerKnownToBeInNoTeam()
    {
        for (int place = PlaceFielding; place <= PlacePitching; place++)
            Assert.IsTrue(AssistAllowed(place, true, RosterRules.NotRegistered, true));
        Assert.IsFalse(AssistAllowed(PlacePerks, true, RosterRules.NotRegistered, true));
        Assert.IsFalse(AssistAllowed(PlaceNone, true, RosterRules.NotRegistered, true));
        Assert.IsFalse(AssistAllowed(PlaceBatting, true, RosterRules.TeamAway, true));
        Assert.IsFalse(AssistAllowed(PlaceBatting, true, RosterRules.TeamHome, true));
        Assert.IsFalse(AssistAllowed(PlaceBatting, true, RosterRules.InvalidQuery, true), "unknown is not free");
        Assert.IsFalse(AssistAllowed(PlaceBatting, false, RosterRules.NotRegistered, true), "the roster has not arrived");
        Assert.IsFalse(AssistAllowed(PlaceBatting, true, RosterRules.NotRegistered, false), "the saved perks are not read");
    }

    [TsukimiTest]
    public void ThePartsAreMadeOneKindATime()
    {
        // Counted here; what each kind makes is its own Behaviour's test.
        battingLane = null;
        pitchingLane = null;
        fielding = null;
        Assert.IsFalse(PartsMade());
        MakeNext();
        MakeNext();
        Assert.IsFalse(PartsMade());
        MakeNext();
        Assert.IsTrue(PartsMade());
    }
}
