using System.Collections.Concurrent;
using System.Reflection;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// SQL Server aggregation concurrency and constraint checks.
/// Skipped when HR_TEST_SQL is unset. These tests are not run in the offline suite.
/// </summary>
[Collection("EvaluationAggregationSql")]
public class EvaluationAggregationSqlTests
{
    private readonly IsolatedLeaveSqlDatabase _sql;

    public EvaluationAggregationSqlTests(IsolatedLeaveSqlDatabase sql) => _sql = sql;

    [SkippableFact]
    public async Task ConcurrentPolicyPublish_SameCode_TwoVersionsOrOneClearRefusal()
    {
        await ReadyAsync();
        var factory = Factory();
        SignInHr();
        var policies = new AggregationPolicyService(factory);
        var code = "AGG-RACE-" + Guid.NewGuid().ToString("N")[..8];
        var first = Wrap(policies.PublishVersionAsync(Sample(code, "رقابت")));
        var second = Wrap(new AggregationPolicyService(factory).PublishVersionAsync(Sample(code, "رقابت")));
        var outcomes = await Task.WhenAll(first, second);
        Assert.DoesNotContain(outcomes, item => item.Error != null && item.Error is not InvalidOperationException);
        var successes = outcomes.Count(item => item.Record != null);
        Assert.InRange(successes, 1, 2);
        await using var db = factory.CreateDbContext();
        var policy = await db.AggregationPolicies.SingleAsync(item => item.Code == code);
        var versions = await db.AggregationPolicyVersions.Where(item => item.PolicyId == policy.Id).ToListAsync();
        Assert.Equal(successes, versions.Count);
        Assert.Equal(versions.Count, versions.Select(item => item.VersionNumber).Distinct().Count());
    }

    [SkippableFact]
    public async Task PolicyCode_DifferentCase_IsOnePolicy()
    {
        await ReadyAsync();
        var factory = Factory();
        SignInHr();
        var policies = new AggregationPolicyService(factory);
        var stored = "AGG-CASE-" + Guid.NewGuid().ToString("N")[..8];
        var first = await policies.PublishVersionAsync(Sample(stored, "حروف"));
        var second = await policies.PublishVersionAsync(Sample(stored.ToLowerInvariant(), "حروف"));
        Assert.Equal(first.PolicyId, second.PolicyId);
        Assert.Equal(2, second.VersionNumber);
        Assert.Equal(stored, second.Code);
        await using var db = factory.CreateDbContext();
        Assert.Equal(1, await db.AggregationPolicies.CountAsync(item => item.Id == first.PolicyId));
        Assert.Equal(2, await db.AggregationPolicyVersions.CountAsync(item => item.PolicyId == first.PolicyId));
    }

    [SkippableFact]
    public async Task ConcurrentPublish_TwoDrafts_OnePublishedRow()
    {
        await ReadyAsync();
        var factory = Factory();
        SignInHr();
        var seeded = await SeedPublishableAsync(factory);
        var first = await new EvaluationAggregationService(factory).ComputeAsync(seeded.CycleId, seeded.EmployeeId);
        var secondId = await CloneDraftAsync(factory, first.AggregateId);
        var left = WrapPublish(new EvaluationAggregationService(factory).PublishAsync(first.AggregateId));
        var right = WrapPublish(new EvaluationAggregationService(factory).PublishAsync(secondId));
        var outcomes = await Task.WhenAll(left, right);
        Assert.DoesNotContain(outcomes, item => item.Error is DbUpdateException);
        Assert.All(outcomes.Where(item => item.Error != null), item => Assert.IsType<InvalidOperationException>(item.Error));
        var successes = outcomes.Where(item => item.Result != null).Select(item => item.Result!).ToList();
        Assert.InRange(successes.Count, 1, 2);
        await using var db = factory.CreateDbContext();
        var published = await db.EvaluationAggregates
            .Where(item => item.EmployeeId == seeded.EmployeeId && item.Status == EvaluationAggregateStatuses.Published)
            .ToListAsync();
        Assert.Single(published);
        if (successes.Count == 2)
        {
            var later = published[0];
            Assert.NotNull(later.PreviousAggregateId);
            Assert.Contains(later.PreviousAggregateId!.Value, new[] { first.AggregateId, secondId });
            Assert.Equal(EvaluationAggregateStatuses.Superseded,
                (await db.EvaluationAggregates.SingleAsync(item => item.Id == later.PreviousAggregateId)).Status);
        }
    }

    [SkippableFact]
    public async Task ConcurrentPublish_SameDraft_OneSuccessOneRefusal()
    {
        await ReadyAsync();
        var factory = Factory();
        SignInHr();
        var seeded = await SeedPublishableAsync(factory);
        var draft = await new EvaluationAggregationService(factory).ComputeAsync(seeded.CycleId, seeded.EmployeeId);
        var left = WrapPublish(new EvaluationAggregationService(factory).PublishAsync(draft.AggregateId));
        var right = WrapPublish(new EvaluationAggregationService(factory).PublishAsync(draft.AggregateId));
        var outcomes = await Task.WhenAll(left, right);
        Assert.Equal(1, outcomes.Count(item => item.Result != null));
        var failure = Assert.Single(outcomes, item => item.Error != null);
        Assert.IsType<InvalidOperationException>(failure.Error);
        Assert.Equal(EvaluationAggregationService.NotDraftMessage, failure.Error!.Message);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoPcsPublishingSameCycle_DatabaseLockAloneSerializes(bool sameDraft)
    {
        await ReadyAsync();
        var factory = Factory();
        SignInHr();
        var seeded = await SeedPublishableAsync(factory);
        var firstDraft = await new EvaluationAggregationService(factory).ComputeAsync(seeded.CycleId, seeded.EmployeeId);
        var secondDraftId = sameDraft ? firstDraft.AggregateId : await CloneDraftAsync(factory, firstDraft.AggregateId);

        var probeCalls = 0;
        Exception? probeError = null;
        Task<(EvaluationAggregatePublishResult? Result, Exception? Error)>? secondTask = null;
        EvaluationCycleAggregationCoordinator.AfterLockProbe = async cycleId =>
        {
            if (cycleId != seeded.CycleId)
                return;

            var call = Interlocked.Increment(ref probeCalls);
            try
            {
                if (call == 1)
                {
                    RemoveCycleGate(seeded.CycleId);
                    secondTask = Task.Run(() => WrapPublish(
                        new EvaluationAggregationService(factory).PublishAsync(secondDraftId)));
                    await WaitUntilSecondPublisherIsBlockedAsync(secondTask);
                    Assert.Equal(1, Volatile.Read(ref probeCalls));
                    return;
                }

                if (call == 2)
                {
                    await using var db = factory.CreateDbContext();
                    var firstRow = await db.EvaluationAggregates.SingleAsync(item => item.Id == firstDraft.AggregateId);
                    Assert.Equal(EvaluationAggregateStatuses.Published, firstRow.Status);
                }
            }
            catch (Exception ex)
            {
                probeError = ex;
                throw;
            }
        };

        (EvaluationAggregatePublishResult? Result, Exception? Error) firstOutcome = (null, null);
        try
        {
            firstOutcome = await WrapPublish(
                new EvaluationAggregationService(factory).PublishAsync(firstDraft.AggregateId))
                .WaitAsync(TimeSpan.FromSeconds(30));
            if (secondTask != null)
                await secondTask.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            EvaluationCycleAggregationCoordinator.AfterLockProbe = null;
            if (secondTask != null && !secondTask.IsCompleted)
            {
                try { await secondTask.WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (TimeoutException) { }
            }
        }

        if (probeError != null)
            Assert.Fail("Probe failed: " + probeError);
        Assert.Equal(2, probeCalls);
        Assert.NotNull(secondTask);
        var secondOutcome = await secondTask!;
        AssertNoRawDatabaseError(firstOutcome.Error);
        AssertNoRawDatabaseError(secondOutcome.Error);

        await using var verify = factory.CreateDbContext();
        var published = await verify.EvaluationAggregates
            .Where(item => item.EmployeeId == seeded.EmployeeId
                && item.EvaluationCycleId == seeded.CycleId
                && item.Status == EvaluationAggregateStatuses.Published)
            .ToListAsync();
        Assert.Single(published);

        if (!sameDraft)
        {
            Assert.Null(firstOutcome.Error);
            Assert.Null(secondOutcome.Error);
            var firstRow = await verify.EvaluationAggregates.SingleAsync(item => item.Id == firstDraft.AggregateId);
            var secondRow = await verify.EvaluationAggregates.SingleAsync(item => item.Id == secondDraftId);
            Assert.Equal(EvaluationAggregateStatuses.Superseded, firstRow.Status);
            Assert.Equal(EvaluationAggregateStatuses.Published, secondRow.Status);
            Assert.Equal(firstDraft.AggregateId, secondRow.PreviousAggregateId);
        }
        else
        {
            Assert.Null(firstOutcome.Error);
            var refused = Assert.IsType<InvalidOperationException>(secondOutcome.Error);
            Assert.Equal(EvaluationAggregationService.NotDraftMessage, refused.Message);
            var row = await verify.EvaluationAggregates.SingleAsync(item => item.Id == firstDraft.AggregateId);
            Assert.Equal(EvaluationAggregateStatuses.Published, row.Status);
            Assert.Null(row.PreviousAggregateId);
        }
    }

    [SkippableFact]
    public async Task AttachRacingPublish_NeverLeavesPublishedPolicyDifferentFromCycle()
    {
        await ReadyAsync();
        var factory = Factory();
        SignInHr();
        var seeded = await SeedPublishableAsync(factory);
        var draft = await new EvaluationAggregationService(factory).ComputeAsync(seeded.CycleId, seeded.EmployeeId);
        var other = await new AggregationPolicyService(factory).PublishVersionAsync(
            Sample("AGG-OTHER-" + Guid.NewGuid().ToString("N")[..8], "دیگر"));
        var publish = WrapPublish(new EvaluationAggregationService(factory).PublishAsync(draft.AggregateId));
        var attach = WrapAttach(new EvaluationCycleAggregationPolicyService(factory).SetAsync(seeded.CycleId, other.VersionId));
        await Task.WhenAll(publish, attach);
        await using var db = factory.CreateDbContext();
        var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == seeded.CycleId);
        var published = await db.EvaluationAggregates
            .Where(item => item.EvaluationCycleId == seeded.CycleId && item.Status == EvaluationAggregateStatuses.Published)
            .ToListAsync();
        Assert.All(published, item => Assert.Equal(cycle.AggregationPolicyVersionId, item.PolicyVersionId));
    }

    [SkippableFact]
    public async Task ComputeAndPublish_AcceptRealConstraints_AndRejectBadRows()
    {
        await ReadyAsync();
        var factory = Factory();
        SignInHr();
        var seeded = await SeedPublishableAsync(factory, blankType: true, longName: true);
        var aggregation = new EvaluationAggregationService(factory);
        var draft = await aggregation.ComputeAsync(seeded.CycleId, seeded.EmployeeId);
        await aggregation.PublishAsync(draft.AggregateId);

        await using var db = factory.CreateDbContext();
        db.EvaluationAggregates.Add(new EvaluationAggregate
        {
            Id = Guid.NewGuid(),
            EmployeeId = seeded.EmployeeId,
            EvaluationCycleId = seeded.CycleId,
            PolicyVersionId = seeded.PolicyVersionId,
            Status = "Nope",
            ComputedAt = DateTime.UtcNow
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        db.ChangeTracker.Clear();
        db.EvaluationAggregateComponents.Add(new EvaluationAggregateComponent
        {
            Id = Guid.NewGuid(),
            AggregateId = draft.AggregateId,
            AttemptId = Guid.NewGuid(),
            EvaluationType = EvaluationTypes.Self,
            Included = true
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [SkippableFact]
    public async Task SaveAttempt_SatisfiesRecordedByForeignKey()
    {
        await ReadyAsync();
        var factory = Factory();
        var stamp = Guid.NewGuid().ToString("N")[..8];
        var userId = await SeedHrUserAsync(factory, "hr-sql-" + stamp);
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "hr-sql-" + stamp,
            DisplayName = "hr-sql-" + stamp,
            Roles = new[] { AppRoles.Hr }
        });
        var employeeId = await SeedEmployeeAsync(factory, "34" + stamp);
        var assessmentCode = "sql-rec-" + stamp;
        await SeedScaleAssessmentAsync(factory, assessmentCode);
        await using (var db = factory.CreateDbContext())
        {
            var attemptId = await new AssessmentService(db).SaveAttemptAsync(new AttemptSave
            {
                EmployeeId = employeeId,
                AssessmentCode = assessmentCode,
                SubmittedAt = DateTime.UtcNow,
                EvaluationType = EvaluationTypes.Self,
                Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = 6 } }
            });
            Assert.Equal(userId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId)).RecordedByUserId);
        }
    }

    [SkippableFact]
    public async Task DeleteAccount_ThatRecordedAttempt_ReturnsOurMessage()
    {
        await ReadyAsync();
        var factory = Factory();
        var stamp = Guid.NewGuid().ToString("N")[..8];
        var adminId = await SeedAdminAsync(factory, "admin-sql-" + stamp);
        var recorder = await SeedHrUserAsync(factory, "hr-del-sql-" + stamp);
        var employeeId = await SeedEmployeeAsync(factory, "34" + stamp);
        var assessmentId = await SeedScaleAssessmentAsync(factory, "sql-del-" + stamp);
        await using (var db = factory.CreateDbContext())
        {
            db.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = Guid.NewGuid(),
                AssessmentId = assessmentId,
                EmployeeId = employeeId,
                Status = "Completed",
                StartedAt = DateTime.UtcNow,
                SubmittedAt = DateTime.UtcNow,
                TotalScore = 50,
                EvaluationType = EvaluationTypes.Self,
                RecordedByUserId = recorder
            });
            await db.SaveChangesAsync();
        }

        AuthSession.SignIn(new CurrentUser
        {
            UserId = adminId,
            Username = "admin-sql-" + stamp,
            DisplayName = "admin-sql-" + stamp,
            Roles = new[] { AppRoles.Admin }
        });
        await using (var db = factory.CreateDbContext())
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => new AuthService(db).DeleteUserAsync(recorder));
            Assert.Equal(AuthService.RecordedAssessmentsDeletionMessage, error.Message);
        }
    }

    private async Task ReadyAsync()
    {
        Skip.If(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HR_TEST_SQL")),
            "HR_TEST_SQL is unset; SQL aggregation tests are skipped.");
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server is not available.");
        IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName(_sql.DatabaseName);
        IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(_sql.ConnectionString);
        Assert.DoesNotContain("Personnel", _sql.ConnectionString, StringComparison.OrdinalIgnoreCase);
        await Task.CompletedTask;
    }

    private SqlAggregationFactory Factory() => new(_sql.ConnectionString);

    private static AggregationPolicyDraft Sample(string code, string title)
    {
        var draft = AggregationPolicyDraft.CreateStartingDraft(code, title);
        draft.ConfirmLowPeerCount = true;
        return draft;
    }

    private static void SignInHr()
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "hr-sql",
            DisplayName = "hr-sql",
            Roles = new[] { AppRoles.Hr }
        });

    private async Task<Seeded> SeedPublishableAsync(SqlAggregationFactory factory, bool blankType = false, bool longName = false)
    {
        var stamp = Guid.NewGuid().ToString("N")[..8];
        var employeeId = await SeedEmployeeAsync(factory, "34" + stamp, longName);
        var managerId = await SeedEmployeeAsync(factory, "35" + stamp);
        var peers = new[]
        {
            await SeedEmployeeAsync(factory, "36" + stamp),
            await SeedEmployeeAsync(factory, "37" + stamp),
            await SeedEmployeeAsync(factory, "38" + stamp)
        };
        var selfId = await SeedAssessmentAsync(factory, "sql-self-" + Guid.NewGuid().ToString("N")[..8]);
        var managerAssessment = await SeedAssessmentAsync(factory, "sql-mgr-" + Guid.NewGuid().ToString("N")[..8]);
        var peerAssessment = await SeedAssessmentAsync(factory, "sql-peer-" + Guid.NewGuid().ToString("N")[..8]);
        Guid cycleId;
        await using (var db = factory.CreateDbContext())
        {
            var cycle = new EvaluationCycle
            {
                Id = Guid.NewGuid(),
                Code = "SQL-" + Guid.NewGuid().ToString("N")[..8],
                Title = "چرخه",
                StartDate = new DateTime(2026, 1, 1),
                EndDate = new DateTime(2026, 12, 31),
                Status = EvaluationCycleStatuses.Active,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.EvaluationCycles.Add(cycle);
            await db.SaveChangesAsync();
            cycleId = cycle.Id;
        }

        var policy = await new AggregationPolicyService(factory).PublishVersionAsync(Sample("AGG-SQL-" + Guid.NewGuid().ToString("N")[..6], "سیاست"));
        await new EvaluationCycleAggregationPolicyService(factory).SetAsync(cycleId, policy.VersionId);
        await AddAttemptAsync(factory, selfId, employeeId, cycleId, EvaluationTypes.Self, 80, employeeId);
        await AddAttemptAsync(factory, managerAssessment, employeeId, cycleId, EvaluationTypes.Manager, 90, managerId);
        await AddAttemptAsync(factory, peerAssessment, employeeId, cycleId, EvaluationTypes.Peer, 70, peers[0]);
        await AddAttemptAsync(factory, peerAssessment, employeeId, cycleId, EvaluationTypes.Peer, 60, peers[1]);
        await AddAttemptAsync(factory, peerAssessment, employeeId, cycleId, EvaluationTypes.Peer, 65, peers[2]);
        if (blankType)
        {
            try
            {
                await AddAttemptAsync(factory, selfId, employeeId, cycleId, "", 50, employeeId);
            }
            catch (DbUpdateException)
            {
                // SQL Server rejects a blank evaluation type on the attempt row.
            }
        }
        return new Seeded(cycleId, employeeId, policy.VersionId);
    }

    private static async Task AddAttemptAsync(
        SqlAggregationFactory factory,
        Guid assessmentId,
        Guid employeeId,
        Guid cycleId,
        string type,
        double score,
        Guid? evaluator)
    {
        await using var db = factory.CreateDbContext();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = new DateTime(2026, 6, 1),
            SubmittedAt = new DateTime(2026, 6, 15),
            TotalScore = score,
            EvaluationType = type,
            EvaluationCycleId = cycleId,
            EvaluatorEmployeeId = evaluator
        });
        await db.SaveChangesAsync();
    }

    private static async Task<Guid> SeedEmployeeAsync(SqlAggregationFactory factory, string nationalCode, bool longName = false)
    {
        await using var db = factory.CreateDbContext();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var employee = SqlitePersonnelStore.NewEmployee(nationalCode, nationalCode + "@example.com");
        if (longName)
        {
            employee.FirstName = new string('آ', 50);
            employee.LastName = new string('ب', 50);
        }

        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private static async Task<Guid> SeedAssessmentAsync(SqlAggregationFactory factory, string code)
    {
        await using var db = factory.CreateDbContext();
        var assessment = new Assessment
        {
            AssessmentId = Guid.NewGuid(),
            Code = code,
            Title = code,
            Category = "عملکرد",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            EvaluationAxis = EvaluationAxes.Performance,
            IsActive = true,
            Version = 1,
            Status = AssessmentStatuses.Published
        };
        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();
        return assessment.AssessmentId;
    }

    private static async Task<Guid> SeedScaleAssessmentAsync(SqlAggregationFactory factory, string code)
    {
        await using var db = factory.CreateDbContext();
        var assessment = AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "مقیاس",
            Category = "مهارتی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            Levels = { new LevelRecord { MinScore = 0, MaxScore = 100, Label = "ثبت" } },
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

    private static async Task<Guid> CloneDraftAsync(SqlAggregationFactory factory, Guid aggregateId)
    {
        await using var db = factory.CreateDbContext();
        var source = await db.EvaluationAggregates.AsNoTracking().SingleAsync(item => item.Id == aggregateId);
        var clone = new EvaluationAggregate
        {
            Id = Guid.NewGuid(),
            EmployeeId = source.EmployeeId,
            EvaluationCycleId = source.EvaluationCycleId,
            PolicyVersionId = source.PolicyVersionId,
            JobProfileVersionId = source.JobProfileVersionId,
            Score = source.Score,
            Status = EvaluationAggregateStatuses.Draft,
            BreakdownJson = source.BreakdownJson,
            ComputedAt = source.ComputedAt,
            ComputedBy = source.ComputedBy
        };
        db.EvaluationAggregates.Add(clone);
        await db.SaveChangesAsync();
        return clone.Id;
    }

    private static async Task<Guid> SeedHrUserAsync(SqlAggregationFactory factory, string username = "hr-sql")
        => await SeedUserAsync(factory, username, AppRoles.Hr);

    private static async Task<Guid> SeedAdminAsync(SqlAggregationFactory factory, string username = "admin-sql")
        => await SeedUserAsync(factory, username, AppRoles.Admin);

    private static async Task EnsureRolesAsync(PersonnelDbContext db)
    {
        var existing = await db.Roles.Select(item => item.Name).ToListAsync();
        var nextId = (byte)((await db.Roles.Select(item => (int?)item.RoleId).MaxAsync() ?? 0) + 1);
        foreach (var name in AppRoles.All)
        {
            if (existing.Any(item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase)))
                continue;
            db.Roles.Add(new Role { RoleId = nextId++, Name = name });
        }

        if (db.ChangeTracker.HasChanges())
            await db.SaveChangesAsync();
    }

    private static async Task<Guid> SeedUserAsync(SqlAggregationFactory factory, string username, string role)
    {
        await using var db = factory.CreateDbContext();
        await EnsureRolesAsync(db);
        var roleId = await db.Roles
            .Where(item => item.Name.ToLower() == role.ToLower())
            .Select(item => item.RoleId)
            .SingleAsync();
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

    private static async Task<int> CountAsync(SqlAggregationFactory factory, Func<PersonnelDbContext, Task<int>> count)
    {
        await using var db = factory.CreateDbContext();
        return await count(db);
    }

    private static async Task<(AggregationPolicyVersionRecord? Record, Exception? Error)> Wrap(
        Task<AggregationPolicyVersionRecord> task)
    {
        try { return (await task, null); }
        catch (Exception ex) { return (null, ex); }
    }

    private static void RemoveCycleGate(Guid cycleId)
    {
        var field = typeof(EvaluationCycleAggregationCoordinator).GetField(
            "Gates", BindingFlags.NonPublic | BindingFlags.Static);
        if (field == null)
        {
            Assert.Fail("EvaluationCycleAggregationCoordinator.Gates was not found; the database-lock test cannot bypass the in-process gate.");
            return;
        }

        if (field.GetValue(null) is not ConcurrentDictionary<Guid, SemaphoreSlim> gates)
        {
            Assert.Fail("EvaluationCycleAggregationCoordinator.Gates is not the expected dictionary.");
            return;
        }

        if (!gates.TryRemove(cycleId, out _))
            Assert.Fail("The in-process gate for this cycle was not removed, so the second publisher would not reach the database lock.");
    }

    private async Task WaitUntilSecondPublisherIsBlockedAsync(
        Task<(EvaluationAggregatePublishResult? Result, Exception? Error)> secondTask)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (secondTask.IsCompleted)
                Assert.Fail("The second publisher finished before the database row lock blocked it.");

            await using var connection = new SqlConnection(_sql.ConnectionString);
            await connection.OpenAsync();
            IsolatedLeaveSqlDatabase.AssertOpenThrowawayCatalog(connection.Database, _sql.DatabaseName);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT COUNT(*)
                FROM sys.dm_tran_locks
                WHERE request_status = N'WAIT'
                  AND resource_database_id = DB_ID()
                """;
            var waiting = Convert.ToInt32(await command.ExecuteScalarAsync());
            if (waiting > 0)
                return;

            await Task.Delay(50);
        }

        Assert.Fail("No waiting database lock appeared within 10 seconds.");
    }

    private static void AssertNoRawDatabaseError(Exception? error)
    {
        for (var current = error; current != null; current = current.InnerException)
        {
            Assert.False(current is DbUpdateException, current.Message);
            Assert.False(current is SqlException, current.Message);
            Assert.DoesNotContain("deadlock", current.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task<(EvaluationAggregatePublishResult? Result, Exception? Error)> WrapPublish(
        Task<EvaluationAggregatePublishResult> task)
    {
        try { return (await task, null); }
        catch (Exception ex) { return (null, ex); }
    }

    private static async Task<(bool Ok, Exception? Error)> WrapAttach(Task task)
    {
        try { await task; return (true, null); }
        catch (Exception ex) { return (false, ex); }
    }

    private sealed record Seeded(Guid CycleId, Guid EmployeeId, Guid PolicyVersionId);

    private sealed class SqlAggregationFactory : IDbContextFactory<PersonnelDbContext>
    {
        private readonly string _connectionString;
        public SqlAggregationFactory(string connectionString) => _connectionString = connectionString;
        public PersonnelDbContext CreateDbContext()
            => new(new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(_connectionString, sql => sql.UseHierarchyId())
                .Options);
    }
}

[CollectionDefinition("EvaluationAggregationSql")]
public sealed class EvaluationAggregationSqlCollection : ICollectionFixture<IsolatedLeaveSqlDatabase>;
