using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Reports stay open when comparison is limited to readable employees.
/// Project details and coverage require Projects.Read.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ReportsAndProjectReadAccessTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private ReportsAnalyticsWorkspaceService _reports = null!;
    private ProjectsWorkspaceService _projects = null!;
    private AssessmentAnalyticsService _analytics = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        var factory = _store.Factory();
        _reports = new ReportsAnalyticsWorkspaceService(factory);
        _projects = new ProjectsWorkspaceService(factory);
        _analytics = new AssessmentAnalyticsService(factory);
        SignInRole(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reports_DepartmentManagerWithoutEmployeesRead_Opens_WithAndWithoutCycle(bool selectCycle)
    {
        var seeded = await SeedReportGraphAsync(withDimensionScores: true);
        SignInCustom(seeded.ManagerId, PermissionKeys.ReportsRead);

        var snapshot = await _reports.LoadSnapshotAsync(selectCycle
            ? new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleA }
            : null);

        Assert.Equal(ReportsAnalyticsUiLabels.ViewDepartmentManager, snapshot.ViewKind);
        Assert.Equal(2, snapshot.Headcount);
        Assert.False(snapshot.IsEmpty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reports_WriteAccountWithoutEmployeesRead_Opens_WithAndWithoutCycle(bool selectCycle)
    {
        var seeded = await SeedReportGraphAsync(withDimensionScores: true);
        SignInCustom(seeded.EmpA, PermissionKeys.ReportsRead, PermissionKeys.CareerDevelopmentWrite);

        var snapshot = await _reports.LoadSnapshotAsync(selectCycle
            ? new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleA }
            : null);

        Assert.True(snapshot.CanViewOrganization);
        Assert.Equal(3, snapshot.Headcount);
        Assert.False(snapshot.IsEmpty);
    }

    [Fact]
    public async Task Reports_FallbackPath_WithoutEmployeesRead_OpensAndDoesNotUseReducedAverages()
    {
        var seeded = await SeedReportGraphAsync(withDimensionScores: false);
        SignInCustom(seeded.ManagerId, PermissionKeys.ReportsRead);

        var snapshot = await _reports.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleA });

        Assert.Equal(2, snapshot.Headcount);
        Assert.Equal(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.CompetencyAccessNotice);
        Assert.Equal(70.0, snapshot.AverageCompetencyScore);
        Assert.Null(snapshot.CriticalGapCount);
        Assert.Null(snapshot.HighPotentialCount);
        var coverage = Assert.Single(snapshot.Coverage, item => item.DepartmentId == seeded.DepartmentA);
        Assert.Equal(70.0, coverage.AverageScore);
        Assert.NotEqual(51.5, coverage.AverageScore);
        Assert.Contains(snapshot.Gaps, item => item.AssessedCount == 1);
    }

    [Fact]
    public async Task Reports_NoLinkedEmployee_WithoutEmployeesRead_Opens()
    {
        await SeedReportGraphAsync(withDimensionScores: true);
        SignInCustom(employeeId: null, PermissionKeys.ReportsRead, PermissionKeys.CareerDevelopmentWrite);

        var snapshot = await _reports.LoadSnapshotAsync();

        Assert.True(snapshot.CanViewOrganization);
        Assert.Equal(3, snapshot.Headcount);
        Assert.Equal(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.CompetencyAccessNotice);
        Assert.Empty(snapshot.Gaps);
        Assert.Null(snapshot.CriticalGapCount);
    }

    [Fact]
    public async Task Reports_NoticeAndLimitedKpis_OnlyWhenSomeoneWasLeftOut()
    {
        var seeded = await SeedReportGraphAsync(withDimensionScores: true);
        SignInRole(AppRoles.Hr);
        var full = await _reports.LoadSnapshotAsync();
        Assert.Equal(string.Empty, full.CompetencyAccessNotice);
        Assert.NotNull(full.CriticalGapCount);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.CompetencyAccessNotice, full.TextSummary);
        var fullCsv = _reports.BuildCsv(full);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.CompetencyAccessNotice, fullCsv);

        SignInCustom(seeded.ManagerId, PermissionKeys.ReportsRead, PermissionKeys.ReportsExport);
        var limited = await _reports.LoadSnapshotAsync();
        Assert.Equal(ReportsAnalyticsUiLabels.CompetencyAccessNotice, limited.CompetencyAccessNotice);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, limited.TextSummary);
        Assert.DoesNotContain(seeded.EmpA.ToString(), limited.CompetencyAccessNotice);
        Assert.Null(limited.CriticalGapCount);
        Assert.Equal(ReportsAnalyticsUiLabels.Unassigned, limited.Kpis.Single(item => item.Title == "شکاف‌های بحرانی").ValueLabel);
        Assert.Equal(70.0, limited.AverageCompetencyScore);
        Assert.NotEqual(51.5, limited.AverageCompetencyScore);
        var coverage = Assert.Single(limited.Coverage, item => item.DepartmentId == seeded.DepartmentA);
        Assert.Equal(70.0, coverage.AverageScore);
        Assert.Contains(limited.Gaps, item => item.AssessedCount == 1);

        var csv = _reports.BuildCsv(limited);
        var text = _reports.BuildTextSummary(limited);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, csv);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, text);
        Assert.DoesNotContain("2 نفر", csv);
        Assert.DoesNotContain("علی", limited.CompetencyAccessNotice);
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Viewer)]
    public async Task Reports_DefaultDirectoryRoles_KeepPreviousOrganizationFiguresWithoutNotice(string role)
    {
        await SeedReportGraphAsync(withDimensionScores: true);
        SignInRole(role);

        var snapshot = await _reports.LoadSnapshotAsync();

        Assert.Equal(string.Empty, snapshot.CompetencyAccessNotice);
        Assert.Equal(3, snapshot.Headcount);
        Assert.Equal(3, snapshot.EvaluatedCount);
        Assert.Equal(100, snapshot.CompletionRate);
        Assert.Equal(70.83, snapshot.AverageCompetencyScore);
        Assert.NotNull(snapshot.CriticalGapCount);
        Assert.Equal(2, snapshot.Coverage.Single(item => item.DepartmentId != 0 && item.Headcount == 2).Headcount);
        Assert.Equal(69.75, snapshot.Coverage.Single(item => item.Headcount == 2).AverageScore);
        Assert.Equal(73.0, snapshot.Coverage.Single(item => item.Headcount == 1).AverageScore);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.TextSummary);
        if (snapshot.CanExport)
        {
            var csv = _reports.BuildCsv(snapshot);
            Assert.DoesNotContain(ReportsAnalyticsUiLabels.CompetencyAccessNotice, csv);
            Assert.Contains("۷۰.۸۳", csv);
        }
    }

    [Fact]
    public async Task Reports_DefaultDepartmentManager_KeepsPreviousScopedFiguresWithoutNotice()
    {
        var seeded = await SeedReportGraphAsync(withDimensionScores: true);
        SignInRole(AppRoles.DepartmentManager, seeded.ManagerId);

        var snapshot = await _reports.LoadSnapshotAsync();

        Assert.Equal(string.Empty, snapshot.CompetencyAccessNotice);
        Assert.Equal(ReportsAnalyticsUiLabels.ViewHumanResources, snapshot.ViewKind);
        Assert.Equal(3, snapshot.Headcount);
        Assert.Equal(3, snapshot.EvaluatedCount);
        Assert.Equal(70.83, snapshot.AverageCompetencyScore);
        Assert.Equal(69.75, snapshot.Coverage.Single(item => item.Headcount == 2).AverageScore);
        Assert.Equal(73.0, snapshot.Coverage.Single(item => item.Headcount == 1).AverageScore);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.TextSummary);
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.DepartmentManager)]
    [InlineData(AppRoles.Viewer)]
    public async Task ProjectDetailsAndCoverage_DefaultRolesWithProjectsRead_AreAllowed(string role)
    {
        var projectId = await SeedProjectAsync();
        SignInRole(role);

        var detail = await _projects.LoadDetailAsync(projectId);
        var coverage = await _analytics.GetProjectCompetencyCoverageAsync(projectId);

        Assert.Equal(projectId, detail.Id);
        Assert.Equal(projectId, coverage.ProjectId);
    }

    [Fact]
    public async Task ProjectDetailsAndCoverage_WithoutProjectsRead_AreRefusedTheSameForMissingProjects()
    {
        var projectId = await SeedProjectAsync();
        SignInCustom(employeeId: null, PermissionKeys.ReportsRead);

        var existingDetail = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _projects.LoadDetailAsync(projectId));
        var missingDetail = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _projects.LoadDetailAsync(999999));
        var existingCoverage = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _analytics.GetProjectCompetencyCoverageAsync(projectId));
        var missingCoverage = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _analytics.GetProjectCompetencyCoverageAsync(999999));

        Assert.Equal(PermissionService.DeniedMessage, existingDetail.Message);
        Assert.Equal(existingDetail.Message, missingDetail.Message);
        Assert.Equal(existingCoverage.Message, missingCoverage.Message);
        Assert.Equal(PermissionService.DeniedMessage, existingCoverage.Message);
    }

    [Fact]
    public async Task ProjectDetailsAndCoverage_ProjectsReadRemovedMidSession_AreRefused()
    {
        var projectId = await SeedProjectAsync();
        var employeeId = await SeedEmployeeAsync("خوانا", "پروژه", departmentId: null);
        var userId = await SeedAccountAsync("project-refresh", AppRoles.Viewer, employeeId);
        await using (var schemaDb = _store.Open())
            await PermissionSchema.EnsureAsync(schemaDb);

        AuthSession.EnableStoreRefresh();
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "project-refresh",
            DisplayName = "بیننده پروژه",
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.Viewer }
        });

        Assert.Equal(projectId, (await _projects.LoadDetailAsync(projectId)).Id);
        Assert.Equal(projectId, (await _analytics.GetProjectCompetencyCoverageAsync(projectId)).ProjectId);

        await using (var db = _store.Open())
        {
            db.UserPermissionOverrides.Add(new UserPermissionOverride
            {
                Id = Guid.NewGuid(),
                AppUserId = userId,
                PermissionKey = PermissionKeys.ProjectsRead,
                Effect = PermissionOverrideEffects.Deny,
                UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var detail = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _projects.LoadDetailAsync(projectId));
        var coverage = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _analytics.GetProjectCompetencyCoverageAsync(projectId));
        Assert.Equal(PermissionService.DeniedMessage, detail.Message);
        Assert.Equal(PermissionService.DeniedMessage, coverage.Message);
        Assert.False(PermissionRuntime.Has(PermissionKeys.ProjectsRead));
    }

    private async Task<ReportGraph> SeedReportGraphAsync(bool withDimensionScores)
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

        var cycles = new EvaluationCycleService(_store.Factory());
        var cycleA = await cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CYC-R-" + (++_seq),
            Title = "دوره گزارش",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });

        await SeedAttemptAsync(assessmentId, empA, cycleA.Id, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), 88, lead, comm, 90, 86, qLead, qComm, withDimensionScores);
        await SeedAttemptAsync(assessmentId, managerId, cycleA.Id, new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc), 52, lead, comm, 48, 55, qLead, qComm, withDimensionScores);
        await SeedAttemptAsync(assessmentId, empB, cycleA.Id, new DateTime(2026, 2, 3, 0, 0, 0, DateTimeKind.Utc), 74, lead, comm, 70, 76, qLead, qComm, withDimensionScores);

        return new ReportGraph(deptA, deptB, cycleA.Id, managerId, empA, empB);
    }

    private async Task<int> SeedProjectAsync()
    {
        await using var db = _store.Open();
        var project = new Project
        {
            Code = "PRJ-READ-" + (++_seq),
            Title = "پروژه مجوز",
            Status = ProjectStatuses.Active,
            ProgressPercent = 10,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "read-test"
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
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
        var emp = SqlitePersonnelStore.NewEmployee($"320000{seq:D4}", $"read-{seq}@example.com");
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
                PersonnelCode = $"R-{seq:D5}",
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
            Code = "reports-read-eval-" + (++_seq),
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

    private async Task<Guid> SeedAccountAsync(string username, string roleName, Guid employeeId)
    {
        await using var db = _store.Open();
        if (!await db.Roles.AnyAsync())
        {
            db.Roles.AddRange(
                new Role { RoleId = 1, Name = AppRoles.Admin },
                new Role { RoleId = 2, Name = AppRoles.Hr },
                new Role { RoleId = 3, Name = AppRoles.Viewer },
                new Role { RoleId = 4, Name = AppRoles.DepartmentManager },
                new Role { RoleId = 5, Name = AppRoles.Employee });
            await db.SaveChangesAsync();
        }

        var roleId = await db.Roles.Where(item => item.Name == roleName).Select(item => item.RoleId).SingleAsync();
        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = username,
            DisplayName = username,
            EmployeeId = employeeId,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            PasswordHash = new byte[32],
            PasswordSalt = new byte[16]
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
        return userId;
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
            Username = "custom-reports",
            DisplayName = "حساب سفارشی",
            EmployeeId = employeeId,
            Roles = Array.Empty<string>()
        });
        PermissionRuntime.Replace(userId, permissions, lastAdminSafety: false);
    }

    private sealed record ReportGraph(
        short DepartmentA,
        short DepartmentB,
        Guid CycleA,
        Guid ManagerId,
        Guid EmpA,
        Guid EmpB);
}
