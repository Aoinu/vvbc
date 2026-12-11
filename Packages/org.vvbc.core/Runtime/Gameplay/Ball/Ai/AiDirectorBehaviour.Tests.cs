using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// The AI director (docs/development/ai-fielders.md): the plan table's layout and motion, and the
// host's decisions from a game view and a ball state the test sets. Home (team 1) fields with
// eight AI fielders; the field is a 27.43 m diamond with home at the origin and second base on +Z.
// Runners are virtual (-1): the runner reads a player's position, which a test cannot give.
public partial class AiDirectorBehaviour
{
    private const float BaseLineForTest = 19.4f;

    private int AiOfRoleForTest(int role) { return AiPlanRules.ActorId(AiPlanRules.RoleCount + role); }
    private int RowOfRoleForTest(int role) { return _rows[role - FirstRole]; }
    private Vector3 RowToForTest(int role)
    {
        int at = (role - FirstRole) * AiPlanRules.FloatsPerRow;
        return new Vector3(_rowFloats[at + AiPlanRules.FToX], 0f, _rowFloats[at + AiPlanRules.FToZ]);
    }

    private Vector3 StationForTest(float depth, float degrees)
    {
        float a = degrees * Mathf.Deg2Rad;
        return new Vector3(depth * Mathf.Sin(a), 0f, depth * Mathf.Cos(a));
    }

    private void ResetForTest()
    {
        _started = true;
        releaseRequests = 0;
        source = null;
        bodies = null;
        hostRoot = null;
        _ground = 0f;
        _basePoints[AiPlanRules.BaseHome] = Vector3.zero;
        _basePoints[AiPlanRules.Base1] = new Vector3(BaseLineForTest, 0f, BaseLineForTest);
        _basePoints[AiPlanRules.Base2] = new Vector3(0f, 0f, 2f * BaseLineForTest);
        _basePoints[AiPlanRules.Base3] = new Vector3(-BaseLineForTest, 0f, BaseLineForTest);
        _stationPoints[AiPlanRules.RoleP] = new Vector3(0f, 0f, 18.44f);
        _stationPoints[AiPlanRules.RoleC] = new Vector3(0f, 0f, -1.6f);
        _stationPoints[AiPlanRules.Role1B] = StationForTest(33.5f, 33f);
        _stationPoints[AiPlanRules.Role2B] = StationForTest(45.7f, 14f);
        _stationPoints[AiPlanRules.Role3B] = StationForTest(35.1f, -31f);
        _stationPoints[AiPlanRules.RoleSS] = StationForTest(45.1f, -15f);
        _stationPoints[AiPlanRules.RoleLF] = StationForTest(89.9f, -27f);
        _stationPoints[AiPlanRules.RoleCF] = StationForTest(97.5f, 0f);
        _stationPoints[AiPlanRules.RoleRF] = StationForTest(89.9f, 27f);
        viewReady = true;
        viewActive = true;
        viewPractice = false;
        viewOuts = 0;
        viewRunnerCount = 0;
        for (int role = 0; role < AiPlanRules.RoleCount; role++)
            viewFielders[role] = role >= FirstRole && role <= LastRole ? AiOfRoleForTest(role) : 0;
        _ballState = AiGameSourceBehaviour.BallNone;
        _ballHolder = 0;
        _ballSerial = 1;
        _ballGrounded = false;
        _ballPosition = Vector3.zero;
        _ballVelocity = Vector3.zero;
        _path = new Vector3[AiGameSourceBehaviour.PathCapacity];
        _pathCount = 0;
        _pathGround = 0f;
    }

    // A ground ball from home at `speed` toward `toward`, losing nothing on the way.
    private void GrounderForTest(Vector3 toward, float speed)
    {
        Vector3 direction = toward.normalized;
        for (int i = 0; i < AiGameSourceBehaviour.PathCapacity; i++)
            _path[i] = direction * (speed * i * AiGameSourceBehaviour.PathStep) + new Vector3(0f, 0.04f, 0f);
        _pathCount = AiGameSourceBehaviour.PathCapacity;
        _ballState = AiGameSourceBehaviour.BallBatted;
        _ballGrounded = true;
        _ballPosition = _path[0];
        _ballVelocity = direction * speed;
        _ballSerial++;
        _reactPending = true;
    }

    // A fly from home that comes down at `landing` after `seconds`, `height` high at its top.
    private void FlyForTest(Vector3 landing, float seconds, float height)
    {
        for (int i = 0; i < AiGameSourceBehaviour.PathCapacity; i++)
        {
            float u = Mathf.Clamp01(i * AiGameSourceBehaviour.PathStep / seconds);
            _path[i] = landing * u + new Vector3(0f, 0.04f + 4f * height * u * (1f - u), 0f);
        }
        _pathCount = AiGameSourceBehaviour.PathCapacity;
        _ballState = AiGameSourceBehaviour.BallBatted;
        _ballGrounded = false;
        _ballPosition = _path[0];
        _ballVelocity = landing / seconds + new Vector3(0f, 4f * height / seconds, 0f);
        _ballSerial++;
        _reactPending = true;
    }

    private void RunnerForTest(int index, int baseIndex, bool forced)
    {
        viewRunnerPlayer[index] = -1;
        viewRunnerBase[index] = baseIndex;
        viewRunnerForced[index] = forced;
        if (viewRunnerCount <= index) viewRunnerCount = index + 1;
    }

    private void HeldByForTest(int role)
    {
        _ballState = AiGameSourceBehaviour.BallHeld;
        _ballHolder = AiOfRoleForTest(role);
        _ballSerial++;
    }

    // ---- The table ----

    [TsukimiTest]
    public void ARowPacksItsSlotKindArgAndActionFlag()
    {
        int packed = AiPlanRules.Pack(15, AiPlanRules.KindThrow, AiPlanRules.Base1, true);
        Assert.AreEqual(15, AiPlanRules.RowSlot(packed));
        Assert.AreEqual(AiPlanRules.KindThrow, AiPlanRules.RowKind(packed));
        Assert.AreEqual(AiPlanRules.Base1, AiPlanRules.RowArg(packed));
        Assert.IsTrue(AiPlanRules.RowHasAction(packed));
        Assert.IsTrue(AiPlanRules.ValidRow(packed));
        packed = AiPlanRules.Pack(0, AiPlanRules.KindStation, 0, false);
        Assert.AreEqual(0, AiPlanRules.RowSlot(packed), "slot 0 is a slot, not a free row");
        Assert.IsFalse(AiPlanRules.RowHasAction(packed));
        Assert.AreEqual(-1, AiPlanRules.RowSlot(0), "a free row");
        Assert.IsTrue(AiPlanRules.ValidRow(0));
        Assert.AreEqual(0, AiPlanRules.Pack(20, AiPlanRules.KindStation, 0, false), "no such slot");
        Assert.AreEqual(0, AiPlanRules.Pack(3, AiPlanRules.KindNone, 0, false), "no such kind");
        Assert.IsFalse(AiPlanRules.ValidRow(-5) || AiPlanRules.ValidRow(21 | (AiPlanRules.KindStation << 6)) || AiPlanRules.ValidRow(4 | (9 << 6)) || AiPlanRules.ValidRow(1 << 19));
        Assert.AreEqual(3000015, AiPlanRules.ActorId(15));
        Assert.AreEqual(15, AiPlanRules.SlotOf(3000015));
        Assert.AreEqual(-1, AiPlanRules.SlotOf(15));
        Assert.AreEqual(AiPlanRules.RoleSS, AiPlanRules.RoleOfSlot(15));
        Assert.AreEqual(1, AiPlanRules.TeamOfSlot(15));
    }

    [TsukimiTest]
    public void AnActorRunsItsSegmentWithTheRunningModelAndStopsAtItsEnd()
    {
        Assert.AreEqual(0f, AiPlanRules.Along(-1f, 20f, 8f, 6.24f, 3f), "before the start");
        Assert.AreEqual(0f, AiPlanRules.Along(1f, 0f, 8f, 6.24f, 3f), "nowhere to go");
        float one = AiPlanRules.Along(1f, 20f, 8f, 6.24f, 3f);
        Assert.IsTrue(one > 3f && one < 8f, "between the initial and the maximum speed");
        Assert.IsTrue(Mathf.Abs(one - AiPlanRules.RunDistance(1f, 8f, 6.24f, 3f)) < 0.0001f);
        Assert.AreEqual(20f, AiPlanRules.Along(30f, 20f, 8f, 6.24f, 3f), "it stops at the end");
        float time = AiPlanRules.RunTime(20f, 8f, 6.24f, 3f);
        Assert.IsTrue(Mathf.Abs(AiPlanRules.RunDistance(time, 8f, 6.24f, 3f) - 20f) < 0.01f, "the time to cover is the inverse");
        Assert.IsTrue(AiPlanRules.RunSpeed(0f, 8f, 6.24f, 3f) == 3f && AiPlanRules.RunSpeed(60f, 8f, 6.24f, 3f) > 7.99f);
        // Server times: across zero and across the wrap.
        Assert.IsTrue(System.Math.Abs(AiPlanRules.Delta(-1.5, 0.5) - 2.0) < 0.000001);
        Assert.IsTrue(System.Math.Abs(AiPlanRules.Delta(2147483.0, -2147483.0) - 1.296) < 0.001);
        Assert.IsTrue(System.Math.Abs(AiPlanRules.Add(2147483.0, 1.0) + 2147483.296) < 0.001);
    }

    [TsukimiTest]
    public void ThrowsAreSlowWhenShortAndFastWhenLong()
    {
        Assert.IsTrue(Mathf.Abs(AiPlanRules.ThrowSpeed(5f, 10f, 40f, 80f, 140f) - 80f / 3.6f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(AiPlanRules.ThrowSpeed(10f, 10f, 40f, 80f, 140f) - 80f / 3.6f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(AiPlanRules.ThrowSpeed(25f, 10f, 40f, 80f, 140f) - 110f / 3.6f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(AiPlanRules.ThrowSpeed(40f, 10f, 40f, 80f, 140f) - 140f / 3.6f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(AiPlanRules.ThrowSpeed(90f, 10f, 40f, 80f, 140f) - 140f / 3.6f) < 0.0001f);
    }

    [TsukimiTest]
    public void TheReachIsACylinderWithAHemisphereOnTop()
    {
        Assert.IsTrue(AiPlanRules.InReach(new Vector3(0.99f, 0.05f, 0f), 1f, 1.5f), "a ball on the ground at arm's length");
        Assert.IsFalse(AiPlanRules.InReach(new Vector3(1.01f, 0.05f, 0f), 1f, 1.5f));
        Assert.IsTrue(AiPlanRules.InReach(new Vector3(0.7f, 1.5f, 0.7f), 1f, 1.5f), "the cylinder's top edge");
        Assert.IsTrue(AiPlanRules.InReach(new Vector3(0f, 2.49f, 0f), 1f, 1.5f), "straight above");
        Assert.IsFalse(AiPlanRules.InReach(new Vector3(0f, 2.51f, 0f), 1f, 1.5f));
        Assert.IsFalse(AiPlanRules.InReach(new Vector3(0.8f, 2.2f, 0f), 1f, 1.5f), "outside the hemisphere");
        Assert.IsFalse(AiPlanRules.InReach(new Vector3(0f, -0.5f, 0f), 1f, 1.5f), "below the ground");
    }

    // ---- Decisions ----

    [TsukimiTest]
    public void WithNoBallInPlayEveryAiFielderStandsAtItsStation()
    {
        Mimic.Join();
        ResetForTest();
        viewFielders[AiPlanRules.Role2B] = 25;   // a player
        viewFielders[AiPlanRules.RoleLF] = 0;    // nobody
        DecideAt(100.0);
        Assert.AreEqual(1, _revision);
        for (int role = FirstRole; role <= LastRole; role++)
        {
            int packed = RowOfRoleForTest(role);
            if (role == AiPlanRules.Role2B || role == AiPlanRules.RoleLF)
            {
                Assert.AreEqual(0, packed, "no row where no AI fields");
                continue;
            }
            Assert.AreEqual(AiPlanRules.RoleCount + role, AiPlanRules.RowSlot(packed));
            Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(packed));
            Assert.IsTrue((RowToForTest(role) - _stationPoints[role]).magnitude < 0.001f);
            Assert.IsTrue((RowFeet(role - FirstRole, 100.0) - _stationPoints[role]).magnitude < 0.001f, "it appears at its station");
        }
        Assert.AreEqual(0, catchCount);
        Assert.AreEqual(-1, pitchCatchSlot);
        DecideAt(101.0);
        Assert.AreEqual(1, _revision, "the same decision writes nothing");
        // The defense changes: the other team's actors take the rows.
        for (int role = FirstRole; role <= LastRole; role++) viewFielders[role] = AiPlanRules.ActorId(role);
        DecideAt(102.0);
        Assert.AreEqual(2, _revision);
        Assert.AreEqual(AiPlanRules.RoleSS, AiPlanRules.RowSlot(RowOfRoleForTest(AiPlanRules.RoleSS)));
        // Unknown match state: nobody fields.
        viewReady = false;
        DecideAt(103.0);
        for (int r = 0; r < AiPlanRules.Rows; r++) Assert.AreEqual(0, _rows[r]);
    }

    [TsukimiTest]
    public void AGrounderIsFieldedByTheFielderWhoMeetsItFirstAndTheBasesAreCovered()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.RoleSS, GetChaseRole());
        Assert.AreEqual(AiPlanRules.KindField, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
        Assert.IsTrue(System.Math.Abs(AiPlanRules.Delta(110.0, _rowStart[AiPlanRules.RoleSS - FirstRole]) - reactionSeconds) < 0.0001, "it starts after the reaction time");
        // It charges: the meeting point is on the path, in front of its station.
        Vector3 meet = RowToForTest(AiPlanRules.RoleSS);
        Assert.IsTrue(meet.magnitude < _stationPoints[AiPlanRules.RoleSS].magnitude - 1f, "in front of the station");
        Assert.IsTrue(Vector3.Cross(meet.normalized, _stationPoints[AiPlanRules.RoleSS].normalized).magnitude < 0.01f, "on the ball's line");
        // The ball is on the left side: 2B takes second, 3B third, 1B first, C home.
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role1B)));
        Assert.AreEqual(AiPlanRules.Base1, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role1B)));
        Assert.IsTrue((RowToForTest(AiPlanRules.Role1B) - _basePoints[AiPlanRules.Base1]).magnitude < 0.001f);
        Assert.AreEqual(AiPlanRules.Base2, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role2B)));
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role2B)));
        Assert.AreEqual(AiPlanRules.Base3, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role3B)));
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)));
        Assert.AreEqual(AiPlanRules.BaseHome, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.RoleC)));
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleCF)), "the outfield stays");
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleRF)));
        // The same ball planned again a moment later: nothing to send.
        int revision = _revision;
        DecideAt(110.1);
        Assert.AreEqual(AiPlanRules.RoleSS, GetChaseRole());
        Assert.AreEqual(revision, _revision, "a plan within its tolerance is kept");
    }

    [TsukimiTest]
    public void AFlySeveralFieldersCanGetUnderIsTakenByTheNearest()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        // A high fly to the shortstop: the pitcher, 2B and 3B would get under it in time as well.
        FlyForTest(_stationPoints[AiPlanRules.RoleSS], 5f, 25f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.RoleSS, GetChaseRole(), "the fielder nearest to where it comes down");
        Assert.AreEqual(AiPlanRules.KindField, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
        Assert.AreNotEqual(AiPlanRules.KindField, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role2B)));
        // Between two fielders, a little to the second baseman's side: the second baseman.
        ResetForTest();
        DecideAt(100.0);
        FlyForTest(_stationPoints[AiPlanRules.RoleSS] * 0.4f + _stationPoints[AiPlanRules.Role2B] * 0.6f, 5f, 25f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.Role2B, GetChaseRole());
    }

    [TsukimiTest]
    public void AGrounderToTheRightSideMakesTheShortstopCoverSecond()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.Role2B], 25f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.Role2B, GetChaseRole());
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
        Assert.AreEqual(AiPlanRules.Base2, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.RoleSS)));
        Assert.AreEqual(AiPlanRules.Base3, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role3B)));
        // The first baseman fields one hit at him: the second baseman takes first.
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.Role1B], 20f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.Role1B, GetChaseRole());
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role2B)));
        Assert.AreEqual(AiPlanRules.Base1, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role2B)));
        Assert.AreEqual(AiPlanRules.Base2, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.RoleSS)));
    }

    [TsukimiTest]
    public void TheHolderThrowsToFirstForTheForceAfterTheTransferTime()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        HeldByForTest(AiPlanRules.RoleSS);
        DecideAt(111.5);
        Assert.AreEqual(AiPlanRules.RoleCount + AiPlanRules.RoleSS, GetHolderSlot());
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind());
        Assert.AreEqual(AiPlanRules.Base1, GetOptionArg());
        int packed = RowOfRoleForTest(AiPlanRules.RoleSS);
        Assert.AreEqual(AiPlanRules.KindThrow, AiPlanRules.RowKind(packed));
        Assert.AreEqual(AiPlanRules.Base1, AiPlanRules.RowArg(packed));
        Assert.IsTrue(AiPlanRules.RowHasAction(packed));
        Assert.IsTrue(Mathf.Abs(GetRowFloat(AiPlanRules.RoleSS - FirstRole, AiPlanRules.FActionDelay) - transferSeconds) < 0.0001f, "the release time is in the plan");
        Assert.AreEqual(0, releaseRequests, "not yet");
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role1B)), "first base stays covered");
        int revision = _revision;
        DecideAt(111.9);
        Assert.AreEqual(0, releaseRequests);
        Assert.AreEqual(revision, _revision, "waiting changes nothing");
        DecideAt(112.31);
        Assert.AreEqual(1, releaseRequests, "released once the transfer time has passed");
        Assert.IsFalse(_execDrop);
        Assert.AreEqual(AiPlanRules.RoleCount + AiPlanRules.RoleSS, _execSlot);
        Assert.IsTrue((_execTarget - (_basePoints[AiPlanRules.Base1] + Vector3.up * throwHeight)).magnitude < 0.001f, "at the base, chest high");
    }

    [TsukimiTest]
    public void TheLeadForcedRunnerIsPlayedFirstAndWithTwoOutsTheSurestOut()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        // Runners at home (the batter) and on first, both forced. The first baseman holds the
        // ball three metres from his bag.
        RunnerForTest(0, 0, true);
        RunnerForTest(1, 1, true);
        GrounderForTest(_basePoints[AiPlanRules.Base1], 12f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.Role1B, GetChaseRole());
        HeldByForTest(AiPlanRules.Role1B);
        DecideAt(113.0);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind(), "the lead runner: to second");
        Assert.AreEqual(AiPlanRules.Base2, GetOptionArg());
        viewOuts = 2;
        DecideAt(113.1);
        Assert.AreEqual(AiPlanRules.KindCarry, GetOptionKind(), "two outs: the surest, his own bag");
        Assert.AreEqual(AiPlanRules.Base1, GetOptionArg());
        int packed = RowOfRoleForTest(AiPlanRules.Role1B);
        Assert.AreEqual(AiPlanRules.KindCarry, AiPlanRules.RowKind(packed));
        Assert.IsTrue((RowToForTest(AiPlanRules.Role1B) - _basePoints[AiPlanRules.Base1]).magnitude < 0.001f, "he runs to the bag with the ball");
        Assert.AreEqual(0, releaseRequests);
    }

    [TsukimiTest]
    public void WithNoPlayLeftTheBallIsDroppedForTheMachineOrKeptForThePitcher()
    {
        Mimic.Join();
        ResetForTest();
        viewPractice = true;
        DecideAt(100.0);
        // The catcher caught a pitch; nobody runs.
        HeldByForTest(AiPlanRules.RoleC);
        DecideAt(101.0);
        Assert.AreEqual(AiPlanRules.KindHold, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)));
        Assert.AreEqual(0, releaseRequests);
        DecideAt(101.0 + returnSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests, "given back within the return time");
        Assert.IsTrue(_execDrop, "practice without a pitcher on the mound: dropped where it is");
        Assert.AreEqual(AiPlanRules.RoleCount + AiPlanRules.RoleC, _execSlot);
        // A match with nobody registered as the pitcher: the same.
        ResetForTest();
        DecideAt(100.0);
        HeldByForTest(AiPlanRules.RoleCF);
        DecideAt(101.0);
        DecideAt(102.0);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsTrue(_execDrop);
    }

    [TsukimiTest]
    public void AnActorThatNoLongerFieldsLetsTheBallGo()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        // Away's shortstop still holds the ball while Home fields.
        _ballState = AiGameSourceBehaviour.BallHeld;
        _ballHolder = AiPlanRules.ActorId(AiPlanRules.RoleSS);
        _ballPosition = new Vector3(4f, 1f, 30f);
        DecideAt(101.0);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsTrue(_execDrop);
        Assert.AreEqual(AiPlanRules.RoleSS, _execSlot);
        Assert.AreEqual(-1, GetHolderSlot());
    }

    [TsukimiTest]
    public void OnlyTheHostDecidesAndEveryClientReceivesThePlan()
    {
        VRCPlayerApi host = Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        int revision = _revision;
        int row = RowOfRoleForTest(AiPlanRules.RoleSS);
        double start = _rowStart[AiPlanRules.RoleSS - FirstRole];
        Vector3 to = RowToForTest(AiPlanRules.RoleSS);
        Mimic.Deliver();
        VRCPlayerApi other = Mimic.Join();
        Mimic.Become(other);
        Assert.IsFalse(IsHost());
        Assert.AreEqual(revision, GetRevision(), "a late joiner has the plan");
        Assert.AreEqual(row, RowOfRoleForTest(AiPlanRules.RoleSS));
        Assert.AreEqual(start, GetRowStart(AiPlanRules.RoleSS - FirstRole));
        Assert.IsTrue((RowToForTest(AiPlanRules.RoleSS) - to).magnitude < 0.0001f);
        Assert.AreEqual(0, catchCount, "nobody but the host catches for the AI");
        Assert.IsTrue(RowsSane());
        _rows[3] = 1 << 19;
        Assert.IsFalse(RowsSane(), "a broken table is not applied");
    }

    // ---- Base contacts ----

    [TsukimiTest]
    public void ACoveringActorTouchesItsBaseFromItsArrivalUntilItLeaves()
    {
        Mimic.Join();
        ResetForTest();
        for (int i = 0; i < ContactCapacity; i++) contactActor[i] = 0;
        DecideAt(100.0);
        int first = AiOfRoleForTest(AiPlanRules.Role1B);
        for (int b = 0; b < AiPlanRules.BaseCount; b++)
            for (int role = FirstRole; role <= LastRole; role++)
                Assert.IsFalse(ContactAt(AiOfRoleForTest(role), b, 105.0), "nobody stands on a bag at their station");
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        int row = AiPlanRules.Role1B - FirstRole;
        double start = GetRowStart(row);
        float distance = (_basePoints[AiPlanRules.Base1] - _stationPoints[AiPlanRules.Role1B]).magnitude;
        float speed = GetRowFloat(row, AiPlanRules.FStartSpeed);
        double arrive = AiPlanRules.Add(start, AiPlanRules.RunTime(distance, maximumSpeed, acceleration, speed));
        double reach = AiPlanRules.Add(start, AiPlanRules.RunTime(distance - baseTouchRadius, maximumSpeed, acceleration, speed));
        Assert.IsFalse(ContactAt(first, AiPlanRules.Base1, 110.0));
        Assert.IsFalse(ContactAt(first, AiPlanRules.Base1, AiPlanRules.Add(reach, -0.02)), "just short of the bag");
        Assert.IsTrue(ContactAt(first, AiPlanRules.Base1, AiPlanRules.Add(reach, 0.02)), "its feet reach the bag");
        Assert.IsTrue(ContactAt(first, AiPlanRules.Base1, AiPlanRules.Add(arrive, 30.0)), "and stay");
        Assert.IsFalse(ContactAt(first, AiPlanRules.Base2, AiPlanRules.Add(arrive, 1.0)) || ContactAt(AiOfRoleForTest(AiPlanRules.RoleSS), AiPlanRules.Base1, AiPlanRules.Add(arrive, 1.0)));
        // The shortstop holds the ball: first base stays covered, the contact goes on unbroken.
        HeldByForTest(AiPlanRules.RoleSS);
        double held = AiPlanRules.Add(arrive, 0.5);
        DecideAt(held);
        Assert.IsTrue(ContactAt(first, AiPlanRules.Base1, AiPlanRules.Add(reach, 0.02)) && ContactAt(first, AiPlanRules.Base1, AiPlanRules.Add(held, 5.0)));
        // The play is over: back to the station. The past contact stays, the bag is left at once.
        _ballState = AiGameSourceBehaviour.BallNone;
        _ballHolder = 0;
        viewRunnerCount = 0;
        double over = AiPlanRules.Add(held, 4.0);
        DecideAt(over);
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role1B)));
        Assert.IsTrue(ContactAt(first, AiPlanRules.Base1, AiPlanRules.Add(over, -1.0)), "what was stays");
        Assert.IsTrue(ContactAt(first, AiPlanRules.Base1, AiPlanRules.Add(over, 0.01)), "still on it at the first step");
        Assert.IsFalse(ContactAt(first, AiPlanRules.Base1, AiPlanRules.Add(over, 1.0)), "gone a second later");
    }

    [TsukimiTest]
    public void APlanReplacedBeforeItsContactBeganTakesTheContactWithIt()
    {
        Mimic.Join();
        ResetForTest();
        for (int i = 0; i < ContactCapacity; i++) contactActor[i] = 0;
        DecideAt(100.0);
        int first = AiOfRoleForTest(AiPlanRules.Role1B);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        Assert.IsTrue(ContactAt(first, AiPlanRules.Base1, 130.0), "planned to cover");
        // The ball is dead a moment later: everybody goes back.
        _ballState = AiGameSourceBehaviour.BallNone;
        viewRunnerCount = 0;
        DecideAt(110.4);
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role1B)));
        Assert.IsFalse(ContactAt(first, AiPlanRules.Base1, 130.0), "it never got there");
        Assert.IsFalse(ContactAt(first, AiPlanRules.Base1, 112.0));
    }
}
