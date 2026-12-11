using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// AI actors on the match side (AiActorRules, docs/development/ai-fielders.md): the id range, the
// duty modes and their edit, and the effective lineup a live play starts with.
public partial class MatchControllerBehaviour
{
    [TsukimiTest]
    public void AiActorIdsAreOutsideEveryOtherIdRange()
    {
        int first = AiActorRules.ActorId(0, 0);
        int last = AiActorRules.ActorId(1, RosterRules.RoleDH);
        Assert.AreEqual(3000000, first);
        Assert.AreEqual(3000019, last);
        Assert.IsTrue(AiActorRules.IsAiActor(first) && AiActorRules.IsAiActor(last));
        Assert.IsFalse(AiActorRules.IsAiActor(first - 1) || AiActorRules.IsAiActor(last + 1));
        Assert.IsFalse(AiActorRules.IsPlayerId(first), "an AI actor is no player");
        Assert.IsTrue(AiActorRules.IsPlayerId(1) && AiActorRules.IsPlayerId(999999));
        Assert.IsFalse(AiActorRules.IsPlayerId(0) || AiActorRules.IsPlayerId(-1) || AiActorRules.IsPlayerId(1000000));
        Assert.IsTrue(first > PlayEvents.SourceEngineBase + AiActorRules.MaxPlayerId, "above the ruling sources");
        Assert.IsTrue(last < PlayEvents.SourceManualBase * 1000, "below the machine pitchers");
        Assert.IsTrue(first > MatchRules.VirtualRunner && first > 0, "never read as nobody");
        Assert.AreEqual(RosterRules.RoleSlot(1, RosterRules.RoleSS), AiActorRules.SlotOf(AiActorRules.ActorId(1, RosterRules.RoleSS)));
        Assert.AreEqual(-1, AiActorRules.SlotOf(12));
    }

    [TsukimiTest]
    public void AnUneditedStateFieldsEmptyPositionsOnly()
    {
        int[] m = MatchRules.NewState();
        Assert.AreEqual(0, MatchRules.FindViolation(m) == 1 ? 1 : 0, "the default duties are valid");
        for (int role = RosterRules.RoleC; role <= RosterRules.RoleRF; role++)
            Assert.AreEqual(AiActorRules.FieldIfEmpty, AiActorRules.FieldMode(m, 0, role));
        Assert.AreEqual(AiActorRules.FieldOff, AiActorRules.FieldMode(m, 0, RosterRules.RoleP), "the P is always a player");
        Assert.AreEqual(AiActorRules.FieldOff, AiActorRules.FieldMode(m, 1, RosterRules.RoleDH), "the DH never fields");
        Assert.AreEqual(AiActorRules.ActorId(1, RosterRules.RoleSS), AiActorRules.FielderOf(AiActorRules.FieldIfEmpty, 1, RosterRules.RoleSS, 0));
        Assert.AreEqual(25, AiActorRules.FielderOf(AiActorRules.FieldIfEmpty, 1, RosterRules.RoleSS, 25));
        Assert.AreEqual(0, AiActorRules.FielderOf(AiActorRules.FieldOff, 1, RosterRules.RoleSS, 0));
        Assert.AreEqual(AiActorRules.ActorId(1, RosterRules.RoleSS), AiActorRules.FielderOf(AiActorRules.FieldAlways, 1, RosterRules.RoleSS, 25));
        Assert.AreEqual(0, AiActorRules.FielderOf(AiActorRules.FieldAlways, 1, RosterRules.RoleP, 0), "never an AI pitcher");
    }

    [TsukimiTest]
    public void DutyModesAreSetPerTeamAndRoleAndCheckedByTheInvariants()
    {
        int[] m = MatchRules.NewState();
        m[MatchRules.Revision] = 1;
        Assert.AreEqual(AiActorRules.Applied, AiActorRules.SetDutyMode(m, 1, RosterRules.RoleSS, AiActorRules.DutyField, AiActorRules.FieldAlways));
        Assert.AreEqual(AiActorRules.Unchanged, AiActorRules.SetDutyMode(m, 1, RosterRules.RoleSS, AiActorRules.DutyField, AiActorRules.FieldAlways));
        Assert.AreEqual(AiActorRules.Applied, AiActorRules.SetDutyMode(m, 0, RosterRules.RoleC, AiActorRules.DutyField, AiActorRules.FieldOff));
        Assert.AreEqual(AiActorRules.FieldAlways, AiActorRules.FieldMode(m, 1, RosterRules.RoleSS));
        Assert.AreEqual(AiActorRules.FieldIfEmpty, AiActorRules.FieldMode(m, 0, RosterRules.RoleSS), "the other team is untouched");
        Assert.AreEqual(AiActorRules.FieldIfEmpty, AiActorRules.FieldMode(m, 1, RosterRules.Role3B), "the other roles are untouched");
        Assert.AreEqual(AiActorRules.FieldOff, AiActorRules.FieldMode(m, 0, RosterRules.RoleC));
        Assert.AreEqual(AiActorRules.Invalid, AiActorRules.SetDutyMode(m, 0, RosterRules.RoleP, AiActorRules.DutyField, AiActorRules.FieldAlways));
        Assert.AreEqual(AiActorRules.Invalid, AiActorRules.SetDutyMode(m, 0, RosterRules.RoleDH, AiActorRules.DutyField, AiActorRules.FieldOff));
        Assert.AreEqual(AiActorRules.Invalid, AiActorRules.SetDutyMode(m, 0, RosterRules.RoleSS, AiActorRules.DutyBat, 1), "reserved duties stay off");
        Assert.AreEqual(AiActorRules.Invalid, AiActorRules.SetDutyMode(m, 0, RosterRules.RoleSS, AiActorRules.DutyField, 3));
        Assert.AreEqual(AiActorRules.Invalid, AiActorRules.SetDutyMode(m, 2, RosterRules.RoleSS, AiActorRules.DutyField, 1));
        Assert.AreEqual(0, MatchRules.FindViolation(m));
        m[AiActorRules.DutyIndex(0, AiActorRules.DutyPitch)] = 1;
        Assert.AreEqual(1, MatchRules.FindViolation(m), "a reserved duty");
        m[AiActorRules.DutyIndex(0, AiActorRules.DutyPitch)] = 0;
        m[AiActorRules.DutyIndex(0, AiActorRules.DutyField)] |= AiActorRules.FieldAlways;
        Assert.AreEqual(1, MatchRules.FindViolation(m), "a field duty for the P");
        m[AiActorRules.DutyIndex(0, AiActorRules.DutyField)] = 3 << (RosterRules.RoleSS * 2);
        Assert.AreEqual(1, MatchRules.FindViolation(m), "mode 3");
    }

    [TsukimiTest]
    public void ResetAndWholeStateCorrectionsKeepTheDutyModes()
    {
        Mimic.Join();
        ResetEditForTest();
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetAiDuty, 1, RosterRules.RoleCF, AiActorRules.DutyField * 4 + AiActorRules.FieldAlways));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpResetMatch, 0, 0));
        Assert.AreEqual(AiActorRules.FieldAlways, GetAiFieldMode(1, RosterRules.RoleCF), "a match reset keeps it");
        int[] proposal = new int[MatchRules.Length];
        MatchRules.Copy(_match, proposal);
        proposal[AiActorRules.DutyIndex(1, AiActorRules.DutyField)] = 0;
        proposal[MatchRules.Balls] = 1;
        Assert.AreEqual(Applied, DecideCorrection(7, true, proposal, 1, _match[MatchRules.Revision], 600.0));
        Assert.AreEqual(1, _match[MatchRules.Balls]);
        Assert.AreEqual(AiActorRules.FieldAlways, GetAiFieldMode(1, RosterRules.RoleCF), "a correction never changes it");
    }

    [TsukimiTest]
    public void OnlyTheUmpireSetsADutyModeAndOnlyWhileDead()
    {
        Mimic.Join();
        ResetEditForTest();
        int op = MatchEditRules.OpSetAiDuty;
        int always = AiActorRules.DutyField * 4 + AiActorRules.FieldAlways;
        _eseq++;
        Assert.AreEqual(RejectedDenied, DecideEdit(8, false, op, 1, RosterRules.RoleSS, always, 0, _match[MatchRules.Revision], _eseq, 500.0, 0f));
        Assert.AreEqual(AiActorRules.FieldIfEmpty, GetAiFieldMode(1, RosterRules.RoleSS));
        int revision = _match[MatchRules.Revision];
        Assert.AreEqual(Applied, EditForTest(op, 1, RosterRules.RoleSS, always));
        Assert.AreEqual(AiActorRules.FieldAlways, GetAiFieldMode(1, RosterRules.RoleSS));
        Assert.AreEqual(revision + 1, _match[MatchRules.Revision], "one correction");
        Assert.AreEqual(CorrectionReasonEditBase + op, GetCorrectionEntry(0, 3));
        Assert.AreEqual(EditUnchanged, EditForTest(op, 1, RosterRules.RoleSS, always));
        Assert.AreEqual(RejectedInvalid, EditForTest(op, 1, RosterRules.RoleP, always));
        Assert.AreEqual(RejectedInvalid, EditForTest(op, 1, RosterRules.RoleSS, AiActorRules.DutyBat * 4 + 1));
        // Practice mode takes it too.
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpResetMatch, 0, 0));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetFieldMode, MatchRules.FieldPractice, 0));
        Assert.AreEqual(Applied, EditForTest(op, 0, RosterRules.RoleLF, AiActorRules.DutyField * 4 + AiActorRules.FieldOff));
        Assert.AreEqual(AiActorRules.FieldOff, GetAiFieldMode(0, RosterRules.RoleLF));
        // Live: refused.
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetFieldMode, MatchRules.FieldMatch, 0));
        _match[MatchRules.Phase] = MatchRules.PhaseInProgress;
        Assert.AreEqual(Applied, StartLiveForTest());
        Assert.AreEqual(RejectedLive, EditForTest(op, 0, RosterRules.RoleLF, always));
    }

    [TsukimiTest]
    public void ALivePlayStartsWithTheDefensesEffectiveLineup()
    {
        Mimic.Join();
        ResetControllerForTest();
        // Top of the first: Home (team 1) fields. Home has no SS; Home's CF hands the fielding over.
        int ss = RosterRules.RoleSlot(1, RosterRules.RoleSS);
        int cf = RosterRules.RoleSlot(1, RosterRules.RoleCF);
        int homeCf = _snapRoles[cf];
        _snapRoles[ss] = 0;
        _snapBatters[RosterRules.OrderSlot(1, RosterRules.RoleSS)] = 0;
        AiActorRules.SetDutyMode(_match, 1, RosterRules.RoleCF, AiActorRules.DutyField, AiActorRules.FieldAlways);
        AiActorRules.SetDutyMode(_match, 1, RosterRules.Role1B, AiActorRules.DutyField, AiActorRules.FieldOff);
        // The offense is not resolved: Away's empty LF stays empty.
        _snapRoles[RosterRules.RoleSlot(0, RosterRules.RoleLF)] = 0;
        _snapBatters[RosterRules.OrderSlot(0, RosterRules.RoleLF)] = 0;
        Assert.AreEqual(Applied, StartLiveForTest());
        int aiSs = AiActorRules.ActorId(1, RosterRules.RoleSS);
        int aiCf = AiActorRules.ActorId(1, RosterRules.RoleCF);
        Assert.AreEqual(aiSs, GetSnapshotRolePlayer(ss), "an empty role is fielded by its AI actor");
        Assert.AreEqual(aiCf, GetSnapshotRolePlayer(cf), "Always replaces the registered player");
        Assert.AreEqual(21 + RosterRules.Role1B, GetSnapshotRolePlayer(RosterRules.RoleSlot(1, RosterRules.Role1B)), "Off keeps the player");
        Assert.AreEqual(21 + RosterRules.RoleP, GetSnapshotRolePlayer(RosterRules.RoleSlot(1, RosterRules.RoleP)), "the P is the player");
        Assert.AreEqual(0, GetSnapshotRolePlayer(RosterRules.RoleSlot(0, RosterRules.RoleLF)), "the offense keeps its roster");
        Assert.AreEqual(0, PlayRules.FindViolation(_play, _playTimes, _baseMatch));
        Assert.IsTrue(PlayRules.IsDefensiveFielder(_play, _baseMatch, aiSs));
        Assert.IsTrue(PlayRules.IsDefensiveFielder(_play, _baseMatch, aiCf));
        Assert.IsFalse(PlayRules.IsDefensiveFielder(_play, _baseMatch, homeCf), "the replaced player does not field");
        Assert.IsFalse(PlayRules.IsDefensiveFielder(_play, _baseMatch, AiActorRules.ActorId(0, RosterRules.RoleLF)), "no AI of the offense");
        Assert.AreEqual(-1, GetSnapshotRoleSlot(homeCf), "so their glove comes off");
        Assert.AreEqual(homeCf, _play[PlayRules.SnapBatters + RosterRules.OrderSlot(1, RosterRules.RoleCF)], "and they still bat");
    }

    [TsukimiTest]
    public void WithoutAReadyRosterNoAiFielderIsNamed()
    {
        ResetControllerForTest();
        int[] roles = new int[RosterRules.RoleTableLength];
        roles[3] = 5;
        Assert.IsFalse(FillAiFielders(roles, RosterRules.TeamHome), "the roster is unknown");
        Assert.AreEqual(5, roles[3], "nothing is written");
        Assert.IsFalse(FillAiFielders(new int[3], RosterRules.TeamHome));
        Assert.IsFalse(FillAiFielders(roles, 2));
    }
}
