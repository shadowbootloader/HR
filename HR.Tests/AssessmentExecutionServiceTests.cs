using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Contextual assignment, project evaluations, dimension scores, attempt rules,
/// expiry, cancellation, and project-scoped reads. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentExecutionServiceTests : IAsyncLifetime
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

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
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task AssignContextual_PersistsProjectEvaluatorCycleAndExpiry()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, evaluatorId);
        await SeedScaleAssessmentAsync("ctx-eval");
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 50);
        var cycle = await _cycles.CreateCycleAsync(Cycle("CTX-1"));

        var assignment = await _execution.AssignContextualAsync(new ContextualAssignmentRequest
        {
            EmployeeId = employeeId,
            AssessmentCode = "ctx-eval",
            DueDate = new DateTime(2026, 4, 10, 15, 0, 0),
            ProjectId = project.Id,
            EvaluatorEmployeeId = evaluatorId,
            EvaluationType = EvaluationTypes.Manager,
            EvaluationCycleId = cycle.Id,
            ExpiresAt = new DateTime(2026, 4, 20, 0, 0, 0, DateTimeKind.Utc)
        });

        Assert.Equal(project.Id, assignment.ProjectId);
        Assert.Equal(evaluatorId, assignment.EvaluatorEmployeeId);
        Assert.Equal(EvaluationTypes.Manager, assignment.EvaluationType);
        Assert.Equal(cycle.Id, assignment.EvaluationCycleId);
        Assert.Equal(AssignmentStatuses.Assigned, assignment.Status);
        Assert.Equal(new DateTime(2026, 4, 10), assignment.DueDate);

        await using var fresh = _store.Open();
        var stored = await fresh.AssessmentAssignments.SingleAsync();
        Assert.Equal(assignment.AssignmentId, stored.AssignmentId);
        Assert.Equal(EvaluationTypes.Manager, stored.EvaluationType);
    }

    [Fact]
    public async Task AssignContextual_RejectsInactiveProjectNonMemberClosedCycleAndInvalidType()
    {
        var employeeId = await SeedEmployeeAsync();
        var outsiderId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("ctx-reject");
        var planned = await _projects.CreateProjectAsync(new Project
        {
            Code = "PLN-" + (++_seq),
            Title = "برنامه‌ریزی",
            Status = ProjectStatuses.Planned
        });
        var active = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(active.Id, employeeId, "عضو", 40);
        var cycleDraft = Cycle("CLS-1");
        cycleDraft.Status = EvaluationCycleStatuses.Planned;
        var cycle = await _cycles.CreateCycleAsync(cycleDraft);
        await _cycles.CloseCycleAsync(cycle.Id);

        var inactiveProject = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.AssignContextualAsync(Request(employeeId, "ctx-reject", planned.Id)));
        Assert.Equal(AssessmentAttemptPersistence.InactiveProjectMessage, inactiveProject.Message);

        var nonMember = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.AssignContextualAsync(Request(outsiderId, "ctx-reject", active.Id)));
        Assert.Equal(AssessmentAttemptPersistence.InactiveMemberMessage, nonMember.Message);

        var closed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.AssignContextualAsync(new ContextualAssignmentRequest
            {
                EmployeeId = employeeId,
                AssessmentCode = "ctx-reject",
                DueDate = DateTime.Today.AddDays(3),
                EvaluationCycleId = cycle.Id
            }));
        Assert.Equal(AssessmentAttemptPersistence.ClosedCycleMessage, closed.Message);

        var badType = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.AssignContextualAsync(new ContextualAssignmentRequest
            {
                EmployeeId = employeeId,
                AssessmentCode = "ctx-reject",
                DueDate = DateTime.Today.AddDays(3),
                EvaluationType = "Unknown"
            }));
        Assert.Equal(AssessmentAttemptPersistence.InvalidEvaluationTypeMessage, badType.Message);
    }

    [Fact]
    public async Task AssignProjectEvaluations_AssignsActiveMembersAtomically()
    {
        var first = await SeedEmployeeAsync();
        var second = await SeedEmployeeAsync();
        var inactive = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("prj-eval");
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, first, "عضو", 50);
        await _projects.AssignMemberAsync(project.Id, second, "عضو", 50);
        var left = await _projects.AssignMemberAsync(project.Id, inactive, "عضو", 20);
        await _projects.RemoveMemberAsync(left.Id);

        var assigned = await _execution.AssignProjectEvaluationsAsync(new ProjectEvaluationAssignRequest
        {
            ProjectId = project.Id,
            AssessmentCode = "prj-eval",
            DueDate = DateTime.Today.AddDays(7),
            EvaluationType = EvaluationTypes.Peer
        });

        Assert.Equal(2, assigned.Count);
        Assert.All(assigned, item => Assert.Equal(project.Id, item.ProjectId));
        Assert.All(assigned, item => Assert.Equal(EvaluationTypes.Peer, item.EvaluationType));
        Assert.DoesNotContain(assigned, item => item.EmployeeId == inactive);

        await using var fresh = _store.Open();
        Assert.Equal(2, await fresh.AssessmentAssignments.CountAsync());
    }

    [Fact]
    public async Task AssignProjectEvaluations_RollsBackWhenAMemberAlreadyHasAnOpenAssignment()
    {
        var first = await SeedEmployeeAsync();
        var second = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("prj-atomic");
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, first, "عضو", 50);
        await _projects.AssignMemberAsync(project.Id, second, "عضو", 50);

        await _execution.AssignContextualAsync(new ContextualAssignmentRequest
        {
            EmployeeId = first,
            AssessmentCode = "prj-atomic",
            DueDate = DateTime.Today.AddDays(3),
            ProjectId = project.Id,
            EvaluationType = EvaluationTypes.Peer
        });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.AssignProjectEvaluationsAsync(new ProjectEvaluationAssignRequest
            {
                ProjectId = project.Id,
                AssessmentCode = "prj-atomic",
                DueDate = DateTime.Today.AddDays(5),
                EvaluationType = EvaluationTypes.Peer
            }));
        Assert.Equal(AssessmentExecutionService.DuplicateAssignmentMessage, error.Message);

        await using var fresh = _store.Open();
        Assert.Equal(1, await fresh.AssessmentAssignments.CountAsync());
        Assert.Equal(first, (await fresh.AssessmentAssignments.SingleAsync()).EmployeeId);
    }

    [Fact]
    public async Task SubmitAttemptWithContext_PersistsDimensionScoresAttemptNumberAndValidity()
    {
        var employeeId = await SeedEmployeeAsync();
        var competencyId = await SeedCompetencyAsync();
        var assessmentId = await SeedScaleAssessmentAsync("dim-eval", competencyId, validityDays: 30, maxAttempts: 3);
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 60);
        var cycle = await _cycles.CreateCycleAsync(Cycle("DIM-1"));

        var assignment = await _execution.AssignContextualAsync(new ContextualAssignmentRequest
        {
            EmployeeId = employeeId,
            AssessmentCode = "dim-eval",
            DueDate = DateTime.Today.AddDays(4),
            ProjectId = project.Id,
            EvaluationType = EvaluationTypes.TechnicalExam,
            EvaluationCycleId = cycle.Id
        });

        var submittedAt = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        var attemptId = await _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            ProjectId = project.Id,
            EvaluationType = EvaluationTypes.TechnicalExam,
            EvaluationCycleId = cycle.Id,
            Attempt = ScaleAttempt(employeeId, "dim-eval", 5, submittedAt)
        });

        await using var fresh = _store.Open();
        var attempt = await fresh.AssessmentAttempts
            .Include(item => item.DimensionScores)
            .SingleAsync(item => item.AttemptId == attemptId);
        Assert.Equal(project.Id, attempt.ProjectId);
        Assert.Equal(EvaluationTypes.TechnicalExam, attempt.EvaluationType);
        Assert.Equal(cycle.Id, attempt.EvaluationCycleId);
        Assert.Equal(1, attempt.AttemptNumber);
        Assert.Equal(submittedAt.AddDays(30), attempt.ValidUntil);

        var score = Assert.Single(attempt.DimensionScores);
        Assert.Equal("skill", score.DimensionKey);
        Assert.Equal(competencyId, score.CompetencyId);
        Assert.Equal(5, score.RawScore);
        Assert.Equal(10, score.MaxScore);
        Assert.Equal(50, score.NormalizedScore);
        Assert.InRange(score.NormalizedScore, 0, 100);

        var storedAssignment = await fresh.AssessmentAssignments.SingleAsync(item => item.AssignmentId == assignment.AssignmentId);
        Assert.Equal(AssignmentStatuses.Submitted, storedAssignment.Status);
        Assert.Equal(attemptId, storedAssignment.CompletedAttemptId);
        Assert.Equal(assessmentId, attempt.AssessmentId);
    }

    [Fact]
    public async Task SaveAttemptAsync_IncrementsAttemptNumber_AndMarksLegacyAssignmentSubmitted()
    {
        var (employeeId, assessmentId) = await _store.SeedEmployeeAndManagerEvalAsync();
        await using (var db = _store.Open())
        {
            await new AssessmentService(db).AssignAsync(employeeId, ManagerAssessmentSeed.Code, DateTime.Today.AddDays(2));
            var firstId = await new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId));
            var secondId = await new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId));

            await using var fresh = _store.Open();
            var attempts = await fresh.AssessmentAttempts
                .Include(item => item.DimensionScores)
                .Where(item => item.EmployeeId == employeeId)
                .OrderBy(item => item.AttemptNumber)
                .ToListAsync();
            Assert.Equal(2, attempts.Count);
            Assert.Equal(1, attempts[0].AttemptNumber);
            Assert.Equal(2, attempts[1].AttemptNumber);
            Assert.Equal(firstId, attempts[0].AttemptId);
            Assert.Equal(secondId, attempts[1].AttemptId);
            Assert.Equal(2, attempts[0].DimensionScores.Count);
            Assert.All(attempts[0].DimensionScores, score => Assert.InRange(score.NormalizedScore, 0, 100));

            var assignment = await fresh.AssessmentAssignments.SingleAsync();
            Assert.Equal(AssignmentStatuses.Submitted, assignment.Status);
            Assert.Equal(firstId, assignment.CompletedAttemptId);
            Assert.Equal(assessmentId, assignment.AssessmentId);
        }
    }

    [Fact]
    public async Task MaxAttemptsAndCooldown_AreEnforcedPerContext()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("rule-eval", maxAttempts: 1, cooldownDays: 7);
        var submittedAt = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);

        await _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            Attempt = ScaleAttempt(employeeId, "rule-eval", 8, submittedAt)
        });

        var maxed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
            {
                Attempt = ScaleAttempt(employeeId, "rule-eval", 9, submittedAt.AddDays(10))
            }));
        Assert.Equal(AssessmentAttemptPersistence.MaxAttemptsReachedMessage, maxed.Message);

        await using (var db = _store.Open())
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "rule-eval");
            assessment.MaxAttempts = 3;
            assessment.RetakeCooldownDays = 7;
            await db.SaveChangesAsync();
        }

        var cooldown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
            {
                Attempt = ScaleAttempt(employeeId, "rule-eval", 9, submittedAt.AddDays(3))
            }));
        Assert.Equal(AssessmentAttemptPersistence.RetakeCooldownMessage, cooldown.Message);

        var secondId = await _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            Attempt = ScaleAttempt(employeeId, "rule-eval", 9, submittedAt.AddDays(8))
        });
        await using var fresh = _store.Open();
        Assert.Equal(2, (await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == secondId)).AttemptNumber);
    }

    [Fact]
    public async Task ExpireOverdueAndCancel_HonorTerminalStates()
    {
        var employeeId = await SeedEmployeeAsync();
        var otherId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("exp-eval");
        var overdue = await _execution.AssignContextualAsync(new ContextualAssignmentRequest
        {
            EmployeeId = employeeId,
            AssessmentCode = "exp-eval",
            DueDate = DateTime.Today.AddDays(1),
            ExpiresAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        });
        var open = await _execution.AssignContextualAsync(new ContextualAssignmentRequest
        {
            EmployeeId = otherId,
            AssessmentCode = "exp-eval",
            DueDate = DateTime.Today.AddDays(1),
            ExpiresAt = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc)
        });

        var expired = await _execution.ExpireOverdueAssignmentsAsync(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(1, expired);

        await using (var check = _store.Open())
        {
            Assert.Equal(AssignmentStatuses.Expired, (await check.AssessmentAssignments.SingleAsync(item => item.AssignmentId == overdue.AssignmentId)).Status);
            Assert.Equal(AssignmentStatuses.Assigned, (await check.AssessmentAssignments.SingleAsync(item => item.AssignmentId == open.AssignmentId)).Status);
        }

        var cancelled = await _execution.CancelAssignmentAsync(open.AssignmentId);
        Assert.Equal(AssignmentStatuses.Cancelled, cancelled.Status);

        var submittedEmployee = await SeedEmployeeAsync();
        var submitted = await _execution.AssignContextualAsync(new ContextualAssignmentRequest
        {
            EmployeeId = submittedEmployee,
            AssessmentCode = "exp-eval",
            DueDate = DateTime.Today.AddDays(2)
        });
        await _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            Attempt = ScaleAttempt(submittedEmployee, "exp-eval", 6, DateTime.UtcNow)
        });

        var reject = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.CancelAssignmentAsync(submitted.AssignmentId));
        Assert.Equal(AssessmentExecutionService.SubmittedCancelMessage, reject.Message);
    }

    [Fact]
    public async Task GetProjectAssessments_ReturnsScopedAssignmentsAndAttempts()
    {
        var employeeId = await SeedEmployeeAsync();
        var otherId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("scope-eval");
        var project = await CreateActiveProjectAsync();
        var otherProject = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 50);
        await _projects.AssignMemberAsync(otherProject.Id, otherId, "عضو", 50);

        await _execution.AssignContextualAsync(Request(employeeId, "scope-eval", project.Id));
        await _execution.AssignContextualAsync(Request(otherId, "scope-eval", otherProject.Id));
        var attemptId = await _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            ProjectId = project.Id,
            Attempt = ScaleAttempt(employeeId, "scope-eval", 7, DateTime.UtcNow)
        });

        var snapshot = await _execution.GetProjectAssessmentsAsync(project.Id);
        Assert.Equal(project.Id, snapshot.ProjectId);
        Assert.Equal(employeeId, Assert.Single(snapshot.Assignments).EmployeeId);
        Assert.Equal(attemptId, Assert.Single(snapshot.Attempts).AttemptId);

        SignInSelf(employeeId);
        var self = await _execution.GetProjectAssessmentsAsync(project.Id);
        Assert.Single(self.Assignments);
        Assert.Single(self.Attempts);

        SignInSelf(otherId);
        var hidden = await _execution.GetProjectAssessmentsAsync(project.Id);
        Assert.Empty(hidden.Assignments);
        Assert.Empty(hidden.Attempts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task Writes_RequirePeopleManagement_AndReadsRejectSignedOut(string? role)
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("auth-eval");
        if (role == null) AuthSession.SignOut();
        else SignIn(role);

        var assign = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _execution.AssignContextualAsync(new ContextualAssignmentRequest
            {
                EmployeeId = employeeId,
                AssessmentCode = "auth-eval",
                DueDate = DateTime.Today.AddDays(1)
            }));
        var submit = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
            {
                Attempt = ScaleAttempt(employeeId, "auth-eval", 4, DateTime.UtcNow)
            }));
        var expire = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _execution.ExpireOverdueAssignmentsAsync());

        if (role == null)
        {
            Assert.Equal(SignInRequired, assign.Message);
            Assert.Equal(SignInRequired, submit.Message);
            Assert.Equal(SignInRequired, expire.Message);
            var read = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                _execution.GetProjectAssessmentsAsync(1));
            Assert.Equal(SignInRequired, read.Message);
        }
        else
        {
            Assert.Equal(PeopleDenied, assign.Message);
            Assert.Equal(PeopleDenied, submit.Message);
            Assert.Equal(PeopleDenied, expire.Message);
        }

        await using var fresh = _store.Open();
        Assert.Equal(0, await fresh.AssessmentAssignments.CountAsync());
        Assert.Equal(0, await fresh.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task Viewer_CanReadProjectAssessments()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("view-eval");
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 50);
        await _execution.AssignContextualAsync(Request(employeeId, "view-eval", project.Id));

        SignIn(AppRoles.Viewer);
        var snapshot = await _execution.GetProjectAssessmentsAsync(project.Id);
        Assert.Single(snapshot.Assignments);
    }

    [Fact]
    public void Constructor_RejectsNullFactory()
        => Assert.Throws<ArgumentNullException>(() => new AssessmentExecutionService(null!));

    [Fact]
    public void ZeroMaxScore_DoesNotDivideByZero()
    {
        var assessment = new Assessment
        {
            Title = "صفر",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            Dimensions = { new AssessmentDimension { Key = "empty", Title = "خالی", Weight = 1 } },
            Questions =
            {
                new AssessmentQuestion
                {
                    Code = "q1",
                    QuestionType = "Scale",
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    DimensionKey = "empty",
                    MinValue = 0,
                    MaxValue = 0
                }
            }
        };

        var scored = AssessmentAttemptScorer.Score(assessment, new[]
        {
            new AnswerSave { QuestionCode = "q1", NumericValue = 0 }
        });
        var dimension = Assert.Single(scored.Dimensions);
        Assert.Equal(0, dimension.MaxScore);
        Assert.InRange(dimension.NormalizedScore, 0, 100);
    }

    private async Task<Project> CreateActiveProjectAsync()
    {
        var created = await _projects.CreateProjectAsync(new Project
        {
            Code = "ACT-" + (++_seq),
            Title = "پروژه فعال",
            Status = ProjectStatuses.Planned
        });
        return await _projects.ChangeStatusAsync(created.Id, ProjectStatuses.Active);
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
            (1000000000 + n).ToString("0000000000"),
            "exec-" + n + "@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task SetDirectManagerAsync(Guid employeeId, Guid managerId)
    {
        await using var db = _store.Open();
        if (!await db.InsuranceTypes.AnyAsync())
        {
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }

        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 1,
            PersonnelCode = "M-" + (++_seq).ToString("D5"),
            DirectManagerEmployeeId = managerId
        });
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedCompetencyAsync()
    {
        await using var db = _store.Open();
        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = "skill-" + (++_seq),
            Title = "مهارت",
            Category = "تخصصی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private async Task<Guid> SeedScaleAssessmentAsync(
        string code,
        Guid? competencyId = null,
        int? validityDays = null,
        int? maxAttempts = null,
        int? cooldownDays = null)
    {
        await using var db = _store.Open();
        var assessment = AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "مقیاس اجرا",
            Category = "مهارتی",
            ScoringMode = "dimensionWeighted",
            NormalizeTo100 = true,
            Dimensions =
            {
                new DimensionRecord { Key = "skill", Title = "مهارت", Weight = 1, CompetencyId = competencyId }
            },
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
        }, "seed");
        assessment.ValidityDays = validityDays;
        assessment.MaxAttempts = maxAttempts;
        assessment.RetakeCooldownDays = cooldownDays;
        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();
        return assessment.AssessmentId;
    }

    private static ContextualAssignmentRequest Request(Guid employeeId, string code, int projectId) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = code,
        DueDate = DateTime.Today.AddDays(3),
        ProjectId = projectId,
        EvaluationType = EvaluationTypes.Self
    };

    private static AttemptSave ScaleAttempt(Guid employeeId, string code, double value, DateTime submittedAt) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = code,
        SubmittedAt = submittedAt,
        Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = value } }
    };

    private static AttemptSave ManagerAttempt(Guid employeeId) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = ManagerAssessmentSeed.Code,
        SubmittedAt = DateTime.UtcNow,
        Answers =
        {
            new AnswerSave { QuestionCode = "q1", NumericValue = 4 },
            new AnswerSave { QuestionCode = "q2", OptionCode = "b" },
            new AnswerSave { QuestionCode = "q3", NumericValue = 8 },
            new AnswerSave { QuestionCode = "q4", NumericValue = 4 },
            new AnswerSave { QuestionCode = "q5", NumericValue = 7 },
            new AnswerSave { QuestionCode = "q6", TextValue = "بازخورد کتبی دادم." }
        }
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

    private static void SignInHr() => SignIn(AppRoles.Hr);

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });

    private static void SignInSelf(Guid employeeId)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "self",
            DisplayName = "خود",
            EmployeeId = employeeId,
            Roles = new[] { "Employee" }
        });
}
