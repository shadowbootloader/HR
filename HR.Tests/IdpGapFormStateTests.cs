using HR.Services.Assessments;

namespace HR.Tests;

public class IdpGapFormStateTests
{
    [Fact]
    public void EmployeeSwitch_ClearsLoadedGapsPickAndPrefill()
    {
        var state = new IdpGapFormState();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var gap = Gap("leadership", "رهبری", 50, 80, 30);

        state.SetFormEmployee(first);
        var generation = state.BeginGapLoad(first, planId: null);
        Assert.True(state.TryApplyGapLoad(generation, first, null, new[] { gap }));
        state.Pick(gap);

        Assert.Equal(first, state.GapsEmployeeId);
        Assert.Equal(gap.CompetencyId, state.SelectedCompetencyId);
        Assert.Contains("رهبری", state.ActionText, StringComparison.Ordinal);
        Assert.Equal(string.Empty, state.CurrentLevelText);
        Assert.Equal(string.Empty, state.TargetLevelText);

        state.EmployeeChanged(second);

        Assert.Equal(second, state.FormEmployeeId);
        Assert.Null(state.GapsEmployeeId);
        Assert.Empty(state.Gaps);
        Assert.Null(state.SelectedCompetencyId);
        Assert.Equal(string.Empty, state.ActionText);
        Assert.Equal(IdpGapFormState.DefaultCurrentLevel, state.CurrentLevelText);
        Assert.Equal(IdpGapFormState.DefaultTargetLevel, state.TargetLevelText);
        Assert.Null(state.ValidateGapSave(second));
    }

    [Fact]
    public void LateGapLoad_IsIgnoredAfterEmployeeOrPlanChanges()
    {
        var state = new IdpGapFormState();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var lateGap = Gap("late", "دیررس", 40, 80, 40);

        state.SetFormEmployee(first);
        var firstLoad = state.BeginGapLoad(first, planId: null);
        state.EmployeeChanged(second);
        Assert.False(state.TryApplyGapLoad(firstLoad, first, null, new[] { lateGap }));
        Assert.Empty(state.Gaps);
        Assert.Null(state.GapsEmployeeId);

        state.SetFormEmployee(second);
        var planLoad = state.BeginGapLoad(second, planId: 11);
        state.BeginEditPlan(22, second);
        Assert.False(state.TryApplyGapLoad(planLoad, second, 11, new[] { lateGap }));
        Assert.Empty(state.Gaps);
        Assert.Equal(22, state.EditingPlanId);
    }

    [Fact]
    public void OpeningAnotherPlan_AfterPick_ClearsGapTextAndRestoresLevels()
    {
        var state = new IdpGapFormState();
        var employee = Guid.NewGuid();
        var gap = Gap("leadership", "رهبری", 50, 80, 30);

        state.SetFormEmployee(employee);
        var generation = state.BeginGapLoad(employee, planId: null);
        Assert.True(state.TryApplyGapLoad(generation, employee, null, new[] { gap }));
        state.Pick(gap);
        Assert.False(string.IsNullOrWhiteSpace(state.ActionText));

        state.BeginEditPlan(7, employee);

        Assert.Null(state.SelectedCompetencyId);
        Assert.Empty(state.Gaps);
        Assert.Equal(string.Empty, state.ActionText);
        Assert.Equal(IdpGapFormState.DefaultCurrentLevel, state.CurrentLevelText);
        Assert.Equal(IdpGapFormState.DefaultTargetLevel, state.TargetLevelText);
        Assert.False(state.ShouldSaveFromGap);
        Assert.True(state.EmployeeLocked);
        Assert.Equal("ذخیره تغییرات", state.SaveButtonText);
    }

    [Fact]
    public void Reload_KeepsPickWhenGapRemains_AndTypedTextWithoutPickIsUnchanged()
    {
        var state = new IdpGapFormState();
        var employee = Guid.NewGuid();
        var gap = Gap("leadership", "رهبری", 50, 80, 30);
        var other = Gap("communication", "ارتباطات", 40, 60, 20);

        state.ActionText = "متن دستی بدون انتخاب شکاف";
        Assert.Equal("متن دستی بدون انتخاب شکاف", state.ActionText);
        Assert.False(state.ShouldSaveFromGap);
        Assert.Equal(IdpGapFormState.DefaultCurrentLevel, state.CurrentLevelText);

        state.SetFormEmployee(employee);
        var first = state.BeginGapLoad(employee, 3);
        Assert.True(state.TryApplyGapLoad(first, employee, 3, new[] { gap, other }));
        state.Pick(gap);
        state.ActionText = "شرح ویرایش‌شده توسط کاربر";

        var reload = state.BeginGapLoad(employee, 3);
        Assert.True(state.TryApplyGapLoad(reload, employee, 3, new[] { gap, other }));
        Assert.Equal(gap.CompetencyId, state.SelectedCompetencyId);
        Assert.Equal("شرح ویرایش‌شده توسط کاربر", state.ActionText);
        Assert.True(state.ShouldSaveFromGap);

        state.ClearPick();
        Assert.Null(state.SelectedCompetencyId);
        Assert.Equal("شرح ویرایش‌شده توسط کاربر", state.ActionText);
        Assert.Equal(IdpGapFormState.DefaultCurrentLevel, state.CurrentLevelText);
        Assert.Equal(IdpGapFormState.DefaultTargetLevel, state.TargetLevelText);
        Assert.False(state.ShouldSaveFromGap);
    }

    [Fact]
    public void ClearingUneditedPick_RemovesPrefillAndRestoresDefaultLevels()
    {
        var state = new IdpGapFormState();
        var gap = Gap("leadership", "رهبری", 50, 80, 30);
        state.Pick(gap);
        state.ClearPick();

        Assert.Null(state.SelectedCompetencyId);
        Assert.Equal(string.Empty, state.ActionText);
        Assert.Equal("2", state.CurrentLevelText);
        Assert.Equal("4", state.TargetLevelText);
    }

    [Fact]
    public void AfterCreate_FormEntersEditState_AndRetryDoesNotLookLikeANewPlan()
    {
        var state = new IdpGapFormState();
        var employee = Guid.NewGuid();
        var gap = Gap("leadership", "رهبری", 50, 80, 30);
        state.SetFormEmployee(employee);
        var generation = state.BeginGapLoad(employee, planId: null);
        Assert.True(state.TryApplyGapLoad(generation, employee, null, new[] { gap }));
        state.Pick(gap);
        state.CurrentLevelText = "2";
        state.TargetLevelText = "4";

        Assert.Null(state.EditingPlanId);
        Assert.Equal("ثبت برنامه", state.SaveButtonText);

        state.AfterPlanCreated(15, employee);

        Assert.Equal(15, state.EditingPlanId);
        Assert.True(state.EmployeeLocked);
        Assert.Equal("ویرایش برنامه توسعه فردی", state.FormTitle);
        Assert.Equal("ذخیره تغییرات", state.SaveButtonText);
        Assert.Equal(gap.CompetencyId, state.SelectedCompetencyId);
        Assert.Contains("رهبری", state.ActionText, StringComparison.Ordinal);
        Assert.Equal(employee, state.EmployeeIdForGapSave());
        Assert.Null(state.ValidateGapSave(employee));
        Assert.Contains("برنامه ذخیره شد", IdpGapFormState.PlanSavedActionNotSavedMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_SendsGapsEmployeeId_AndStopsWhenFormEmployeeDiffers()
    {
        var state = new IdpGapFormState();
        var gapsEmployee = Guid.NewGuid();
        var other = Guid.NewGuid();
        var gap = Gap("leadership", "رهبری", 50, 80, 30);

        state.SetFormEmployee(gapsEmployee);
        var generation = state.BeginGapLoad(gapsEmployee, null);
        Assert.True(state.TryApplyGapLoad(generation, gapsEmployee, null, new[] { gap }));
        state.Pick(gap);

        Assert.Equal(gapsEmployee, state.EmployeeIdForGapSave());
        Assert.Null(state.ValidateGapSave(gapsEmployee));

        state.SetFormEmployee(other);
        Assert.Equal(IdpGapFormState.EmployeeMismatchMessage, state.ValidateGapSave(other));
        Assert.Equal(gapsEmployee, state.EmployeeIdForGapSave());
    }

    private static EmployeeCompetencyGapRow Gap(
        string code,
        string title,
        double actual,
        double required,
        double gap)
        => new()
        {
            CompetencyId = Guid.NewGuid(),
            CompetencyCode = code,
            CompetencyTitle = title,
            ActualScore = actual,
            RequiredScore = required,
            Gap = gap
        };
}
