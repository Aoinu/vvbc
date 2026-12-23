using System.Collections;
using NUnit.Framework;
using UnityEngine;
using VRC.SDKBase;

namespace VVBC.Simulation
{
    // Issue #68: a third strike the catcher caught was ruled uncaught when the MatchManager Owner
    // pitched. On device the Owner's own copy of its pitch flies without the avatar delay every
    // other client shows a hand pitch with, so it reaches the ground on the Owner's client before
    // the catcher, whose copy is still in the air, holds the ball. ClientSim has no such delay:
    // the contact is handed to the Owner's engine instead, OwnerGroundLead before the plate
    // crossing, as soon as the pitch crossed there. The other two plays of the rule follow
    // without it: the match's own caught strikes, and a third strike that C lets through.
    public partial class BallparkTests
    {
        [Category("Match"), ScenarioSeconds(900)] public IEnumerator F5_S1_ThirdStrike_OwnerSeesTheGroundFirst() => ThirdStrikes();

        const double OwnerGroundLead = 0.3;
        // Armed for one pitch: the Owner's ground contact is handed over when that pitch crosses.
        bool ownerGroundArmed;
        (int, int) ownerGroundAfter;   // the pitch before it: its crossing is not the one waited for
        double ownerGroundTime;

        void TickOwnerGround()
        {
            if (!ownerGroundArmed || crossingTime <= 0) return;
            var (thrower, number) = Lineage(MainBall(LocalId));
            if (number <= 0 || (thrower, number) == ownerGroundAfter) return;
            ownerGroundArmed = false;
            ownerGroundTime = crossingTime - OwnerGroundLead;
            Call(Engine(LocalId), "GroundContact", false, thrower, number, Plate.position, ownerGroundTime);
            Record("the Owner's own copy touched the ground", "-", $"pitch {thrower}#{number} at {ownerGroundTime:0.000}, crossing {crossingTime:0.000}");
        }

        IEnumerator ThirdStrikes()
        {
            using (pose = new ScenarioPose())
            {
                try
                {
                    ownerGroundArmed = false;
                    ownerGroundTime = 0;
                    yield return SetUpMatch();
                    HomeFields(true);
                    ToBench(TeamAway, a2, a3, a4);
                    yield return Up(a1);
                    yield return ReturnByUmpire("Ball to P (H1)");
                    yield return PlayBall("PLAY");

                    // A1: strike three caught, although the Owner's copy was on the ground first.
                    yield return TwoStrikes("A1");
                    ownerGroundAfter = Lineage(MainBall(LocalId));
                    ownerGroundArmed = true;
                    yield return Take("A1 pitch 3", true);
                    Assert.That(ownerGroundTime > 0, "the Owner's ground contact was handed to its engine");
                    yield return ReturnByThrow("C returns the ball to P", h2);

                    // A2: strike three passes C, who picks it up off the ground and throws to first.
                    yield return Up(a2);
                    yield return TwoStrikes("A2");
                    yield return DroppedThirdStrike("A2 pitch 3", a2, safe: false);
                }
                finally
                {
                    ownerGroundArmed = false;
                    StopRunners();
                    displayTracks = null;
                }
            }
            Finish();
        }

        IEnumerator TwoStrikes(string name)
        {
            for (int i = 1; i <= 2; i++)
            {
                yield return Take($"{name} pitch {i}", true);
                yield return ReturnByThrow("C returns the ball to P", h2);
            }
        }
    }
}
