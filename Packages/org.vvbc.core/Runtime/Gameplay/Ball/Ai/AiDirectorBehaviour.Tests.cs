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
        _stationPoints[AiPlanRules.RoleC] = new Vector3(0f, 0f, -2.44f);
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
        for (int i = 0; i < 4; i++) viewRunnerSpeedFactor[i] = 1f;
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
        for (int role = 0; role < AiPlanRules.RoleCount; role++) _fielderHere[role] = false;
        for (int i = 0; i < 4; i++) _runnerHere[i] = false;
        _holderSlot = -1;
        _chaseRole = -1;
        _throwSerial = -1;
        _thrown = false;
        _throwRole = -1;
        _ignoreSerial = -1;
        _looseSlow = false;
        _reacting = false;
        _reactPending = false;
        _returnReady = false;
        _noContact = false;
        _lastState = AiGameSourceBehaviour.BallNone;
        _battedKnown = false;
        _batterHere = false;
        for (int r = 0; r < AiPlanRules.Rows; r++) _sentKnown[r] = false;
        _releasedNow = false;
        ClearAttempts();
        attemptRange = 3f;
        _yieldRole = -1;
        _yieldSerial = -1;
        _takenSerial = -1;
        _notedSerial = -1;
        _chaseNote = "";
    }

    // A ground ball from home toward `degrees` (0 = second base, negative = the third base
    // side) at a steady `speed` that stops `carry` metres out.
    private void HardGrounderForTest(float degrees, float speed, float carry)
    {
        Vector3 direction = StationForTest(1f, degrees);
        for (int i = 0; i < AiGameSourceBehaviour.PathCapacity; i++)
            _path[i] = direction * Mathf.Min(speed * i * AiGameSourceBehaviour.PathStep, carry) + new Vector3(0f, 0.04f, 0f);
        _pathCount = AiGameSourceBehaviour.PathCapacity;
        _ballState = AiGameSourceBehaviour.BallBatted;
        _ballGrounded = true;
        _ballPosition = _path[0];
        _ballVelocity = direction * speed;
        _ballSerial++;
        _reactPending = true;
    }

    // The same flight `seconds` later.
    private void AdvancePathForTest(float seconds)
    {
        int shift = Mathf.RoundToInt(seconds / AiGameSourceBehaviour.PathStep);
        int last = AiGameSourceBehaviour.PathCapacity - 1;
        for (int i = 0; i <= last; i++) _path[i] = _path[Mathf.Min(i + shift, last)];
        _ballPosition = _path[0];
    }

    // A player of the defense in `role`, standing at `at` (what ReadPlayers would have read).
    private void PlayerFielderForTest(int role, int id, Vector3 at)
    {
        viewFielders[role] = id;
        _fielderHere[role] = true;
        _fielderAt[role] = at;
    }

    // A player runner of base `baseIndex`, standing at `at`.
    private void PlayerRunnerForTest(int index, int id, int baseIndex, bool forced, Vector3 at)
    {
        viewRunnerPlayer[index] = id;
        viewRunnerBase[index] = baseIndex;
        viewRunnerForced[index] = forced;
        if (viewRunnerCount <= index) viewRunnerCount = index + 1;
        _runnerHere[index] = true;
        _runnerAt[index] = at;
    }

    // A ball in the air along the line from home through `toward`, `height` high up to `carry`
    // metres from home and on the ground five metres further on, where it stays.
    private void LinerForTest(Vector3 toward, float speed, float height, float carry)
    {
        Vector3 direction = toward.normalized;
        for (int i = 0; i < AiGameSourceBehaviour.PathCapacity; i++)
        {
            float along = Mathf.Min(speed * i * AiGameSourceBehaviour.PathStep, carry + 5f);
            _path[i] = direction * along + new Vector3(0f, along >= carry + 5f ? 0.04f : height, 0f);
        }
        _pathCount = AiGameSourceBehaviour.PathCapacity;
        _ballState = AiGameSourceBehaviour.BallBatted;
        _ballGrounded = false;
        _ballPosition = _path[0];
        _ballVelocity = direction * speed;
        _ballSerial++;
        _reactPending = true;
    }

    // The ball lies still at `at`.
    private void BallAtRestForTest(Vector3 at)
    {
        for (int i = 0; i < AiGameSourceBehaviour.PathCapacity; i++) _path[i] = new Vector3(at.x, 0.04f, at.z);
        _pathCount = AiGameSourceBehaviour.PathCapacity;
        _ballGrounded = true;
        _ballPosition = _path[0];
        _ballVelocity = Vector3.zero;
    }

    private int CoverOfBaseForTest(int baseIndex)
    {
        for (int role = FirstRole; role <= LastRole; role++)
        {
            int packed = RowOfRoleForTest(role);
            if (AiPlanRules.RowKind(packed) == AiPlanRules.KindCover && AiPlanRules.RowArg(packed) == baseIndex) return role;
        }
        return -1;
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

    // A throw released at `from` that passes `target` chest high at `speed`, by `thrower` (a
    // role, or -1 for a player), and comes down 20 m behind the target.
    private void ThrowForTest(Vector3 from, Vector3 target, float speed, int thrower, double now)
    {
        Vector3 direction = target - from;
        direction.y = 0f;
        float distance = direction.magnitude;
        direction = direction.normalized;
        for (int i = 0; i < AiGameSourceBehaviour.PathCapacity; i++)
        {
            float along = Mathf.Min(speed * i * AiGameSourceBehaviour.PathStep, distance + 20f);
            float height = along <= distance ? 1.5f : Mathf.Max(0.04f, 1.5f * (1f - (along - distance) / 20f));
            _path[i] = new Vector3(from.x, 0f, from.z) + direction * along + new Vector3(0f, height, 0f);
        }
        _pathCount = AiGameSourceBehaviour.PathCapacity;
        _ballState = AiGameSourceBehaviour.BallLoose;
        _ballGrounded = false;
        _ballPosition = _path[0];
        _ballVelocity = direction * speed;
        _ballSerial++;
        _lastThrower = thrower >= 0 ? AiPlanRules.RoleCount + thrower : -1;
        _lastThrowAt = now;
    }

    private int FieldingCountForTest()
    {
        int count = 0;
        for (int role = FirstRole; role <= LastRole; role++)
            if (AiPlanRules.RowKind(RowOfRoleForTest(role)) == AiPlanRules.KindField) count++;
        return count;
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
        Assert.IsFalse(AiPlanRules.ValidRow(-5) || AiPlanRules.ValidRow(21 | (AiPlanRules.KindStation << 6)) || AiPlanRules.ValidRow(4 | (AiPlanRules.KindCount << 6)) || AiPlanRules.ValidRow(1 << 19));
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
        Assert.IsTrue(AiPlanRules.LeavingReach(new Vector3(0.3f, 0.8f, 0.7f), new Vector3(20f, 0f, 5f), 1f, 1.5f));
        Assert.IsTrue(AiPlanRules.LeavingReach(new Vector3(0.3f, 0.8f, 0.7f), new Vector3(1f, -4f, 0f), 1f, 1.5f), "down and out, below the shoulder");
        Assert.IsFalse(AiPlanRules.LeavingReach(new Vector3(0.3f, 0.8f, 0.7f), new Vector3(0f, 2f, -30f), 1f, 1.5f), "into the body, below the shoulder");
        Assert.IsTrue(AiPlanRules.LeavingReach(new Vector3(0f, 2f, 0.1f), new Vector3(0f, 10f, -1f), 1f, 1.5f), "up from above the shoulder");
        Assert.IsFalse(AiPlanRules.LeavingReach(new Vector3(1.2f, 0.8f, 0f), new Vector3(20f, 0f, 0f), 1f, 1.5f), "out of reach from the start");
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
        // The ball is on the left side: 2B takes second, 3B third, 1B first. Nobody can score:
        // the catcher stays behind the plate (#28).
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role1B)));
        Assert.AreEqual(AiPlanRules.Base1, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role1B)));
        Assert.IsTrue((RowToForTest(AiPlanRules.Role1B) - _basePoints[AiPlanRules.Base1]).magnitude < 0.001f);
        Assert.AreEqual(AiPlanRules.Base2, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role2B)));
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role2B)));
        Assert.AreEqual(AiPlanRules.Base3, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role3B)));
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)));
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

    // ---- A fielder on the run, liners, players of the defense, covers ----

    [TsukimiTest]
    public void AFielderOnTheRunTurnsFromWhereItIsWithTheSpeedItHas()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        int ss = AiPlanRules.RoleSS - FirstRole;
        int first = AiPlanRules.Role1B - FirstRole;
        Vector3 oldTo = RowToForTest(AiPlanRules.RoleSS);
        double firstStart = GetRowStart(first);
        int firstRow = GetRow(first);
        Assert.IsTrue(Mathf.Abs((float)AiPlanRules.Delta(110.0, GetRowStart(ss)) - reactionSeconds) < 0.0001f, "the first step comes after the reaction time");
        // The ball takes a hop three metres to the side while the shortstop is on the run.
        Vector3 side = new Vector3(3f, 0f, 0f);
        for (int i = 0; i < AiGameSourceBehaviour.PathCapacity; i++) _path[i] += side;
        Vector3 feet = RowFeet(ss, 110.9);
        float running = AiPlanRules.RunSpeed(0.9f - reactionSeconds, maximumSpeed, acceleration, GetRowFloat(ss, AiPlanRules.FStartSpeed));
        int revision = _revision;
        DecideAt(110.9);
        Assert.AreEqual(AiPlanRules.RoleSS, GetChaseRole(), "the same fielder goes on");
        Assert.AreEqual(revision + 1, _revision);
        Assert.IsTrue((RowToForTest(AiPlanRules.RoleSS) - oldTo).magnitude > 0.75f, "to the new meeting point");
        Assert.IsTrue(Mathf.Abs(GetRowFloat(ss, AiPlanRules.FFromX) - feet.x) < 0.001f && Mathf.Abs(GetRowFloat(ss, AiPlanRules.FFromZ) - feet.z) < 0.001f, "from where it is");
        Assert.IsTrue((RowFeet(ss, 110.9) - feet).magnitude < 0.001f, "no jump");
        Assert.AreEqual(110.9, GetRowStart(ss), "at once: it is already running");
        float speed = GetRowFloat(ss, AiPlanRules.FStartSpeed);
        Assert.IsTrue(speed >= initialSpeed && speed <= running + 0.001f, "with no more than the speed it had");
        Assert.AreEqual(firstRow, GetRow(first), "a fielder whose task did not change keeps its plan");
        Assert.AreEqual(firstStart, GetRowStart(first));
    }

    [TsukimiTest]
    public void ALinerAtAFielderIsItsBallAndOneOverItsHeadIsNot()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        // Chest high through the shortstop's station.
        LinerForTest(_stationPoints[AiPlanRules.RoleSS], 35f, 1.2f, 80f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.RoleSS, GetChaseRole());
        Assert.AreEqual(AiPlanRules.KindField, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
        Assert.IsTrue((RowToForTest(AiPlanRules.RoleSS) - _stationPoints[AiPlanRules.RoleSS]).magnitude < 6f, "met close to where it stands");
        Assert.AreEqual(1, FieldingCountForTest());
        // Five metres up over the infield, down in left field.
        ResetForTest();
        DecideAt(120.0);
        LinerForTest(_stationPoints[AiPlanRules.RoleSS], 35f, 5f, 80f);
        DecideAt(130.0);
        Assert.AreEqual(AiPlanRules.RoleLF, GetChaseRole(), "out of the infielders' reach all the way");
        Assert.IsTrue(RowToForTest(AiPlanRules.RoleLF).magnitude > 80f, "taken where it comes down");
        Assert.AreNotEqual(AiPlanRules.KindField, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
    }

    [TsukimiTest]
    public void APlayerWhoGetsThereNoLaterTakesTheBallUntilItHasLainStill()
    {
        Mimic.Join();
        ResetForTest();
        PlayerFielderForTest(AiPlanRules.RoleSS, 25, _stationPoints[AiPlanRules.RoleSS]);
        DecideAt(100.0);
        Assert.AreEqual(0, RowOfRoleForTest(AiPlanRules.RoleSS), "a player's role has no AI");
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        Assert.AreEqual(-1, GetChaseRole(), "the player's ball");
        Assert.AreEqual(0, FieldingCountForTest());
        Assert.AreEqual(AiPlanRules.Role1B, CoverOfBaseForTest(AiPlanRules.Base1), "the bases are covered all the same");
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base2));
        // The player lets it through; it stops in shallow left and nobody picks it up.
        BallAtRestForTest(new Vector3(-15f, 0f, 52f));
        DecideAt(115.0);
        Assert.AreEqual(-1, GetChaseRole(), "the player is nearer: waited for");
        DecideAt(117.5);
        Assert.AreEqual(-1, GetChaseRole());
        DecideAt(118.2);
        Assert.IsTrue(GetChaseRole() >= FirstRole, "nobody came for three seconds: an AI fetches it");
        Assert.AreEqual(1, FieldingCountForTest());
        Assert.IsTrue((RowToForTest(GetChaseRole()) - new Vector3(-15f, 0f, 52f)).magnitude < 0.001f);
    }

    [TsukimiTest]
    public void APlayersBaseIsLeftToThemAndABaseWithoutItsFielderIsTakenOver()
    {
        Mimic.Join();
        ResetForTest();
        // A player (somewhere) is the first baseman.
        viewFielders[AiPlanRules.Role1B] = 22;
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.RoleSS, GetChaseRole());
        Assert.AreEqual(-1, CoverOfBaseForTest(AiPlanRules.Base1), "first base is the player's");
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base2));
        Assert.AreEqual(AiPlanRules.Role3B, CoverOfBaseForTest(AiPlanRules.Base3));
        Assert.AreEqual(-1, CoverOfBaseForTest(AiPlanRules.BaseHome), "nobody can score: the catcher stays");
        // Nobody plays third: a fly to left sends the shortstop there.
        ResetForTest();
        viewFielders[AiPlanRules.Role3B] = 0;
        DecideAt(120.0);
        FlyForTest(_stationPoints[AiPlanRules.RoleLF], 4f, 20f);
        DecideAt(130.0);
        Assert.AreEqual(AiPlanRules.RoleLF, GetChaseRole());
        Assert.AreEqual(AiPlanRules.Role1B, CoverOfBaseForTest(AiPlanRules.Base1));
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base2));
        Assert.AreEqual(AiPlanRules.RoleSS, CoverOfBaseForTest(AiPlanRules.Base3), "the base without its own fielder");
        // The first baseman fields a ball himself: the second baseman takes his bag.
        ResetForTest();
        DecideAt(140.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_basePoints[AiPlanRules.Base1], 12f);
        DecideAt(150.0);
        Assert.AreEqual(AiPlanRules.Role1B, GetChaseRole());
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base1));
        Assert.AreEqual(AiPlanRules.RoleSS, CoverOfBaseForTest(AiPlanRules.Base2));
    }

    [TsukimiTest]
    public void ARunnerOffTheirBaseIsThrownAheadOfAndOneOnItIsNot()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        // A player runner of first, not forced, six metres toward second. The centre fielder has the ball.
        Vector3 toSecond = (_basePoints[AiPlanRules.Base2] - _basePoints[AiPlanRules.Base1]).normalized;
        PlayerRunnerForTest(0, 31, AiPlanRules.Base1, false, _basePoints[AiPlanRules.Base1] + toSecond * 6f);
        HeldByForTest(AiPlanRules.RoleCF);
        DecideAt(101.0);
        Assert.IsTrue(CoverOfBaseForTest(AiPlanRules.Base2) >= 0, "a runner on the move: the bases are covered");
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind());
        Assert.AreEqual(AiPlanRules.Base2, GetOptionArg(), "the base ahead of the runner");
        int packed = RowOfRoleForTest(AiPlanRules.RoleCF);
        Assert.AreEqual(AiPlanRules.KindThrow, AiPlanRules.RowKind(packed));
        Assert.IsTrue(AiPlanRules.RowHasAction(packed));
        Assert.AreEqual(0, releaseRequests);
        // The runner is back on the bag: there is no play.
        _runnerAt[0] = _basePoints[AiPlanRules.Base1];
        DecideAt(101.2);
        Assert.AreEqual(OptionDrop, GetOptionKind(), "nobody pitches: for the machine");
        Assert.AreEqual(AiPlanRules.KindHold, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleCF)));
    }

    [TsukimiTest]
    public void TheBallGoesBackToAPitcherOnTheMoundAndWaitsForOneWhoIsAway()
    {
        Mimic.Join();
        ResetForTest();
        Vector3 pitcher = _stationPoints[AiPlanRules.RoleP] + new Vector3(0.5f, 0f, 0f);
        PlayerFielderForTest(AiPlanRules.RoleP, 21, pitcher);
        DecideAt(100.0);
        // The catcher caught a pitch.
        HeldByForTest(AiPlanRules.RoleC);
        DecideAt(101.0);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind());
        Assert.AreEqual(AiPlanRules.ThrowToPitcher, GetOptionArg());
        int packed = RowOfRoleForTest(AiPlanRules.RoleC);
        Assert.AreEqual(AiPlanRules.KindThrow, AiPlanRules.RowKind(packed));
        Assert.AreEqual(AiPlanRules.ThrowToPitcher, AiPlanRules.RowArg(packed));
        Assert.IsTrue(Mathf.Abs(GetRowFloat(AiPlanRules.RoleC - FirstRole, AiPlanRules.FActionDelay) - playReturnSeconds) < 0.0001f, "a match: after the play return time, not the transfer time");
        Assert.AreEqual(0, releaseRequests);
        DecideAt(101.0 + playReturnSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsFalse(_execDrop, "thrown");
        Assert.IsTrue((_execTarget - (pitcher + Vector3.up * returnThrowHeight)).magnitude < 0.001f, "at the pitcher, where they stand");
        // The pitcher is away from the mound: the ball is kept for them.
        ResetForTest();
        PlayerFielderForTest(AiPlanRules.RoleP, 21, new Vector3(30f, 0f, 0f));
        DecideAt(110.0);
        HeldByForTest(AiPlanRules.RoleC);
        DecideAt(111.0);
        DecideAt(116.0);
        Assert.AreEqual(0, releaseRequests);
        Assert.AreEqual(AiPlanRules.KindHold, GetOptionKind());
        Assert.AreEqual(AiPlanRules.KindHold, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)));
        // They come back: thrown the play return time after that, not at once (#36).
        _fielderAt[AiPlanRules.RoleP] = pitcher;
        DecideAt(116.5);
        Assert.AreEqual(0, releaseRequests);
        Assert.AreEqual(AiPlanRules.KindThrow, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)));
        DecideAt(116.5 + playReturnSeconds - 0.1);
        Assert.AreEqual(0, releaseRequests);
        DecideAt(116.5 + playReturnSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsFalse(_execDrop);
        // Practice: a player on the mound gets the ball thrown, one away from it does not wait.
        ResetForTest();
        viewPractice = true;
        PlayerFielderForTest(AiPlanRules.RoleP, 21, pitcher);
        DecideAt(120.0);
        HeldByForTest(AiPlanRules.RoleLF);
        DecideAt(121.0);
        DecideAt(121.0 + returnSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsFalse(_execDrop);
        Assert.IsTrue((_execTarget - (pitcher + Vector3.up * returnThrowHeight)).magnitude < 0.001f);
        ResetForTest();
        viewPractice = true;
        PlayerFielderForTest(AiPlanRules.RoleP, 21, new Vector3(30f, 0f, 0f));
        DecideAt(130.0);
        HeldByForTest(AiPlanRules.RoleLF);
        DecideAt(131.0);
        DecideAt(131.0 + returnSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsTrue(_execDrop, "practice goes on: dropped for the machine");
    }

    [TsukimiTest]
    public void APitchIsOfferedToNoFielderAndWithoutABodyNotToTheCatcherEither()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        _ballState = AiGameSourceBehaviour.BallPitch;
        _ballSerial++;
        int revision = _revision;
        DecideAt(101.0);
        Assert.AreEqual(-1, GetChaseRole(), "nobody goes for a pitch");
        Assert.AreEqual(0, catchCount);
        Assert.AreEqual(-1, pitchCatchSlot, "no catcher body in this scene");
        Assert.AreEqual(revision, _revision, "everybody stays at their station");
    }

    // ---- A ball through the infield ----

    [TsukimiTest]
    public void AGrounderThroughTheHoleDrawsTheInfielderOnEachSideAndAnOutfielderTakesIt()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        // Between third and short, 5.5 m from each: too fast for either (36 m/s: with the AI's
        // reaction time of 0.45 s the third baseman is 2.8 m short, within the attempt range).
        HardGrounderForTest(-22f, 36f, 95f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.RoleLF, GetChaseRole(), "the ball is the left fielder's");
        Assert.AreEqual(AiPlanRules.KindField, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)), "the shortstop goes for it all the same");
        Assert.AreEqual(AiPlanRules.KindField, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role3B)), "and so does the third baseman");
        Assert.AreEqual(3, FieldingCountForTest(), "one on each side, no more");
        Vector3 line = StationForTest(1f, -22f);
        Vector3 to = RowToForTest(AiPlanRules.RoleSS);
        Assert.IsTrue(Mathf.Abs(to.x * line.z - to.z * line.x) < 0.01f, "to a point of the ball's path");
        Assert.IsTrue((to - _stationPoints[AiPlanRules.RoleSS]).magnitude < 6.5f, "the nearest one");
        to = RowToForTest(AiPlanRules.Role3B);
        Assert.IsTrue(Mathf.Abs(to.x * line.z - to.z * line.x) < 0.01f && (to - _stationPoints[AiPlanRules.Role3B]).magnitude < 6.5f);
        Assert.IsTrue(Mathf.Abs((float)AiPlanRules.Delta(110.0, GetRowStart(AiPlanRules.RoleSS - FirstRole)) - reactionSeconds) < 0.0001f, "after the reaction time");
        Assert.AreEqual(AiPlanRules.Role1B, CoverOfBaseForTest(AiPlanRules.Base1));
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base2));
        Assert.AreEqual(-1, CoverOfBaseForTest(AiPlanRules.BaseHome), "nobody can score: the catcher stays");
        int second = RowOfRoleForTest(AiPlanRules.Role2B);
        double secondStart = GetRowStart(AiPlanRules.Role2B - FirstRole);
        // A moment later nothing changed: they are still on their way.
        AdvancePathForTest(0.3f);
        DecideAt(110.3);
        Assert.AreEqual(3, FieldingCountForTest());
        // The ball is through: they give it up and the open base is taken; nobody swaps.
        AdvancePathForTest(1.2f);
        DecideAt(111.5);
        Assert.AreEqual(AiPlanRules.RoleLF, GetChaseRole());
        Assert.AreEqual(1, FieldingCountForTest(), "only the left fielder now");
        Assert.AreEqual(AiPlanRules.Role3B, CoverOfBaseForTest(AiPlanRules.Base3), "third base is covered again");
        Assert.AreEqual(AiPlanRules.KindRelay, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)), "no base is open for the shortstop: it goes out for the relay");
        Assert.AreEqual(second, RowOfRoleForTest(AiPlanRules.Role2B), "second base keeps its fielder");
        Assert.AreEqual(secondStart, GetRowStart(AiPlanRules.Role2B - FirstRole));
        Assert.AreEqual(AiPlanRules.Role1B, CoverOfBaseForTest(AiPlanRules.Base1));
        // Once is enough: the ball rolling on draws nobody again.
        AdvancePathForTest(0.3f);
        DecideAt(111.8);
        Assert.AreEqual(1, FieldingCountForTest());
    }

    [TsukimiTest]
    public void ABallTooFarAwayOrOverTheInfieldDrawsNobody()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        // The same hole with the attempts switched off.
        attemptRange = 0f;
        HardGrounderForTest(-22f, 38f, 95f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.RoleLF, GetChaseRole());
        Assert.AreEqual(1, FieldingCountForTest(), "nobody tries");
        Assert.AreEqual(AiPlanRules.Role3B, CoverOfBaseForTest(AiPlanRules.Base3), "they cover at once");
        // Too fast to get near.
        ResetForTest();
        DecideAt(120.0);
        HardGrounderForTest(-22f, 70f, 95f);
        DecideAt(130.0);
        Assert.AreEqual(1, FieldingCountForTest());
        // A fly over the infield to left.
        ResetForTest();
        DecideAt(140.0);
        FlyForTest(_stationPoints[AiPlanRules.RoleLF], 4f, 20f);
        DecideAt(150.0);
        Assert.AreEqual(AiPlanRules.RoleLF, GetChaseRole());
        Assert.AreEqual(1, FieldingCountForTest(), "nobody steps under a fly that is not theirs");
        // A liner over their heads.
        ResetForTest();
        DecideAt(160.0);
        LinerForTest(StationForTest(1f, -22f), 38f, 5f, 80f);
        DecideAt(170.0);
        Assert.AreEqual(1, FieldingCountForTest());
    }

    [TsukimiTest]
    public void TheBaseOfAnInfielderWhoWentForTheBallKeepsWhoeverTookIt()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        // Past the first baseman on the line side: only he is near enough to try.
        HardGrounderForTest(38f, 45f, 95f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.RoleRF, GetChaseRole());
        Assert.AreEqual(AiPlanRules.KindField, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role1B)));
        Assert.AreEqual(2, FieldingCountForTest());
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base1), "his bag is taken by the second baseman");
        Assert.AreEqual(AiPlanRules.RoleSS, CoverOfBaseForTest(AiPlanRules.Base2));
        int first = RowOfRoleForTest(AiPlanRules.Role2B);
        double firstStart = GetRowStart(AiPlanRules.Role2B - FirstRole);
        AdvancePathForTest(1.2f);
        DecideAt(111.2);
        Assert.AreEqual(1, FieldingCountForTest());
        Assert.AreEqual(first, RowOfRoleForTest(AiPlanRules.Role2B), "who keeps it: no swap back");
        Assert.AreEqual(firstStart, GetRowStart(AiPlanRules.Role2B - FirstRole));
        Assert.AreEqual(AiPlanRules.RoleSS, CoverOfBaseForTest(AiPlanRules.Base2));
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role1B)), "the first baseman has no base to take");
        // The right fielder has it: the covers of the play stay.
        HeldByForTest(AiPlanRules.RoleRF);
        DecideAt(113.0);
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base1));
        Assert.AreEqual(AiPlanRules.RoleSS, CoverOfBaseForTest(AiPlanRules.Base2));
        // The play is over and a new ball is hit: the first baseman covers first as always.
        _ballState = AiGameSourceBehaviour.BallNone;
        _ballHolder = 0;
        viewRunnerCount = 0;
        DecideAt(120.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(130.0);
        Assert.AreEqual(AiPlanRules.Role1B, CoverOfBaseForTest(AiPlanRules.Base1));
    }

    // ---- A change of host ----

    [TsukimiTest]
    public void ANewHostGoesOnWithTheFielderAlreadyOnTheRun()
    {
        VRCPlayerApi host = Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.RoleSS, GetChaseRole());
        Mimic.Deliver();
        VRCPlayerApi other = Mimic.Join();
        Mimic.Become(other);
        Assert.IsFalse(IsHost());
        // The old host is gone one second later: this client owns the director now. It never
        // decided anything; it has the plan table and reads the same ball and view.
        Networking.SetOwner(other, gameObject);
        Assert.IsTrue(IsHost());
        ResetForTest();
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        _reactPending = false;
        Vector3 travelled = _ballVelocity * 1f;
        for (int i = 0; i < AiGameSourceBehaviour.PathCapacity; i++) _path[i] += travelled;
        _ballPosition = _path[0];
        int ss = AiPlanRules.RoleSS - FirstRole;
        int first = AiPlanRules.Role1B - FirstRole;
        Vector3 feet = RowFeet(ss, 111.0);
        Assert.IsTrue((feet - _stationPoints[AiPlanRules.RoleSS]).magnitude > 0.5f, "the shortstop is on its way");
        int revision = _revision;
        int firstRow = GetRow(first);
        double firstStart = GetRowStart(first);
        DecideAt(111.0);
        Assert.AreEqual(AiPlanRules.RoleSS, GetChaseRole(), "the same fielder");
        Assert.AreEqual(1, FieldingCountForTest());
        Assert.IsTrue((RowFeet(ss, 111.0) - feet).magnitude < 0.001f, "from where it is: no jump");
        Assert.IsTrue(_revision - revision <= 1);
        Assert.AreEqual(firstRow, GetRow(first), "the covers go on as planned");
        Assert.AreEqual(firstStart, GetRowStart(first));
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base2));
    }

    [TsukimiTest]
    public void ABallHeldAtAHostChangeIsThrownAfterAFreshTransferTime()
    {
        VRCPlayerApi host = Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        HeldByForTest(AiPlanRules.RoleSS);
        DecideAt(112.0);
        Assert.AreEqual(AiPlanRules.KindThrow, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
        Mimic.Deliver();
        VRCPlayerApi other = Mimic.Join();
        Mimic.Become(other);
        Networking.SetOwner(other, gameObject);
        ResetForTest();
        RunnerForTest(0, 0, true);
        HeldByForTest(AiPlanRules.RoleSS);
        int row = RowOfRoleForTest(AiPlanRules.RoleSS);
        Assert.AreEqual(AiPlanRules.KindThrow, AiPlanRules.RowKind(row), "the plan arrived");
        int revision = _revision;
        DecideAt(112.3);
        Assert.AreEqual(AiPlanRules.RoleCount + AiPlanRules.RoleSS, GetHolderSlot(), "the new host knows the holder from the ball");
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind());
        Assert.AreEqual(AiPlanRules.Base1, GetOptionArg(), "the same play");
        Assert.AreEqual(0, releaseRequests);
        Assert.AreEqual(row, RowOfRoleForTest(AiPlanRules.RoleSS));
        Assert.AreEqual(revision, _revision, "nothing new to send");
        Assert.AreEqual(AiPlanRules.Role1B, CoverOfBaseForTest(AiPlanRules.Base1));
        DecideAt(112.3 + transferSeconds - 0.1);
        Assert.AreEqual(0, releaseRequests, "it counts the transfer time from when it took over (a short stall)");
        DecideAt(112.3 + transferSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsFalse(_execDrop);
        Assert.IsTrue((_execTarget - (_basePoints[AiPlanRules.Base1] + Vector3.up * throwHeight)).magnitude < 0.001f);
    }

    // ---- Throws ----

    // The shortstop fielded a grounder with the batter running: 1B covers first, 2B second.
    private Vector3 ShortstopReadyToThrowForTest()
    {
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        HeldByForTest(AiPlanRules.RoleSS);
        DecideAt(112.0);
        return RowToForTest(AiPlanRules.RoleSS);
    }

    [TsukimiTest]
    public void AThrowToACoveredBaseIsTakenOnTheBagAndNobodyElseMoves()
    {
        Mimic.Join();
        Vector3 from = ShortstopReadyToThrowForTest();
        Assert.AreEqual(AiPlanRules.Base1, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role1B)));
        Assert.AreEqual(AiPlanRules.Base2, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role2B)));
        ThrowForTest(from, _basePoints[AiPlanRules.Base1], 30f, AiPlanRules.RoleSS, 112.3);
        DecideAt(112.3);
        Assert.AreEqual(-1, GetChaseRole(), "the receiver stays on the bag");
        Assert.AreEqual(0, FieldingCountForTest(), "nobody runs after the throw");
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role1B)));
        Assert.IsTrue((RowToForTest(AiPlanRules.Role1B) - _basePoints[AiPlanRules.Base1]).magnitude < 0.001f);
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role2B)), "second stays covered");
        Assert.AreEqual(AiPlanRules.Base2, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role2B)));
        Assert.AreEqual(AiPlanRules.Base3, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role3B)));
        Assert.AreEqual(AiPlanRules.Role1B, _throwRole);
    }

    [TsukimiTest]
    public void AnOffLineThrowMovesOnlyItsReceiver()
    {
        Mimic.Join();
        Vector3 from = ShortstopReadyToThrowForTest();
        // Two metres wide of first base.
        Vector3 line = _basePoints[AiPlanRules.Base1] - from;
        line.y = 0f;
        line = line.normalized;
        Vector3 target = _basePoints[AiPlanRules.Base1] + new Vector3(-line.z, 0f, line.x) * 2f;
        ThrowForTest(from, target, 30f, AiPlanRules.RoleSS, 112.3);
        DecideAt(112.3);
        Assert.AreEqual(AiPlanRules.Role1B, GetChaseRole());
        Assert.AreEqual(AiPlanRules.KindField, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role1B)));
        Assert.AreEqual(1, FieldingCountForTest(), "only the receiver");
        Vector3 to = RowToForTest(AiPlanRules.Role1B);
        Assert.IsTrue((to - _basePoints[AiPlanRules.Base1]).magnitude < 2.5f, "a step to the throw's line, not a run at the thrower");
        Assert.IsTrue((to - _basePoints[AiPlanRules.Base1]).magnitude > 0.6f);
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role2B)));
        Assert.AreEqual(AiPlanRules.Base2, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role2B)), "the second baseman keeps second");
        // It gets past and is on the ground: the receiver goes after it and first is taken over.
        _ballGrounded = true;
        _ballPosition = target + (target - from).normalized * 12f;
        _ballVelocity = (target - from).normalized * 6f;
        for (int i = 0; i < AiGameSourceBehaviour.PathCapacity; i++)
            _path[i] = _ballPosition + _ballVelocity * (i * AiGameSourceBehaviour.PathStep) + new Vector3(0f, 0.04f, 0f);
        DecideAt(113.0);
        Assert.AreEqual(AiPlanRules.Role1B, GetChaseRole(), "still the receiver's ball");
        Assert.AreEqual(1, FieldingCountForTest());
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role2B)));
        Assert.AreEqual(AiPlanRules.Base1, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role2B)), "no base is left open");
        Assert.AreEqual(AiPlanRules.Base2, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.RoleSS)));
    }

    [TsukimiTest]
    public void AThrowAtNobodyIsLeftAloneInTheAirAndFetchedFromTheGround()
    {
        Mimic.Join();
        Vector3 from = ShortstopReadyToThrowForTest();
        // A player's throw from short into foul ground behind third: no AI is going there.
        Vector3 target = new Vector3(-40f, 0f, 5f);
        ThrowForTest(from, target, 25f, -1, 112.3);
        DecideAt(112.3);
        Assert.AreEqual(-1, _throwRole);
        Assert.AreEqual(-1, GetChaseRole());
        Assert.AreEqual(0, FieldingCountForTest(), "nobody leaves a base for a throw in the air");
        _ballGrounded = true;
        _ballPosition = target;
        _ballVelocity = Vector3.zero;
        for (int i = 0; i < AiGameSourceBehaviour.PathCapacity; i++) _path[i] = target + new Vector3(0f, 0.04f, 0f);
        DecideAt(114.0);
        Assert.AreEqual(AiPlanRules.Role3B, GetChaseRole(), "on the ground it is anybody's: the nearest");
        Assert.AreEqual(AiPlanRules.Base3, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.RoleSS)), "and third is taken over");
        // A ball dropped in place (no throw) is fetched at once.
        ResetForTest();
        DecideAt(100.0);
        ThrowForTest(_stationPoints[AiPlanRules.RoleSS] + new Vector3(2f, 0f, 0f), _stationPoints[AiPlanRules.RoleSS] + new Vector3(3f, 0f, 0f), 1f, -1, 101.0);
        DecideAt(101.0);
        Assert.AreEqual(AiPlanRules.RoleSS, GetChaseRole());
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
        DecideAt(101.0 + playReturnSeconds + 0.01);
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

    // ---- Phase 2: tags, retouch, relays, back-ups ----

    private int RoleOfKindForTest(int kind)
    {
        for (int role = FirstRole; role <= LastRole; role++)
            if (AiPlanRules.RowKind(RowOfRoleForTest(role)) == kind) return role;
        return -1;
    }

    [TsukimiTest]
    public void ARunnerComesWithinReachOnceForEachContact()
    {
        Mimic.Join();
        ResetForTest();
        Vector3 feet = new Vector3(3f, 0f, 4f);
        Assert.IsFalse(TagTouch(0, feet, feet + new Vector3(1.2f, 0f, 0f)), "out of reach");
        Assert.IsTrue(TagTouch(0, feet, feet + new Vector3(0.6f, 0f, 0.5f)), "within reach: a tag");
        Assert.IsFalse(TagTouch(0, feet, feet + new Vector3(0.2f, 0f, 0f)), "the same contact");
        Assert.IsFalse(TagTouch(0, feet, feet + new Vector3(0.95f, 0f, 0f)), "not clear yet");
        Assert.IsFalse(TagTouch(0, feet, feet + new Vector3(1.5f, 0f, 0f)), "clear");
        Assert.IsTrue(TagTouch(0, feet, feet + new Vector3(0f, 0f, 0.8f)), "a new contact: a new tag");
        Assert.IsTrue(TagTouch(1, feet, feet + new Vector3(0f, 0f, 0.8f)), "each runner on their own");
        Assert.IsFalse(TagTouch(2, feet, feet + new Vector3(0f, 3f, 0.3f)), "not a runner far above");
    }

    [TsukimiTest]
    public void TheHolderThrowsAheadOfARunnerOnTheMoveAndRunsAtOneCloseBy()
    {
        Mimic.Join();
        ResetForTest();
        _stationPoints[AiPlanRules.RoleSS] = _basePoints[AiPlanRules.Base2] + new Vector3(-4f, 0f, 0f);
        DecideAt(100.0);
        // A player runner of first, not forced, fourteen metres toward second and running there.
        // The shortstop plays four metres from second, so the throw there beats the runner (from its
        // usual station the cover comes too late, and the second baseman would sooner run there).
        Vector3 toSecond = (_basePoints[AiPlanRules.Base2] - _basePoints[AiPlanRules.Base1]).normalized;
        PlayerRunnerForTest(0, 31, AiPlanRules.Base1, false, _basePoints[AiPlanRules.Base1] + toSecond * 14f);
        _runnerVelocity[0] = toSecond * 6f;
        HeldByForTest(AiPlanRules.Role2B);
        _ballPosition = _stationPoints[AiPlanRules.Role2B];
        DecideAt(101.0);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind(), "too far to run at, and second is covered");
        Assert.AreEqual(AiPlanRules.Base2, GetOptionArg(), "the base the runner is heading for");
        Assert.AreEqual(AiPlanRules.RoleSS, CoverOfBaseForTest(AiPlanRules.Base2));
        int back = RoleOfKindForTest(AiPlanRules.KindBackup);
        Assert.IsTrue(back >= 0, "somebody backs the throw up");
        Assert.AreEqual(AiPlanRules.Base2, AiPlanRules.RowArg(RowOfRoleForTest(back)));
        Assert.IsTrue(Flat(RowToForTest(back), _basePoints[AiPlanRules.Base2]) > backupDistance - 0.1f, "behind the base");
        Assert.IsTrue(Flat(RowToForTest(back), _stationPoints[AiPlanRules.Role2B]) > Flat(_basePoints[AiPlanRules.Base2], _stationPoints[AiPlanRules.Role2B]), "on the far side from the thrower");
        // The runner turns back: now first is where they are heading, and it is covered.
        _runnerVelocity[0] = toSecond * -6f;
        DecideAt(101.1);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind());
        Assert.AreEqual(AiPlanRules.Base1, GetOptionArg(), "the base behind a runner going back");
        // The runner is three metres from the holder: it goes at them.
        Vector3 feet = _stationPoints[AiPlanRules.Role2B];
        _runnerAt[0] = feet + new Vector3(3f, 0f, 0f);
        _runnerVelocity[0] = new Vector3(5f, 0f, 0f);
        DecideAt(101.2);
        Assert.AreEqual(AiPlanRules.KindChase, GetOptionKind());
        int packed = RowOfRoleForTest(AiPlanRules.Role2B);
        Assert.AreEqual(AiPlanRules.KindChase, AiPlanRules.RowKind(packed));
        Assert.AreEqual(0, AiPlanRules.RowArg(packed), "the runner's index");
        Assert.IsTrue(Flat(RowToForTest(AiPlanRules.Role2B), feet + new Vector3(3f + 5f * (3f / (maximumSpeed - 5f)), 0f, 0f)) < 0.01f, "where it catches the runner up (3 m at 7.2 m/s against 5 m/s: 1.36 s)");
        Assert.AreEqual(0, releaseRequests, "it keeps the ball");
        // The runner is back on first: no play is left.
        _runnerAt[0] = _basePoints[AiPlanRules.Base1];
        _runnerVelocity[0] = Vector3.zero;
        DecideAt(101.5);
        Assert.AreEqual(OptionDrop, GetOptionKind());
    }

    // The second baseman holds the ball at its station, a player shortstop stands on second and a
    // player third baseman on third (both take a throw at once); a player runner of `fromBase`,
    // `forced` or not, `metres` short of the next base and running there at 8 m/s, with Max Speed
    // `factor`. Decides at the first moment of the hold.
    private void RunnerShortOfTheNextBaseForTest(int fromBase, bool forced, float metres, float factor)
    {
        ResetForTest();
        DecideAt(100.0);
        PlayerFielderForTest(AiPlanRules.RoleSS, 22, _basePoints[AiPlanRules.Base2]);
        PlayerFielderForTest(AiPlanRules.Role3B, 23, _basePoints[AiPlanRules.Base3]);
        PlayerFielderForTest(AiPlanRules.RoleC, 24, _basePoints[AiPlanRules.BaseHome]);
        Vector3 next = _basePoints[(fromBase + 1) & 3];
        Vector3 toNext = (next - _basePoints[fromBase]).normalized;
        PlayerRunnerForTest(0, 31, fromBase, forced, next - toNext * metres);
        _runnerVelocity[0] = toNext * 8f;
        viewRunnerSpeedFactor[0] = factor;
        HeldByForTest(AiPlanRules.Role2B);
        _ballPosition = _stationPoints[AiPlanRules.Role2B];
        DecideAt(101.0);
    }

    // The second baseman's throw to second, from the catch: transfer and flight (on the test field).
    private float ThrowToSecondForTest()
    {
        ResetForTest();
        float distance = Flat(_stationPoints[AiPlanRules.Role2B], _basePoints[AiPlanRules.Base2]);
        return transferSeconds + distance / (AiPlanRules.ThrowSpeed(distance, throwNearDistance, throwFarDistance, throwSlowKmh, throwFastKmh) * 0.92f);
    }

    [TsukimiTest]
    public void ARunnersMaxSpeedPerkDecidesWhetherTheForceIsPlayed()
    {
        Mimic.Join();
        // As far from second as 8.9 m/s covers in the throw time less 0.4 s: within the -0.4 s
        // margin at 8.0 m/s, beyond it at 9.9 m/s (Max Speed III).
        float metres = (ThrowToSecondForTest() - 0.4f) * 8.9f;
        RunnerShortOfTheNextBaseForTest(AiPlanRules.Base1, true, metres, 1f);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind(), "no perk: the force is played");
        Assert.AreEqual(AiPlanRules.Base2, GetOptionArg());
        Assert.IsTrue(_optionPlay);
        RunnerShortOfTheNextBaseForTest(AiPlanRules.Base1, true, metres, 9.9f / 8f);
        Assert.IsFalse(_optionPlay, "Max Speed III: no out to be made at second");
        // Max Speed Debuff (7.5 m/s): played as well.
        RunnerShortOfTheNextBaseForTest(AiPlanRules.Base1, true, metres, 7.5f / 8f);
        Assert.AreEqual(AiPlanRules.Base2, GetOptionArg(), "the debuff: the force is played");
        Assert.IsTrue(_optionPlay);
    }

    [TsukimiTest]
    public void ARunnerPastFirstBeatingTheThrowToSecondIsStoppedWithAThrowToThird()
    {
        Mimic.Join();
        float metres = (ThrowToSecondForTest() - 0.4f) * 8.9f;
        RunnerShortOfTheNextBaseForTest(AiPlanRules.Base1, false, metres, 1f);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind(), "no perk: the throw to second is in time");
        Assert.AreEqual(AiPlanRules.Base2, GetOptionArg());
        RunnerShortOfTheNextBaseForTest(AiPlanRules.Base1, false, metres, 9.9f / 8f);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind());
        Assert.AreEqual(AiPlanRules.Base3, GetOptionArg(), "Max Speed III beats it: the base after second");
        // One metre short of second: no throw beats the runner anywhere; third stops them.
        RunnerShortOfTheNextBaseForTest(AiPlanRules.Base1, false, 1f, 1f);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind());
        Assert.AreEqual(AiPlanRules.Base3, GetOptionArg(), "too late at second: third");
        // A runner of third one metre short of home: home is the last base.
        RunnerShortOfTheNextBaseForTest(AiPlanRules.Base3, false, 1f, 1f);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind());
        Assert.AreEqual(AiPlanRules.BaseHome, GetOptionArg(), "nothing after home");
    }

    [TsukimiTest]
    public void AHolderOnTheBagWaitsForTheRunnerComingToIt()
    {
        Mimic.Join();
        ResetForTest();
        _stationPoints[AiPlanRules.Role2B] = _basePoints[AiPlanRules.Base2];
        DecideAt(100.0);
        Vector3 toSecond = (_basePoints[AiPlanRules.Base2] - _basePoints[AiPlanRules.Base1]).normalized;
        PlayerRunnerForTest(0, 31, AiPlanRules.Base1, false, _basePoints[AiPlanRules.Base1] + toSecond * 12f);
        _runnerVelocity[0] = toSecond * 6f;
        HeldByForTest(AiPlanRules.Role2B);
        DecideAt(101.0);
        Assert.AreEqual(AiPlanRules.KindHold, GetOptionKind(), "it is on the bag the runner is coming to");
        Assert.IsTrue(_optionPlay);
        Assert.AreEqual(AiPlanRules.KindHold, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role2B)));
        DecideAt(103.0);
        Assert.AreEqual(0, releaseRequests, "it does not give the ball away while the runner is coming");
        // The runner stops: the holder is between them and the base, and goes at them.
        _runnerVelocity[0] = Vector3.zero;
        _runnerAt[0] = _basePoints[AiPlanRules.Base2] - toSecond * 8f;
        DecideAt(103.1);
        Assert.AreEqual(AiPlanRules.KindChase, GetOptionKind());
    }

    [TsukimiTest]
    public void ARunnerOffTheBaseWhenAFlyIsCaughtIsPlayedAtTheBaseTheyLeft()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        // Runners of second (twelve metres toward third) and of first (on the bag) as the fly is caught.
        Vector3 toThird = (_basePoints[AiPlanRules.Base3] - _basePoints[AiPlanRules.Base2]).normalized;
        PlayerRunnerForTest(0, 31, AiPlanRules.Base2, false, _basePoints[AiPlanRules.Base2] + toThird * 12f);
        PlayerRunnerForTest(1, 32, AiPlanRules.Base1, false, _basePoints[AiPlanRules.Base1]);
        FlyForTest(_stationPoints[AiPlanRules.RoleSS], 3f, 12f);
        DecideAt(110.0);
        HeldByForTest(AiPlanRules.RoleSS);
        DecideAt(113.0);
        Assert.IsTrue(_retouch[0], "off the base at the catch");
        Assert.IsFalse(_retouch[1], "on the base at the catch");
        Assert.AreEqual(AiPlanRules.Base2, GetOptionArg(), "the base the runner left");
        Assert.IsTrue(GetOptionKind() == AiPlanRules.KindCarry || GetOptionKind() == AiPlanRules.KindThrow);
        // The runner of first leaves after the catch: a tag-up, no retouch.
        Vector3 toSecond = (_basePoints[AiPlanRules.Base2] - _basePoints[AiPlanRules.Base1]).normalized;
        _runnerAt[1] = _basePoints[AiPlanRules.Base1] + toSecond * 5f;
        DecideAt(113.1);
        Assert.IsFalse(_retouch[1]);
        // The runner of second is back: nothing to retouch any more.
        _runnerAt[0] = _basePoints[AiPlanRules.Base2];
        DecideAt(113.2);
        Assert.IsFalse(_retouch[0]);
        // A ball that touched the ground before it was held asks for no retouch.
        ResetForTest();
        DecideAt(120.0);
        PlayerRunnerForTest(0, 31, AiPlanRules.Base2, false, _basePoints[AiPlanRules.Base2] + toThird * 12f);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(121.0);
        HeldByForTest(AiPlanRules.RoleSS);
        DecideAt(123.0);
        Assert.IsFalse(_retouch[0]);
    }

    [TsukimiTest]
    public void ABallDeepInTheOutfieldComesBackThroughTheRelayManWithABackUpBehindIt()
    {
        Mimic.Join();
        ResetForTest();
        PlayerFielderForTest(AiPlanRules.RoleP, 21, _stationPoints[AiPlanRules.RoleP]);
        DecideAt(100.0);
        Vector3 spot = _stationPoints[AiPlanRules.RoleLF] * 1.05f;
        _ballState = AiGameSourceBehaviour.BallBatted;
        _ballSerial++;
        BallAtRestForTest(spot);
        DecideAt(101.0);
        Assert.AreEqual(AiPlanRules.RoleLF, GetChaseRole());
        // Left field: the second baseman covers second and the shortstop goes out.
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base2));
        int relay = RowOfRoleForTest(AiPlanRules.RoleSS);
        Assert.AreEqual(AiPlanRules.KindRelay, AiPlanRules.RowKind(relay));
        Assert.AreEqual(AiPlanRules.Base2, AiPlanRules.RowArg(relay), "nobody on: the throw is expected at second");
        Vector3 middle = (spot + _basePoints[AiPlanRules.Base2]) * 0.5f;
        Assert.IsTrue(Flat(RowToForTest(AiPlanRules.RoleSS), middle) < 1.6f, "half way between the ball and the base");
        int back = RowOfRoleForTest(AiPlanRules.RoleCF);
        Assert.AreEqual(AiPlanRules.KindBackup, AiPlanRules.RowKind(back), "the nearest free outfielder backs the ball up");
        Assert.AreEqual(AiPlanRules.NoBase, AiPlanRules.RowArg(back));
        Assert.IsTrue(RowToForTest(AiPlanRules.RoleCF).magnitude > spot.magnitude + backupDistance - 0.5f, "behind the ball as seen from home");
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleRF)), "one back-up is enough");
        // The left fielder has the ball and no play is left: a match brings it in at once, by the
        // relay man (#26), with no wait for the play's end.
        HeldByForTest(AiPlanRules.RoleLF);
        DecideAt(112.0);
        Assert.AreEqual(AiPlanRules.KindRelay, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)), "the relay man stays out");
        Assert.AreEqual(AiPlanRules.ThrowToRole + AiPlanRules.RoleSS, GetOptionArg(), "to the relay man");
        Assert.AreEqual(0, releaseRequests);
        DecideAt(112.0 + transferSeconds + 0.05);
        Assert.AreEqual(1, releaseRequests, "after the transfer time");
        Assert.IsTrue(Flat(_execTarget, RowToForTest(AiPlanRules.RoleSS)) < 0.01f, "thrown to the relay man, not all the way");
        // The throw is in the air: the relay man and the back-up keep their points.
        Vector3 from = RoleFeet(AiPlanRules.RoleLF, 114.1);
        ThrowForTest(from, RowToForTest(AiPlanRules.RoleSS), 30f, AiPlanRules.RoleLF, 114.1);
        DecideAt(114.2);
        Assert.AreEqual(AiPlanRules.RoleSS, _throwRole, "the relay man is the receiver");
        Assert.AreEqual(AiPlanRules.KindRelay, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
        Assert.AreEqual(AiPlanRules.KindBackup, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleCF)));
        // The relay man has it, still outside the infield: on to second, where the second baseman
        // covers. From there it goes back to the pitcher (the tests of #26 and #36).
        HeldByForTest(AiPlanRules.RoleSS);
        DecideAt(115.5);
        Assert.AreEqual(1, releaseRequests);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind());
        Assert.AreEqual(AiPlanRules.Base2, GetOptionArg());
        DecideAt(115.5 + transferSeconds + 0.05);
        Assert.AreEqual(2, releaseRequests);
        Assert.IsTrue(Flat(_execTarget, _basePoints[AiPlanRules.Base2]) < 0.01f, "to second base");
    }

    [TsukimiTest]
    public void TheRelayLinesUpForThirdOrHomeByTheLeadRunnerAndAShortThrowNeedsNone()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, AiPlanRules.Base1, false);
        Vector3 spot = _stationPoints[AiPlanRules.RoleRF];
        _ballState = AiGameSourceBehaviour.BallBatted;
        _ballSerial++;
        BallAtRestForTest(spot);
        DecideAt(101.0);
        // Right field: the shortstop covers second and the second baseman goes out, toward third.
        int relay = RowOfRoleForTest(AiPlanRules.Role2B);
        Assert.AreEqual(AiPlanRules.KindRelay, AiPlanRules.RowKind(relay));
        Assert.AreEqual(AiPlanRules.Base3, AiPlanRules.RowArg(relay), "the lead runner is on first");
        viewRunnerBase[0] = AiPlanRules.Base2;
        DecideAt(101.1);
        Assert.AreEqual(AiPlanRules.BaseHome, AiPlanRules.RowArg(RowOfRoleForTest(AiPlanRules.Role2B)), "a runner in scoring position");
        // A ball just behind the infield needs no relay to second.
        ResetForTest();
        DecideAt(120.0);
        _ballState = AiGameSourceBehaviour.BallBatted;
        _ballSerial++;
        BallAtRestForTest(StationForTest(60f, -10f));
        DecideAt(121.0);
        Assert.AreEqual(-1, RoleOfKindForTest(AiPlanRules.KindRelay));
    }

    [TsukimiTest]
    public void AnAisThrowBelongsToTheFielderItWasThrownAtAndAThrowAtAPlayerToNobody()
    {
        Mimic.Join();
        Vector3 from = ShortstopReadyToThrowForTest();
        ThrowForTest(from, _basePoints[AiPlanRules.Base1], 30f, AiPlanRules.RoleSS, 112.3);
        _intentThrow = true;
        _intentTo = _basePoints[AiPlanRules.Base1] + Vector3.up * 1.5f;
        DecideAt(112.3);
        Assert.AreEqual(AiPlanRules.Role1B, _throwRole, "thrown at first: the first baseman's");
        Assert.IsFalse(_throwNobody);
        // The same flight, thrown at a player standing behind first: no AI takes it out of the air.
        ThrowForTest(from, _basePoints[AiPlanRules.Base1], 30f, AiPlanRules.RoleSS, 113.0);
        _intentThrow = true;
        _intentTo = _basePoints[AiPlanRules.Base1] + (_basePoints[AiPlanRules.Base1] - from).normalized * 8f;
        DecideAt(113.0);
        Assert.AreEqual(-1, _throwRole);
        Assert.IsTrue(_throwNobody);
        Assert.AreEqual(0, catchCount, "nobody may catch it in the air");
        Assert.AreEqual(0, FieldingCountForTest(), "nobody runs after it in the air");
    }

    [TsukimiTest]
    public void AnAisThrowAtABagAPlayerStandsOnIsThePlayersAndWithThePlayerAwayTheCoveringAis()
    {
        Mimic.Join();
        Vector3 from = ShortstopReadyToThrowForTest();
        Vector3 second = _basePoints[AiPlanRules.Base2];
        // A player of the defense stands on second beside the AI covering it: the player's throw.
        PlayerFielderForTest(AiPlanRules.RoleCF, 24, second);
        ThrowForTest(from, second, 30f, AiPlanRules.RoleSS, 112.3);
        _intentThrow = true;
        _intentTo = second + Vector3.up * 1.5f;
        DecideAt(112.3);
        Assert.AreEqual(-1, _throwRole, "two on the bag: the AI leaves it to the player");
        Assert.IsTrue(_throwNobody);
        Assert.AreEqual(0, catchCount, "no AI may catch it in the air");
        // The same throw with the player 5 m from the bag: the AI covering second takes it.
        PlayerFielderForTest(AiPlanRules.RoleCF, 24, second + new Vector3(0f, 0f, 5f));
        ThrowForTest(from, second, 30f, AiPlanRules.RoleSS, 113.0);
        _intentThrow = true;
        _intentTo = second + Vector3.up * 1.5f;
        DecideAt(113.0);
        Assert.AreEqual(AiPlanRules.Role2B, _throwRole, "thrown at second: the second baseman's");
        Assert.IsFalse(_throwNobody);
    }

    [TsukimiTest]
    public void APlayersThrowStillRisingPastAFielderIsTheOneItComesDownAt()
    {
        Mimic.Join();
        ShortstopReadyToThrowForTest();
        Vector3 first = _basePoints[AiPlanRules.Base1];
        Vector3 second = _basePoints[AiPlanRules.Base2];
        Vector3 line = (first - second).normalized;
        Vector3 from = second - line * 10f;
        Vector3 target = first + new Vector3(-line.z, 0f, line.x);
        // Flat past second: the fielder on second is nearest to the line.
        ThrowForTest(from, target, 30f, -1, 112.3);
        DecideAt(112.3);
        Assert.AreEqual(AiPlanRules.Role2B, _throwRole);
        // The same line, lobbed over second and coming down at first.
        ThrowForTest(from, target, 30f, -1, 113.0);
        _ballVelocity = new Vector3(_ballVelocity.x, 7f, _ballVelocity.z);
        DecideAt(113.0);
        Assert.AreEqual(AiPlanRules.Role1B, _throwRole);
    }

    // ---- The end of a play, and the decision that releases the ball ----

    [TsukimiTest]
    public void InAMatchTheBallGoesBackOnlyAfterThePlayReturnTimeAndInPracticeAfterTheReturnTime()
    {
        Mimic.Join();
        ResetForTest();
        Vector3 pitcher = _stationPoints[AiPlanRules.RoleP];
        PlayerFielderForTest(AiPlanRules.RoleP, 21, pitcher);
        DecideAt(100.0);
        // A taken pitch, caught by the catcher: no play.
        _ballState = AiGameSourceBehaviour.BallPitch;
        _ballSerial++;
        DecideAt(100.5);
        HeldByForTest(AiPlanRules.RoleC);
        DecideAt(101.0);
        Assert.IsFalse(_optionPlay);
        DecideAt(101.0 + returnSeconds + 0.01);
        Assert.AreEqual(0, releaseRequests, "the pitcher is still in the follow-through");
        DecideAt(101.0 + playReturnSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsFalse(_execDrop);
        // A batted ball fielded with nobody to play on.
        ResetForTest();
        PlayerFielderForTest(AiPlanRules.RoleP, 21, pitcher);
        DecideAt(110.0);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(111.0);
        HeldByForTest(AiPlanRules.RoleSS);
        DecideAt(112.0);
        Assert.IsFalse(_optionPlay);
        DecideAt(112.0 + returnSeconds + 0.01);
        Assert.AreEqual(0, releaseRequests);
        DecideAt(112.0 + playReturnSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsFalse(_execDrop);
        // Practice: after the return time, as before.
        ResetForTest();
        viewPractice = true;
        PlayerFielderForTest(AiPlanRules.RoleP, 21, pitcher);
        DecideAt(120.0);
        _ballState = AiGameSourceBehaviour.BallPitch;
        _ballSerial++;
        DecideAt(120.5);
        HeldByForTest(AiPlanRules.RoleC);
        DecideAt(121.0);
        Assert.AreEqual(0, releaseRequests);
        DecideAt(121.0 + returnSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
    }

    [TsukimiTest]
    public void TheDecisionThatReleasesTheBallLeavesTheTableToTheNextOne()
    {
        Mimic.Join();
        Vector3 from = ShortstopReadyToThrowForTest();
        int revision = _revision;
        int row = RowOfRoleForTest(AiPlanRules.RoleSS);
        int first = RowOfRoleForTest(AiPlanRules.Role1B);
        Assert.AreEqual(AiPlanRules.KindThrow, AiPlanRules.RowKind(row));
        // A test has no ball source to report the release done: what _ExecuteRelease sets then.
        _releasedNow = true;
        DecideAt(112.0 + transferSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsFalse(_releasedNow);
        Assert.AreEqual(revision, _revision, "the releasing decision writes nothing");
        Assert.AreEqual(row, RowOfRoleForTest(AiPlanRules.RoleSS));
        Assert.AreEqual(first, RowOfRoleForTest(AiPlanRules.Role1B));
        // The next decision plans around the ball in the air.
        ThrowForTest(from, _basePoints[AiPlanRules.Base1], 30f, AiPlanRules.RoleSS, 112.85);
        DecideAt(112.85);
        Assert.AreEqual(revision + 1, _revision, "the table changes once, then");
        Assert.AreNotEqual(AiPlanRules.KindThrow, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
        Assert.AreEqual(AiPlanRules.KindCover, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role1B)));
    }

    // ---- The device test of 2026-12-11 (issues #26 to #38) ----

    // A batted ball lies still at `spot`, `role` goes for it (decided at `now`) and then holds it there.
    private void FetchedByForTest(int role, Vector3 spot, double now)
    {
        _ballState = AiGameSourceBehaviour.BallBatted;
        _ballSerial++;
        BallAtRestForTest(spot);
        DecideAt(now);
        HeldByForTest(role);
    }

    private void HeldAtForTest(int role, Vector3 at)
    {
        HeldByForTest(role);
        _ballPosition = at;
        _ballVelocity = Vector3.zero;
    }

    [TsukimiTest]
    public void AnOutfielderWithNoPlayLeftThrowsTheBallInAndItGoesBackToThePitcherFromTheInfield()
    {
        Mimic.Join();
        ResetForTest();
        // The pitcher (a player) is far from the mound.
        Vector3 mound = _stationPoints[AiPlanRules.RoleP];
        PlayerFielderForTest(AiPlanRules.RoleP, 21, new Vector3(30f, 0f, 0f));
        DecideAt(100.0);
        Vector3 spot = _stationPoints[AiPlanRules.RoleLF] * 1.05f;
        FetchedByForTest(AiPlanRules.RoleLF, spot, 101.0);
        DecideAt(112.0);
        Assert.IsFalse(_optionPlay, "nobody runs: no out to play for");
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind(), "a ball in the outfield is thrown in, not kept for the pitcher (#26)");
        Assert.AreEqual(AiPlanRules.KindThrow, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleLF)));
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base2), "second stays covered while the ball is in the outfield");
        Assert.AreEqual(AiPlanRules.KindRelay, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
        DecideAt(112.0 + transferSeconds - 0.05);
        Assert.AreEqual(0, releaseRequests);
        DecideAt(112.0 + transferSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests, "after the transfer time, as any throw");
        Vector3 relayAt = RowToForTest(AiPlanRules.RoleSS);
        Assert.IsTrue(Flat(_execTarget, relayAt) < 0.01f, "to the relay man");
        Assert.IsTrue(Flat(relayAt, mound) > 29f, "who stands outside the infield");
        // The relay man has it, still outside the infield: on to the fielder on second.
        HeldAtForTest(AiPlanRules.RoleSS, relayAt);
        DecideAt(114.5);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind());
        Assert.AreEqual(AiPlanRules.Base2, GetOptionArg(), "nobody on: to second");
        DecideAt(114.5 + transferSeconds + 0.01);
        Assert.AreEqual(2, releaseRequests);
        Assert.IsTrue((_execTarget - (_basePoints[AiPlanRules.Base2] + Vector3.up * throwHeight)).magnitude < 0.001f);
        // The second baseman has it on the bag, in the infield: it waits there for the pitcher.
        HeldAtForTest(AiPlanRules.Role2B, _basePoints[AiPlanRules.Base2]);
        DecideAt(117.0);
        DecideAt(120.0);
        Assert.AreEqual(2, releaseRequests, "the pitcher is away: kept in the infield");
        Assert.AreEqual(AiPlanRules.KindHold, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role2B)));
        // The pitcher steps on the mound: the ball goes back two seconds later (#36), at 1.6 m (#35).
        _fielderAt[AiPlanRules.RoleP] = mound;
        DecideAt(121.0);
        DecideAt(122.9);
        Assert.AreEqual(2, releaseRequests, "not at once");
        DecideAt(123.01);
        Assert.AreEqual(3, releaseRequests);
        Assert.IsTrue((_execTarget - (mound + Vector3.up * 1.6f)).magnitude < 0.001f);
    }

    [TsukimiTest]
    public void WithoutARelayManTheBallComesInToTheBaseAheadOfTheLeadRunner()
    {
        Mimic.Join();
        ResetForTest();
        PlayerFielderForTest(AiPlanRules.RoleP, 21, new Vector3(30f, 0f, 0f));
        // A player (somewhere else) plays short: nobody goes out for a ball in left.
        viewFielders[AiPlanRules.RoleSS] = 25;
        DecideAt(100.0);
        Vector3 spot = _stationPoints[AiPlanRules.RoleLF];
        FetchedByForTest(AiPlanRules.RoleLF, spot, 101.0);
        DecideAt(112.0);
        Assert.AreEqual(-1, RoleOfKindForTest(AiPlanRules.KindRelay));
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind(), "not kept in the outfield");
        Assert.AreEqual(AiPlanRules.Base2, GetOptionArg(), "nobody on: second");
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base2));
        DecideAt(112.0 + transferSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsTrue((_execTarget - (_basePoints[AiPlanRules.Base2] + Vector3.up * throwHeight)).magnitude < 0.001f);
        // The lead runner stands on first: second again (the base ahead of them).
        ResetForTest();
        PlayerFielderForTest(AiPlanRules.RoleP, 21, new Vector3(30f, 0f, 0f));
        viewFielders[AiPlanRules.RoleSS] = 25;
        RunnerForTest(0, AiPlanRules.Base1, false);
        DecideAt(200.0);
        FetchedByForTest(AiPlanRules.RoleLF, spot, 201.0);
        DecideAt(212.0);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind());
        Assert.AreEqual(AiPlanRules.Base2, GetOptionArg());
        // The lead runner stands on third: home, where the catcher covers.
        ResetForTest();
        PlayerFielderForTest(AiPlanRules.RoleP, 21, new Vector3(30f, 0f, 0f));
        viewFielders[AiPlanRules.RoleSS] = 25;
        RunnerForTest(0, AiPlanRules.Base3, false);
        DecideAt(300.0);
        FetchedByForTest(AiPlanRules.RoleLF, spot, 301.0);
        DecideAt(312.0);
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind());
        Assert.AreEqual(AiPlanRules.BaseHome, GetOptionArg());
        Assert.AreEqual(AiPlanRules.RoleC, CoverOfBaseForTest(AiPlanRules.BaseHome));
    }

    [TsukimiTest]
    public void WhileThePitcherHoldsTheBallOnTheMoundTheCatcherStaysBehindThePlateAndTheRunnersAreHeld()
    {
        Mimic.Join();
        ResetForTest();
        Vector3 mound = _stationPoints[AiPlanRules.RoleP];
        PlayerFielderForTest(AiPlanRules.RoleP, 21, mound);
        // A player runner of third leads three metres toward home.
        Vector3 third = _basePoints[AiPlanRules.Base3];
        PlayerRunnerForTest(0, 31, AiPlanRules.Base3, false, third + (_basePoints[AiPlanRules.BaseHome] - third).normalized * 3f);
        _ballState = AiGameSourceBehaviour.BallHeld;
        _ballHolder = 21;
        _ballPosition = mound;
        DecideAt(100.0);
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)), "waiting for the pitch: the catcher is at its station (#27)");
        Assert.IsTrue((RowToForTest(AiPlanRules.RoleC) - _stationPoints[AiPlanRules.RoleC]).magnitude < 0.001f);
        Assert.AreEqual(AiPlanRules.Role3B, CoverOfBaseForTest(AiPlanRules.Base3), "the third baseman holds the runner on (#34)");
        Assert.AreEqual(-1, CoverOfBaseForTest(AiPlanRules.Base1), "no runner there");
        Assert.AreEqual(-1, CoverOfBaseForTest(AiPlanRules.Base2));
        Assert.IsTrue(Mathf.Abs(catcherCatchDepth - 1.9f) < 0.0001f, "the catch plane (#27)");
    }

    [TsukimiTest]
    public void RunnersAreHeldOnBeforeThePitchLeftForItAndHeldOnAgainOnceItIsCaught()
    {
        Mimic.Join();
        ResetForTest();
        Vector3 mound = _stationPoints[AiPlanRules.RoleP];
        PlayerFielderForTest(AiPlanRules.RoleP, 21, mound);
        RunnerForTest(0, AiPlanRules.Base1, false);
        RunnerForTest(1, AiPlanRules.Base2, false);
        RunnerForTest(2, AiPlanRules.Base3, false);
        _ballState = AiGameSourceBehaviour.BallHeld;
        _ballHolder = 21;
        _ballPosition = mound;
        DecideAt(100.0);
        Assert.AreEqual(AiPlanRules.Role1B, CoverOfBaseForTest(AiPlanRules.Base1), "waiting for the pitch");
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base2), "no batter in the box: the second baseman");
        Assert.AreEqual(AiPlanRules.Role3B, CoverOfBaseForTest(AiPlanRules.Base3));
        Assert.IsTrue((RowToForTest(AiPlanRules.Role1B) - _basePoints[AiPlanRules.Base1]).magnitude < 0.001f, "on the bag");
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)));
        // The pitch is released: everybody to their station.
        _ballState = AiGameSourceBehaviour.BallPitch;
        _ballHolder = 0;
        _ballSerial++;
        DecideAt(110.0);
        for (int role = FirstRole; role <= LastRole; role++)
            Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(role)), "the pitch is on its way");
        // The catcher has it (no contact): back to the bags at once.
        HeldByForTest(AiPlanRules.RoleC);
        DecideAt(110.5);
        Assert.AreEqual(AiPlanRules.Role1B, CoverOfBaseForTest(AiPlanRules.Base1), "no contact: held on again");
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base2));
        Assert.AreEqual(AiPlanRules.Role3B, CoverOfBaseForTest(AiPlanRules.Base3));
        Assert.AreEqual(-1, CoverOfBaseForTest(AiPlanRules.BaseHome), "the catcher does not step on the plate");
        // A player in the base's role is left to it: no AI stands in.
        ResetForTest();
        PlayerFielderForTest(AiPlanRules.RoleP, 21, mound);
        viewFielders[AiPlanRules.Role1B] = 22;
        RunnerForTest(0, AiPlanRules.Base1, false);
        _ballState = AiGameSourceBehaviour.BallHeld;
        _ballHolder = 21;
        _ballPosition = mound;
        DecideAt(200.0);
        Assert.AreEqual(-1, CoverOfBaseForTest(AiPlanRules.Base1));
    }

    [TsukimiTest]
    public void WithNobodyInScoringPositionTheCatcherStaysBehindThePlateOnAHit()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        // Nobody on: the catcher stays behind the plate.
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        DecideAt(112.0);
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)), "no play at home with nobody on (#28)");
        // A runner on first only: the same.
        ResetForTest();
        DecideAt(120.0);
        RunnerForTest(0, 0, true);
        RunnerForTest(1, AiPlanRules.Base1, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(130.0);
        DecideAt(132.0);
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)));
    }

    [TsukimiTest]
    public void TheCatcherCoversHomeOnlyForARunnerWhoCanScoreAndNotAtOnce()
    {
        Mimic.Join();
        // A runner on third: the catcher goes to the plate 1.5 s after the hit.
        ResetForTest();
        DecideAt(140.0);
        RunnerForTest(0, 0, true);
        RunnerForTest(1, AiPlanRules.Base3, false);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(150.0);
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)), "not at once");
        AdvancePathForTest(1.4f);
        DecideAt(151.4);
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)));
        DecideAt(151.55);
        Assert.AreEqual(AiPlanRules.RoleC, CoverOfBaseForTest(AiPlanRules.BaseHome), "1.5 s after the hit");
        Assert.IsTrue((RowToForTest(AiPlanRules.RoleC) - _basePoints[AiPlanRules.BaseHome]).magnitude < 0.001f, "on the plate, for the force");
    }

    [TsukimiTest]
    public void TheCatcherGoesForABallInFrontOfThePlateAfterItsOwnReactionTime()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        RunnerForTest(0, 0, true);
        // A bunt that stops four metres in front of the plate.
        HardGrounderForTest(0f, 6f, 4f);
        DecideAt(110.0);
        Assert.AreEqual(AiPlanRules.RoleC, GetChaseRole());
        Assert.AreEqual(AiPlanRules.KindField, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)));
        Assert.IsTrue(System.Math.Abs(AiPlanRules.Delta(110.0, GetRowStart(AiPlanRules.RoleC - FirstRole)) - 0.6) < 0.0001, "0.6 s after the hit (#28)");
    }

    [TsukimiTest]
    public void AnAiFielderReactsLaterAndRunsALittleSlowerThanAPlayer()
    {
        Mimic.Join();
        ResetForTest();
        Assert.IsTrue(Mathf.Abs(reactionSeconds - 0.45f) < 0.0001f, "the reaction time (#31)");
        Assert.IsTrue(Mathf.Abs(maximumSpeed - 7.2f) < 0.0001f, "90% of a player's maximum speed");
        Assert.IsTrue(Mathf.Abs(acceleration - 6.24f) < 0.0001f && Mathf.Abs(initialSpeed - 3f) < 0.0001f, "unchanged");
        // From rest, by the time since the hit.
        Assert.IsTrue(Mathf.Abs(AiPlanRules.RunDistance(1f - reactionSeconds, maximumSpeed, acceleration, initialSpeed) - 2.1f) < 0.1f);
        Assert.IsTrue(Mathf.Abs(AiPlanRules.RunDistance(2f - reactionSeconds, maximumSpeed, acceleration, initialSpeed) - 7.6f) < 0.1f);
        Assert.IsTrue(Mathf.Abs(AiPlanRules.RunDistance(3f - reactionSeconds, maximumSpeed, acceleration, initialSpeed) - 14.0f) < 0.1f);
        DecideAt(100.0);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        int ss = AiPlanRules.RoleSS - FirstRole;
        Assert.IsTrue(System.Math.Abs(AiPlanRules.Delta(110.0, GetRowStart(ss)) - 0.45) < 0.0001, "nobody moves for 0.45 s after the hit");
        Assert.IsTrue((RowFeet(ss, 110.44) - _stationPoints[AiPlanRules.RoleSS]).magnitude < 0.001f);
        Assert.IsTrue((RowFeet(ss, 110.6) - _stationPoints[AiPlanRules.RoleSS]).magnitude > 0.3f);
    }

    // The centre fielder stands at (0, depth) and fetches a ball at (0, ball); a virtual runner is forced from first to second.
    private void CentreFielderFetchesForTest(float depth, float ball, double now)
    {
        ResetForTest();
        _stationPoints[AiPlanRules.RoleCF] = new Vector3(0f, 0f, depth);
        DecideAt(now);
        RunnerForTest(0, AiPlanRules.Base1, true);
        FetchedByForTest(AiPlanRules.RoleCF, new Vector3(0f, 0f, ball), now + 1.0);
    }

    [TsukimiTest]
    public void AnOutfieldersThrowGoesThroughTheRelayManUnlessTheBaseIsNear()
    {
        Mimic.Join();
        Vector3 second = _basePoints[AiPlanRules.Base2];
        // Forty metres from second with time to make the out: through the relay man all the same.
        CentreFielderFetchesForTest(97.5f, 2f * BaseLineForTest + 40f, 100.0);
        second = _basePoints[AiPlanRules.Base2];
        DecideAt(112.0);
        Assert.IsTrue(_optionPlay, "the force at second can be made");
        int relay = RoleOfKindForTest(AiPlanRules.KindRelay);
        Assert.IsTrue(relay >= 0, "a relay man is out");
        DecideAt(112.0 + transferSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsTrue(Flat(_execTarget, RowToForTest(relay)) < 0.01f, "more than 30 m: to the relay man (#29)");
        // Twenty-eight metres from second, but five metres deeper than its station: the relay man.
        CentreFielderFetchesForTest(61.8f, 2f * BaseLineForTest + 28f, 200.0);
        DecideAt(212.0);
        Assert.IsTrue(_optionPlay);
        relay = RoleOfKindForTest(AiPlanRules.KindRelay);
        Assert.IsTrue(relay >= 0);
        DecideAt(212.0 + transferSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsTrue(Flat(_execTarget, RowToForTest(relay)) < 0.01f, "caught deep: to the relay man");
        // Twenty-five metres from second, at its own depth: straight to the base.
        CentreFielderFetchesForTest(62f, 2f * BaseLineForTest + 25f, 300.0);
        DecideAt(312.0);
        Assert.IsTrue(_optionPlay);
        DecideAt(312.0 + transferSeconds + 0.01);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsTrue((_execTarget - (second + Vector3.up * throwHeight)).magnitude < 0.001f, "a short throw with the out in time goes straight");
    }

    [TsukimiTest]
    public void TheOutfielderWaitsForTheRelayManAtMostTwoSecondsAndTheRelayStandsWithinFortyMetres()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        // A fly caught by the centre fielder where it stands: the relay man starts only now.
        RunnerForTest(0, AiPlanRules.Base1, true);
        HeldAtForTest(AiPlanRules.RoleCF, _stationPoints[AiPlanRules.RoleCF]);
        DecideAt(110.0);
        int relay = RoleOfKindForTest(AiPlanRules.KindRelay);
        Assert.IsTrue(relay >= 0);
        Assert.IsTrue(Flat(RowToForTest(relay), _stationPoints[AiPlanRules.RoleCF]) < 40.01f, "no farther than 40 m from the outfielder (#29)");
        DecideAt(110.0 + transferSeconds + 0.01);
        DecideAt(111.9);
        Assert.AreEqual(0, releaseRequests, "it waits for the relay man");
        DecideAt(112.01);
        Assert.AreEqual(1, releaseRequests, "two seconds after the catch at the latest");
        Assert.IsTrue((_execTarget - (_basePoints[AiPlanRules.Base2] + Vector3.up * throwHeight)).magnitude < 0.001f, "he is not there: straight to the base");
    }

    [TsukimiTest]
    public void TheCatcherThrowsBehindALeadingRunnerOrKeepsTheBallAndNeverRunsAfterThem()
    {
        Mimic.Join();
        ResetForTest();
        Vector3 mound = _stationPoints[AiPlanRules.RoleP];
        Vector3 home = _basePoints[AiPlanRules.BaseHome];
        Vector3 third = _basePoints[AiPlanRules.Base3];
        Vector3 toHome = (home - third).normalized;
        PlayerFielderForTest(AiPlanRules.RoleP, 21, mound);
        // Nobody plays third or short: no receiver at third.
        viewFielders[AiPlanRules.Role3B] = 0;
        viewFielders[AiPlanRules.RoleSS] = 0;
        PlayerRunnerForTest(0, 31, AiPlanRules.Base3, false, third + toHome * 3f);
        DecideAt(100.0);
        _ballState = AiGameSourceBehaviour.BallPitch;
        _ballSerial++;
        DecideAt(100.5);
        HeldAtForTest(AiPlanRules.RoleC, _stationPoints[AiPlanRules.RoleC]);
        DecideAt(101.0);
        Assert.AreNotEqual(AiPlanRules.KindChase, GetOptionKind(), "a lead of three metres: the catcher does not run at the runner (#33)");
        Assert.IsFalse(_optionPlay, "no play: the ball goes back to the pitcher");
        Assert.AreEqual(AiPlanRules.ThrowToPitcher, GetOptionArg());
        Assert.AreNotEqual(AiPlanRules.KindChase, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleC)));
        // The runner is three metres from the plate: a tag play at home, as before.
        _runnerAt[0] = home - toHome * 3f;
        _runnerVelocity[0] = toHome * 5f;
        DecideAt(101.1);
        Assert.AreEqual(AiPlanRules.KindChase, GetOptionKind());
        // The third baseman holds the runner on; the runner is caught twelve metres off the bag: a throw behind them.
        ResetForTest();
        PlayerFielderForTest(AiPlanRules.RoleP, 21, mound);
        PlayerRunnerForTest(0, 31, AiPlanRules.Base3, false, third);
        _ballState = AiGameSourceBehaviour.BallHeld;
        _ballHolder = 21;
        _ballPosition = mound;
        DecideAt(200.0);
        _ballState = AiGameSourceBehaviour.BallPitch;
        _ballHolder = 0;
        _ballSerial++;
        DecideAt(210.0);
        _runnerAt[0] = third + toHome * 12f;
        _runnerVelocity[0] = Vector3.zero;
        HeldAtForTest(AiPlanRules.RoleC, _stationPoints[AiPlanRules.RoleC]);
        DecideAt(210.5);
        Assert.AreEqual(AiPlanRules.Role3B, CoverOfBaseForTest(AiPlanRules.Base3));
        Assert.AreEqual(AiPlanRules.KindThrow, GetOptionKind(), "far off the bag with a fielder on it: thrown out");
        Assert.AreEqual(AiPlanRules.Base3, GetOptionArg());
        Assert.IsTrue(_optionPlay);
    }

    [TsukimiTest]
    public void TheReturnToThePitcherWaitsTwoSecondsFromTheMomentThePitcherIsOnTheMound()
    {
        Mimic.Join();
        ResetForTest();
        Vector3 mound = _stationPoints[AiPlanRules.RoleP];
        PlayerFielderForTest(AiPlanRules.RoleP, 21, new Vector3(30f, 0f, 0f));
        DecideAt(100.0);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 25f);
        DecideAt(110.0);
        HeldByForTest(AiPlanRules.RoleSS);
        DecideAt(112.0);
        Assert.IsFalse(_optionPlay);
        Assert.AreEqual(AiPlanRules.KindHold, GetOptionKind(), "the pitcher is away: kept in the infield");
        // Three seconds later the pitcher steps on the mound: two more seconds (#36).
        _fielderAt[AiPlanRules.RoleP] = mound;
        DecideAt(115.0);
        Assert.AreEqual(0, releaseRequests, "not the moment the pitcher arrives");
        Assert.AreEqual(AiPlanRules.KindThrow, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
        Assert.IsTrue(Mathf.Abs(GetRowFloat(AiPlanRules.RoleSS - FirstRole, AiPlanRules.FActionDelay) - playReturnSeconds) < 0.0001f, "the release time is in the plan");
        // The pitcher leaves a second later and comes back: counted again.
        _fielderAt[AiPlanRules.RoleP] = new Vector3(30f, 0f, 0f);
        DecideAt(116.0);
        Assert.AreEqual(AiPlanRules.KindHold, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
        _fielderAt[AiPlanRules.RoleP] = mound;
        DecideAt(116.5);
        DecideAt(117.1);
        Assert.AreEqual(0, releaseRequests, "two seconds after the first arrival is too early");
        DecideAt(118.4);
        Assert.AreEqual(0, releaseRequests);
        DecideAt(118.51);
        Assert.AreEqual(1, releaseRequests);
        Assert.IsFalse(_execDrop);
        Assert.IsTrue((_execTarget - (mound + Vector3.up * 1.6f)).magnitude < 0.001f, "1.6 m above the pitcher's feet (#35)");
    }

    [TsukimiTest]
    public void ARunThatWouldCrossAFenceEndsHalfAMetreShortOfIt()
    {
        Vector3 from = new Vector3(0f, 0f, 80f);
        Vector3 to = new Vector3(0f, 0f, 110f);
        // The fence is 20 m along the line: the run ends at 19.5 m (#30).
        Vector3 stop = AiPlanRules.FenceStop(from, to, 20f, 0.5f);
        Assert.IsTrue((stop - new Vector3(0f, 0f, 99.5f)).magnitude < 0.001f);
        // A fielder already against the fence stays where it is; it never backs away from it.
        stop = AiPlanRules.FenceStop(from, to, 0.3f, 0.5f);
        Assert.IsTrue((stop - from).magnitude < 0.001f);
        // The height of the target is kept, the line may be at any angle.
        stop = AiPlanRules.FenceStop(new Vector3(10f, 0f, 10f), new Vector3(40f, 0.2f, 50f), 25f, 0.5f);
        Assert.IsTrue(Flat(stop, new Vector3(10f, 0f, 10f)) > 24.49f && Flat(stop, new Vector3(10f, 0f, 10f)) < 24.51f);
        Assert.IsTrue(Mathf.Abs((stop.x - 10f) * 40f - (stop.z - 10f) * 30f) < 0.01f, "on the same line");
    }

    [TsukimiTest]
    public void TheCatcherStandsAndCatchesBehindThePlateOnTheLineFromSecond()
    {
        Vector3 home = new Vector3(0f, 0f, 0f);
        Vector3 second = new Vector3(0f, 0f, 38.8f);
        // Feet 2.44 m behind the centre of the plate, the catch 1.9 m behind it (#27).
        Assert.IsTrue((AiPlanRules.BehindPlate(home, second, 2.44f) - new Vector3(0f, 0f, -2.44f)).magnitude < 0.001f);
        Assert.IsTrue((AiPlanRules.BehindPlate(home, second, 1.9f) - new Vector3(0f, 0f, -1.9f)).magnitude < 0.001f);
        Assert.IsTrue(Mathf.Abs(catcherStationDepth - 2.44f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(catcherCatchDepth - 1.9f) < 0.0001f);
        // A diamond turned in the scene: still on the line from second through the plate.
        Vector3 behind = AiPlanRules.BehindPlate(new Vector3(5f, 1f, 5f), new Vector3(35f, 1f, 45f), 2.5f);
        Assert.IsTrue((behind - new Vector3(3.5f, 1f, 3f)).magnitude < 0.001f);
    }

    [TsukimiTest]
    public void ALeftHandedBatterPutsTheShortstopOnSecondToHoldTheRunner()
    {
        Mimic.Join();
        ResetForTest();
        PlayerFielderForTest(AiPlanRules.RoleP, 21, _stationPoints[AiPlanRules.RoleP]);
        RunnerForTest(0, AiPlanRules.Base2, false);
        // The batter stands on the first base side of the plate.
        _batterHere = true;
        _batterAt = _basePoints[AiPlanRules.BaseHome] + (_basePoints[AiPlanRules.Base1] - _basePoints[AiPlanRules.Base3]).normalized * 0.9f;
        Assert.IsTrue(BatterLeftHanded());
        DecideAt(100.0);
        Assert.AreEqual(AiPlanRules.RoleSS, CoverOfBaseForTest(AiPlanRules.Base2), "the shortstop holds the runner");
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role2B)));
        // On the third base side (right-handed), and with no batter known: the second baseman.
        _batterAt = _basePoints[AiPlanRules.BaseHome] - (_basePoints[AiPlanRules.Base1] - _basePoints[AiPlanRules.Base3]).normalized * 0.9f;
        Assert.IsFalse(BatterLeftHanded());
        DecideAt(100.5);
        Assert.AreEqual(AiPlanRules.Role2B, CoverOfBaseForTest(AiPlanRules.Base2));
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleSS)));
        _batterHere = false;
        Assert.IsFalse(BatterLeftHanded());
    }

    [TsukimiTest]
    public void TheIconOfAThrowNamesItsTargetAndAHoldForThePitcherShowsTheWait()
    {
        Assert.AreEqual(AiPlanRules.IconThrow, AiPlanRules.IconState(AiPlanRules.KindThrow, AiPlanRules.Base2));
        Assert.AreEqual(AiPlanRules.IconWait, AiPlanRules.IconState(AiPlanRules.KindThrow, AiPlanRules.ThrowToPitcher), "the return to the pitcher is a wait until it leaves");
        Assert.AreEqual(AiPlanRules.IconWait, AiPlanRules.IconState(AiPlanRules.KindHold, AiPlanRules.HoldForPitcher));
        Assert.AreEqual(AiPlanRules.IconBall, AiPlanRules.IconState(AiPlanRules.KindHold, 0), "holding for a play: the ball");
        Assert.AreEqual(AiPlanRules.IconBall, AiPlanRules.IconState(AiPlanRules.KindCarry, AiPlanRules.Base1));
        Assert.AreEqual(AiPlanRules.IconBall, AiPlanRules.IconState(AiPlanRules.KindChase, 0));
        Assert.AreEqual(AiPlanRules.IconNone, AiPlanRules.IconState(AiPlanRules.KindStation, 0));
        Assert.AreEqual(AiPlanRules.IconNone, AiPlanRules.IconState(AiPlanRules.KindField, 0));
        Assert.AreEqual(AiPlanRules.IconNone, AiPlanRules.IconState(AiPlanRules.KindCover, AiPlanRules.Base1));
        Assert.AreEqual("1", AiPlanRules.IconLabel(AiPlanRules.IconTargetCell(AiPlanRules.Base1)));
        Assert.AreEqual("3", AiPlanRules.IconLabel(AiPlanRules.IconTargetCell(AiPlanRules.Base3)));
        Assert.AreEqual("H", AiPlanRules.IconLabel(AiPlanRules.IconTargetCell(AiPlanRules.BaseHome)));
        Assert.AreEqual("P", AiPlanRules.IconLabel(AiPlanRules.IconTargetCell(AiPlanRules.ThrowToPitcher)));
        Assert.AreEqual("SS", AiPlanRules.IconLabel(AiPlanRules.IconTargetCell(AiPlanRules.ThrowToRole + AiPlanRules.RoleSS)), "the relay man");
        Assert.AreEqual("2", AiPlanRules.IconLabel(AiPlanRules.IconTargetCell(AiPlanRules.Base2)));
    }

    [TsukimiTest]
    public void AnAiTagsWhereTheRunnerReallyIsAndNotBeforeItHasHeldTheBallForItsTagWait()
    {
        Mimic.Join();
        ResetForTest();
        Vector3 feet = _stationPoints[AiPlanRules.Role2B];
        _holdSince = 100.0;
        // The runner stands within reach, the ball was caught 0.1 s ago: no tag yet (#32).
        Assert.IsFalse(TagDue(0, feet, feet + new Vector3(0.5f, 0f, 0f), Vector3.zero, 0f, 100.1), "not before the tag wait");
        Assert.IsFalse(TagDue(0, feet, feet + new Vector3(0.5f, 0f, 0f), Vector3.zero, 0f, 100.29));
        // Still there once 0.3 s have passed: tagged then, once.
        Assert.IsTrue(TagDue(0, feet, feet + new Vector3(0.5f, 0f, 0f), Vector3.zero, 0f, 100.31), "tagged when the wait is over");
        Assert.IsFalse(TagDue(0, feet, feet + new Vector3(0.5f, 0f, 0f), Vector3.zero, 0f, 100.4), "the same contact");
        // Shown 2.4 m away, running at the holder at 6 m/s, shown 0.3 s late: really 0.6 m away.
        Assert.IsTrue(TagDue(1, feet, feet + new Vector3(2.4f, 0f, 0f), new Vector3(-6f, 0f, 0f), 0.3f, 101.0), "the estimated position is within reach");
        // Shown within reach but really past the holder by now: no tag.
        Assert.IsFalse(TagDue(2, feet, feet + new Vector3(0.5f, 0f, 0f), new Vector3(6f, 0f, 0f), 0.3f, 101.0), "the runner is 2.3 m away by now");
        // The delay is not known: the shown position.
        Assert.IsTrue(TagDue(2, feet, feet + new Vector3(0.5f, 0f, 0f), new Vector3(6f, 0f, 0f), 0f, 101.1));
        Assert.IsTrue(Mathf.Abs(tagReach - 0.9f) < 0.0001f, "the reach is unchanged");
    }

    [TsukimiTest]
    public void AChaseAlongTheSameLineIsNotSentAgainUntilItsPointIsNear()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        Vector3 feet = _stationPoints[AiPlanRules.Role2B];
        PlayerRunnerForTest(0, 31, AiPlanRules.Base1, false, feet + new Vector3(3f, 0f, 0f));
        _runnerVelocity[0] = new Vector3(5f, 0f, 0f);
        HeldByForTest(AiPlanRules.Role2B);
        _ballPosition = feet;
        DecideAt(101.0);
        Assert.AreEqual(AiPlanRules.KindChase, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role2B)));
        int revision = _revision;
        Vector3 to = RowToForTest(AiPlanRules.Role2B);
        // 0.3 s later the runner is 1.5 m further on the same course: the point where the
        // holder catches them up is further along the same line. The body is already running
        // there, so nothing is sent.
        _runnerAt[0] = feet + new Vector3(4.5f, 0f, 0f);
        DecideAt(101.3);
        Assert.AreEqual(AiPlanRules.KindChase, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.Role2B)));
        Assert.AreEqual(revision, _revision, "the same line: not sent again");
        Assert.IsTrue(Flat(RowToForTest(AiPlanRules.Role2B), to) < 0.001f);
        // The runner turns off that line: a new row.
        _runnerAt[0] = feet + new Vector3(4.5f, 0f, 3f);
        _runnerVelocity[0] = new Vector3(0f, 0f, 5f);
        DecideAt(101.6);
        Assert.IsTrue(_revision > revision, "off the line: sent");
    }

    // ---- The first step and the reset in practice ----

    // The fielder is on its way back to its station from `offset` beside it since `start`.
    private void WalkBackForTest(int role, Vector3 offset, double start)
    {
        int r = role - FirstRole;
        int at = r * AiPlanRules.FloatsPerRow;
        Vector3 to = _stationPoints[role];
        _rows[r] = AiPlanRules.Pack(AiPlanRules.RoleCount + role, AiPlanRules.KindStation, 0, false);
        _rowFloats[at + AiPlanRules.FFromX] = to.x + offset.x;
        _rowFloats[at + AiPlanRules.FFromZ] = to.z + offset.z;
        _rowFloats[at + AiPlanRules.FToX] = to.x;
        _rowFloats[at + AiPlanRules.FToZ] = to.z;
        _rowFloats[at + AiPlanRules.FStartSpeed] = initialSpeed;
        _rowStart[r] = start;
        _sentKnown[r] = false;
    }

    // The fielder of `role`, on its way back since 109.0, keeps that run after the hit at 110.0
    // for `reaction` seconds and goes for the ball then, from where it is: 0, or the first step
    // that went wrong.
    private int WaitsOnTheRunForTest(int role, float reaction)
    {
        int r = role - FirstRole;
        _tickWant = -1f;
        DecideAt(110.0);
        if (GetChaseRole() != role) return 1;
        if (AiPlanRules.RowKind(GetRow(r)) != AiPlanRules.KindStation) return 2;
        if (GetRowStart(r) != 109.0) return 3;
        // Decided again when the reaction time is over, or sooner.
        if (!(_tickWant > 0f && _tickWant <= reaction + 0.021f)) return 4;
        AdvancePathForTest(reaction - 0.05f);
        DecideAt(110.0 + reaction - 0.05);
        if (AiPlanRules.RowKind(GetRow(r)) != AiPlanRules.KindStation || GetRowStart(r) != 109.0) return 5;
        double due = 110.0 + reaction + 0.02;
        AdvancePathForTest(0.05f);
        Vector3 feet = RowFeet(r, due);
        DecideAt(due);
        if (GetChaseRole() != role) return 6;
        if (AiPlanRules.RowKind(GetRow(r)) != AiPlanRules.KindField) return 7;
        if (GetRowStart(r) != due) return 8;
        if (Flat(RowFeet(r, due), feet) > 0.001f) return 9;
        return 0;
    }

    [TsukimiTest]
    public void AnInfielderOnTheRunReactsNoSoonerThanOneThatStandsAndCoversStartAtOnce()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        WalkBackForTest(AiPlanRules.RoleSS, new Vector3(-10f, 0f, 0f), 109.0);
        WalkBackForTest(AiPlanRules.Role1B, new Vector3(10f, 0f, 0f), 109.0);
        RunnerForTest(0, 0, true);
        GrounderForTest(_stationPoints[AiPlanRules.RoleSS], 20f);
        Assert.AreEqual(0, WaitsOnTheRunForTest(AiPlanRules.RoleSS, reactionSeconds), "the run goes on for the reaction time, then it goes for the ball");
        Assert.AreEqual(AiPlanRules.Role1B, CoverOfBaseForTest(AiPlanRules.Base1));
        Assert.AreEqual(110.0, GetRowStart(AiPlanRules.Role1B - FirstRole), "a cover needs no reaction time");
    }

    [TsukimiTest]
    public void AnOutfielderOnTheRunReactsAfterTheOutfieldersReactionTime()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        WalkBackForTest(AiPlanRules.RoleLF, new Vector3(-20f, 0f, 0f), 109.0);
        FlyForTest(_stationPoints[AiPlanRules.RoleLF] + new Vector3(-12f, 0f, 0f), 5f, 30f);
        Assert.AreEqual(0, WaitsOnTheRunForTest(AiPlanRules.RoleLF, outfieldReactionSeconds), "the run goes on for the reaction time, then it goes for the ball");
    }

    [TsukimiTest]
    public void TheCatcherOnTheRunReactsAfterItsOwnReactionTime()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        WalkBackForTest(AiPlanRules.RoleC, new Vector3(0f, 0f, -12f), 109.0);
        HardGrounderForTest(0f, 3f, 2f);
        Assert.AreEqual(0, WaitsOnTheRunForTest(AiPlanRules.RoleC, catcherReactionSeconds), "the run goes on for the reaction time, then it goes for the ball");
    }

    [TsukimiTest(maxSteps: 2000000)]
    public void AnOutfielderStartsLaterThanAnInfielderAndMeetsTheBallWhereItCanBeByThen()
    {
        Mimic.Join();
        ResetForTest();
        Assert.IsTrue(Mathf.Abs(outfieldReactionSeconds - 0.65f) < 0.0001f);
        // Over the infield and along the ground past the left fielder, 3 to 7 m beside it; the
        // same in practice and in a match.
        for (int run = 0; run < 3; run++)
        {
            ResetForTest();
            attemptRange = 0f;
            viewPractice = run % 2 == 1;
            DecideAt(100.0);
            Vector3 along = StationForTest(1f, -25f + 1.2f * run);
            LinerForTest(along, 40f, 5f, 70f);
            for (int i = 0; i < AiGameSourceBehaviour.PathCapacity; i++)
            {
                float d = 40f * i * AiGameSourceBehaviour.PathStep;
                _path[i] = along * d + new Vector3(0f, d < 70f ? 5f : 0.04f, 0f);
            }
            DecideAt(110.0);
            int lf = AiPlanRules.RoleLF - FirstRole;
            Assert.AreEqual(AiPlanRules.RoleLF, GetChaseRole());
            Assert.IsTrue(System.Math.Abs(AiPlanRules.Delta(110.0, GetRowStart(lf)) - 0.65) < 0.0001, "0.65 s after the hit");
            Vector3 meet = RowToForTest(AiPlanRules.RoleLF);
            float gap = Flat(meet, _stationPoints[AiPlanRules.RoleLF]);
            float time = meet.magnitude / 40f;
            Assert.IsTrue(gap <= catchRadius * 0.6f + AiPlanRules.RunDistance(time - 0.65f, maximumSpeed, acceleration, initialSpeed) + 0.01f, "there in time from its late start");
            // Decided again after the infielders' time is over: still the same start.
            AdvancePathForTest(0.5f);
            double start = GetRowStart(lf);
            DecideAt(110.5);
            Assert.IsTrue(System.Math.Abs(AiPlanRules.Delta(start, GetRowStart(lf))) < 0.0001, "the start is not moved");
        }
    }

    [TsukimiTest]
    public void InPracticeTheResetOfTheBallPutsEverybodyAtTheirPlaceAtOnce()
    {
        Mimic.Join();
        ResetForTest();
        for (int i = 0; i < ContactCapacity; i++) contactActor[i] = 0;
        viewPractice = true;
        DecideAt(100.0);
        RunnerForTest(0, AiPlanRules.Base1, false);
        FlyForTest(_stationPoints[AiPlanRules.RoleLF] + new Vector3(-12f, 0f, 0f), 5f, 30f);
        DecideAt(110.0);
        DecideAt(112.0);
        Assert.IsTrue(Flat(RowFeet(AiPlanRules.RoleLF - FirstRole, 113.0), _stationPoints[AiPlanRules.RoleLF]) > 3f, "the left fielder is away");
        // One of them is already on its way back.
        WalkBackForTest(AiPlanRules.RoleCF, new Vector3(20f, 0f, 0f), 112.5);
        // The machine takes the ball.
        _ballState = AiGameSourceBehaviour.BallNone;
        _ballSerial++;
        int revision = _revision;
        DecideAt(113.0);
        Assert.AreEqual(revision + 1, _revision, "one table");
        for (int role = FirstRole; role <= LastRole; role++)
        {
            Vector3 place = role == AiPlanRules.Role1B ? _basePoints[AiPlanRules.Base1] : _stationPoints[role];
            Assert.IsTrue(Flat(RowFeet(role - FirstRole, 113.0), place) < 0.06f, "at their place at once");
            Assert.IsTrue(Flat(RowFeet(role - FirstRole, 115.0), place) < 0.06f, "and they stay");
        }
        Assert.IsTrue(ContactAt(AiOfRoleForTest(AiPlanRules.Role1B), AiPlanRules.Base1, 113.1), "the first baseman holds the runner on the bag");
        revision = _revision;
        DecideAt(113.2);
        Assert.AreEqual(revision, _revision, "nothing more to send");
    }

    [TsukimiTest]
    public void InAMatchNobodyIsPutBackAtOnce()
    {
        Mimic.Join();
        ResetForTest();
        DecideAt(100.0);
        FlyForTest(_stationPoints[AiPlanRules.RoleLF] + new Vector3(-12f, 0f, 0f), 5f, 30f);
        DecideAt(110.0);
        int lf = AiPlanRules.RoleLF - FirstRole;
        Vector3 feet = RowFeet(lf, 113.0);
        _ballState = AiGameSourceBehaviour.BallNone;
        _ballSerial++;
        DecideAt(113.0);
        Assert.AreEqual(AiPlanRules.KindStation, AiPlanRules.RowKind(GetRow(lf)));
        Assert.IsTrue(Flat(RowFeet(lf, 113.0), feet) < 0.001f, "it runs back from where it is");
        // Practice, but the ball is in a player's hand (nobody took it for the next one).
        ResetForTest();
        viewPractice = true;
        DecideAt(200.0);
        FlyForTest(_stationPoints[AiPlanRules.RoleLF] + new Vector3(-12f, 0f, 0f), 5f, 30f);
        DecideAt(210.0);
        feet = RowFeet(lf, 213.0);
        PlayerFielderForTest(AiPlanRules.RoleP, 21, _stationPoints[AiPlanRules.RoleP]);
        _ballState = AiGameSourceBehaviour.BallHeld;
        _ballHolder = 21;
        _ballSerial++;
        DecideAt(213.0);
        Assert.IsTrue(Flat(RowFeet(lf, 213.0), feet) < 0.001f, "a player pitches: nobody jumps");
    }

    // ---- Flies (issue #113) ----

    // When FlyForTest's ball has come down to `low`, by the same parabola.
    private float FallTimeForTest(float seconds, float height, float low)
    {
        return seconds * 0.5f * (1f + Mathf.Sqrt(1f - (low - 0.04f) / height));
    }

    // A player who gets within reach of `point` `spare` seconds before `due`, coming from the left.
    private void PlayerWithTimeToSpareForTest(int role, int id, Vector3 point, float due, float spare)
    {
        float metres = catchRadius * 0.6f + AiPlanRules.RunDistance(due - reactionSeconds - spare, maximumSpeed, acceleration, initialSpeed);
        PlayerFielderForTest(role, id, new Vector3(point.x - metres, 0f, point.z));
    }

    [TsukimiTest(maxSteps: 20000000)]
    public void AFlyIsWaitedForWhereItHasComeDownToTheShoulder()
    {
        Mimic.Join();
        ResetForTest();
        Vector3 landing = new Vector3(4f, 0f, 90f);
        FlyForTest(landing, 5f, 30f);
        DecideAt(100.0);
        Assert.AreEqual(AiPlanRules.RoleCF, GetChaseRole());
        Vector3 to = RowToForTest(AiPlanRules.RoleCF);
        Vector3 expected = landing * (FallTimeForTest(5f, 30f, 1.5f) / 5f);
        Assert.IsTrue(Flat(to, expected) < 0.05f, "where it is at the shoulder, not at the top of the reach");
        // A fielder who is only just in time goes as far as it gets, and no fly is given up for it.
        Vector3 feet = _stationPoints[AiPlanRules.RoleCF];
        int caught = 0;
        for (float x = 14f; x < 32f; x += 0.5f)
        {
            ResetForTest();
            for (int role = FirstRole; role <= LastRole; role++) if (role != AiPlanRules.RoleCF) viewFielders[role] = 0;
            landing = new Vector3(x, 0f, 97.5f);
            FlyForTest(landing, 5f, 30f);
            float early = 0f;
            for (int i = 90; i <= 100 && early == 0f; i += 2)
                if (_path[i].y <= 2.5f && Flat(_path[i], feet) <= 0.6f + AiPlanRules.RunDistance((i - 13) * 0.05f, maximumSpeed, acceleration, initialSpeed) - 0.01f && _path[i].y > 0.05f) early = i * 0.05f;
            DecideAt(200.0 + x * 10f);
            if (early == 0f) continue;
            caught++;
            Assert.IsTrue(_playAt.y > 0.05f && _playAt.y <= 2.5f, "met in the air");
            float due = _playAt.x / x * 5f;
            Assert.IsTrue(due >= early - 0.001f, "never before the first sample it can meet");
            Assert.IsTrue(Flat(_playAt, feet) <= 0.6f + AiPlanRules.RunDistance(due - 0.6f, maximumSpeed, acceleration, initialSpeed) + 0.01f, "in time");
        }
        Assert.IsTrue(caught > 10);
    }

    [TsukimiTest]
    public void ABallThatDropsSlowlyIsMetWhereItComesIntoReach()
    {
        Vector3[] path = new Vector3[8];
        for (int i = 0; i < 8; i++) path[i] = new Vector3(0f, 3f - 0.2f * i, i);
        Assert.AreEqual(3, AiPlanRules.DropIndex(path, 3, 8, 1.5f, 2.5f), "a liner: 4 m/s down");
        for (int i = 0; i < 8; i++) path[i] = new Vector3(0f, Mathf.Max(0.04f, 3f - 0.4f * i), i);
        Assert.AreEqual(4, AiPlanRules.DropIndex(path, 2, 8, 1.5f, 2.5f), "a fly: 8 m/s down");
        Assert.AreEqual(2, AiPlanRules.DropIndex(path, 2, 4, 1.5f, 2.5f), "the path ends first");
        Assert.IsTrue(Mathf.Abs(AiPlanRules.PointAtHeight(path, 4, 1.5f).z - 3.75f) < 0.001f);
        Assert.AreEqual(5, AiPlanRules.DropIndex(path, 5, 8, 1.5f, 2.5f), "low already");
        for (int i = 0; i < 8; i++) path[i] = new Vector3(0f, 1.6f + 0.2f * i, i);
        Assert.AreEqual(1, AiPlanRules.DropIndex(path, 1, 8, 1.5f, 2.5f), "on its way up");
        Assert.IsTrue(AiPlanRules.MetInAir(path, 7, 0f, 2.5f));
        path[3] = new Vector3(0f, 0.0366f, 3f);
        Assert.IsTrue(AiPlanRules.MetInAir(path, 2, 0f, 2.5f) && !AiPlanRules.MetInAir(path, 5, 0f, 2.5f));
        // A high fly drops through the catch range between two looked-at samples.
        for (int i = 0; i < 8; i++) path[i] = new Vector3(0f, i < 5 ? 6.6f - 1.3f * i : 0.04f, i);
        Assert.AreEqual(4, AiPlanRules.DropIndex(path, 4, 8, 1.5f, 2.5f));
        for (int i = 0; i < 8; i++) path[i] = new Vector3(0f, i < 5 ? 8f - 1.3f * i : 0.04f, i);
        Assert.IsTrue(AiPlanRules.MetInAir(path, 6, 0f, 2.5f), "it lands at 5, met at 6");
        Assert.AreEqual(5, AiPlanRules.DropIndex(path, 6, 8, 1.5f, 2.5f));
        Assert.IsTrue(AiPlanRules.PointAtHeight(path, 5, 1.5f).z < 5f);
    }

    [TsukimiTest(maxSteps: 10000000)]
    public void AFlyIsLeftOnlyToAPlayerWithTimeToSpareAndAnAiGoesBehindThem()
    {
        Mimic.Join();
        ResetForTest();
        Vector3 landing = new Vector3(4f, 0f, 80f);
        float due = FallTimeForTest(5f, 30f, 1.5f);
        Vector3 at = landing * (due / 5f);
        PlayerWithTimeToSpareForTest(AiPlanRules.RoleLF, 25, at, due, 0.55f);
        FlyForTest(landing, 5f, 30f);
        DecideAt(100.0);
        Assert.AreEqual(AiPlanRules.RoleCF, GetChaseRole(), "0.55 s to spare is too little");
        Assert.AreEqual(AiPlanRules.KindField, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleCF)));
        // The player turns out faster: the AI on its way keeps the fly.
        _fielderAt[AiPlanRules.RoleLF] = at;
        AdvancePathForTest(1f);
        DecideAt(101.0);
        Assert.AreEqual(AiPlanRules.RoleCF, GetChaseRole());
        ResetForTest();
        PlayerWithTimeToSpareForTest(AiPlanRules.RoleLF, 25, at, due, 0.85f);
        FlyForTest(landing, 5f, 30f);
        DecideAt(200.0);
        Assert.AreEqual(-1, GetChaseRole(), "0.85 s is enough");
        Assert.AreEqual(AiPlanRules.KindBackup, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleCF)), "behind them");
        Vector3 back = RowToForTest(AiPlanRules.RoleCF);
        Assert.IsTrue(Mathf.Abs(Flat(back, at) - backupDistance) < 0.1f && back.z > at.z + 5f);
        // A short fly beyond the infield too, though it is within backupFrom of home.
        ResetForTest();
        landing = new Vector3(20f, 0f, 45f);
        PlayerFielderForTest(AiPlanRules.Role2B, 25, landing);
        FlyForTest(landing, 5f, 30f);
        DecideAt(300.0);
        Assert.AreEqual(-1, GetChaseRole());
        Assert.AreEqual(AiPlanRules.KindBackup, AiPlanRules.RowKind(RowOfRoleForTest(AiPlanRules.RoleRF)));
        // Not behind one over the infield.
        ResetForTest();
        PlayerFielderForTest(AiPlanRules.Role1B, 25, _stationPoints[AiPlanRules.Role1B]);
        FlyForTest(_stationPoints[AiPlanRules.Role1B], 4f, 20f);
        DecideAt(400.0);
        Assert.AreEqual(-1, GetChaseRole());
        Assert.AreEqual(-1, RoleOfKindForTest(AiPlanRules.KindBackup));
        // A liner straight at a player is theirs, however little time is left.
        ResetForTest();
        PlayerFielderForTest(AiPlanRules.RoleSS, 25, _stationPoints[AiPlanRules.RoleSS]);
        LinerForTest(_stationPoints[AiPlanRules.RoleSS], 45f, 1.4f, 70f);
        DecideAt(500.0);
        Assert.AreEqual(-1, GetChaseRole());
    }

    [TsukimiTest(maxSteps: 10000000)]
    public void AnAiTakesAFlyOverFromAPlayerWhoDoesNotGoForIt()
    {
        Mimic.Join();
        ResetForTest();
        Vector3 landing = new Vector3(4f, 0f, 80f);
        float due = FallTimeForTest(6f, 40f, 1.5f);
        Vector3 at = landing * (due / 6f);
        PlayerWithTimeToSpareForTest(AiPlanRules.RoleLF, 25, at, due, 1.5f);
        FlyForTest(landing, 6f, 40f);
        DecideAt(100.0);
        Assert.AreEqual(-1, GetChaseRole());
        Assert.IsTrue(_tickWant > 0f && _tickWant <= yieldCheckSeconds, "checked again in the air");
        Assert.IsTrue(_chaseNote.Contains("\"yieldTo\":25") && _chaseNote.Contains("\"why\":\"hit\""), _chaseNote);
        _chaseNote = "";
        float seconds = 0f;
        while (GetChaseRole() < 0 && seconds < 5.5f)
        {
            seconds += 0.5f;
            AdvancePathForTest(0.5f);
            DecideAt(100.0 + seconds);
            if (GetChaseRole() < 0) Assert.AreEqual("", _chaseNote, "one line a ball");
        }
        Assert.AreEqual(AiPlanRules.RoleCF, GetChaseRole(), "the player never moved");
        Assert.IsTrue(seconds >= 1.5f && seconds <= 2.5f, "once they would be too late");
        Assert.IsTrue(_chaseNote.Contains("\"why\":\"takeover\""), _chaseNote);
        Assert.IsTrue(Flat(RowFeet(AiPlanRules.RoleCF - FirstRole, 100.0 + due), at) <= catchRadius, "and it is there in time");
        _chaseNote = "";
        _fielderAt[AiPlanRules.RoleLF] = at;
        AdvancePathForTest(0.5f);
        DecideAt(100.5 + seconds);
        Assert.AreEqual(AiPlanRules.RoleCF, GetChaseRole(), "not given back");
        Assert.AreEqual("", _chaseNote, "noted once");
        // A player who runs for it keeps it to the end.
        ResetForTest();
        PlayerWithTimeToSpareForTest(AiPlanRules.RoleLF, 25, at, due, 0.8f);
        Vector3 from = _fielderAt[AiPlanRules.RoleLF];
        FlyForTest(landing, 6f, 40f);
        for (float t = 0f; t < due; t += 0.5f)
        {
            float run = AiPlanRules.RunDistance(t - reactionSeconds, maximumSpeed, acceleration, initialSpeed);
            _fielderAt[AiPlanRules.RoleLF] = Vector3.MoveTowards(from, at, run);
            DecideAt(200.0 + t);
            Assert.AreEqual(-1, GetChaseRole(), "theirs");
            AdvancePathForTest(0.5f);
        }
    }
}
