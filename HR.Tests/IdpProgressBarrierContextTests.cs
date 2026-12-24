using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// WP-S10 / WP-S11: IDP progress and barriers as display-only context.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class IdpProgressBarrierContextTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private CareerDevelopmentWorkspaceService _workspace = null!;
    private GovernanceAndIdpService _governance = null!;
    private AssessmentEvidenceService _evidence = null!;
    private NineBoxTalentService _talent = null!;
    private RecommendationsWorkspaceService _recommendations = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        var factory = _store.Factory();
        _workspace = new CareerDevelopmentWorkspaceService(factory);
        _governance = new GovernanceAndIdpService(factory);
        _evidence = new AssessmentEvidenceService(factory);
        _talent = new NineBoxTalentService(factory);
        _recommendations = new RecommendationsWorkspaceService(factory);
        SignInRole(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void Progress_CountsCompletedCancelledOverdueAndUnknownDueDates()
    {
        var today = new DateTime(2026, 6, 15);
        var snapshot = IdpProgressBarrierContext.Build(new IdpProgressBarrierBuildRequest
        {
            PlanId = 1,
            EmployeeId = Guid.NewGuid(),
            PlanStatus = IdpStatuses.Active,
            PlanCycleId = Guid.NewGuid(),
            PlanCycleTitle = "چرخه برنامه",
            PlanCycleEndDate = new DateTime(2026, 3, 31),
            Today = today,
            CanViewBarriers = true,
            Actions =
            [
                new() { Status = IdpActionStatuses.Completed, DueDate = today.AddDays(-10) },
                new() { Status = IdpActionStatuses.Planned, DueDate = today.AddDays(-1) },
                new() { Status = IdpActionStatuses.InProgress, DueDate = null },
                new() { Status = IdpActionStatuses.Planned, DueDate = today.AddDays(3) },
                new() { Status = IdpActionStatuses.Cancelled, DueDate = today.AddDays(-20) }
            ]
        });

        Assert.Equal(4, snapshot.CountingActionCount);
        Assert.Equal(1, snapshot.CompletedActionCount);
        Assert.Equal(1, snapshot.CancelledActionCount);
        Assert.Equal(1, snapshot.OverdueOpenActionCount);
        Assert.Equal(1, snapshot.UnknownDueOpenActionCount);
        Assert.Equal(IdpProgressBarrierLabels.CountingSummary(1, 4), snapshot.ProgressSummaryLabel);
        Assert.Equal(IdpProgressBarrierLabels.CancelledSummary(1), snapshot.CancelledSummaryLabel);
        Assert.Contains(IdpProgressBarrierLabels.DueDateUnknown, snapshot.UnknownDueSummaryLabel, StringComparison.Ordinal);
        Assert.Contains(snapshot.OpenActionDueRows, row => row.DueLabel == IdpProgressBarrierLabels.DueDateUnknown);
        Assert.DoesNotContain("۰٪", snapshot.ProgressSummaryLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("0%", snapshot.ProgressSummaryLabel, StringComparison.Ordinal);
        Assert.Contains(IdpProgressBarrierLabels.ContextOnly, snapshot.ContextOnlyLabel, StringComparison.Ordinal);
    }

    [Fact]
    public void Progress_NoActions_ShowsNoActionRecorded_NotZeroPercent()
    {
        var snapshot = IdpProgressBarrierContext.Build(new IdpProgressBarrierBuildRequest
        {
            PlanId = 2,
            EmployeeId = Guid.NewGuid(),
            PlanStatus = IdpStatuses.Draft,
            Today = DateTime.Today,
            CanViewBarriers = true
        });

        Assert.Equal(IdpProgressBarrierLabels.NoActionRecorded, snapshot.ProgressSummaryLabel);
        Assert.Equal(0, snapshot.CountingActionCount);
        Assert.DoesNotContain("%", snapshot.ProgressSummaryLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("٪", snapshot.ProgressSummaryLabel, StringComparison.Ordinal);
        Assert.NotEqual("۰", snapshot.ProgressSummaryLabel);
    }

    [Fact]
    public void NextCycle_UsesEarliestStartAfterPlanCycleEnd_AndStatesMissingCases()
    {
        var planCycle = Guid.NewGuid();
        var later = Guid.NewGuid();
        var earliest = Guid.NewGuid();
        var sameDay = Guid.NewGuid();
        var cycles = new[]
        {
            new IdpProgressBarrierCycleInput { Id = planCycle, Title = "جاری", StartDate = new DateTime(2026, 1, 1), EndDate = new DateTime(2026, 3, 31) },
            new IdpProgressBarrierCycleInput { Id = sameDay, Title = "هم‌روز", StartDate = new DateTime(2026, 3, 31), EndDate = new DateTime(2026, 4, 30) },
            new IdpProgressBarrierCycleInput { Id = later, Title = "دیرتر", StartDate = new DateTime(2026, 7, 1), EndDate = new DateTime(2026, 9, 30) },
            new IdpProgressBarrierCycleInput { Id = earliest, Title = "بعدی", StartDate = new DateTime(2026, 4, 1), EndDate = new DateTime(2026, 6, 30) }
        };

        var found = IdpProgressBarrierContext.Build(PlanRequest(planCycle, "جاری", new DateTime(2026, 3, 31), cycles));
        Assert.True(found.HasNextCycle);
        Assert.Equal(earliest, found.NextCycleId);
        Assert.Equal("بعدی", found.NextCycleLabel);
        Assert.Contains(IdpProgressBarrierLabels.PlanBelongsToEarlierCycle, found.CycleContextLabel, StringComparison.Ordinal);

        var none = IdpProgressBarrierContext.Build(PlanRequest(planCycle, "جاری", new DateTime(2026, 12, 31), cycles));
        Assert.False(none.HasNextCycle);
        Assert.Equal(IdpProgressBarrierLabels.NoNextCycle, none.CycleContextLabel);
        Assert.DoesNotContain(IdpProgressBarrierLabels.PlanBelongsToEarlierCycle, none.CycleContextLabel, StringComparison.Ordinal);
        Assert.True(none.HasPlan);

        var noCycle = IdpProgressBarrierContext.Build(new IdpProgressBarrierBuildRequest
        {
            PlanId = 3,
            EmployeeId = Guid.NewGuid(),
            PlanStatus = IdpStatuses.Active,
            Cycles = cycles,
            Today = DateTime.Today,
            CanViewBarriers = true
        });
        Assert.False(noCycle.PlanHasCycle);
        Assert.Equal(IdpProgressBarrierLabels.CycleUnknown, noCycle.PlanCycleLabel);
        Assert.Equal(IdpProgressBarrierLabels.PlanHasNoCycle, noCycle.CycleContextLabel);
        Assert.False(noCycle.HasNextCycle);
    }

    [Fact]
    public void Barriers_SplitPlanCycleAndUnscoped_AndNeverClaimAbsence()
    {
        var planCycle = Guid.NewGuid();
        var otherCycle = Guid.NewGuid();
        var snapshot = IdpProgressBarrierContext.Build(new IdpProgressBarrierBuildRequest
        {
            PlanId = 4,
            EmployeeId = Guid.NewGuid(),
            PlanStatus = IdpStatuses.Active,
            PlanCycleId = planCycle,
            PlanCycleTitle = "چرخه برنامه",
            PlanCycleEndDate = new DateTime(2026, 3, 31),
            Today = DateTime.Today,
            CanViewBarriers = true,
            Barriers =
            [
                Barrier(1, planCycle, "چرخه برنامه", BarrierFactorCategories.Process, resolved: false),
                Barrier(2, null, null, BarrierFactorCategories.Individual, resolved: true),
                Barrier(3, otherCycle, "چرخه دیگر", BarrierFactorCategories.External, resolved: false)
            ]
        });

        Assert.Equal(2, snapshot.Barriers.Count);
        Assert.Contains(snapshot.Barriers, row => row.CycleScopeLabel == IdpProgressBarrierLabels.BarrierInPlanCycle && !row.IsResolved);
        Assert.Contains(snapshot.Barriers, row => row.CycleScopeLabel == IdpProgressBarrierLabels.BarrierWithoutCycle && row.IsResolved);
        Assert.DoesNotContain(snapshot.Barriers, row => row.Id == 3);
        Assert.Equal(string.Empty, snapshot.BarrierEmptyLabel);
        Assert.DoesNotContain("هیچ مانعی وجود ندارد", snapshot.BarrierEmptyLabel, StringComparison.Ordinal);

        var empty = IdpProgressBarrierContext.Build(new IdpProgressBarrierBuildRequest
        {
            PlanId = 5,
            EmployeeId = Guid.NewGuid(),
            PlanStatus = IdpStatuses.Active,
            PlanCycleId = planCycle,
            PlanCycleTitle = "چرخه برنامه",
            Today = DateTime.Today,
            CanViewBarriers = true
        });
        Assert.Equal(IdpProgressBarrierLabels.NoBarrierRecorded, empty.BarrierEmptyLabel);
        Assert.DoesNotContain("وجود ندارد", empty.BarrierEmptyLabel, StringComparison.Ordinal);

        var noPlanCycle = IdpProgressBarrierContext.Build(new IdpProgressBarrierBuildRequest
        {
            PlanId = 6,
            EmployeeId = Guid.NewGuid(),
            PlanStatus = IdpStatuses.Active,
            Today = DateTime.Today,
            CanViewBarriers = true,
            Barriers =
            [
                Barrier(8, otherCycle, "چرخه دیگر", BarrierFactorCategories.Resource, resolved: false),
                Barrier(9, null, null, BarrierFactorCategories.Managerial, resolved: false)
            ]
        });
        Assert.Equal(2, noPlanCycle.Barriers.Count);
        Assert.Equal(IdpProgressBarrierLabels.PlanCycleUnknownForBarriers, noPlanCycle.BarrierSectionLabel);
        Assert.Contains(noPlanCycle.Barriers, row => row.CycleLabel == IdpProgressBarrierLabels.CycleUnknown);
        Assert.All(noPlanCycle.Barriers, row => Assert.DoesNotContain("RecordedBy", row.Description, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Load_ProgressAndBarriers_ForSelectedPlan()
    {
        var seeded = await SeedPlanWithCycleAsync();
        await AddActionAsync(seeded.PlanId, IdpActionStatuses.Completed, DateTime.Today.AddDays(-2));
        await AddActionAsync(seeded.PlanId, IdpActionStatuses.Cancelled, DateTime.Today.AddDays(-9));
        await AddActionAsync(seeded.PlanId, IdpActionStatuses.Planned, due: null);
        await AddActionAsync(seeded.PlanId, IdpActionStatuses.InProgress, DateTime.Today.AddDays(-1));
        await _evidence.RecordBarrierFactorAsync(seeded.EmployeeId, BarrierFactorCategories.Process, 3, "فرآیند", seeded.PlanCycleId);
        await _evidence.RecordBarrierFactorAsync(seeded.EmployeeId, BarrierFactorCategories.Individual, 2, "فردی بدون چرخه");
        await _evidence.RecordBarrierFactorAsync(seeded.EmployeeId, BarrierFactorCategories.External, 4, "چرخه دیگر", seeded.NextCycleId);

        var snapshot = await _workspace.LoadSelectedIdpContextAsync(seeded.PlanId);
        Assert.Equal(seeded.EmployeeId, snapshot.EmployeeId);
        Assert.Equal(3, snapshot.CountingActionCount);
        Assert.Equal(1, snapshot.CompletedActionCount);
        Assert.Equal(1, snapshot.CancelledActionCount);
        Assert.Equal(1, snapshot.UnknownDueOpenActionCount);
        Assert.Equal(1, snapshot.OverdueOpenActionCount);
        Assert.True(snapshot.HasNextCycle);
        Assert.Equal(seeded.NextCycleId, snapshot.NextCycleId);
        Assert.Equal(2, snapshot.Barriers.Count);
        Assert.DoesNotContain(snapshot.Barriers, row => row.Description == "چرخه دیگر");
        Assert.All(snapshot.Barriers, row => Assert.False(string.IsNullOrWhiteSpace(row.CategoryLabel)));
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task Access_HrAndAdmin_CanReadAnyPlan(string role)
    {
        var seeded = await SeedPlanWithCycleAsync();
        SignInRole(role);
        var snapshot = await _workspace.LoadSelectedIdpContextAsync(seeded.PlanId);
        Assert.Equal(seeded.PlanId, snapshot.PlanId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Access_DepartmentManager_InsideAndOutsideUnit_CurrentlyAllowed(bool insideUnit)
    {
        var units = await SeedTwoUnitsAsync();
        var target = insideUnit ? units.Inside : units.Outside;
        SignInRole(AppRoles.DepartmentManager, units.ManagerId);
        var snapshot = await _workspace.LoadSelectedIdpContextAsync(target.PlanId);
        Assert.Equal(target.EmployeeId, snapshot.EmployeeId);
    }

    [Fact]
    public async Task Access_DefaultEmployee_OwnAllowed_OthersRefused()
    {
        var self = await SeedPlanWithCycleAsync("خود", "کارمند");
        var other = await SeedPlanWithCycleAsync("دیگر", "کارمند");
        SignInRole(AppRoles.Employee, self.EmployeeId);

        var own = await _workspace.LoadSelectedIdpContextAsync(self.PlanId);
        Assert.Equal(self.EmployeeId, own.EmployeeId);

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.LoadSelectedIdpContextAsync(other.PlanId));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, denied.Message);
    }

    [Fact]
    public async Task Access_CustomAccountWithoutEmployeesRead_RefusedOnOthers()
    {
        var self = await SeedPlanWithCycleAsync("خود", "سفارشی");
        var other = await SeedPlanWithCycleAsync("دیگر", "سفارشی");
        SignInCustom(self.EmployeeId, PermissionKeys.CareerDevelopmentRead, PermissionKeys.AssessmentsRead);

        var own = await _workspace.LoadSelectedIdpContextAsync(self.PlanId);
        Assert.Equal(self.EmployeeId, own.EmployeeId);

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.LoadSelectedIdpContextAsync(other.PlanId));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, denied.Message);
    }

    [Fact]
    public async Task Access_WithoutAssessmentsRead_HidesBarriers_ButKeepsProgress()
    {
        var seeded = await SeedPlanWithCycleAsync();
        await _evidence.RecordBarrierFactorAsync(seeded.EmployeeId, BarrierFactorCategories.External, 3, "مانع پنهان", seeded.PlanCycleId);
        SignInCustom(seeded.EmployeeId, PermissionKeys.CareerDevelopmentRead);

        var snapshot = await _workspace.LoadSelectedIdpContextAsync(seeded.PlanId);
        Assert.False(snapshot.CanViewBarriers);
        Assert.Empty(snapshot.Barriers);
        Assert.Equal(IdpProgressBarrierLabels.BarriersHidden, snapshot.BarrierSectionLabel);
        Assert.NotEqual(IdpProgressBarrierLabels.NoBarrierRecorded, snapshot.BarrierEmptyLabel);
        Assert.True(snapshot.HasPlan);
    }

    [Fact]
    public async Task BarrierReads_RequireEmployeeRecord_OwnAllowed_OthersRefused()
    {
        var self = await SeedPlanWithCycleAsync("خود", "مانع");
        var other = await SeedPlanWithCycleAsync("دیگر", "مانع");
        await _evidence.RecordBarrierFactorAsync(self.EmployeeId, BarrierFactorCategories.Process, 2, "خود");
        await _evidence.RecordBarrierFactorAsync(other.EmployeeId, BarrierFactorCategories.Process, 2, "دیگر");

        SignInRole(AppRoles.Viewer);
        Assert.NotEmpty(await _evidence.ListBarrierFactorsAsync(other.EmployeeId));
        Assert.True((await _evidence.GetExternalBarrierSummaryAsync(other.EmployeeId)).ExternalSystemic.TotalCount >= 0);

        SignInRole(AppRoles.Employee, self.EmployeeId);
        Assert.NotEmpty(await _evidence.ListBarrierFactorsAsync(self.EmployeeId));
        Assert.NotNull(await _evidence.GetExternalBarrierSummaryAsync(self.EmployeeId));
        var deniedList = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _evidence.ListBarrierFactorsAsync(other.EmployeeId));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, deniedList.Message);
        var deniedSummary = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _evidence.GetExternalBarrierSummaryAsync(other.EmployeeId));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, deniedSummary.Message);
    }

    [Fact]
    public async Task QueryCount_StaysTheSame_ForFewAndManyRows()
    {
        var few = await SeedPlanWithCycleAsync("کم", "ردیف");
        await AddActionAsync(few.PlanId, IdpActionStatuses.Planned, DateTime.Today.AddDays(2));
        await _evidence.RecordBarrierFactorAsync(few.EmployeeId, BarrierFactorCategories.Process, 2, "یکی", few.PlanCycleId);

        var many = await SeedPlanWithCycleAsync("زیاد", "ردیف");
        for (var i = 0; i < 8; i++)
        {
            await AddActionAsync(many.PlanId, IdpActionStatuses.Planned, DateTime.Today.AddDays(i));
            await _evidence.RecordBarrierFactorAsync(many.EmployeeId, BarrierFactorCategories.Resource, 3, "مانع " + i, many.PlanCycleId);
            await SeedPlanWithCycleAsync("اضافه" + i, "ردیف");
        }

        var fewCount = await CountQueriesAsync(few.PlanId);
        var manyCount = await CountQueriesAsync(many.PlanId);
        Assert.Equal(fewCount, manyCount);
        Assert.InRange(fewCount, 1, 12);
    }

    [Fact]
    public async Task ScoresNineBoxAndRecommendations_StayIdentical_AfterContextLoad()
    {
        var employeeId = await SeedScoredEmployeeAsync();
        var beforePlacement = await _talent.EvaluateNineBoxAsync(employeeId);
        var beforeRecommendations = await SnapshotRecommendationsAsync();

        var withoutPlan = await _workspace.LoadSelectedIdpContextAsync(planId: null, employeeId);
        Assert.False(withoutPlan.HasPlan);
        await AssertScoresUnchangedAsync(employeeId, beforePlacement, beforeRecommendations);

        SignInRole(AppRoles.Hr);
        var plan = await _governance.CreateIdpAsync(new CreateIdpRequest
        {
            EmployeeId = employeeId,
            TargetRoleTitle = "نقش زمینه",
            TargetCareerTrack = CareerTracks.Specialist,
            ReadinessLevel = ReadinessLevels.Developing
        });
        await _governance.AddOrUpdateActionItemAsync(new IdpActionItemInput
        {
            PlanId = plan.Id,
            CurrentLevel = 2,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Training,
            Description = "اقدام زمینه",
            Status = IdpActionStatuses.Completed
        });
        await _evidence.RecordBarrierFactorAsync(employeeId, BarrierFactorCategories.External, 5, "مانع زمینه");

        var withPlanPlacement = await _talent.EvaluateNineBoxAsync(employeeId);
        var withPlanRecommendations = await SnapshotRecommendationsAsync();
        await _workspace.LoadSelectedIdpContextAsync(plan.Id);
        await AssertScoresUnchangedAsync(employeeId, withPlanPlacement, withPlanRecommendations);
    }

    [Fact]
    public void LateLoad_IsIgnoredAfterSelectionChangeAndAccessLoss()
    {
        var state = new IdpProgressBarrierViewState();
        var firstEmployee = Guid.NewGuid();
        var secondEmployee = Guid.NewGuid();
        var first = Snapshot(11, firstEmployee, "اول");
        var second = Snapshot(22, secondEmployee, "دوم");

        var firstGeneration = state.BeginLoad(11, firstEmployee);
        var firstEpoch = state.AccessEpoch;
        var secondGeneration = state.BeginLoad(22, secondEmployee);
        Assert.False(state.TryApply(firstGeneration, firstEpoch, 11, firstEmployee, first));
        Assert.Null(state.Snapshot);
        Assert.True(state.TryApply(secondGeneration, firstEpoch, 22, secondEmployee, second));
        Assert.Equal(22, state.Snapshot?.PlanId);

        var lateGeneration = state.BeginLoad(22, secondEmployee);
        var epochBeforeLoss = state.AccessEpoch;
        state.NoteAccessLost();
        Assert.False(state.TryApply(lateGeneration, epochBeforeLoss, 22, secondEmployee, second));
        Assert.Null(state.Snapshot);
        Assert.False(state.TryApplyError(lateGeneration, epochBeforeLoss, 22, secondEmployee, "دیر"));
        Assert.Null(state.ErrorText);
    }

    [Fact]
    public void FailedLoad_ShowsError_WithoutEmptyOrZeroState()
    {
        var state = new IdpProgressBarrierViewState();
        var employee = Guid.NewGuid();
        var generation = state.BeginLoad(3, employee);
        Assert.True(state.TryApplyError(generation, state.AccessEpoch, 3, employee, "خواندن انجام نشد."));
        Assert.Null(state.Snapshot);
        Assert.Equal("خواندن انجام نشد.", state.ErrorText);
        Assert.DoesNotContain("۰", state.ErrorText, StringComparison.Ordinal);
    }

    [Fact]
    public void UnchangedPageReload_RefreshesSelectedContext_AndKeepsSameSelectionOnScreen()
    {
        Assert.True(IdpProgressBarrierViewState.ShouldRefreshAfterUnchangedPageReload);

        var state = new IdpProgressBarrierViewState();
        var employee = Guid.NewGuid();
        var first = Snapshot(11, employee, "همان");
        var generation = state.BeginLoad(11, employee);
        Assert.True(state.TryApply(generation, state.AccessEpoch, 11, employee, first));

        var refresh = state.BeginLoad(11, employee);
        Assert.True(state.KeepContentWhileLoading);
        Assert.Same(first, state.Snapshot);
        Assert.True(state.IsLoading);

        var updated = Snapshot(11, employee, "تازه");
        Assert.True(state.TryApply(refresh, state.AccessEpoch, 11, employee, updated));
        Assert.Same(updated, state.Snapshot);

        var other = Guid.NewGuid();
        state.BeginLoad(22, other);
        Assert.False(state.KeepContentWhileLoading);
        Assert.Null(state.Snapshot);
    }

    [Fact]
    public void NextCycle_UnknownEndDate_DoesNotGuessALaterCycle()
    {
        var planCycle = Guid.NewGuid();
        var snapshot = IdpProgressBarrierContext.Build(new IdpProgressBarrierBuildRequest
        {
            PlanId = 8,
            EmployeeId = Guid.NewGuid(),
            PlanStatus = IdpStatuses.Active,
            PlanCycleId = planCycle,
            PlanCycleTitle = "چرخه برنامه",
            PlanCycleEndDate = null,
            Cycles =
            [
                new() { Id = Guid.NewGuid(), Title = "بعدی", StartDate = new DateTime(2026, 4, 1), EndDate = new DateTime(2026, 6, 30) }
            ],
            Today = DateTime.Today,
            CanViewBarriers = true
        });

        Assert.True(snapshot.PlanHasCycle);
        Assert.False(snapshot.HasNextCycle);
        Assert.Equal(IdpProgressBarrierLabels.PlanCycleEndUnknown, snapshot.CycleContextLabel);
        Assert.DoesNotContain(IdpProgressBarrierLabels.PlanBelongsToEarlierCycle, snapshot.CycleContextLabel, StringComparison.Ordinal);
    }

    [Fact]
    public void Barriers_UnknownPlanCycle_DoesNotCallACycledBarrierOther()
    {
        var otherCycle = Guid.NewGuid();
        var noPlan = IdpProgressBarrierContext.Build(new IdpProgressBarrierBuildRequest
        {
            EmployeeId = Guid.NewGuid(),
            Today = DateTime.Today,
            CanViewBarriers = true,
            Barriers = [Barrier(1, otherCycle, "چرخه دیگر", BarrierFactorCategories.External, resolved: false)]
        });
        Assert.Equal(IdpProgressBarrierLabels.NoPlanSelectedForBarriers, noPlan.BarrierSectionLabel);
        Assert.Equal(IdpProgressBarrierLabels.BarrierPlanCycleRelationUnknown, Assert.Single(noPlan.Barriers).CycleScopeLabel);
        Assert.DoesNotContain(IdpProgressBarrierLabels.BarrierOtherCycle, noPlan.Barriers[0].CycleScopeLabel, StringComparison.Ordinal);

        var noCycle = IdpProgressBarrierContext.Build(new IdpProgressBarrierBuildRequest
        {
            PlanId = 6,
            EmployeeId = Guid.NewGuid(),
            PlanStatus = IdpStatuses.Active,
            Today = DateTime.Today,
            CanViewBarriers = true,
            Barriers = [Barrier(2, otherCycle, "چرخه دیگر", BarrierFactorCategories.Resource, resolved: false)]
        });
        Assert.Equal(IdpProgressBarrierLabels.PlanCycleUnknownForBarriers, noCycle.BarrierSectionLabel);
        Assert.Equal(IdpProgressBarrierLabels.BarrierPlanCycleRelationUnknown, Assert.Single(noCycle.Barriers).CycleScopeLabel);
    }

    [Fact]
    public void Barriers_OtherCyclesOnly_DoesNotSayNoneRecorded()
    {
        var planCycle = Guid.NewGuid();
        var snapshot = IdpProgressBarrierContext.Build(new IdpProgressBarrierBuildRequest
        {
            PlanId = 7,
            EmployeeId = Guid.NewGuid(),
            PlanStatus = IdpStatuses.Active,
            PlanCycleId = planCycle,
            PlanCycleTitle = "چرخه برنامه",
            PlanCycleEndDate = new DateTime(2026, 3, 31),
            Today = DateTime.Today,
            CanViewBarriers = true,
            Barriers =
            [
                Barrier(3, Guid.NewGuid(), "چرخه دیگر", BarrierFactorCategories.External, resolved: false),
                Barrier(4, Guid.NewGuid(), "چرخه سوم", BarrierFactorCategories.Process, resolved: true)
            ]
        });

        Assert.Empty(snapshot.Barriers);
        Assert.NotEqual(IdpProgressBarrierLabels.NoBarrierRecorded, snapshot.BarrierEmptyLabel);
        Assert.Contains(IdpProgressBarrierLabels.NoBarrierForPlanCycle, snapshot.BarrierEmptyLabel, StringComparison.Ordinal);
        Assert.Contains(IdpProgressBarrierLabels.OtherCycleBarriersExist(2), snapshot.BarrierEmptyLabel, StringComparison.Ordinal);
    }

    [Fact]
    public void NewFormAndEmployeeOnly_ClearSelectedPlan_LateSaveDoesNotReselect()
    {
        var state = new IdpProgressBarrierViewState();
        var employeeA = Guid.NewGuid();
        var employeeB = Guid.NewGuid();
        var generation = state.BeginLoad(11, employeeA);
        Assert.True(state.TryApply(generation, state.AccessEpoch, 11, employeeA, Snapshot(11, employeeA, "الف")));
        Assert.Equal(11, state.SelectedPlanId);

        state.NoteNewPlanForm();
        Assert.Null(state.SelectedPlanId);
        Assert.Null(state.Snapshot);

        state.NoteEmployeeOnlySelection(employeeB);
        Assert.Null(state.SelectedPlanId);
        Assert.Equal(employeeB, state.SelectedEmployeeId);

        Assert.False(state.TrySelectSavedPlan(33, employeeB, saveStillOnCurrentForm: false));
        Assert.Null(state.SelectedPlanId);

        Assert.True(state.TrySelectSavedPlan(33, employeeB, saveStillOnCurrentForm: true));
        Assert.Equal(33, state.SelectedPlanId);
        Assert.Equal(employeeB, state.SelectedEmployeeId);
    }

    [Fact]
    public void AccessLoss_ClearsData_AndKeepsRefusalText()
    {
        var state = new IdpProgressBarrierViewState();
        var employee = Guid.NewGuid();
        var generation = state.BeginLoad(4, employee);
        Assert.True(state.TryApply(generation, state.AccessEpoch, 4, employee, Snapshot(4, employee, "خود")));

        state.NoteAccessLost(EmployeeReadAccess.SelfScopeDeniedMessage);
        Assert.Null(state.Snapshot);
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, state.ErrorText);
        Assert.Null(state.SelectedPlanId);
    }

    private static IdpProgressBarrierBuildRequest PlanRequest(
        Guid planCycleId,
        string title,
        DateTime end,
        IReadOnlyList<IdpProgressBarrierCycleInput> cycles)
        => new()
        {
            PlanId = 9,
            EmployeeId = Guid.NewGuid(),
            PlanStatus = IdpStatuses.Active,
            PlanCycleId = planCycleId,
            PlanCycleTitle = title,
            PlanCycleEndDate = end,
            Cycles = cycles,
            Today = DateTime.Today,
            CanViewBarriers = true
        };

    private static IdpProgressBarrierFactorInput Barrier(
        int id,
        Guid? cycleId,
        string? cycleTitle,
        string category,
        bool resolved)
        => new()
        {
            Id = id,
            EvaluationCycleId = cycleId,
            EvaluationCycleTitle = cycleTitle,
            Category = category,
            Severity = 3,
            Description = "شرح " + id,
            RecordedAt = new DateTime(2026, 2, id),
            ResolvedAt = resolved ? new DateTime(2026, 3, 1) : null
        };

    private static IdpProgressBarrierContextSnapshot Snapshot(int planId, Guid employeeId, string name)
        => new()
        {
            PlanId = planId,
            EmployeeId = employeeId,
            EmployeeName = name,
            HasPlan = true
        };

    private async Task<int> CountQueriesAsync(int planId)
    {
        var recorder = new RecordingInterceptor();
        var workspace = new CareerDevelopmentWorkspaceService(_store.Factory(recorder));
        recorder.CommandTexts.Clear();
        await workspace.LoadSelectedIdpContextAsync(planId);
        return recorder.CommandTexts.Count;
    }

    private async Task AssertScoresUnchangedAsync(
        Guid employeeId,
        NineBoxPlacement beforePlacement,
        RecommendationScoreSnapshot beforeRecommendations)
    {
        var afterPlacement = await _talent.EvaluateNineBoxAsync(employeeId);
        Assert.Equal(beforePlacement.PerformanceScore, afterPlacement.PerformanceScore);
        Assert.Equal(beforePlacement.PotentialScore, afterPlacement.PotentialScore);
        Assert.Equal(beforePlacement.BoxNumber, afterPlacement.BoxNumber);
        Assert.Equal(beforePlacement.PlacementStatus, afterPlacement.PlacementStatus);
        Assert.Equal(beforePlacement.AutomaticPromotion, afterPlacement.AutomaticPromotion);
        Assert.Equal(beforePlacement.AutomaticTermination, afterPlacement.AutomaticTermination);

        var afterRecommendations = await SnapshotRecommendationsAsync();
        Assert.Equal(beforeRecommendations.MatchScores, afterRecommendations.MatchScores);
        Assert.Equal(beforeRecommendations.TalentKinds, afterRecommendations.TalentKinds);
        Assert.Equal(beforeRecommendations.Readiness, afterRecommendations.Readiness);
    }

    private async Task<RecommendationScoreSnapshot> SnapshotRecommendationsAsync()
    {
        var snapshot = await _recommendations.LoadWorkspaceAsync();
        var idps = await _workspace.LoadIdpsAsync();
        return new RecommendationScoreSnapshot(
            snapshot.Matches.Select(item => item.EmployeeId.ToString("N") + ":" + item.MatchScore.ToString("0.###")).ToArray(),
            snapshot.TalentRecommendations.Select(item => item.EmployeeId.ToString("N") + ":" + item.Kind + ":" + item.NineBoxLabel).ToArray(),
            idps.Plans.Select(item => item.Id + ":" + item.ReadinessLevel).ToArray());
    }

    private async Task<SeededPlan> SeedPlanWithCycleAsync(string firstName = "زمینه", string lastName = "برنامه")
    {
        SignInRole(AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync(firstName, lastName);
        var planCycle = await SeedCycleAsync("PLAN", new DateTime(2026, 1, 1), new DateTime(2026, 3, 31));
        var nextCycle = await SeedCycleAsync("NEXT", new DateTime(2026, 4, 1), new DateTime(2026, 6, 30));
        var plan = await _governance.CreateIdpAsync(new CreateIdpRequest
        {
            EmployeeId = employeeId,
            EvaluationCycleId = planCycle,
            TargetRoleTitle = "نقش زمینه",
            TargetCareerTrack = CareerTracks.Specialist,
            ReadinessLevel = ReadinessLevels.Developing,
            Status = IdpStatuses.Active
        });
        return new SeededPlan(employeeId, plan.Id, planCycle, nextCycle);
    }

    private async Task<(Guid ManagerId, SeededPlan Inside, SeededPlan Outside)> SeedTwoUnitsAsync()
    {
        var insideDept = await SeedDepartmentAsync("واحد خود");
        var outsideDept = await SeedDepartmentAsync("واحد دیگر");
        var managerId = await SeedEmployeeAsync("مدیر", "واحد", insideDept);
        var insideId = await SeedEmployeeAsync("داخل", "واحد", insideDept);
        var outsideId = await SeedEmployeeAsync("خارج", "واحد", outsideDept);
        return (managerId, await CreatePlanForEmployeeAsync(insideId), await CreatePlanForEmployeeAsync(outsideId));
    }

    private async Task<SeededPlan> CreatePlanForEmployeeAsync(Guid employeeId)
    {
        SignInRole(AppRoles.Hr);
        var planCycle = await SeedCycleAsync("UNIT", new DateTime(2026, 1, 1), new DateTime(2026, 3, 31));
        var nextCycle = await SeedCycleAsync("UNITN", new DateTime(2026, 4, 1), new DateTime(2026, 6, 30));
        var plan = await _governance.CreateIdpAsync(new CreateIdpRequest
        {
            EmployeeId = employeeId,
            EvaluationCycleId = planCycle,
            TargetRoleTitle = "نقش واحد",
            TargetCareerTrack = CareerTracks.Specialist,
            ReadinessLevel = ReadinessLevels.Developing
        });
        return new SeededPlan(employeeId, plan.Id, planCycle, nextCycle);
    }

    private async Task AddActionAsync(int planId, string status, DateTime? due)
    {
        SignInRole(AppRoles.Hr);
        await _governance.AddOrUpdateActionItemAsync(new IdpActionItemInput
        {
            PlanId = planId,
            CurrentLevel = 2,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Training,
            Description = "اقدام " + status,
            Status = status,
            DueDate = due
        });
    }

    private async Task<Guid> SeedScoredEmployeeAsync()
    {
        var employeeId = await SeedEmployeeAsync("نمره", "ثابت");
        var performanceId = await SeedAssessmentAsync("perf-ctx", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-ctx", EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(performanceId, employeeId, 82, new DateTime(2026, 1, 10));
        await SeedSubmittedAttemptAsync(performanceId, employeeId, 84, new DateTime(2026, 2, 10));
        await SeedSubmittedAttemptAsync(potentialId, employeeId, 88, new DateTime(2026, 3, 10));
        return employeeId;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short? departmentId = null)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }

        var seq = ++_seq;
        var emp = SqlitePersonnelStore.NewEmployee($"610000{seq:D4}", $"idp-ctx-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
        if (departmentId.HasValue)
        {
            db.EmployeeSupplements.Add(new EmployeeSupplement
            {
                EmployeeSupplementId = Guid.NewGuid(),
                EmployeeId = emp.EmployeeId,
                PositionTitle = "کارشناس",
                InsuranceTypeId = 1,
                CooperationTypeId = 1,
                StartDate = new DateTime(2024, 1, 1),
                Salary = 10000000m,
                PersonnelCode = $"C-{seq:D5}",
                DepartmentId = departmentId
            });
        }

        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = $"{title}-{++_seq}", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedCycleAsync(string code, DateTime start, DateTime end)
    {
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = code + "-" + (++_seq),
            Title = "چرخه " + code,
            StartDate = start,
            EndDate = end,
            Status = EvaluationCycleStatuses.Active,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private async Task<Guid> SeedAssessmentAsync(string code, string axis)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = code + "-" + (++_seq),
            Title = code,
            Category = "استعداد",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            EvaluationAxis = axis,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private async Task SeedSubmittedAttemptAsync(Guid assessmentId, Guid employeeId, double totalScore, DateTime submittedAt)
    {
        await using var db = _store.Open();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-10),
            SubmittedAt = submittedAt,
            TotalScore = totalScore
        });
        await db.SaveChangesAsync();
    }

    private static void SignInRole(string role, Guid? employeeId = null)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            EmployeeId = employeeId,
            Roles = new[] { role }
        });
    }

    private static void SignInCustom(Guid employeeId, params string[] permissions)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "custom-reader",
            DisplayName = "خواننده سفارشی",
            EmployeeId = employeeId,
            Roles = Array.Empty<string>()
        });
        PermissionRuntime.Replace(Guid.Empty, permissions, lastAdminSafety: false);
    }

    private sealed record SeededPlan(Guid EmployeeId, int PlanId, Guid PlanCycleId, Guid NextCycleId);

    private sealed record RecommendationScoreSnapshot(
        IReadOnlyList<string> MatchScores,
        IReadOnlyList<string> TalentKinds,
        IReadOnlyList<string> Readiness);
}
