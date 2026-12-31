using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HR.Tests;

/// <summary>
/// AssessmentAssignment uniqueness is per source/context, not per employee+form.
/// SQLite is not SQL Server; NULL uniqueness is covered by the SQL-gated tests.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentAssignmentUniquenessTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private AssessmentExecutionService _execution = null!;
    private EvaluationCycleService _cycles = null!;
    private ProjectService _projects = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _execution = new AssessmentExecutionService(_store.Factory());
        _cycles = new EvaluationCycleService(_store.Factory());
        _projects = new ProjectService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task SelfManagerPeersCyclesAndProjects_CoexistOnTheSameForm()
    {
        var employeeId = await SeedEmployeeAsync("کارمند");
        var managerId = await SeedEmployeeAsync("مدیر");
        var peer1 = await SeedEmployeeAsync("همتا یک");
        var peer2 = await SeedEmployeeAsync("همتا دو");
        await SetDirectManagerAsync(employeeId, managerId);
        await PlaceInSameDepartmentAsync(employeeId, peer1, peer2);
        await SeedScaleAssessmentAsync("uniq-coexist");
        var cycleA = await _cycles.CreateCycleAsync(Cycle("UA"));
        var cycleB = await _cycles.CreateCycleAsync(Cycle("UB"));
        var projectA = await CreateActiveProjectAsync();
        var projectB = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(projectA.Id, employeeId, "عضو", 50);
        await _projects.AssignMemberAsync(projectB.Id, employeeId, "عضو", 50);

        await AssignAsync(employeeId, "uniq-coexist", EvaluationTypes.Self);
        await AssignAsync(employeeId, "uniq-coexist", EvaluationTypes.Manager, managerId);
        await AssignAsync(employeeId, "uniq-coexist", EvaluationTypes.Peer, peer1);
        await AssignAsync(employeeId, "uniq-coexist", EvaluationTypes.Peer, peer2);
        await AssignAsync(employeeId, "uniq-coexist", EvaluationTypes.Self, cycleId: cycleA.Id);
        await AssignAsync(employeeId, "uniq-coexist", EvaluationTypes.Self, cycleId: cycleB.Id);
        await AssignAsync(employeeId, "uniq-coexist", EvaluationTypes.Self, projectId: projectA.Id);
        await AssignAsync(employeeId, "uniq-coexist", EvaluationTypes.Self, projectId: projectB.Id);

        await using var db = _store.Open();
        var rows = await db.AssessmentAssignments.Where(item => item.EmployeeId == employeeId).ToListAsync();
        Assert.Equal(8, rows.Count);
        Assert.Equal(8, rows.Select(item => item.AssignmentId).Distinct().Count());
    }

    [Fact]
    public async Task SameOpenCombination_IsRejected_AndClosedCombination_ReopensWithoutTouchingOthers()
    {
        var employeeId = await SeedEmployeeAsync("کارمند");
        var managerId = await SeedEmployeeAsync("مدیر");
        await SetDirectManagerAsync(employeeId, managerId);
        await SeedScaleAssessmentAsync("uniq-same");

        var self = await AssignAsync(employeeId, "uniq-same", EvaluationTypes.Self);
        var manager = await AssignAsync(employeeId, "uniq-same", EvaluationTypes.Manager, managerId);

        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AssignAsync(employeeId, "uniq-same", EvaluationTypes.Self));
        Assert.Equal(AssessmentExecutionService.DuplicateAssignmentMessage, duplicate.Message);

        await using (var db = _store.Open())
        {
            var stored = await db.AssessmentAssignments.SingleAsync(item => item.AssignmentId == self.AssignmentId);
            stored.Status = AssignmentStatuses.Submitted;
            await db.SaveChangesAsync();
        }

        var reopened = await AssignAsync(employeeId, "uniq-same", EvaluationTypes.Self);
        Assert.Equal(self.AssignmentId, reopened.AssignmentId);
        Assert.Equal(AssignmentStatuses.Assigned, reopened.Status);

        await using var fresh = _store.Open();
        var managerRow = await fresh.AssessmentAssignments.SingleAsync(item => item.AssignmentId == manager.AssignmentId);
        Assert.Equal(AssignmentStatuses.Assigned, managerRow.Status);
        Assert.Equal(2, await fresh.AssessmentAssignments.CountAsync(item => item.EmployeeId == employeeId));
    }

    [Fact]
    public async Task DifferentCombination_AddsARow_AndDoesNotOverwriteACompletedAssignment()
    {
        var employeeId = await SeedEmployeeAsync("کارمند");
        var managerId = await SeedEmployeeAsync("مدیر");
        await SetDirectManagerAsync(employeeId, managerId);
        await SeedScaleAssessmentAsync("uniq-diff");

        var self = await AssignAsync(employeeId, "uniq-diff", EvaluationTypes.Self);
        await using (var db = _store.Open())
        {
            var stored = await db.AssessmentAssignments.SingleAsync(item => item.AssignmentId == self.AssignmentId);
            stored.Status = AssignmentStatuses.Submitted;
            stored.CompletedAttemptId = null;
            await db.SaveChangesAsync();
        }

        var manager = await AssignAsync(employeeId, "uniq-diff", EvaluationTypes.Manager, managerId);
        Assert.NotEqual(self.AssignmentId, manager.AssignmentId);

        await using var fresh = _store.Open();
        var completed = await fresh.AssessmentAssignments.SingleAsync(item => item.AssignmentId == self.AssignmentId);
        Assert.Equal(AssignmentStatuses.Submitted, completed.Status);
        Assert.Equal(EvaluationTypes.Self, completed.EvaluationType);
        Assert.Equal(2, await fresh.AssessmentAssignments.CountAsync(item => item.EmployeeId == employeeId));
    }

    [Fact]
    public async Task NamedAssessor_FillsTheOpenEmptyAssessorRow()
    {
        var employeeId = await SeedEmployeeAsync("کارمند");
        var managerId = await SeedEmployeeAsync("مدیر");
        await SetDirectManagerAsync(employeeId, managerId);
        await SeedScaleAssessmentAsync("uniq-fill");

        var open = await AssignAsync(employeeId, "uniq-fill", EvaluationTypes.Manager);
        Assert.Null(open.EvaluatorEmployeeId);

        var filled = await AssignAsync(employeeId, "uniq-fill", EvaluationTypes.Manager, managerId);
        Assert.Equal(open.AssignmentId, filled.AssignmentId);
        Assert.Equal(managerId, filled.EvaluatorEmployeeId);

        await using var fresh = _store.Open();
        Assert.Equal(1, await fresh.AssessmentAssignments.CountAsync(item => item.EmployeeId == employeeId));
    }

    [Fact]
    public async Task SelfAssignment_TreatsNullAndOwnEmployeeIdAsTheSameAssessor()
    {
        var employeeId = await SeedEmployeeAsync("کارمند");
        await SeedScaleAssessmentAsync("uniq-self-slot");
        var named = await AssignAsync(employeeId, "uniq-self-slot", EvaluationTypes.Self, employeeId);
        Assert.Equal(employeeId, named.EvaluatorEmployeeId);

        await using (var db = _store.Open())
        {
            var attempt = new AssessmentAttempt
            {
                AttemptId = Guid.NewGuid(),
                EmployeeId = employeeId,
                AssessmentId = named.AssessmentId,
                EvaluationType = EvaluationTypes.Self,
                EvaluatorEmployeeId = null,
                Status = "Completed",
                StartedAt = DateTime.UtcNow,
                SubmittedAt = DateTime.UtcNow
            };
            db.AssessmentAttempts.Add(attempt);
            await AssessmentAttemptPersistence.CompleteMatchingAssignmentAsync(db, attempt);
            await db.SaveChangesAsync();
        }

        await using (var fresh = _store.Open())
        {
            var stored = await fresh.AssessmentAssignments.SingleAsync(item => item.AssignmentId == named.AssignmentId);
            Assert.Equal(AssignmentStatuses.Submitted, stored.Status);
        }

        await using (var db = _store.Open())
        {
            var stored = await db.AssessmentAssignments.SingleAsync(item => item.AssignmentId == named.AssignmentId);
            stored.EvaluatorEmployeeId = null;
            stored.Status = AssignmentStatuses.Assigned;
            stored.CompletedAttemptId = null;
            await db.SaveChangesAsync();

            var attempt = new AssessmentAttempt
            {
                AttemptId = Guid.NewGuid(),
                EmployeeId = employeeId,
                AssessmentId = named.AssessmentId,
                EvaluationType = EvaluationTypes.Self,
                EvaluatorEmployeeId = employeeId,
                Status = "Completed",
                StartedAt = DateTime.UtcNow,
                SubmittedAt = DateTime.UtcNow
            };
            db.AssessmentAttempts.Add(attempt);
            await AssessmentAttemptPersistence.CompleteMatchingAssignmentAsync(db, attempt);
            await db.SaveChangesAsync();
        }

        await using var closed = _store.Open();
        Assert.Equal(
            AssignmentStatuses.Submitted,
            (await closed.AssessmentAssignments.SingleAsync(item => item.AssignmentId == named.AssignmentId)).Status);
    }

    [Fact]
    public async Task ManagerAttempt_ClosesOnlyTheManagerAssignment_AndNamedAssessorPrefersExactRow()
    {
        var employeeId = await SeedEmployeeAsync("کارمند");
        var managerId = await SeedEmployeeAsync("مدیر");
        var peerId = await SeedEmployeeAsync("همتا");
        await SetDirectManagerAsync(employeeId, managerId);
        await PlaceInSameDepartmentAsync(employeeId, peerId);
        await SeedScaleAssessmentAsync("uniq-close");

        var self = await AssignAsync(employeeId, "uniq-close", EvaluationTypes.Self);
        var managerEmpty = await AssignAsync(employeeId, "uniq-close", EvaluationTypes.Manager);
        var peer = await AssignAsync(employeeId, "uniq-close", EvaluationTypes.Peer, peerId);

        await using (var db = _store.Open())
        {
            db.AssessmentAssignments.Add(new AssessmentAssignment
            {
                AssignmentId = Guid.NewGuid(),
                EmployeeId = employeeId,
                AssessmentId = managerEmpty.AssessmentId,
                DueDate = DateTime.Today.AddDays(3),
                AssignedAt = DateTime.UtcNow,
                EvaluationType = EvaluationTypes.Manager,
                EvaluatorEmployeeId = managerId,
                Status = AssignmentStatuses.Assigned
            });
            await db.SaveChangesAsync();
        }

        Guid namedId;
        await using (var db = _store.Open())
        {
            namedId = (await db.AssessmentAssignments.SingleAsync(item =>
                item.EmployeeId == employeeId && item.EvaluatorEmployeeId == managerId)).AssignmentId;
        }

        await _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            EvaluationType = EvaluationTypes.Manager,
            EvaluatorEmployeeId = managerId,
            Attempt = ScaleAttempt(employeeId, "uniq-close", 7)
        });

        await using var fresh = _store.Open();
        Assert.Equal(AssignmentStatuses.Assigned, (await fresh.AssessmentAssignments.SingleAsync(item => item.AssignmentId == self.AssignmentId)).Status);
        Assert.Equal(AssignmentStatuses.Assigned, (await fresh.AssessmentAssignments.SingleAsync(item => item.AssignmentId == peer.AssignmentId)).Status);
        Assert.Equal(AssignmentStatuses.Assigned, (await fresh.AssessmentAssignments.SingleAsync(item => item.AssignmentId == managerEmpty.AssignmentId)).Status);
        Assert.Equal(AssignmentStatuses.Submitted, (await fresh.AssessmentAssignments.SingleAsync(item => item.AssignmentId == namedId)).Status);
    }

    [Fact]
    public async Task PendingAnalyticsAndDashboard_KeepOtherSourcesVisibleAfterOneCompletion()
    {
        var departmentId = await SeedDepartmentAsync();
        var employeeId = await SeedEmployeeAsync("کارمند", departmentId);
        var managerId = await SeedEmployeeAsync("مدیر", departmentId);
        await SetDirectManagerAsync(employeeId, managerId);
        await SeedScaleAssessmentAsync("uniq-pending");

        await AssignAsync(employeeId, "uniq-pending", EvaluationTypes.Self, dueDate: DateTime.Today.AddDays(-2));
        await AssignAsync(employeeId, "uniq-pending", EvaluationTypes.Manager, managerId, dueDate: DateTime.Today.AddDays(-1));

        await using (var db = _store.Open())
        {
            await new AssessmentService(db).SaveAttemptAsync(new AttemptSave
            {
                EmployeeId = employeeId,
                AssessmentCode = "uniq-pending",
                EvaluationType = EvaluationTypes.Self,
                SubmittedAt = DateTime.UtcNow,
                Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = 6 } }
            });
        }

        await using (var db = _store.Open())
        {
            var pending = await new AssessmentService(db).PendingAsync(employeeId);
            Assert.Contains(pending, item => item.AssessmentCode == "uniq-pending");
            Assert.Single(pending, item => item.AssessmentCode == "uniq-pending");
        }

        var analytics = new AssessmentAnalyticsService(_store.Factory());
        var summary = Assert.Single(await analytics.GetDepartmentAssessmentSummaryAsync(departmentId, DateTime.Today));
        Assert.Equal(1, summary.OverdueAssignmentCount);

        await using (var db = _store.Open())
        {
            var snapshot = await new DashboardService(db).GetAsync(DateTime.Today);
            Assert.Contains(snapshot.Issues, item => item.EmployeeId == employeeId);
        }
    }

    [Fact]
    public void UniqueIndex_IsUnfilteredInEf_AndScriptsDropTheOldConstraint()
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(
                "Server=127.0.0.1,1;Database=HR_Schema_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=1;Pooling=false",
                sql => sql.UseHierarchyId())
            .Options;
        using var db = new PersonnelDbContext(options);
        var entity = db.Model.FindEntityType(typeof(AssessmentAssignment))!;
        var index = Assert.Single(entity.GetIndexes(), item => item.GetDatabaseName() == "UX_AssessmentAssignment_Context");
        Assert.True(index.IsUnique);
        Assert.Null(index.GetFilter());
        Assert.Equal(
            new[]
            {
                "EmployeeId",
                "AssessmentId",
                "EvaluationCycleId",
                "EvaluationType",
                "EvaluatorEmployeeId",
                "ProjectId"
            },
            index.Properties.Select(item => item.Name).ToArray());

        var scriptBytes = File.ReadAllBytes(Path.Combine(FindRepoRoot(), "HR", "DB", "DbScript.sql"));
        Assert.True(scriptBytes.Length >= 2 && scriptBytes[0] == 0xFF && scriptBytes[1] == 0xFE);
        var script = System.Text.Encoding.Unicode.GetString(scriptBytes, 2, scriptBytes.Length - 2);
        Assert.DoesNotContain('\n', script.Replace("\r\n", "", StringComparison.Ordinal));
        Assert.DoesNotContain("UQ_AssessmentAssignment_Employee", script, StringComparison.Ordinal);
        Assert.Contains("UX_AssessmentAssignment_Context", script, StringComparison.Ordinal);
        Assert.Contains("[EmployeeId] ASC", script, StringComparison.Ordinal);
        AssertIndexColumnOrder(script, "UX_AssessmentAssignment_Context");

        var upgradeBytes = File.ReadAllBytes(Path.Combine(FindRepoRoot(), "HR", "DB", "DbUpgrade.sql"));
        Assert.True(upgradeBytes.Length >= 3 && upgradeBytes[0] == 0xEF && upgradeBytes[1] == 0xBB && upgradeBytes[2] == 0xBF);
        var upgrade = System.Text.Encoding.UTF8.GetString(upgradeBytes, 3, upgradeBytes.Length - 3);
        Assert.DoesNotContain("\r\n", upgrade, StringComparison.Ordinal);
        Assert.Contains("UX_AssessmentAssignment_Context", upgrade, StringComparison.Ordinal);
        Assert.Contains("DROP CONSTRAINT [UQ_AssessmentAssignment_Employee]", upgrade, StringComparison.Ordinal);
        Assert.Contains("DROP INDEX [UQ_AssessmentAssignment_Employee]", upgrade, StringComparison.Ordinal);
        Assert.Contains("filter_definition IS NULL", upgrade, StringComparison.Ordinal);
        AssertIndexColumnOrder(upgrade.Replace("''", "'", StringComparison.Ordinal), "UX_AssessmentAssignment_Context");
    }

    private static void AssertIndexColumnOrder(string sql, string indexName)
    {
        var start = sql.IndexOf(indexName, StringComparison.Ordinal);
        Assert.True(start >= 0, indexName + " was not found.");
        var slice = sql[start..];
        var employee = slice.IndexOf("[EmployeeId]", StringComparison.Ordinal);
        var assessment = slice.IndexOf("[AssessmentId]", StringComparison.Ordinal);
        var cycle = slice.IndexOf("[EvaluationCycleId]", StringComparison.Ordinal);
        var type = slice.IndexOf("[EvaluationType]", StringComparison.Ordinal);
        var assessor = slice.IndexOf("[EvaluatorEmployeeId]", StringComparison.Ordinal);
        var project = slice.IndexOf("[ProjectId]", StringComparison.Ordinal);
        Assert.True(employee >= 0 && employee < assessment && assessment < cycle && cycle < type && type < assessor && assessor < project);
    }

    private async Task<AssessmentAssignment> AssignAsync(
        Guid employeeId,
        string code,
        string evaluationType,
        Guid? evaluatorId = null,
        Guid? cycleId = null,
        int? projectId = null,
        DateTime? dueDate = null)
        => await _execution.AssignContextualAsync(new ContextualAssignmentRequest
        {
            EmployeeId = employeeId,
            AssessmentCode = code,
            DueDate = dueDate ?? DateTime.Today.AddDays(4),
            EvaluationType = evaluationType,
            EvaluatorEmployeeId = evaluatorId,
            EvaluationCycleId = cycleId,
            ProjectId = projectId
        });

    private async Task<Project> CreateActiveProjectAsync()
    {
        var created = await _projects.CreateProjectAsync(new Project
        {
            Code = "UQ-" + (++_seq),
            Title = "پروژه یکتایی",
            Status = ProjectStatuses.Planned
        });
        return await _projects.ChangeStatusAsync(created.Id, ProjectStatuses.Active);
    }

    private async Task<short> SeedDepartmentAsync()
    {
        await using var db = _store.Open();
        var department = new Department { Title = "یکتا-" + (++_seq), IsActive = true };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string first, short? departmentId = null)
    {
        await EnsureLookupsAsync();
        await using var db = _store.Open();
        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (4300000000 + n).ToString("0000000000"),
            "uniq-" + n + "@example.com");
        employee.FirstName = first;
        db.Employees.Add(employee);
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 1,
            PersonnelCode = "U-" + n.ToString("D5"),
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task SetDirectManagerAsync(Guid employeeId, Guid managerId)
    {
        await using var db = _store.Open();
        var supplement = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == employeeId);
        supplement.DirectManagerEmployeeId = managerId;
        await db.SaveChangesAsync();
    }

    private async Task PlaceInSameDepartmentAsync(params Guid[] employeeIds)
    {
        await using var db = _store.Open();
        var department = new Department { Title = "همتا-" + (++_seq), IsActive = true };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        foreach (var employeeId in employeeIds)
        {
            var supplement = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == employeeId);
            supplement.DepartmentId = department.DepartmentId;
        }

        await db.SaveChangesAsync();
    }

    private async Task EnsureLookupsAsync()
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

    private async Task SeedScaleAssessmentAsync(string code)
    {
        await using var db = _store.Open();
        db.Assessments.Add(AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "مقیاس یکتایی",
            Category = "مهارتی",
            ScoringMode = "dimensionWeighted",
            NormalizeTo100 = true,
            Dimensions = { new DimensionRecord { Key = "skill", Title = "مهارت", Weight = 1 } },
            Levels =
            {
                new LevelRecord { MinScore = 0, MaxScore = 49.99, Label = "نیاز به توسعه" },
                new LevelRecord { MinScore = 50, MaxScore = 100, Label = "قوی" }
            },
            Questions =
            {
                new QuestionRecord
                {
                    Code = "q1",
                    SortOrder = 1,
                    QuestionType = "Scale",
                    Text = "نمره مقیاس",
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    DimensionKey = "skill",
                    MinValue = 0,
                    MaxValue = 10
                }
            }
        }, "seed"));
        await db.SaveChangesAsync();
    }

    private static AttemptSave ScaleAttempt(Guid employeeId, string code, double value) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = code,
        SubmittedAt = DateTime.UtcNow,
        Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = value } }
    };

    private static EvaluationCycleRecord Cycle(string code) => new()
    {
        Code = code,
        Title = "چرخه " + code,
        StartDate = new DateTime(2026, 1, 1),
        EndDate = new DateTime(2026, 12, 31),
        Status = EvaluationCycleStatuses.Active,
        IsActive = true
    };

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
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

        throw new InvalidOperationException("Repository root was not found.");
    }
}
