using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Selected-cycle stored AttemptDimensionScores follow the same readable-employee rule as #95.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ReportsStoredScoresAccessTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private ReportsAnalyticsWorkspaceService _reports = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        _reports = new ReportsAnalyticsWorkspaceService(_store.Factory());
        SignInRole(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Theory]
    [InlineData(AppRoles.Admin, false)]
    [InlineData(AppRoles.Admin, true)]
    [InlineData(AppRoles.Hr, false)]
    [InlineData(AppRoles.Hr, true)]
    [InlineData(AppRoles.DepartmentManager, false)]
    [InlineData(AppRoles.DepartmentManager, true)]
    [InlineData(AppRoles.Viewer, false)]
    [InlineData(AppRoles.Viewer, true)]
    public async Task DefaultRoles_KeepExactFiguresAndNoNotice_WithAndWithoutSelectedCycle(string role, bool selectCycle)
    {
        var seeded = await SeedReportGraphAsync(ScoreSeed.AllStored);
        SignInRole(role, role == AppRoles.DepartmentManager ? seeded.ManagerId : null);

        var snapshot = await LoadAsync(seeded, selectCycle);

        Assert.Equal(string.Empty, snapshot.CompetencyAccessNotice);
        Assert.Equal(3, snapshot.Headcount);
        Assert.Equal(3, snapshot.EvaluatedCount);
        Assert.Equal(100, snapshot.CompletionRate);
        Assert.Equal(70.83, snapshot.AverageCompetencyScore);
        Assert.Equal(0, snapshot.CriticalGapCount);
        Assert.Equal(role == AppRoles.Viewer ? 1 : 0, snapshot.HighPotentialCount);
        Assert.Equal(4, snapshot.Gaps.Count);
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "leadership" && item.AssessedCount == 2 && item.AverageScore == 69);
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "communication" && item.AssessedCount == 2 && item.AverageScore == 70.5);
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "leadership" && item.AssessedCount == 1 && item.AverageScore == 70);
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "communication" && item.AssessedCount == 1 && item.AverageScore == 76);
        Assert.Equal(69.75, snapshot.Coverage.Single(item => item.Headcount == 2).AverageScore);
        Assert.Equal(73.0, snapshot.Coverage.Single(item => item.Headcount == 1).AverageScore);
        Assert.Equal("۷۰.۸۳", snapshot.Kpis.Single(item => item.Title == "میانگین نمره شایستگی").ValueLabel);
        Assert.Equal("۰", snapshot.Kpis.Single(item => item.Title == "شکاف‌های بحرانی").ValueLabel);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.TextSummary);
        if (snapshot.CanExport)
        {
            var csv = _reports.BuildCsv(snapshot);
            var text = _reports.BuildTextSummary(snapshot);
            Assert.DoesNotContain(ReportsAnalyticsUiLabels.CompetencyAccessNotice, csv);
            Assert.DoesNotContain(ReportsAnalyticsUiLabels.CompetencyAccessNotice, text);
            Assert.Contains("۷۰.۸۳", csv);
            Assert.Contains("۷۰.۸۳", text);
        }
    }

    [Fact]
    public async Task DepartmentManagerWithoutEmployeesRead_SelectedCycleStoredScores_GetsOnlyOwnScoresAndNotice()
    {
        var seeded = await SeedReportGraphAsync(ScoreSeed.AllStored);
        SignInCustom(seeded.ManagerId, PermissionKeys.ReportsRead, PermissionKeys.ReportsExport);

        var snapshot = await LoadAsync(seeded, selectCycle: true);

        AssertLimitedOwnScores(snapshot, expectedHeadcount: 2, expectedAverage: 70.0, expectedCoverageAverage: 70.0);
        Assert.Equal(ReportsAnalyticsUiLabels.ViewDepartmentManager, snapshot.ViewKind);
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "leadership" && item.AverageScore == 48 && item.AssessedCount == 1);
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "communication" && item.AverageScore == 55 && item.AssessedCount == 1);
        Assert.DoesNotContain(snapshot.Gaps, item => item.AssessedCount == 2);
        Assert.DoesNotContain(snapshot.Gaps, item => item.AverageScore == 69);
        Assert.DoesNotContain(snapshot.Gaps, item => item.AverageScore == 69.75);
        var csv = _reports.BuildCsv(snapshot);
        var text = _reports.BuildTextSummary(snapshot);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, csv);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, text);
        Assert.DoesNotContain("۶۹.۷۵", csv);
        Assert.DoesNotContain("۶۹٫۷۵", csv);
    }

    [Fact]
    public async Task OrganisationWideAccountWithoutEmployeesRead_SelectedCycleStoredScores_GetsOnlyOwnScoresAndNotice()
    {
        var seeded = await SeedReportGraphAsync(ScoreSeed.AllStored);
        SignInCustom(seeded.EmpA, PermissionKeys.ReportsRead, PermissionKeys.CareerDevelopmentWrite, PermissionKeys.ReportsExport);

        var snapshot = await LoadAsync(seeded, selectCycle: true);

        Assert.True(snapshot.CanViewOrganization);
        Assert.Equal(3, snapshot.Headcount);
        Assert.Equal(3, snapshot.EvaluatedCount);
        Assert.Equal(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.CompetencyAccessNotice);
        Assert.Equal(71.33, snapshot.AverageCompetencyScore);
        Assert.NotEqual(70.83, snapshot.AverageCompetencyScore);
        Assert.Null(snapshot.CriticalGapCount);
        Assert.Equal(ReportsAnalyticsUiLabels.Unassigned, snapshot.Kpis.Single(item => item.Title == "شکاف‌های بحرانی").ValueLabel);
        Assert.Equal(2, snapshot.Gaps.Count);
        Assert.All(snapshot.Gaps, item => Assert.Equal(1, item.AssessedCount));
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "leadership" && item.AverageScore == 90);
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "communication" && item.AverageScore == 86);
        Assert.DoesNotContain(snapshot.Gaps, item => item.AverageScore == 69);
        Assert.DoesNotContain(snapshot.Gaps, item => item.AverageScore == 48);
        Assert.Equal(70.0, snapshot.Coverage.Single(item => item.Headcount == 2).AverageScore);
        Assert.Equal(74.0, snapshot.Coverage.Single(item => item.Headcount == 1).AverageScore);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.TextSummary);
        var csv = _reports.BuildCsv(snapshot);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, csv);
        Assert.DoesNotContain("۷۰.۸۳", csv);
    }

    [Fact]
    public async Task AccountWithoutEmployeesRead_OnlyOwnAttemptInSelectedCycle_GetsNoNotice()
    {
        var seeded = await SeedReportGraphAsync(ScoreSeed.OwnAttemptOnly);
        SignInCustom(seeded.ManagerId, PermissionKeys.ReportsRead, PermissionKeys.ReportsExport);

        var snapshot = await LoadAsync(seeded, selectCycle: true);

        Assert.Equal(string.Empty, snapshot.CompetencyAccessNotice);
        Assert.Equal(2, snapshot.Headcount);
        Assert.Equal(1, snapshot.EvaluatedCount);
        Assert.Equal(51.5, snapshot.AverageCompetencyScore);
        Assert.NotNull(snapshot.CriticalGapCount);
        Assert.Equal(2, snapshot.Gaps.Count);
        Assert.All(snapshot.Gaps, item => Assert.Equal(1, item.AssessedCount));
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "leadership" && item.AverageScore == 48);
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "communication" && item.AverageScore == 55);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.TextSummary);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.CompetencyAccessNotice, _reports.BuildCsv(snapshot));
    }

    [Fact]
    public async Task OnlyLeftOutPeopleHaveStoredScores_DoesNotSwitchToFallback()
    {
        var seeded = await SeedReportGraphAsync(ScoreSeed.OnlyOthersStored);
        SignInCustom(seeded.ManagerId, PermissionKeys.ReportsRead, PermissionKeys.ReportsExport);

        var snapshot = await LoadAsync(seeded, selectCycle: true);

        Assert.Equal(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.CompetencyAccessNotice);
        Assert.Empty(snapshot.Gaps);
        Assert.DoesNotContain(snapshot.Gaps, item => item.AverageScore == 48);
        Assert.DoesNotContain(snapshot.Gaps, item => item.AverageScore == 55);
        Assert.Equal(70.0, snapshot.AverageCompetencyScore);
        Assert.Null(snapshot.CriticalGapCount);
        Assert.Null(snapshot.HighPotentialCount);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.TextSummary);
        Assert.Contains(ReportsAnalyticsUiLabels.EmptyGaps, snapshot.TextSummary);
        var csv = _reports.BuildCsv(snapshot);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, csv);
        Assert.DoesNotContain("۴۸", csv);
        Assert.DoesNotContain("۵۵", csv);
    }

    [Fact]
    public async Task NobodyHasStoredScores_FallbackStillLimitsToReadableEmployees()
    {
        var seeded = await SeedReportGraphAsync(ScoreSeed.NoneStored);
        SignInCustom(seeded.ManagerId, PermissionKeys.ReportsRead);

        var snapshot = await LoadAsync(seeded, selectCycle: true);

        AssertLimitedOwnScores(snapshot, expectedHeadcount: 2, expectedAverage: 70.0, expectedCoverageAverage: 70.0);
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "leadership" && item.AverageScore == 48 && item.AssessedCount == 1);
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "communication" && item.AverageScore == 55 && item.AssessedCount == 1);
        Assert.DoesNotContain(snapshot.Gaps, item => item.AssessedCount == 2);
    }

    [Fact]
    public async Task AccountWithNoLinkedEmployee_SelectedCycleStoredScores_OpensWithNoticeAndNoCompetencyRows()
    {
        var seeded = await SeedReportGraphAsync(ScoreSeed.AllStored);
        SignInCustom(employeeId: null, PermissionKeys.ReportsRead, PermissionKeys.CareerDevelopmentWrite);

        var snapshot = await LoadAsync(seeded, selectCycle: true);

        Assert.True(snapshot.CanViewOrganization);
        Assert.Equal(3, snapshot.Headcount);
        Assert.False(snapshot.IsEmpty);
        Assert.Equal(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.CompetencyAccessNotice);
        Assert.Empty(snapshot.Gaps);
        Assert.Equal(71.33, snapshot.AverageCompetencyScore);
        Assert.Null(snapshot.CriticalGapCount);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.TextSummary);
    }

    private static void AssertLimitedOwnScores(
        ReportsAnalyticsSnapshot snapshot,
        int expectedHeadcount,
        double expectedAverage,
        double expectedCoverageAverage)
    {
        Assert.Equal(expectedHeadcount, snapshot.Headcount);
        Assert.Equal(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.CompetencyAccessNotice);
        Assert.Equal(expectedAverage, snapshot.AverageCompetencyScore);
        Assert.NotEqual(51.5, snapshot.AverageCompetencyScore);
        Assert.NotEqual(69.75, snapshot.AverageCompetencyScore);
        Assert.Null(snapshot.CriticalGapCount);
        Assert.Null(snapshot.HighPotentialCount);
        Assert.Equal(ReportsAnalyticsUiLabels.Unassigned, snapshot.Kpis.Single(item => item.Title == "شکاف‌های بحرانی").ValueLabel);
        var coverage = Assert.Single(snapshot.Coverage);
        Assert.Equal(expectedCoverageAverage, coverage.AverageScore);
        Assert.NotEqual(51.5, coverage.AverageScore);
        Assert.Contains(snapshot.Gaps, item => item.AssessedCount == 1);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.TextSummary);
    }

    private Task<ReportsAnalyticsSnapshot> LoadAsync(ReportGraph seeded, bool selectCycle)
        => _reports.LoadSnapshotAsync(selectCycle
            ? new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleA }
            : null);

    private async Task<ReportGraph> SeedReportGraphAsync(ScoreSeed scoreSeed)
    {
        var deptA = await SeedDepartmentAsync("فناوری");
        var deptB = await SeedDepartmentAsync("مالی");
        var managerId = await SeedEmployeeAsync("مدیر", "فناوری", deptA);
        await SetDepartmentManagerAsync(deptA, managerId);
        var empA = await SeedEmployeeAsync("علی", "رضایی", deptA);
        var empB = await SeedEmployeeAsync("سارا", "کریمی", deptB);

        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var (assessmentId, qLead, qComm) = await SeedAssessmentAsync(lead, comm);
        await AssignLevelThreeProfileAsync(managerId, empA, empB, lead, comm);

        var cycles = new EvaluationCycleService(_store.Factory());
        var cycleA = await cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CYC-S-" + (++_seq),
            Title = "دوره نمره ذخیره‌شده",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true
        });

        var storeManager = scoreSeed is ScoreSeed.AllStored or ScoreSeed.OwnAttemptOnly;
        var storeOthers = scoreSeed is ScoreSeed.AllStored or ScoreSeed.OnlyOthersStored;
        var seedOthers = scoreSeed != ScoreSeed.OwnAttemptOnly;

        await SeedAttemptAsync(assessmentId, managerId, cycleA.Id, new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc), 52, lead, comm, 48, 55, qLead, qComm, storeManager);
        if (seedOthers)
        {
            await SeedAttemptAsync(assessmentId, empA, cycleA.Id, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), 88, lead, comm, 90, 86, qLead, qComm, storeOthers);
            await SeedAttemptAsync(assessmentId, empB, cycleA.Id, new DateTime(2026, 2, 3, 0, 0, 0, DateTimeKind.Utc), 74, lead, comm, 70, 76, qLead, qComm, storeOthers);
        }

        return new ReportGraph(deptA, deptB, cycleA.Id, managerId, empA, empB);
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = $"{title}-{++_seq}", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task SetDepartmentManagerAsync(short departmentId, Guid managerId)
    {
        await using var db = _store.Open();
        var dept = await db.Departments.FirstAsync(item => item.DepartmentId == departmentId);
        dept.ManagerEmployeeId = managerId;
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short? departmentId)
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
        var emp = SqlitePersonnelStore.NewEmployee($"330000{seq:D4}", $"stored-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
        if (departmentId is short dept)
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
                PersonnelCode = $"S-{seq:D5}",
                DepartmentId = dept
            });
        }

        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
        var existing = await db.Competencies.FirstOrDefaultAsync(item => item.Code == code);
        if (existing != null)
            return existing.Id;

        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            Category = "عمومی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private async Task<(Guid AssessmentId, Guid QLead, Guid QComm)> SeedAssessmentAsync(Guid leadId, Guid commId)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var qLead = Guid.NewGuid();
        var qComm = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "reports-stored-eval-" + (++_seq),
            Title = "ارزیابی گزارش",
            Category = "تحلیلی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow,
            Dimensions = new List<AssessmentDimension>
            {
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = leadId, Key = "lead", Title = "رهبری", Weight = 1 },
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = commId, Key = "comm", Title = "ارتباطات", Weight = 1 }
            },
            Questions = new List<AssessmentQuestion>
            {
                new() { QuestionId = qLead, AssessmentId = assessmentId, Code = "Q1", SortOrder = 1, QuestionType = "slider", Text = "رهبری", CountsTowardTotal = true, Weight = 1, DimensionKey = "lead" },
                new() { QuestionId = qComm, AssessmentId = assessmentId, Code = "Q2", SortOrder = 2, QuestionType = "slider", Text = "ارتباطات", CountsTowardTotal = true, Weight = 1, DimensionKey = "comm" }
            }
        });
        await db.SaveChangesAsync();
        return (assessmentId, qLead, qComm);
    }

    private async Task SeedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        Guid cycleId,
        DateTime submittedAt,
        double totalScore,
        Guid leadId,
        Guid commId,
        double leadScore,
        double commScore,
        Guid qLead,
        Guid qComm,
        bool withDimensionScores)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = totalScore,
            EvaluationCycleId = cycleId,
            AttemptNumber = 1,
            Answers =
            {
                new AssessmentAnswer { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = qLead, Score = leadScore },
                new AssessmentAnswer { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = qComm, Score = commScore }
            }
        });
        if (withDimensionScores)
        {
            db.AttemptDimensionScores.Add(new AttemptDimensionScore
            {
                Id = Guid.NewGuid(),
                AttemptId = attemptId,
                DimensionKey = "lead",
                CompetencyId = leadId,
                RawScore = leadScore,
                MaxScore = 100,
                NormalizedScore = leadScore
            });
            db.AttemptDimensionScores.Add(new AttemptDimensionScore
            {
                Id = Guid.NewGuid(),
                AttemptId = attemptId,
                DimensionKey = "comm",
                CompetencyId = commId,
                RawScore = commScore,
                MaxScore = 100,
                NormalizedScore = commScore
            });
        }

        await db.SaveChangesAsync();
    }

    private async Task AssignLevelThreeProfileAsync(Guid managerId, Guid empA, Guid empB, Guid lead, Guid comm)
    {
        var profiles = new JobProfileService(_store.Factory());
        var profile = await profiles.CreateJobProfileAsync(new JobProfileRecord
        {
            Code = "JP-STORED-" + (++_seq),
            Title = "شناسنامه نمره ذخیره‌شده",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            IsActive = true
        });
        await profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = lead, RequiredLevel = 3, IsCritical = false },
            new JobProfileCompetencyRecord { CompetencyId = comm, RequiredLevel = 3, IsCritical = false }
        });

        await using var db = _store.Open();
        foreach (var employeeId in new[] { managerId, empA, empB })
        {
            db.EmployeeJobAssignments.Add(new EmployeeJobAssignment
            {
                Id = Guid.NewGuid(),
                EmployeeId = employeeId,
                JobProfileId = profile.Id,
                EffectiveFrom = new DateTime(2024, 1, 1),
                IsPrimary = true
            });
        }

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

    private static void SignInCustom(Guid? employeeId, params string[] permissions)
    {
        PermissionRuntime.Clear();
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "custom-stored-reports",
            DisplayName = "حساب سفارشی",
            EmployeeId = employeeId,
            Roles = Array.Empty<string>()
        });
        PermissionRuntime.Replace(userId, permissions, lastAdminSafety: false);
    }

    private enum ScoreSeed
    {
        AllStored,
        NoneStored,
        OnlyOthersStored,
        OwnAttemptOnly
    }

    private sealed record ReportGraph(
        short DepartmentA,
        short DepartmentB,
        Guid CycleA,
        Guid ManagerId,
        Guid EmpA,
        Guid EmpB);
}
