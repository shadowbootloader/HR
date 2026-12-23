using HR.Data.Entities;
using HR.Services.Assessments;

namespace HR.Tests;

public class AssessmentRecordingChoicesTests
{
    private static readonly Guid PersonA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid PersonB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid CycleA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid CycleB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void LateLoadForA_IsDroppedAfterSwitchingToB()
    {
        Assert.False(AssessmentRecordingChoices.ShouldApplyLoad(
            loadGeneration: 1, latestGeneration: 2, loadEmployeeId: PersonA, selectedEmployeeId: PersonB));
    }

    [Fact]
    public void PickForB_SurvivesLateLoadFromA_AndBsOwnLoad()
    {
        Assert.False(AssessmentRecordingChoices.ShouldApplyLoad(1, 2, PersonA, PersonB));
        Assert.True(AssessmentRecordingChoices.ShouldApplyLoad(2, 2, PersonB, PersonB));
        Assert.Equal(CycleB, AssessmentRecordingChoices.CycleToRestore(CycleB, new[] { CycleA, CycleB }));
    }

    [Fact]
    public void PickMadeDuringSamePersonRefresh_IsRestored()
    {
        Assert.True(AssessmentRecordingChoices.ShouldApplyLoad(3, 3, PersonA, PersonA));
        Assert.Equal(CycleA, AssessmentRecordingChoices.CycleToRestore(CycleA, new[] { CycleA }));
    }

    [Fact]
    public void OnlyTheLatestOfTwoLoadsForTheSamePerson_IsApplied()
    {
        Assert.False(AssessmentRecordingChoices.ShouldApplyLoad(4, 5, PersonA, PersonA));
        Assert.True(AssessmentRecordingChoices.ShouldApplyLoad(5, 5, PersonA, PersonA));
    }

    [Fact]
    public void SwitchingFromAToBAndBackToA_DropsTheFirstLoadForA()
    {
        Assert.False(AssessmentRecordingChoices.ShouldApplyLoad(1, 3, PersonA, PersonA));
        Assert.True(AssessmentRecordingChoices.ShouldApplyLoad(3, 3, PersonA, PersonA));
    }

    [Fact]
    public void CycleMissingFromTheList_FallsBackToNone()
    {
        Assert.Null(AssessmentRecordingChoices.CycleToRestore(CycleA, new[] { CycleB }));
        Assert.Null(AssessmentRecordingChoices.CycleToRestore(null, new[] { CycleA }));
    }

    [Fact]
    public void Defaults_AreSelfForOwnRecord_AndManagerOtherwise()
    {
        Assert.Equal(EvaluationTypes.Self, AssessmentRecordingChoices.DefaultEvaluationType(PersonA, PersonA));
        Assert.Equal(EvaluationTypes.Manager, AssessmentRecordingChoices.DefaultEvaluationType(PersonB, PersonA));
        Assert.Equal(EvaluationTypes.Manager, AssessmentRecordingChoices.DefaultEvaluationType(PersonA, null));
        Assert.Equal(EvaluationTypes.Manager, AssessmentRecordingChoices.DefaultEvaluationType(null, PersonA));
    }
}
