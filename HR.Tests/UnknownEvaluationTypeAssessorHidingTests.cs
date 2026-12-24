using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Blank and unrecognised evaluation types hide the stored assessor the same way Peer does.
/// EvaluationType is a required string; null cannot be stored. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class UnknownEvaluationTypeAssessorHidingTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private AssessmentExecutionService _execution = null!;
    private ProjectService _projects = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _execution = new AssessmentExecutionService(_store.Factory());
        _projects = new ProjectService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Theory]
    [InlineData("Mystery")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UnknownOrBlankType_HidesAssessorOnAttemptAndAssignmentReads(string evaluationType)
    {
        var seeded = await SeedTypedResultAsync(evaluationType);

        SignIn(AppRoles.Viewer);
        await AssertHiddenAsync(seeded);

        SignIn(AppRoles.Employee, seeded.EmployeeId);
        await AssertHiddenAsync(seeded);

        SignIn(AppRoles.Hr);
        await AssertVisibleAsync(seeded);

        SignIn(AppRoles.Admin);
        await AssertVisibleAsync(seeded);

        SignIn(AppRoles.Employee, seeded.AssessorId);
        await AssertVisibleAsync(seeded);
    }

    [Fact]
    public async Task CompletedAssignmentWithUnknownAttempt_HidesAssessorOnBoth()
    {
        var seeded = await SeedTypedResultAsync("Mystery", completed: true);
        SignIn(AppRoles.Viewer);
        var snapshot = await _execution.GetProjectAssessmentsAsync(seeded.ProjectId);
        var assignment = Assert.Single(snapshot.Assignments, item => item.AssignmentId == seeded.AssignmentId);
        var attempt = Assert.Single(snapshot.Attempts, item => item.AttemptId == seeded.AttemptId);
        Assert.Null(assignment.EvaluatorEmployeeId);
        Assert.True(assignment.AssessorIdentityConfidential);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, assignment.AssessorIdentityLabel);
        Assert.Null(attempt.EvaluatorEmployeeId);
        Assert.True(attempt.AssessorIdentityConfidential);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, attempt.AssessorIdentityLabel);
    }

    [Fact]
    public async Task SelfAndManagerRows_KeepPreviousAssessorVisibility()
    {
        var employeeId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("self-keep");
        await SeedScaleAssessmentAsync("mgr-keep");
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 50);

        var selfAttempt = await SeedStoredAttemptAsync(employeeId, "self-keep", EvaluationTypes.Self, null, project.Id);
        var selfAssignment = await SeedStoredAssignmentAsync(employeeId, "self-keep", "self", employeeId, project.Id);
        var managerAttempt = await SeedStoredAttemptAsync(employeeId, "mgr-keep", " Manager ", managerId, project.Id);
        var managerAssignment = await SeedStoredAssignmentAsync(employeeId, "mgr-keep", EvaluationTypes.Manager, managerId, project.Id);

        SignIn(AppRoles.Employee, employeeId);
        var snapshot = await _execution.GetProjectAssessmentsAsync(project.Id);
        var self = Assert.Single(snapshot.Attempts, item => item.AttemptId == selfAttempt);
        Assert.Null(self.EvaluatorEmployeeId);
        Assert.False(self.AssessorIdentityConfidential);
        Assert.Equal(employeeId, Assert.Single(snapshot.Assignments, item => item.AssignmentId == selfAssignment).EvaluatorEmployeeId);
        Assert.False(Assert.Single(snapshot.Assignments, item => item.AssignmentId == selfAssignment).AssessorIdentityConfidential);

        var manager = Assert.Single(snapshot.Attempts, item => item.AttemptId == managerAttempt);
        Assert.Equal(managerId, manager.EvaluatorEmployeeId);
        Assert.False(manager.AssessorIdentityConfidential);
        Assert.Equal(managerId, Assert.Single(snapshot.Assignments, item => item.AssignmentId == managerAssignment).EvaluatorEmployeeId);

        Assert.Equal(
            TalentResultBasis.UnrecordedAssessorLabel,
            TalentResultBasis.AssessorTypeLabel(EvaluationTypes.Self, evaluatorEmployeeId: null));
        Assert.Equal("ارزیاب ثبت نشده", TalentResultBasis.UnrecordedAssessorLabel);
    }

    [Fact]
    public async Task BlankType_AssessedEmployeeWhoIsOwnStoredAssessor_SeesConfidentialLabel()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("blank-self-assessor");
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 50);
        var attemptId = await SeedStoredAttemptAsync(employeeId, "blank-self-assessor", "", employeeId, project.Id);
        var assignmentId = await SeedStoredAssignmentAsync(employeeId, "blank-self-assessor", "", employeeId, project.Id);

        SignIn(AppRoles.Employee, employeeId);
        var snapshot = await _execution.GetProjectAssessmentsAsync(project.Id);
        var attempt = Assert.Single(snapshot.Attempts, item => item.AttemptId == attemptId);
        var assignment = Assert.Single(snapshot.Assignments, item => item.AssignmentId == assignmentId);
        Assert.Null(attempt.EvaluatorEmployeeId);
        Assert.True(attempt.AssessorIdentityConfidential);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, attempt.AssessorIdentityLabel);
        Assert.Null(assignment.EvaluatorEmployeeId);
        Assert.True(assignment.AssessorIdentityConfidential);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, assignment.AssessorIdentityLabel);
    }

    private async Task AssertHiddenAsync(SeededTypedResult seeded)
    {
        var snapshot = await _execution.GetProjectAssessmentsAsync(seeded.ProjectId);
        var attempt = Assert.Single(snapshot.Attempts, item => item.AttemptId == seeded.AttemptId);
        var assignment = Assert.Single(snapshot.Assignments, item => item.AssignmentId == seeded.AssignmentId);
        Assert.Null(attempt.EvaluatorEmployeeId);
        Assert.True(attempt.AssessorIdentityConfidential);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, attempt.AssessorIdentityLabel);
        Assert.Null(assignment.EvaluatorEmployeeId);
        Assert.True(assignment.AssessorIdentityConfidential);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, assignment.AssessorIdentityLabel);
    }

    private async Task AssertVisibleAsync(SeededTypedResult seeded)
    {
        var snapshot = await _execution.GetProjectAssessmentsAsync(seeded.ProjectId);
        var attempt = Assert.Single(snapshot.Attempts, item => item.AttemptId == seeded.AttemptId);
        var assignment = Assert.Single(snapshot.Assignments, item => item.AssignmentId == seeded.AssignmentId);
        Assert.Equal(seeded.AssessorId, attempt.EvaluatorEmployeeId);
        Assert.False(attempt.AssessorIdentityConfidential);
        Assert.Equal(seeded.AssessorId, assignment.EvaluatorEmployeeId);
        Assert.False(assignment.AssessorIdentityConfidential);
    }

    private async Task<SeededTypedResult> SeedTypedResultAsync(string evaluationType, bool completed = false)
    {
        SignIn(AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync();
        var assessorId = await SeedEmployeeAsync();
        var code = "unk-" + (++_seq);
        await SeedScaleAssessmentAsync(code);
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 50);
        await _projects.AssignMemberAsync(project.Id, assessorId, "ارزیاب", 20);
        var attemptId = await SeedStoredAttemptAsync(employeeId, code, evaluationType, assessorId, project.Id);
        var assignmentId = await SeedStoredAssignmentAsync(
            employeeId, code, evaluationType, assessorId, project.Id, completed ? attemptId : null);
        return new SeededTypedResult(employeeId, assessorId, project.Id, assignmentId, attemptId);
    }

    private async Task<Guid> SeedStoredAttemptAsync(
        Guid employeeId,
        string assessmentCode,
        string evaluationType,
        Guid? evaluatorId,
        int? projectId)
    {
        await using var db = _store.Open();
        var assessment = await db.Assessments.SingleAsync(item => item.Code == assessmentCode);
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessment.AssessmentId,
            EmployeeId = employeeId,
            EvaluatorEmployeeId = evaluatorId,
            EvaluationType = evaluationType,
            ProjectId = projectId,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-8),
            SubmittedAt = DateTime.UtcNow,
            TotalScore = 70
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task<Guid> SeedStoredAssignmentAsync(
        Guid employeeId,
        string assessmentCode,
        string evaluationType,
        Guid? evaluatorId,
        int projectId,
        Guid? completedAttemptId = null)
    {
        await using var db = _store.Open();
        var assessment = await db.Assessments.SingleAsync(item => item.Code == assessmentCode);
        var assignmentId = Guid.NewGuid();
        db.AssessmentAssignments.Add(new AssessmentAssignment
        {
            AssignmentId = assignmentId,
            EmployeeId = employeeId,
            AssessmentId = assessment.AssessmentId,
            DueDate = DateTime.Today.AddDays(3),
            AssignedAt = DateTime.UtcNow,
            ProjectId = projectId,
            EvaluatorEmployeeId = evaluatorId,
            EvaluationType = evaluationType,
            Status = completedAttemptId == null ? AssignmentStatuses.Assigned : AssignmentStatuses.Submitted,
            CompletedAttemptId = completedAttemptId
        });
        await db.SaveChangesAsync();
        return assignmentId;
    }

    private async Task SeedScaleAssessmentAsync(string code)
    {
        await using var db = _store.Open();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = Guid.NewGuid(),
            Code = code,
            Title = "آزمون نوع ناشناخته",
            Category = "عمومی",
            CreatedAt = DateTime.UtcNow,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1
        });
        await db.SaveChangesAsync();
    }

    private async Task<Project> CreateActiveProjectAsync()
        => await _projects.CreateProjectAsync(new Project
        {
            Code = "UNK-" + (++_seq),
            Title = "پروژه نوع ناشناخته",
            Status = ProjectStatuses.Active
        });

    private async Task EnsureLookupsAsync()
    {
        await using var db = _store.Open();
        if (await db.Genders.AnyAsync())
            return;
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedEmployeeAsync()
    {
        await EnsureLookupsAsync();
        await using var db = _store.Open();
        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (4300000000 + n).ToString("0000000000"),
            "unknown-type-" + n + "@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private static void SignIn(string role, Guid? employeeId = null)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant() + "-" + (employeeId?.ToString("N")[..6] ?? "none"),
            DisplayName = role + "-" + (employeeId?.ToString("N")[..6] ?? "none"),
            EmployeeId = employeeId,
            Roles = new[] { role }
        });
    }

    private sealed record SeededTypedResult(
        Guid EmployeeId,
        Guid AssessorId,
        int ProjectId,
        Guid AssignmentId,
        Guid AttemptId);
}
