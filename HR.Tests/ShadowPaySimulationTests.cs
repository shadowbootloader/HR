using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Compensation;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Shadow pay simulation writes scenario rows only. Salary, snapshots, and adjustment logs stay unchanged.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ShadowPaySimulationTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private ShadowPaySimulationService _shadow = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        _shadow = new ShadowPaySimulationService(_store.Factory());
        SignIn(AppRoles.Hr);
        await SeedLookupsAsync();
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task RunAsync_DoesNotModifySalarySnapshotOrAdjustmentLog()
    {
        var departmentId = await SeedDepartmentAsync("مالی");
        var employeeId = await SeedEmployeeAsync("سارا", "حقوق", departmentId, 50_000_000m, new DateTime(2020, 1, 1));
        await SeedRulesAsync();
        await SeedSnapshotAsync(employeeId, 61_000_000m);
        await SeedAdjustmentLogAsync(employeeId, 50_000_000m, 61_000_000m);

        var before = await CapturePayStateAsync();
        var asOf = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);
        var scenario = await _shadow.RunAsync(new ShadowPayScenarioDraft
        {
            Title = "سناریوی بدون نوشتن حقوق",
            AsOfDateUtc = asOf
        });

        Assert.NotEqual(Guid.Empty, scenario.Id);
        Assert.Single(scenario.Employees);
        Assert.Equal(61_000_000m, scenario.Employees[0].CurrentSalary);
        Assert.Equal(ShadowPayCurrentSalarySources.SnapshotTotalPackage, scenario.Employees[0].CurrentSalarySource);

        var after = await CapturePayStateAsync();
        Assert.Equal(before.Salary, after.Salary);
        Assert.Equal(before.SnapshotCount, after.SnapshotCount);
        Assert.Equal(before.SnapshotPackage, after.SnapshotPackage);
        Assert.Equal(before.SnapshotFingerprint, after.SnapshotFingerprint);
        Assert.Equal(before.LogCount, after.LogCount);
        Assert.Equal(before.LogNewTotal, after.LogNewTotal);

        await using var db = _store.Open();
        Assert.Equal(1, await db.ShadowPayScenarios.CountAsync());
        Assert.Equal(1, await db.ShadowPayScenarioEmployees.CountAsync());
    }

    [Fact]
    public async Task TwoRuns_WithSameInputsAndAsOfDate_AreRepeatable()
    {
        var departmentId = await SeedDepartmentAsync("عملیات");
        var employeeId = await SeedEmployeeAsync("رضا", "تکرار", departmentId, 40_000_000m, new DateTime(2019, 3, 1));
        await SeedRulesAsync();
        var assessmentId = await SeedAssessmentAsync("shadow-repeat");
        await SeedAttemptAsync(assessmentId, employeeId, 82, new DateTime(2026, 4, 1, 9, 0, 0, DateTimeKind.Utc));

        var asOf = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);
        var first = await _shadow.RunAsync(new ShadowPayScenarioDraft
        {
            Title = "تکرار اول",
            Code = "SHD-REPEAT-1",
            AsOfDateUtc = asOf
        });
        var second = await _shadow.RunAsync(new ShadowPayScenarioDraft
        {
            Title = "تکرار دوم",
            Code = "SHD-REPEAT-2",
            AsOfDateUtc = asOf
        });

        Assert.Equal(first.PolicyFingerprint, second.PolicyFingerprint);
        Assert.Equal(first.Employees[0].SimulatedTotal, second.Employees[0].SimulatedTotal);
        Assert.Equal(first.Employees[0].Delta, second.Employees[0].Delta);
        Assert.Equal(first.Employees[0].InputScoreSource, second.Employees[0].InputScoreSource);
        Assert.Equal(ShadowPayInputScoreSources.LatestAttempt, first.Employees[0].InputScoreSource);
        Assert.Equal(82, first.Employees[0].InputScore);
    }

    [Fact]
    public async Task ScoreResolution_PrefersPublishedAggregate_ThenLatestAttempt_ThenNull()
    {
        var departmentId = await SeedDepartmentAsync("ارزیابی");
        var publishedId = await SeedEmployeeAsync("مینا", "انتشار", departmentId, 45_000_000m, new DateTime(2021, 1, 1));
        var attemptIdEmp = await SeedEmployeeAsync("نیما", "تلاش", departmentId, 45_000_000m, new DateTime(2021, 1, 1));
        var noneId = await SeedEmployeeAsync("لیلا", "بدون", departmentId, 45_000_000m, new DateTime(2021, 1, 1));
        await SeedRulesAsync();

        var cycleId = await SeedCycleAsync("CYC-SHADOW-1", "دوره سایه");
        var policyVersionId = await SeedPolicyVersionAsync("AGG-SHADOW");
        var assessmentId = await SeedAssessmentAsync("shadow-score");
        await SeedAttemptAsync(assessmentId, publishedId, 55, new DateTime(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc), cycleId);
        await SeedAttemptAsync(assessmentId, attemptIdEmp, 71, new DateTime(2026, 3, 2, 8, 0, 0, DateTimeKind.Utc), cycleId);
        await SeedAttemptAsync(assessmentId, attemptIdEmp, 88, new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc), cycleId);

        await InsertAggregateAsync(publishedId, cycleId, policyVersionId, 12, EvaluationAggregateStatuses.Draft);
        await InsertAggregateAsync(publishedId, cycleId, policyVersionId, 18, EvaluationAggregateStatuses.Superseded);
        var older = Guid.Parse("00000000-0000-0000-0000-000000000011");
        var newer = Guid.Parse("ffffffff-ffff-ffff-ffff-fffffffffff1");
        var computedAt = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        await InsertAggregateAsync(publishedId, cycleId, policyVersionId, 40, EvaluationAggregateStatuses.Published, older, computedAt);
        await InsertAggregateAsync(publishedId, cycleId, policyVersionId, 93, EvaluationAggregateStatuses.Published, newer, computedAt);

        var scenario = await _shadow.RunAsync(new ShadowPayScenarioDraft
        {
            Title = "منبع نمره",
            EvaluationCycleId = cycleId,
            AsOfDateUtc = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc)
        });

        var published = Assert.Single(scenario.Employees, item => item.EmployeeId == publishedId);
        Assert.Equal(ShadowPayInputScoreSources.PublishedAggregate, published.InputScoreSource);
        Assert.Equal(93, published.InputScore);
        Assert.Equal(ShadowPaySimulationLabels.PublishedAggregate, published.InputScoreSourceLabel);

        var latest = Assert.Single(scenario.Employees, item => item.EmployeeId == attemptIdEmp);
        Assert.Equal(ShadowPayInputScoreSources.LatestAttempt, latest.InputScoreSource);
        Assert.Equal(88, latest.InputScore);
        Assert.Equal(ShadowPaySimulationLabels.LatestAttempt, latest.InputScoreSourceLabel);

        var none = Assert.Single(scenario.Employees, item => item.EmployeeId == noneId);
        Assert.Null(none.InputScore);
        Assert.Null(none.InputScoreSource);
        Assert.Equal(ShadowPaySimulationLabels.NoScore, none.InputScoreSourceLabel);

        Assert.Equal(1, scenario.PublishedAggregateCount);
        Assert.Equal(1, scenario.LatestAttemptCount);
        Assert.Equal(1, scenario.NoScoreCount);

        await using var db = _store.Open();
        var stored = await db.ShadowPayScenarioEmployees.AsNoTracking()
            .Where(item => item.ScenarioId == scenario.Id)
            .ToListAsync();
        Assert.All(stored, row =>
            Assert.True(row.InputScoreSource is null
                or ShadowPayInputScoreSources.LatestAttempt
                or ShadowPayInputScoreSources.PublishedAggregate));
    }

    [Fact]
    public async Task NullCycle_UsesLatestAttempt_AndIgnoresPublishedAggregate()
    {
        var departmentId = await SeedDepartmentAsync("بدون چرخه");
        var employeeId = await SeedEmployeeAsync("آوا", "چرخه", departmentId, 42_000_000m, new DateTime(2022, 1, 1));
        await SeedRulesAsync();
        var cycleId = await SeedCycleAsync("CYC-SHADOW-NULL", "دوره نادیده");
        var policyVersionId = await SeedPolicyVersionAsync("AGG-SHADOW-NULL");
        var assessmentId = await SeedAssessmentAsync("shadow-null-cycle");
        await SeedAttemptAsync(assessmentId, employeeId, 64, new DateTime(2026, 2, 1, 8, 0, 0, DateTimeKind.Utc), cycleId);
        await InsertAggregateAsync(employeeId, cycleId, policyVersionId, 99, EvaluationAggregateStatuses.Published);

        var scenario = await _shadow.RunAsync(new ShadowPayScenarioDraft
        {
            Title = "بدون چرخه",
            AsOfDateUtc = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc)
        });

        var row = Assert.Single(scenario.Employees);
        Assert.Equal(ShadowPayInputScoreSources.LatestAttempt, row.InputScoreSource);
        Assert.Equal(64, row.InputScore);
    }

    [Fact]
    public async Task DepartmentScope_BudgetCap_AndCompare_WorkFromSavedScenarios()
    {
        var deptA = await SeedDepartmentAsync("الف");
        var deptB = await SeedDepartmentAsync("ب");
        var inA = await SeedEmployeeAsync("کارمند", "الف", deptA, 30_000_000m, new DateTime(2020, 1, 1));
        var inB = await SeedEmployeeAsync("کارمند", "ب", deptB, 30_000_000m, new DateTime(2020, 1, 1));
        await SeedOrgPositionAsync(inB, deptA, "جایگاه الف");
        await SeedRulesAsync();

        var asOf = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);
        var scoped = await _shadow.RunAsync(new ShadowPayScenarioDraft
        {
            Title = "فقط دپارتمان الف",
            TargetDepartmentId = deptA,
            BudgetCap = 1m,
            AsOfDateUtc = asOf
        });
        Assert.Equal(2, scoped.EmployeeCount);
        Assert.Contains(scoped.Employees, item => item.EmployeeId == inA);
        Assert.Contains(scoped.Employees, item => item.EmployeeId == inB);
        Assert.Equal(deptA, scoped.TargetDepartmentId);
        Assert.True(scoped.IsOverBudget);
        Assert.Equal(ShadowPaySimulationLabels.OverBudget, scoped.BudgetStatusLabel);
        Assert.Equal(1m - scoped.TotalDelta, scoped.BudgetVariance);

        var under = await _shadow.RunAsync(new ShadowPayScenarioDraft
        {
            Title = "سقف بالا",
            TargetDepartmentId = deptA,
            BudgetCap = scoped.TotalDelta + 1_000_000m,
            AsOfDateUtc = asOf
        });
        Assert.False(under.IsOverBudget);
        Assert.Equal(ShadowPaySimulationLabels.UnderBudget, under.BudgetStatusLabel);

        var onlyB = await _shadow.RunAsync(new ShadowPayScenarioDraft
        {
            Title = "فقط دپارتمان ب",
            TargetDepartmentId = deptB,
            AsOfDateUtc = asOf
        });
        Assert.Empty(onlyB.Employees);

        var listed = await _shadow.ListAsync(targetDepartmentId: deptA);
        Assert.Equal(2, listed.Count);
        Assert.All(listed, item => Assert.Equal(deptA, item.TargetDepartmentId));

        var comparison = await _shadow.CompareAsync(scoped.Id, under.Id);
        Assert.Equal(scoped.EmployeeCount, comparison.BaseEmployeeCount);
        Assert.Equal(under.EmployeeCount, comparison.CompareEmployeeCount);
        Assert.Equal(under.TotalSimulated - scoped.TotalSimulated, comparison.SimulatedTotalDelta);
        Assert.Equal(under.TotalDelta - scoped.TotalDelta, comparison.TotalDeltaDifference);
        Assert.Equal(2, comparison.Employees.Count);
        Assert.All(comparison.Employees, item => Assert.Equal(0m, item.DeltaDifference));

        var loaded = await _shadow.GetAsync(scoped.Id);
        Assert.Equal(scoped.TotalDelta, loaded.TotalDelta);
        Assert.Equal(scoped.PolicyFingerprint, loaded.PolicyFingerprint);
        Assert.DoesNotContain("{", loaded.BudgetStatusLabel);
        Assert.All(loaded.Employees, item => Assert.DoesNotContain("{", item.InputScoreSourceLabel));
    }

    [Theory]
    [InlineData(AppRoles.Employee)]
    [InlineData(AppRoles.Viewer)]
    [InlineData(AppRoles.DepartmentManager)]
    public async Task NonPermittedAndSelfScopedUsers_AreDenied(string role)
    {
        SignIn(role, employeeId: Guid.NewGuid());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _shadow.RunAsync(new ShadowPayScenarioDraft { Title = "ممنوع" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _shadow.GetAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _shadow.ListAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _shadow.CompareAsync(Guid.NewGuid(), Guid.NewGuid()));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _shadow.LoadLookupsAsync());
        Assert.False(ShadowPaySimulationService.CanOpenScreen);
        Assert.False(ShadowPaySimulationService.CanRun);
    }

    [Fact]
    public async Task CompensationReadWithFullFile_CanReadAndCompare_ButCannotRun()
    {
        var departmentId = await SeedDepartmentAsync("خواندن");
        await SeedEmployeeAsync("خوانا", "فقط", departmentId, 33_000_000m, new DateTime(2020, 1, 1));
        await SeedRulesAsync();
        var first = await _shadow.RunAsync(new ShadowPayScenarioDraft
        {
            Title = "مبنای خواندن",
            AsOfDateUtc = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc)
        });
        var second = await _shadow.RunAsync(new ShadowPayScenarioDraft
        {
            Title = "مقایسه خواندن",
            AsOfDateUtc = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc)
        });

        SignIn(AppRoles.Hr);
        PermissionRuntime.Replace(
            Guid.Empty,
            new[]
            {
                PermissionKeys.CompensationRead,
                PermissionKeys.EmployeesRead,
                PermissionKeys.EmployeesSensitiveData
            },
            lastAdminSafety: false);

        Assert.True(ShadowPaySimulationService.CanOpenScreen);
        Assert.False(ShadowPaySimulationService.CanRun);
        var loaded = await _shadow.GetAsync(first.Id);
        Assert.Equal(first.Id, loaded.Id);
        var listed = await _shadow.ListAsync();
        Assert.Equal(2, listed.Count);
        var comparison = await _shadow.CompareAsync(first.Id, second.Id);
        Assert.Equal(first.EmployeeCount, comparison.BaseEmployeeCount);
        var lookups = await _shadow.LoadLookupsAsync();
        Assert.False(lookups.CanRun);

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _shadow.RunAsync(new ShadowPayScenarioDraft { Title = "نباید اجرا شود" }));
        Assert.Equal(ShadowPaySimulationService.WriteDeniedMessage, denied.Message);
    }

    [Fact]
    public void PageAndNavigation_FollowRtlThemeAndRestrictedFileRules()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "ShadowPaySimulationPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "ShadowPaySimulationPage.xaml.cs"));
        var compensationXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CompensationPoliciesPage.xaml"));
        var compensationCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CompensationPoliciesPage.xaml.cs"));
        var mainCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var service = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Compensation", "ShadowPaySimulationService.cs"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
        Assert.Contains("#0B1120", xaml);
        Assert.Contains("#0F172A", xaml);
        Assert.Contains("B Nazanin", xaml);
        Assert.Contains("شبیه‌سازی حقوق (سایه)", xaml);
        Assert.Contains("تجمیع منتشرشده", File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Compensation", "ShadowPaySimulationModels.cs")));
        Assert.Contains("_writeBusy", code);
        Assert.Contains("RunWriteAsync", code);
        Assert.Contains("_loadSeq", code);
        Assert.Contains("_detailLoadSeq", code);
        Assert.Contains("_compareLoadSeq", code);
        Assert.DoesNotContain("BreakdownJson", xaml);
        Assert.DoesNotContain("AssumptionsJson", xaml);
        Assert.Contains("شبیه‌سازی حقوق (سایه)", compensationXaml);
        Assert.Contains("NavigationRequested", compensationCode);
        Assert.Contains("EmployeeReadAccess.CanReadFullEmployeeFile", compensationCode);
        Assert.Contains("ShadowPaySimulationPage", mainCode);
        Assert.Contains("شبیه‌سازی حقوق (سایه)", mainCode);
        Assert.Contains("Compensation.Shadow", service);
        Assert.Contains("AsNoTracking()", service);
        Assert.DoesNotContain("Supplement.Salary =", service);
        Assert.DoesNotContain("EmployeeCompensationSnapshots.Add", service);
        Assert.DoesNotContain("CompensationAdjustmentLogs.Add", service);
    }

    private async Task SeedLookupsAsync()
    {
        await using var db = _store.Open();
        if (await db.Genders.AnyAsync())
            return;
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        await db.SaveChangesAsync();
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = title + "-" + (++_seq), IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string first, string last, short departmentId, decimal salary, DateTime start)
    {
        await using var db = _store.Open();
        var seq = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee($"610000{seq:D4}", $"shadow-{seq}@example.com");
        employee.FirstName = first;
        employee.LastName = last;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = start,
            Salary = salary,
            PersonnelCode = "S-" + seq,
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task SeedOrgPositionAsync(Guid employeeId, short departmentId, string title)
    {
        await using var db = _store.Open();
        db.OrgPositions.Add(new OrgPosition
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            Title = title,
            OccupantEmployeeId = employeeId,
            IsActive = true
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedRulesAsync()
    {
        await using var db = _store.Open();
        if (await db.CompensationPolicyRules.AnyAsync())
            return;

        var from = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        db.CompensationPolicyRules.Add(new CompensationPolicyRule
        {
            Id = Guid.NewGuid(),
            Name = "پایه ثابت سایه",
            RuleType = CompensationRuleTypes.BaseSalaryByPosition,
            CalculationMode = CompensationCalculationModes.FixedAmount,
            ElementCode = CompensationElementCodes.BaseSalary,
            ElementTitle = "حقوق پایه",
            Amount = 40_000_000m,
            Multiplier = 1m,
            Priority = 10,
            IsActive = true,
            EffectiveFrom = from,
            CreatedAt = DateTime.UtcNow
        });
        db.CompensationPolicyRules.Add(new CompensationPolicyRule
        {
            Id = Guid.NewGuid(),
            Name = "ضریب عملکرد سایه",
            RuleType = CompensationRuleTypes.PerformanceMultiplier,
            CalculationMode = CompensationCalculationModes.Tiered,
            ElementCode = CompensationElementCodes.Performance,
            ElementTitle = "فوق‌العاده عملکرد",
            Multiplier = 1m,
            TiersJson = """[{"min":0,"max":59.99,"percentage":0},{"min":60,"max":79.99,"percentage":5},{"min":80,"max":100,"percentage":10}]""",
            Priority = 40,
            IsActive = true,
            EffectiveFrom = from,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedSnapshotAsync(Guid employeeId, decimal totalPackage)
    {
        await using var db = _store.Open();
        db.EmployeeCompensationSnapshots.Add(new EmployeeCompensationSnapshot
        {
            EmployeeId = employeeId,
            BaseSalary = totalPackage,
            TotalPackage = totalPackage,
            PreviousTotal = totalPackage,
            BreakdownJson = "[]",
            StateFingerprint = "shadow-test-fingerprint",
            LastTriggerReason = "seed",
            CalculatedAt = DateTime.UtcNow,
            CalculatedBy = "shadow-test"
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedAdjustmentLogAsync(Guid employeeId, decimal previous, decimal next)
    {
        await using var db = _store.Open();
        db.CompensationAdjustmentLogs.Add(new CompensationAdjustmentLog
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            TriggerReason = "seed",
            PreviousTotal = previous,
            NewTotal = next,
            Delta = next - previous,
            PreviousSalary = previous,
            NewSalary = next,
            PreviousBreakdownJson = "[]",
            NewBreakdownJson = "[]",
            OccurredAt = DateTime.UtcNow,
            Actor = "shadow-test"
        });
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedCycleAsync(string code, string title)
    {
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "shadow-test"
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private async Task<Guid> SeedPolicyVersionAsync(string code)
    {
        await using var db = _store.Open();
        var policy = new AggregationPolicy
        {
            Id = Guid.NewGuid(),
            Code = code + "-" + (++_seq),
            Title = code,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "shadow-test"
        };
        var version = new AggregationPolicyVersion
        {
            Id = Guid.NewGuid(),
            PolicyId = policy.Id,
            VersionNumber = 1,
            EvaluationTypeScope = "All",
            MinPeerCount = 0,
            MinCoveragePercent = 0,
            MissingSourcePolicy = AggregationMissingSourcePolicies.Skip,
            LateResponsePolicy = AggregationLateResponsePolicies.AcceptUntilClose,
            PublishedAt = DateTime.UtcNow,
            PublishedBy = "shadow-test",
            IsImmutable = true
        };
        db.AggregationPolicies.Add(policy);
        db.AggregationPolicyVersions.Add(version);
        await db.SaveChangesAsync();
        return version.Id;
    }

    private async Task<Guid> SeedAssessmentAsync(string code)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = code + "-" + (++_seq),
            Title = code,
            Category = "عملکرد",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private async Task SeedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        double totalScore,
        DateTime submittedAt,
        Guid? cycleId = null)
    {
        await using var db = _store.Open();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = totalScore,
            EvaluationCycleId = cycleId,
            EvaluationType = EvaluationTypes.Manager,
            AttemptNumber = 1
        });
        await db.SaveChangesAsync();
    }

    private async Task InsertAggregateAsync(
        Guid employeeId,
        Guid cycleId,
        Guid policyVersionId,
        double? score,
        string status,
        Guid? id = null,
        DateTime? computedAt = null)
    {
        await using var db = _store.Open();
        db.EvaluationAggregates.Add(new EvaluationAggregate
        {
            Id = id ?? Guid.NewGuid(),
            EmployeeId = employeeId,
            EvaluationCycleId = cycleId,
            PolicyVersionId = policyVersionId,
            Score = score,
            Status = status,
            ComputedAt = computedAt ?? DateTime.UtcNow,
            ComputedBy = "shadow-test"
        });
        await db.SaveChangesAsync();
    }

    private async Task<PayState> CapturePayStateAsync()
    {
        await using var db = _store.Open();
        var salary = await db.EmployeeSupplements.AsNoTracking().Select(item => item.Salary).SingleAsync();
        var snapshots = await db.EmployeeCompensationSnapshots.AsNoTracking().ToListAsync();
        var logs = await db.CompensationAdjustmentLogs.AsNoTracking().ToListAsync();
        return new PayState(
            salary,
            snapshots.Count,
            snapshots.Single().TotalPackage,
            snapshots.Single().StateFingerprint,
            logs.Count,
            logs.Single().NewTotal);
    }

    private static void SignIn(string role, Guid? employeeId = null)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role },
            EmployeeId = employeeId
        });

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    private sealed record PayState(
        decimal Salary,
        int SnapshotCount,
        decimal SnapshotPackage,
        string SnapshotFingerprint,
        int LogCount,
        decimal LogNewTotal);
}
