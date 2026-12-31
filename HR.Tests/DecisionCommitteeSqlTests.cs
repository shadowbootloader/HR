using System.Collections.Concurrent;
using System.Reflection;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// SQL Server proof that vote and close serialize on the decision-case row lock.
/// Skipped when HR_TEST_SQL is unset. These tests are not run in the offline suite.
/// </summary>
[Collection("DecisionCommitteeSql")]
public class DecisionCommitteeSqlTests
{
    private readonly IsolatedLeaveSqlDatabase _sql;

    public DecisionCommitteeSqlTests(IsolatedLeaveSqlDatabase sql) => _sql = sql;

    [SkippableFact]
    public async Task ConcurrentClose_OnSqlServer_PersistsExactlyOneTerminalStatus()
    {
        await ReadyAsync();
        var factory = Factory();
        var world = await SeedWorldAsync(factory);

        RemoveCaseGate(world.CaseId);
        SignInHr();
        var first = WrapClose(factory, world.CaseId);
        var second = WrapClose(factory, world.CaseId);
        var outcomes = await Task.WhenAll(first, second);

        Assert.Equal(1, outcomes.Count(item => item.Record != null));
        Assert.Equal(1, outcomes.Count(item => item.Error is InvalidOperationException));

        await using var db = factory.CreateDbContext();
        var stored = await db.DecisionCases.AsNoTracking().SingleAsync(item => item.Id == world.CaseId);
        Assert.Equal(DecisionCaseStatuses.Approved, stored.Status);
        Assert.NotNull(stored.ClosedAt);
    }

    [SkippableFact]
    public async Task ConcurrentVoteAndClose_OnSqlServer_DoNotLoseTheCaseLock()
    {
        await ReadyAsync();
        var factory = Factory();
        var world = await SeedPendingVotesAsync(factory);

        RemoveCaseGate(world.CaseId);
        var vote = WrapVote(factory, world.Members[2], world.CaseId, DecisionCaseVotes.Abstain);
        SignInHr();
        var close = WrapClose(factory, world.CaseId);
        await Task.WhenAll(vote, close);

        await using var db = factory.CreateDbContext();
        var stored = await db.DecisionCases.AsNoTracking().SingleAsync(item => item.Id == world.CaseId);
        var votes = await db.DecisionCaseVotes.AsNoTracking().CountAsync(item => item.CaseId == world.CaseId);
        Assert.InRange(votes, 2, 3);
        if (stored.Status != DecisionCaseStatuses.Pending)
            Assert.Equal(DecisionCaseStatuses.Approved, stored.Status);
    }

    private async Task ReadyAsync()
    {
        Skip.If(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HR_TEST_SQL")),
            "HR_TEST_SQL is unset; SQL committee tests are skipped.");
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server is not available.");
        IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName(_sql.DatabaseName);
        IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(_sql.ConnectionString);
        Assert.DoesNotContain("Personnel", _sql.ConnectionString, StringComparison.OrdinalIgnoreCase);
        EncryptedAudit.Current = new ConfirmingAuditLogger();
        await Task.CompletedTask;
    }

    private SqlCommitteeFactory Factory() => new(_sql.ConnectionString);

    private async Task<SqlWorld> SeedPendingVotesAsync(SqlCommitteeFactory factory)
    {
        var world = await SeedCommitteeAsync(factory);
        SignInHr();
        var opened = await new DecisionCommitteeService(factory).OpenAsync(new DecisionCaseDraft
        {
            CommitteeId = world.CommitteeId,
            EmployeeId = world.SubjectId,
            EvaluationCycleId = world.CycleId,
            CaseType = DecisionCaseTypes.Promotion
        }, CancellationToken.None);
        await VoteAsAsync(factory, world.Members[0], opened.Id, DecisionCaseVotes.Approve);
        await VoteAsAsync(factory, world.Members[1], opened.Id, DecisionCaseVotes.Approve);
        return world with { CaseId = opened.Id };
    }

    private async Task<SqlWorld> SeedWorldAsync(SqlCommitteeFactory factory)
    {
        var world = await SeedPendingVotesAsync(factory);
        await VoteAsAsync(factory, world.Members[2], world.CaseId, DecisionCaseVotes.Abstain);
        return world;
    }

    private async Task<SqlWorld> SeedCommitteeAsync(SqlCommitteeFactory factory)
    {
        SignInHr();
        var committee = new DecisionCommitteeService(factory);
        var created = await committee.CreateCommitteeAsync(new DecisionCommitteeDraft
        {
            Code = "SQL-" + Guid.NewGuid().ToString("N")[..8],
            Title = "کمیته SQL",
            Quorum = 3,
            MinApproveVotes = 2,
            IsActive = true
        });
        var subject = await SeedEmployeeAsync(factory);
        var members = new[]
        {
            await SeedEmployeeAsync(factory),
            await SeedEmployeeAsync(factory),
            await SeedEmployeeAsync(factory)
        };
        foreach (var memberId in members)
        {
            await committee.AddMemberAsync(new DecisionCommitteeMemberDraft
            {
                CommitteeId = created.Id,
                EmployeeId = memberId,
                Role = "Member",
                IsActive = true
            });
        }

        var cycleId = await SeedCycleAsync(factory);
        return new SqlWorld(created.Id, subject, members, Guid.Empty, cycleId);
    }

    private static async Task<Guid> SeedCycleAsync(SqlCommitteeFactory factory)
    {
        await using var db = factory.CreateDbContext();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = "SQL-CY-" + Guid.NewGuid().ToString("N")[..8],
            Title = "چرخه SQL",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = EvaluationCycleStatuses.Active,
            LifecycleStatus = EvaluationCycleLifecycleStatuses.Open,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private static async Task VoteAsAsync(SqlCommitteeFactory factory, Guid memberId, Guid caseId, string vote)
    {
        SignInVote(memberId);
        await new DecisionCommitteeService(factory).VoteAsync(caseId, new DecisionVoteDraft
        {
            MemberEmployeeId = memberId,
            Vote = vote
        }, CancellationToken.None);
    }

    private static async Task<(DecisionCaseRecord? Record, Exception? Error)> WrapClose(
        SqlCommitteeFactory factory,
        Guid caseId)
    {
        try
        {
            SignInHr();
            var record = await new DecisionCommitteeService(factory).CloseAsync(caseId, CancellationToken.None);
            return (record, null);
        }
        catch (Exception ex)
        {
            return (null, ex);
        }
    }

    private static async Task<(bool Ok, Exception? Error)> WrapVote(
        SqlCommitteeFactory factory,
        Guid memberId,
        Guid caseId,
        string vote)
    {
        try
        {
            await VoteAsAsync(factory, memberId, caseId, vote);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex);
        }
    }

    private static async Task<Guid> SeedEmployeeAsync(SqlCommitteeFactory factory)
    {
        await using var db = factory.CreateDbContext();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var stamp = Guid.NewGuid().ToString("N")[..10];
        var employee = SqlitePersonnelStore.NewEmployee(stamp, stamp + "@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private static void RemoveCaseGate(Guid caseId)
    {
        var field = typeof(DecisionCaseCoordinator).GetField(
            "Gates", BindingFlags.NonPublic | BindingFlags.Static);
        if (field?.GetValue(null) is ConcurrentDictionary<Guid, SemaphoreSlim> gates)
            gates.TryRemove(caseId, out _);
    }

    private static void SignInHr()
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr-committee-sql",
            DisplayName = "hr-committee-sql",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInVote(Guid employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "vote-committee-sql",
            DisplayName = "vote-committee-sql",
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.Hr }
        });
        PermissionRuntime.Replace(Guid.Empty, new[] { PermissionKeys.CommitteeVote }, lastAdminSafety: false);
    }

    private sealed record SqlWorld(Guid CommitteeId, Guid SubjectId, Guid[] Members, Guid CaseId, Guid CycleId);

    private sealed class SqlCommitteeFactory : IDbContextFactory<PersonnelDbContext>
    {
        private readonly string _connectionString;
        public SqlCommitteeFactory(string connectionString) => _connectionString = connectionString;
        public PersonnelDbContext CreateDbContext()
            => new(new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(_connectionString, sql => sql.UseHierarchyId())
                .Options);
    }

    private sealed class ConfirmingAuditLogger : IEncryptedAuditLogger
    {
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) { }
        public Task<bool> WriteAndConfirmAsync(EncryptedAuditWrite entry, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }
}

[CollectionDefinition("DecisionCommitteeSql")]
public sealed class DecisionCommitteeSqlCollection : ICollectionFixture<IsolatedLeaveSqlDatabase>;
