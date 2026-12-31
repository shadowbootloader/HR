using System.Text.Json;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// New attempts store the live session account. Reads never return that id.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentAttemptRecorderTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private EvaluationCycleService _cycles = null!;
    private AssessmentExecutionService _execution = null!;
    private ProjectService _projects = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        _cycles = new EvaluationCycleService(_store.Factory());
        _execution = new AssessmentExecutionService(_store.Factory());
        _projects = new ProjectService(_store.Factory());
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task ThreeSavePaths_StoreTheSessionAccount()
    {
        var recorder = await SeedAccountAsync("hr-recorder", AppRoles.Hr);
        SignIn(recorder, "hr-recorder", AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("rec-save");
        await SeedScaleAssessmentAsync("rec-none");
        var cycle = await _cycles.CreateCycleAsync(Cycle("REC-SAVE"));

        Guid savedId;
        await using (var db = _store.Open())
        {
            savedId = await new AssessmentService(db).SaveAttemptAsync(
                ScaleAttempt(employeeId, "rec-save", 6, cycle.Id));
        }

        var submittedId = await _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            EvaluationType = EvaluationTypes.Self,
            EvaluationCycleId = cycle.Id,
            Attempt = ScaleAttempt(employeeId, "rec-save", 7, cycle.Id, startedAt: DateTime.UtcNow.AddMinutes(1))
        });

        NonResponseSummary nonResponse;
        await using (var db = _store.Open())
        {
            nonResponse = await new AssessmentService(db).RecordNonResponseAsync(new NonResponseSave
            {
                EmployeeId = employeeId,
                AssessmentCode = "rec-none",
                EvaluationType = EvaluationTypes.Self,
                EvaluationCycleId = cycle.Id,
                Disposition = AssessmentResponseDispositions.Declined
            });
        }

        await using var fresh = _store.Open();
        Assert.Equal(recorder, (await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == savedId)).RecordedByUserId);
        Assert.Equal(recorder, (await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == submittedId)).RecordedByUserId);
        Assert.Equal(recorder, (await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == nonResponse.AttemptId)).RecordedByUserId);
    }

    [Fact]
    public async Task AbsentSessionAccount_LeavesRecorderEmpty_AndCallerCannotSupplyOne()
    {
        SignIn(Guid.Empty, "hr", AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("rec-absent");
        var forged = Guid.NewGuid();

        Guid attemptId;
        await using (var db = _store.Open())
        {
            attemptId = await new AssessmentService(db).SaveAttemptAsync(
                ScaleAttempt(employeeId, "rec-absent", 5, cycleId: null));
        }

        await using var fresh = _store.Open();
        var stored = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);
        Assert.Null(stored.RecordedByUserId);
        Assert.NotEqual(forged, stored.RecordedByUserId);
        Assert.DoesNotContain(
            typeof(AttemptSave).GetProperties().Select(item => item.Name),
            name => name.Contains("Recorded", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            typeof(NonResponseSave).GetProperties().Select(item => item.Name),
            name => name.Contains("RecordedByUser", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Retry_KeepsTheOriginalRecorder()
    {
        var first = await SeedAccountAsync("hr-first", AppRoles.Hr);
        var second = await SeedAccountAsync("hr-second", AppRoles.Hr);
        SignIn(first, "hr-first", AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("rec-retry");
        var attemptId = Guid.NewGuid();
        var started = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);
        var save = ScaleAttempt(employeeId, "rec-retry", 6, cycleId: null, startedAt: started);
        save.AttemptId = attemptId;

        await using (var db = _store.Open())
            Assert.Equal(attemptId, await new AssessmentService(db).SaveAttemptAsync(save));

        SignIn(second, "hr-second", AppRoles.Hr);
        await using (var db = _store.Open())
            Assert.Equal(attemptId, await new AssessmentService(db).SaveAttemptAsync(save));

        await using var fresh = _store.Open();
        Assert.Equal(first, (await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId)).RecordedByUserId);
        Assert.Equal(1, await fresh.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task OldRows_StayEmpty()
    {
        var recorder = await SeedAccountAsync("hr-old", AppRoles.Hr);
        SignIn(recorder, "hr-old", AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync();
        var assessmentId = await SeedScaleAssessmentAsync("rec-old");
        var oldId = Guid.NewGuid();
        await using (var db = _store.Open())
        {
            db.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = oldId,
                AssessmentId = assessmentId,
                EmployeeId = employeeId,
                Status = "Completed",
                StartedAt = DateTime.UtcNow.AddDays(-2),
                SubmittedAt = DateTime.UtcNow.AddDays(-2),
                TotalScore = 40,
                EvaluationType = EvaluationTypes.Self,
                AttemptNumber = 1
            });
            await db.SaveChangesAsync();
        }

        await using (var db = _store.Open())
        {
            await new AssessmentService(db).SaveAttemptAsync(
                ScaleAttempt(employeeId, "rec-old", 8, cycleId: null, startedAt: DateTime.UtcNow));
        }

        await using var fresh = _store.Open();
        Assert.Null((await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == oldId)).RecordedByUserId);
        Assert.Equal(recorder, (await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId != oldId)).RecordedByUserId);
    }

    [Fact]
    public async Task Reads_DoNotReturnTheRecorder()
    {
        var recorder = await SeedAccountAsync("hr-read", AppRoles.Hr);
        SignIn(recorder, "hr-read", AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("rec-read");
        await SeedScaleAssessmentAsync("rec-read-nr");
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 50);
        var cycle = await _cycles.CreateCycleAsync(Cycle("REC-READ"));

        var attemptId = await _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            ProjectId = project.Id,
            EvaluationType = EvaluationTypes.Self,
            EvaluationCycleId = cycle.Id,
            Attempt = ScaleAttempt(employeeId, "rec-read", 6, cycle.Id)
        });

        NonResponseSummary nonResponse;
        await using (var db = _store.Open())
        {
            nonResponse = await new AssessmentService(db).RecordNonResponseAsync(new NonResponseSave
            {
                EmployeeId = employeeId,
                AssessmentCode = "rec-read-nr",
                EvaluationType = EvaluationTypes.Self,
                ProjectId = project.Id,
                EvaluationCycleId = cycle.Id,
                Disposition = AssessmentResponseDispositions.NoResponse
            });
        }

        var history = await new AssessmentService(_store.Factory()).HistoryAsync(employeeId, includeSelfAssessment: true);
        var listed = await new AssessmentService(_store.Factory()).ListNonResponsesAsync(employeeId);
        var snapshot = await _execution.GetProjectAssessmentsAsync(project.Id);
        var storedResult = _execution.LastSavedAttempt;

        Assert.DoesNotContain(recorder.ToString(), JsonSerializer.Serialize(history), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(recorder.ToString(), JsonSerializer.Serialize(listed), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(recorder.ToString(), JsonSerializer.Serialize(nonResponse), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(recorder.ToString(), JsonSerializer.Serialize(storedResult), StringComparison.OrdinalIgnoreCase);
        Assert.All(snapshot.Attempts, item => Assert.Null(item.RecordedByUserId));
        Assert.DoesNotContain(recorder.ToString(), JsonSerializer.Serialize(snapshot.Attempts), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(history, item => item.AttemptId == attemptId);
        Assert.DoesNotContain(
            typeof(AttemptSummary).GetProperties().Select(item => item.Name),
            name => name.Contains("Recorded", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            typeof(NonResponseSummary).GetProperties().Select(item => item.Name),
            name => name.Contains("RecordedByUser", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            typeof(StoredAttemptResult).GetProperties().Select(item => item.Name),
            name => name.Contains("Recorded", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<Guid> SeedAccountAsync(string username, string role)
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

        var roleId = await db.Roles.Where(item => item.Name == role).Select(item => item.RoleId).SingleAsync();
        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = username,
            DisplayName = username,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
        return userId;
    }

    private async Task<Guid> SeedEmployeeAsync()
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (3100000000 + n).ToString("0000000000"),
            "recorder-" + n + "@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task<Guid> SeedScaleAssessmentAsync(string code)
    {
        await using var db = _store.Open();
        var assessment = AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "مقیاس ثبت",
            Category = "مهارتی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            Levels =
            {
                new LevelRecord { MinScore = 0, MaxScore = 100, Label = "ثبت" }
            },
            Questions =
            {
                new QuestionRecord
                {
                    Code = "q1",
                    SortOrder = 1,
                    QuestionType = "Scale",
                    Text = "مقدار",
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    MinValue = 0,
                    MaxValue = 10
                }
            }
        }, "seed");
        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();
        return assessment.AssessmentId;
    }

    private async Task<Project> CreateActiveProjectAsync()
    {
        var created = await _projects.CreateProjectAsync(new Project
        {
            Code = "REC-" + (++_seq),
            Title = "پروژه ثبت",
            Status = ProjectStatuses.Planned
        });
        return await _projects.ChangeStatusAsync(created.Id, ProjectStatuses.Active);
    }

    private static AttemptSave ScaleAttempt(
        Guid employeeId,
        string code,
        double value,
        Guid? cycleId,
        DateTime? startedAt = null) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = code,
        StartedAt = startedAt ?? DateTime.UtcNow,
        SubmittedAt = DateTime.UtcNow,
        EvaluationType = EvaluationTypes.Self,
        EvaluationCycleId = cycleId,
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

    private static void SignIn(Guid userId, string username, string role)
        => AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = username,
            DisplayName = username,
            Roles = new[] { role }
        });
}
