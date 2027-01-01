using Tsukimi;
using VRC.SDKBase;

public partial class PitchSettingsBehaviour
{
    [TsukimiTest]
    public void EveryPitchNameEndsWithTheCodeTheMoundShows()
    {
        Assert.AreEqual("4-Seam 4SFB", texts[TextPitch + PitchType.FourSeam]);
        for (int type = 0; type < PitchType.Count; type++)
        {
            string name = texts[TextPitch + type];
            Assert.IsTrue(name.EndsWith(" " + PitchType.Code(type)), name);
        }
    }

    [TsukimiTest]
    public void ApplyingStateDoesNotScheduleACommit()
    {
        applying = true;
        Edited();
        Assert.IsFalse(commitScheduled);
    }

    [TsukimiTest]
    public void CommitWaitsForTheLastEdit()
    {
        commitDelaySeconds = 0.5f;
        lastEditTime = 10f;
        Assert.IsTrue(CommitRemaining(10.2f) > 0.29f);
        Assert.IsTrue(CommitRemaining(10.5f) <= 0.01f);
        // a later edit pushes the commit back
        lastEditTime = 10.4f;
        Assert.IsTrue(CommitRemaining(10.5f) > 0.39f);
    }

    [TsukimiTest]
    public void TheInnerCoursesAreTheStrikeZone()
    {
        Assert.IsTrue(InZone(PitchPlaylist.CenterCourse));
        Assert.IsTrue(InZone(6) && InZone(18), "the corners of the zone");
        Assert.IsFalse(InZone(0) || InZone(4) || InZone(5) || InZone(9) || InZone(20) || InZone(24), "the ring is balls");
        Assert.AreEqual(accentColor, CourseColor(1 << 5, 5));
        Assert.AreEqual(outsideColor, CourseColor(1 << 5, 9));
        Assert.AreEqual(idleColor, CourseColor(1 << 5, 6));
    }

    [TsukimiTest]
    public void TheDraftHoldsAPitchAndANewTypeStartsFromTheStandard()
    {
        Mimic.Join();
        int saved = PitchPlaylist.PackBuild(PitchType.Knuckle, 0.1f, 0.9f, 0.3f);
        SetDraft(1 << 3, saved);
        Assert.AreEqual(PitchType.Knuckle, draftType);
        Assert.AreEqual(1 << 3, draftMask);
        Assert.AreEqual(saved, DraftBuild(), "the saved parameters come back");
        SelectType(PitchType.Knuckle);
        Assert.AreEqual(saved, DraftBuild(), "choosing the same type keeps them");
        SelectType(PitchType.Sweeper);
        Assert.AreEqual(PitchType.Sweeper, PitchPlaylist.Type(DraftBuild()));
        Assert.AreEqual(0.5f, draftParameters[0], "another type starts from its standard build");
        SelectType(10);
        Assert.AreEqual(PitchType.Sweeper, draftType, "an unknown option is ignored");
        SetDraft(0, saved);
        Assert.AreEqual(PitchPlaylist.CenterMask, draftMask, "no course is the middle");
    }

    [TsukimiTest]
    public void TheLastCourseCannotBeTakenAway()
    {
        Mimic.Join();
        SetDraft(1 << 7, PitchPlaylist.DefaultBuild);
        ToggleCourse(7);
        Assert.AreEqual(1 << 7, draftMask);
        ToggleCourse(24);
        ToggleCourse(7);
        Assert.AreEqual(1 << 24, draftMask);
    }

    [TsukimiTest]
    public void EveryParameterHasItsOwnTexts()
    {
        Assert.AreEqual(0, FirstParameter(PitchType.TwoSeam), "the 4-Seam has none");
        Assert.AreEqual("Velocity", texts[TextParameter + FirstParameter(PitchType.Slider)]);
        Assert.AreEqual("Flutter size", texts[TextParameter + FirstParameter(PitchType.Knuckle) + 2]);
        Assert.AreEqual(TextLow, TextParameter + FirstParameter(PitchType.Count), "one name per parameter");
        Assert.AreEqual("Arm side", texts[TextHigh + FirstParameter(PitchType.Knuckle) + 1]);
    }

    [TsukimiTest]
    public void TheFormsOfAPitcherThatHasSomeCanBeChosen()
    {
        Mimic.Join();
        pitcher.localOnly = true;
        // The pitcher takes edits once it has its state.
        pitcher.SendCustomEvent("_onDeserialization");
        _RefreshForm();
        Assert.AreEqual(-1, shownForm, "a machine has none");
        pitcher.formStates = new string[] { "A", "B", "C" };
        pitcher.formLeftHanded = new bool[3];
        _RefreshForm();
        Assert.AreEqual(0, shownForm);
        Assert.AreEqual("Overhand R1", texts[TextForm + shownForm]);
        _Form2();
        _RefreshForm();
        Assert.AreEqual(2, shownForm);
        Assert.AreEqual("Underhand R1", texts[TextForm + shownForm]);
    }

    [TsukimiTest]
    public void OnlyCommittedPhasesShowACountdown()
    {
        Assert.IsTrue(HasCountdown(BattingPitcherBehaviour.PhaseScheduled));
        Assert.IsTrue(HasCountdown(BattingPitcherBehaviour.PhaseAwaitingContact));
        Assert.IsTrue(HasCountdown(BattingPitcherBehaviour.PhaseResetting));
        Assert.IsFalse(HasCountdown(BattingPitcherBehaviour.PhasePreparing));
        Assert.IsFalse(HasCountdown(BattingPitcherBehaviour.PhaseBallHeld));
        Assert.IsFalse(HasCountdown(BattingPitcherBehaviour.PhaseSyncing));
        Assert.IsFalse(HasCountdown(BattingPitcherBehaviour.PhaseStopped));
        Assert.AreEqual("Waiting for the hit", PhaseTitle(BattingPitcherBehaviour.PhaseAwaitingContact));
        Assert.AreEqual("Pitching", PhaseTitle(BattingPitcherBehaviour.PhaseScheduled));
        Assert.AreEqual("Stopped", PhaseTitle(BattingPitcherBehaviour.PhaseStopped));
    }
}
