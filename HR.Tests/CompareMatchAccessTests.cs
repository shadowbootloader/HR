using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Employee-record access for project-role matching and employee comparison.
/// Department-manager cases record current behaviour: Employees.Read still allows every unit.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class CompareMatchAccessTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private AssessmentAnalyticsService _analytics = null!;
    private ProjectsWorkspaceService _projects = null!;
    private RecommendationsWorkspaceService _recommendations = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        var factory = _store.Factory();
        _analytics = new AssessmentAnalyticsService(factory);
        _projects = new ProjectsWorkspaceService(factory);
        _recommendations = new RecommendationsWorkspaceService(factory);
        SignInRole(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.DepartmentManager)]
    [InlineData(AppRoles.Viewer)]
    public async Task Match_DefaultRolesWithEmployeesRead_SameRankingAsBefore(string role)
    {
        var seeded = await SeedMatchGraphAsync();
        SignInRole(AppRoles.Hr);
        var baseline = await _analytics.MatchCandidatesForProjectRoleAsync(seeded.ProjectId, "Backend Lead", topN: 10);

        SignInRole(role, seeded.SelfId);
        var ranked = await _analytics.MatchCandidatesForProjectRoleAsync(seeded.ProjectId, "Backend Lead", topN: 10);

        Assert.Equal(baseline.Select(item => item.EmployeeId).ToArray(), ranked.Select(item => item.EmployeeId).ToArray());
        Assert.Equal(baseline.Select(item => item.WeightedFitScore).ToArray(), ranked.Select(item => item.WeightedFitScore).ToArray());
        Assert.Equal(baseline.Select(item => item.EmployeeName).ToArray(), ranked.Select(item => item.EmployeeName).ToArray());
        Assert.Equal(4, ranked.Count);
    }

    [Fact]
    public async Task Match_CustomAccountWithoutEmployeesRead_ReturnsOnlyOwnRow_EvenWhenBelowTopN()
    {
        var seeded = await SeedMatchGraphAsync();
        SignInCustomWithoutEmployeesRead(seeded.SelfId);

        var ranked = await _analytics.MatchCandidatesForProjectRoleAsync(seeded.ProjectId, "Backend Lead", topN: 1);

        var own = Assert.Single(ranked);
        Assert.Equal(seeded.SelfId, own.EmployeeId);
        Assert.Equal("خود پایین", own.EmployeeName);
        Assert.DoesNotContain(ranked, item => item.EmployeeId != seeded.SelfId);
    }

    [Fact]
    public async Task Match_NoLinkedEmployee_ReturnsNone()
    {
        var seeded = await SeedMatchGraphAsync();
        SignInCustomWithoutEmployeesRead(employeeId: null);

        var ranked = await _analytics.MatchCandidatesForProjectRoleAsync(seeded.ProjectId, "Backend Lead", topN: 10);

        Assert.Empty(ranked);
    }

    [Fact]
    public async Task Match_PermissionRemovedMidSession_IsRespected()
    {
        var seeded = await SeedMatchGraphAsync();
        var userId = await SeedAccountAsync("match-refresh", AppRoles.Viewer, seeded.SelfId);
        await using (var schemaDb = _store.Open())
            await PermissionSchema.EnsureAsync(schemaDb);

        AuthSession.EnableStoreRefresh();
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "match-refresh",
            DisplayName = "بیننده تطبیق",
            EmployeeId = seeded.SelfId,
            Roles = new[] { AppRoles.Viewer }
        });

        var before = await _analytics.MatchCandidatesForProjectRoleAsync(seeded.ProjectId, "Backend Lead", topN: 10);
        Assert.Equal(4, before.Count);

        await using (var db = _store.Open())
        {
            db.UserPermissionOverrides.Add(new UserPermissionOverride
            {
                Id = Guid.NewGuid(),
                AppUserId = userId,
                PermissionKey = PermissionKeys.EmployeesRead,
                Effect = PermissionOverrideEffects.Deny,
                UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var after = await _analytics.MatchCandidatesForProjectRoleAsync(seeded.ProjectId, "Backend Lead", topN: 10);
        var own = Assert.Single(after);
        Assert.Equal(seeded.SelfId, own.EmployeeId);
        Assert.False(EmployeeReadAccess.CanReadDirectory);
    }

    [Fact]
    public async Task LoadDetailAsync_WithoutEmployeesRead_DoesNotReturnOtherPeoplesMatchRows()
    {
        var seeded = await SeedMatchGraphAsync();
        SignInCustomWithoutEmployeesRead(seeded.SelfId, PermissionKeys.ProjectsRead);

        var detail = await _projects.LoadDetailAsync(seeded.ProjectId, candidateTopN: 8);
        var group = Assert.Single(detail.CandidateMatches);
        Assert.DoesNotContain(group.Candidates, item => item.EmployeeId != seeded.SelfId);
        Assert.All(group.Candidates, item => Assert.Equal(seeded.SelfId, item.EmployeeId));
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.DepartmentManager)]
    [InlineData(AppRoles.Viewer)]
    [InlineData(AppRoles.Employee)]
    public async Task RecommendationsPage_DefaultRoles_ResultUnchanged(string role)
    {
        var seeded = await SeedMatchGraphAsync();
        SignInRole(AppRoles.Hr, seeded.SelfId);
        var baseline = await _recommendations.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            TargetKind = RecommendationUiLabels.ProjectRoleTarget,
            ProjectId = seeded.ProjectId,
            ProjectRoleTitle = "Backend Lead"
        });

        SignInRole(role, seeded.SelfId);
        var snapshot = await _recommendations.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            TargetKind = RecommendationUiLabels.ProjectRoleTarget,
            ProjectId = seeded.ProjectId,
            ProjectRoleTitle = "Backend Lead"
        });

        if (role == AppRoles.Employee)
        {
            Assert.Equal(new[] { seeded.SelfId }, snapshot.Matches.Select(item => item.EmployeeId).ToArray());
            return;
        }

        Assert.Equal(baseline.Matches.Select(item => item.EmployeeId).ToArray(), snapshot.Matches.Select(item => item.EmployeeId).ToArray());
        Assert.Equal(baseline.Matches.Select(item => item.MatchScore).ToArray(), snapshot.Matches.Select(item => item.MatchScore).ToArray());
        Assert.Equal(baseline.Matches.Select(item => item.EmployeeName).ToArray(), snapshot.Matches.Select(item => item.EmployeeName).ToArray());
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.DepartmentManager)]
    [InlineData(AppRoles.Viewer)]
    public async Task Compare_DirectoryReaders_Allowed(string role)
    {
        var seeded = await SeedMatchGraphAsync();
        SignInRole(role, seeded.SelfId);

        var comparison = await _analytics.CompareEmployeesAsync(new[] { seeded.SelfId, seeded.TopId });

        Assert.Equal(new[] { seeded.SelfId, seeded.TopId }, comparison.Employees.Select(item => item.EmployeeId).ToArray());
    }

    [Fact]
    public async Task Compare_OwnRecord_Allowed()
    {
        var seeded = await SeedMatchGraphAsync();
        SignInCustomWithoutEmployeesRead(seeded.SelfId);

        var comparison = await _analytics.CompareEmployeesAsync(new[] { seeded.SelfId });

        Assert.Equal(seeded.SelfId, Assert.Single(comparison.Employees).EmployeeId);
    }

    [Fact]
    public async Task Compare_AnotherPersonsRecord_Refused_WithoutRevealingExistence()
    {
        var seeded = await SeedMatchGraphAsync();
        SignInCustomWithoutEmployeesRead(seeded.SelfId);
        var missing = Guid.NewGuid();

        var other = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _analytics.CompareEmployeesAsync(new[] { seeded.TopId }));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, other.Message);

        var unknown = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _analytics.CompareEmployeesAsync(new[] { missing }));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, unknown.Message);
        Assert.Equal(other.Message, unknown.Message);
    }

    [Fact]
    public async Task Compare_MixedList_Refused()
    {
        var seeded = await SeedMatchGraphAsync();
        SignInCustomWithoutEmployeesRead(seeded.SelfId);

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _analytics.CompareEmployeesAsync(new[] { seeded.SelfId, seeded.TopId }));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, denied.Message);
    }

    [Fact]
    public async Task Compare_EmptyList_ReturnsEmpty()
    {
        var seeded = await SeedMatchGraphAsync();
        SignInCustomWithoutEmployeesRead(seeded.SelfId);

        var empty = await _analytics.CompareEmployeesAsync(Array.Empty<Guid>());
        Assert.Empty(empty.Employees);
        Assert.Empty(empty.CompetencyCodes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompareEmployeesAsync_DepartmentManager_InsideAndOutsideUnit_CurrentlyAllowed(bool insideUnit)
    {
        // Records current behaviour: DepartmentManager has Employees.Read, so comparison
        // is allowed inside and outside the manager's unit. A unit limit is not applied.
        var units = await SeedTwoUnitsAsync();
        var targetId = insideUnit ? units.InsideId : units.OutsideId;
        SignInRole(AppRoles.DepartmentManager, units.ManagerId);

        var comparison = await _analytics.CompareEmployeesAsync(new[] { targetId });

        Assert.Equal(targetId, Assert.Single(comparison.Employees).EmployeeId);
    }

    private async Task<MatchGraph> SeedMatchGraphAsync()
    {
        var deptId = await SeedDepartmentAsync("تطبیق");
        var topId = await SeedEmployeeAsync("بالا", "اول", deptId);
        var midId = await SeedEmployeeAsync("میانه", "دوم", deptId);
        var lowId = await SeedEmployeeAsync("پایین", "سوم", deptId);
        var selfId = await SeedEmployeeAsync("خود", "پایین", deptId);

        var competency = await SeedCompetencyAsync("leadership", "رهبری");
        var (assessmentId, questionId) = await SeedLeadershipAssessmentAsync(competency);
        var when = new DateTime(2026, 4, 1, 9, 0, 0, DateTimeKind.Utc);
        await SeedAttemptAsync(assessmentId, topId, when, 95, questionId, 95);
        await SeedAttemptAsync(assessmentId, midId, when, 80, questionId, 80);
        await SeedAttemptAsync(assessmentId, lowId, when, 70, questionId, 70);
        await SeedAttemptAsync(assessmentId, selfId, when, 40, questionId, 40);

        var projectId = await SeedProjectAsync("PRJ-ACC", "پروژه دسترسی", deptId);
        await SeedRoleRequirementsAsync(projectId, "Backend Lead", "leadership", 60, 1m, true);
        return new MatchGraph(projectId, selfId, topId, midId, lowId);
    }

    private async Task<TwoUnits> SeedTwoUnitsAsync()
    {
        var insideDept = await SeedDepartmentAsync("داخل");
        var outsideDept = await SeedDepartmentAsync("خارج");
        var managerId = await SeedEmployeeAsync("مدیر", "واحد", insideDept);
        var insideId = await SeedEmployeeAsync("داخل", "واحد", insideDept);
        var outsideId = await SeedEmployeeAsync("خارج", "واحد", outsideDept);
        return new TwoUnits(managerId, insideId, outsideId);
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department
        {
            Title = $"{title}-{++_seq}",
            IsActive = true
        };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short departmentId)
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
        var emp = SqlitePersonnelStore.NewEmployee($"210000{seq:D4}", $"access-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = emp.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 10000000m,
            PersonnelCode = $"A-{seq:D5}",
            DepartmentId = departmentId
        });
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

    private async Task<(Guid AssessmentId, Guid QuestionId)> SeedLeadershipAssessmentAsync(Guid competencyId)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var questionId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "access-lead-" + (++_seq),
            Title = "ارزیابی رهبری",
            Category = "تحلیلی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow,
            Dimensions = new List<AssessmentDimension>
            {
                new()
                {
                    DimensionId = Guid.NewGuid(),
                    AssessmentId = assessmentId,
                    CompetencyId = competencyId,
                    Key = "lead",
                    Title = "رهبری",
                    Weight = 1
                }
            },
            Questions = new List<AssessmentQuestion>
            {
                new()
                {
                    QuestionId = questionId,
                    AssessmentId = assessmentId,
                    Code = "Q1",
                    SortOrder = 1,
                    QuestionType = "slider",
                    Text = "رهبری",
                    CountsTowardTotal = true,
                    Weight = 1,
                    DimensionKey = "lead"
                }
            }
        });
        await db.SaveChangesAsync();
        return (assessmentId, questionId);
    }

    private async Task SeedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        DateTime submittedAt,
        double totalScore,
        Guid questionId,
        double score)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-15),
            SubmittedAt = submittedAt,
            TotalScore = totalScore,
            Answers =
            {
                new AssessmentAnswer
                {
                    AnswerId = Guid.NewGuid(),
                    AttemptId = attemptId,
                    QuestionId = questionId,
                    Score = score
                }
            }
        });
        await db.SaveChangesAsync();
    }

    private async Task<int> SeedProjectAsync(string code, string title, short departmentId)
    {
        await using var db = _store.Open();
        var project = new Project
        {
            Code = code + "-" + (++_seq),
            Title = title,
            DepartmentId = departmentId,
            Status = ProjectStatuses.Active,
            ProgressPercent = 10,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "access-test"
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    }

    private async Task SeedRoleRequirementsAsync(
        int projectId,
        string roleTitle,
        string competencyCode,
        int minimumScore,
        decimal weight,
        bool isMandatory)
    {
        await using var db = _store.Open();
        db.ProjectRoleRequirements.Add(new ProjectRoleRequirement
        {
            ProjectId = projectId,
            RoleTitle = roleTitle,
            CompetencyCode = competencyCode,
            MinimumScore = minimumScore,
            Weight = weight,
            IsMandatory = isMandatory
        });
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

    private static void SignInCustomWithoutEmployeesRead(Guid? employeeId, params string[] extraPermissions)
    {
        PermissionRuntime.Clear();
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "custom-self",
            DisplayName = "حساب سفارشی",
            EmployeeId = employeeId,
            Roles = Array.Empty<string>()
        });
        var granted = extraPermissions.Length == 0
            ? new[] { PermissionKeys.DashboardSelf }
            : extraPermissions;
        PermissionRuntime.Replace(userId, granted, lastAdminSafety: false);
    }

    private sealed record MatchGraph(int ProjectId, Guid SelfId, Guid TopId, Guid MidId, Guid LowId);

    private sealed record TwoUnits(Guid ManagerId, Guid InsideId, Guid OutsideId);
}
