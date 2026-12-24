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

    [Fact]
    public void SaveFailureMessage_OnlyWhenPlanSavedAndActionThenFailed()
    {
        Assert.Equal(
            "نقش هدف الزامی است.",
            IdpGapFormState.SaveFailureMessage(
                planSavedThisClick: false,
                actionSaveAttempted: true,
                actionSaved: false,
                "نقش هدف الزامی است."));
        Assert.Equal(
            IdpGapFormState.PlanSavedActionNotSavedMessage + " سطح نامعتبر",
            IdpGapFormState.SaveFailureMessage(
                planSavedThisClick: true,
                actionSaveAttempted: true,
                actionSaved: false,
                "سطح نامعتبر"));
        Assert.Equal(
            "بارگذاری فهرست ناموفق بود.",
            IdpGapFormState.SaveFailureMessage(
                planSavedThisClick: true,
                actionSaveAttempted: true,
                actionSaved: true,
                "بارگذاری فهرست ناموفق بود."));
        Assert.Equal(
            "بارگذاری فهرست ناموفق بود.",
            IdpGapFormState.SaveFailureMessage(
                planSavedThisClick: true,
                actionSaveAttempted: false,
                actionSaved: false,
                "بارگذاری فهرست ناموفق بود."));
    }

    [Fact]
    public void FinishGapLoad_KeepsTextTypedDuringLoad_AndIgnoresStaleLoad()
    {
        var state = new IdpGapFormState();
        var employee = Guid.NewGuid();
        var other = Guid.NewGuid();
        var gap = Gap("leadership", "رهبری", 50, 80, 30);

        state.SetFormEmployee(employee);
        state.ActionText = "متن قبل از بارگذاری";
        state.CurrentLevelText = "2";
        state.TargetLevelText = "4";
        var generation = state.BeginGapLoad(employee, planId: null);

        Assert.True(state.TryFinishGapLoad(
            generation,
            employee,
            null,
            new[] { gap },
            "متن نوشته‌شده هنگام بارگذاری",
            "3",
            "5"));
        Assert.Equal("متن نوشته‌شده هنگام بارگذاری", state.ActionText);
        Assert.Equal("3", state.CurrentLevelText);
        Assert.Equal("5", state.TargetLevelText);
        Assert.Equal(employee, state.GapsEmployeeId);

        var stale = state.BeginGapLoad(employee, planId: null);
        state.EmployeeChanged(other);
        state.ActionText = "متن کارمند جدید";
        Assert.False(state.TryFinishGapLoad(
            stale,
            employee,
            null,
            new[] { gap },
            "نباید اعمال شود",
            "1",
            "1"));
        Assert.Equal("متن کارمند جدید", state.ActionText);
        Assert.Null(state.GapsEmployeeId);
        Assert.Empty(state.Gaps);
    }

    [Fact]
    public void AccessLoss_ClearsGapsPickPrefillAndLevels()
    {
        var state = FilledGapForm(out var gap);
        state.BeginDuplicateConfirmation();

        state.NoteAccessLost();

        Assert.Empty(state.Gaps);
        Assert.Null(state.GapsEmployeeId);
        Assert.Null(state.SelectedCompetencyId);
        Assert.Equal(string.Empty, state.ActionText);
        Assert.Equal(IdpGapFormState.DefaultCurrentLevel, state.CurrentLevelText);
        Assert.Equal(IdpGapFormState.DefaultTargetLevel, state.TargetLevelText);
        Assert.False(state.PendingDuplicateConfirmation);
        Assert.Null(state.EditingPlanId);
        Assert.NotEqual(gap.CompetencyId, state.SelectedCompetencyId);
    }

    [Fact]
    public void LateGapLoad_AfterAccessLoss_IsIgnored()
    {
        var state = new IdpGapFormState();
        var employee = Guid.NewGuid();
        var gap = Gap("leadership", "رهبری", 50, 80, 30);
        state.SetFormEmployee(employee);
        var generation = state.BeginGapLoad(employee, planId: null);

        state.NoteAccessLost();

        Assert.False(state.TryFinishGapLoad(generation, employee, null, new[] { gap }, "نباید برگردد", "1", "1"));
        Assert.False(state.ShouldApplyGapLoadError(generation));
        Assert.Empty(state.Gaps);
        Assert.Equal(string.Empty, state.ActionText);
    }

    [Fact]
    public void LatePlanSave_AfterAccessLoss_DoesNotContinue()
    {
        var state = FilledGapForm(out _);
        var session = state.CaptureSession();

        state.NoteAccessLost();

        Assert.False(state.IsCurrentSession(session));
        Assert.False(state.EmployeeLocked);
        Assert.Null(state.EditingPlanId);
    }

    [Fact]
    public void DuplicateConfirm_AfterAccessLoss_IsNotSent()
    {
        var state = FilledGapForm(out _);
        var session = state.CaptureSession();
        state.BeginDuplicateConfirmation();

        state.NoteAccessLost();

        Assert.False(state.PendingDuplicateConfirmation);
        Assert.False(state.IsCurrentSession(session));
    }

    [Fact]
    public void NewFormAfterAccessLoss_IsNotTouchedByOldSave()
    {
        var state = FilledGapForm(out _);
        var oldSession = state.CaptureSession();
        state.NoteAccessLost();

        state.ActionText = "فرم جدید کاربر";
        state.CurrentLevelText = "3";
        state.TargetLevelText = "5";
        var newSession = state.CaptureSession();

        Assert.False(state.IsCurrentSession(oldSession));
        Assert.True(state.IsCurrentSession(newSession));
        Assert.Equal("فرم جدید کاربر", state.ActionText);
        Assert.Equal("3", state.CurrentLevelText);
        Assert.Equal("5", state.TargetLevelText);
    }

    [Fact]
    public void OrdinaryReloadError_LeavesFormAlone()
    {
        var state = FilledGapForm(out var gap);
        var session = state.CaptureSession();

        Assert.False(IdpGapFormState.ShouldClearFormOnReloadError(unauthorizedAccess: false));
        Assert.True(state.IsCurrentSession(session));
        Assert.Equal(gap.CompetencyId, state.SelectedCompetencyId);
        Assert.Contains("رهبری", state.ActionText, StringComparison.Ordinal);
        Assert.Equal(string.Empty, state.CurrentLevelText);
    }

    [Fact]
    public void UserMovedOn_WithTypedActionNotSaved_AsksForPlanSavedNotice()
    {
        var state = FilledGapForm(out _);
        var session = state.CaptureSession();
        var accessEpoch = state.AccessEpoch;
        state.Reset();

        Assert.Equal(IdpSaveContinuation.UserMovedOn, state.ClassifyContinuation(session, accessEpoch));
        var notice = IdpGapFormState.MovedOnSaveNotice(true, true, true, false, "سرپرست", null);
        Assert.False(notice.Success);
        Assert.Contains(IdpGapFormState.PlanSavedActionNotSavedMessage, notice.Message, StringComparison.Ordinal);
        Assert.Contains("سرپرست", notice.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UserMovedOn_WithEverythingSaved_UsesNormalSuccessNotice()
    {
        var state = FilledGapForm(out _);
        var session = state.CaptureSession();
        var accessEpoch = state.AccessEpoch;
        state.BeginEditPlan(9, Guid.NewGuid());

        Assert.Equal(IdpSaveContinuation.UserMovedOn, state.ClassifyContinuation(session, accessEpoch));
        var notice = IdpGapFormState.MovedOnSaveNotice(true, true, true, true, "سرپرست", null);
        Assert.True(notice.Success);
        Assert.Equal("برنامه ثبت شد", notice.Title);
        Assert.Equal("سرپرست", notice.Message);
    }

    [Fact]
    public void AccessLost_StaysQuiet()
    {
        var state = FilledGapForm(out _);
        var session = state.CaptureSession();
        var accessEpoch = state.AccessEpoch;
        state.NoteAccessLost();

        Assert.Equal(IdpSaveContinuation.AccessLost, state.ClassifyContinuation(session, accessEpoch));
    }

    [Fact]
    public void UserMovedOn_ThenAccessLost_AccessLostWins()
    {
        var state = FilledGapForm(out _);
        var session = state.CaptureSession();
        var accessEpoch = state.AccessEpoch;
        state.Reset();
        state.NoteAccessLost();

        Assert.Equal(IdpSaveContinuation.AccessLost, state.ClassifyContinuation(session, accessEpoch));
    }

    private static IdpGapFormState FilledGapForm(out EmployeeCompetencyGapRow gap)
    {
        var state = new IdpGapFormState();
        var employee = Guid.NewGuid();
        gap = Gap("leadership", "رهبری", 50, 80, 30);
        state.SetFormEmployee(employee);
        var generation = state.BeginGapLoad(employee, planId: 4);
        Assert.True(state.TryApplyGapLoad(generation, employee, 4, new[] { gap }));
        state.Pick(gap);
        return state;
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
