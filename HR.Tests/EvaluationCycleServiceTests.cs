using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Evaluation cycle CRUD, uniqueness, date validation, close, listing, and authorization.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class EvaluationCycleServiceTests : IAsyncLifetime
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    private SqlitePersonnelStore _store = null!;
    private EvaluationCycleService _cycles = null!;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _cycles = new EvaluationCycleService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task CreateUpdateListAndClose_RoundTrip()
    {
        var created = await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "  CYC-2026  ",
            Title = "  دوره بهاره  ",
            StartDate = new DateTime(2026, 3, 1, 8, 0, 0),
            EndDate = new DateTime(2026, 6, 1, 18, 0, 0),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true
        });

        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.Equal("CYC-2026", created.Code);
        Assert.Equal("دوره بهاره", created.Title);
        Assert.Equal(new DateTime(2026, 3, 1), created.StartDate);
        Assert.Equal(new DateTime(2026, 6, 1), created.EndDate);
        Assert.Equal(EvaluationCycleStatuses.Active, created.Status);
        Assert.True(created.IsActive);
        Assert.False(string.IsNullOrWhiteSpace(created.CreatedBy));

        var listed = Assert.Single(await _cycles.ListCyclesAsync());
        Assert.Equal(created.Id, listed.Id);

        var updated = await _cycles.UpdateCycleAsync(new EvaluationCycleRecord
        {
            Id = created.Id,
            Code = "CYC-2026",
            Title = "دوره بهاره ویرایش",
            StartDate = new DateTime(2026, 3, 2),
            EndDate = new DateTime(2026, 6, 15),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        Assert.Equal("دوره بهاره ویرایش", updated.Title);
        Assert.Equal(EvaluationCycleStatuses.Planned, updated.Status);

        var closed = await _cycles.CloseCycleAsync(created.Id);
        Assert.Equal(EvaluationCycleStatuses.Closed, closed.Status);
        Assert.False(closed.IsActive);
        Assert.Empty(await _cycles.ListCyclesAsync());
        Assert.Single(await _cycles.ListCyclesAsync(includeInactive: true));
        Assert.Equal(created.Id, Assert.Single(await _cycles.ListCyclesAsync(status: EvaluationCycleStatuses.Closed, includeInactive: true)).Id);
        Assert.Equal(created.Id, Assert.Single(await _cycles.ListCyclesAsync(includeInactive: true, searchText: "بهاره")).Id);
    }

    [Fact]
    public async Task CreateAndUpdate_RejectDuplicateCodeInvalidDatesAndStatus()
    {
        await _cycles.CreateCycleAsync(Sample("DUP-1", "اول"));

        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _cycles.CreateCycleAsync(Sample("DUP-1", "دوم")));
        Assert.Equal(EvaluationCycleService.DuplicateCodeMessage, duplicate.Message);

        var missingTitle = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _cycles.CreateCycleAsync(Sample("NEW-1", "  ")));
        Assert.Equal(EvaluationCycleService.MissingTitleMessage, missingTitle.Message);

        var missingCode = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _cycles.CreateCycleAsync(Sample("  ", "عنوان")));
        Assert.Equal(EvaluationCycleService.MissingCodeMessage, missingCode.Message);

        var badDates = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _cycles.CreateCycleAsync(new EvaluationCycleRecord
            {
                Code = "BAD-DATE",
                Title = "بازه نامعتبر",
                StartDate = new DateTime(2026, 6, 2),
                EndDate = new DateTime(2026, 6, 1),
                Status = EvaluationCycleStatuses.Planned
            }));
        Assert.Equal(EvaluationCycleService.InvalidDatesMessage, badDates.Message);

        var badStatus = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _cycles.CreateCycleAsync(new EvaluationCycleRecord
            {
                Code = "BAD-STATUS",
                Title = "وضعیت نامعتبر",
                StartDate = new DateTime(2026, 1, 1),
                EndDate = new DateTime(2026, 2, 1),
                Status = "Paused"
            }));
        Assert.Equal(EvaluationCycleService.InvalidStatusMessage, badStatus.Message);

        var other = await _cycles.CreateCycleAsync(Sample("DUP-2", "دیگر"));
        var updateDuplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _cycles.UpdateCycleAsync(new EvaluationCycleRecord
            {
                Id = other.Id,
                Code = "DUP-1",
                Title = "دیگر",
                StartDate = new DateTime(2026, 1, 1),
                EndDate = new DateTime(2026, 2, 1),
                Status = EvaluationCycleStatuses.Planned,
                IsActive = true
            }));
        Assert.Equal(EvaluationCycleService.DuplicateCodeMessage, updateDuplicate.Message);
    }

    [Fact]
    public async Task CloseCycle_RejectsSecondClose_AndClosedUpdate()
    {
        var created = await _cycles.CreateCycleAsync(Sample("CLOSE-1", "بستن"));
        await _cycles.CloseCycleAsync(created.Id);

        var second = await Assert.ThrowsAsync<InvalidOperationException>(() => _cycles.CloseCycleAsync(created.Id));
        Assert.Equal(EvaluationCycleService.AlreadyClosedMessage, second.Message);

        var update = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _cycles.UpdateCycleAsync(Sample("CLOSE-1", "پس از بستن", created.Id)));
        Assert.Equal(EvaluationCycleService.ClosedCycleMessage, update.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task Writes_RequirePeopleManagement_AndReadsRejectSignedOut(string? role)
    {
        if (role == null) AuthSession.SignOut();
        else SignIn(role);

        var create = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _cycles.CreateCycleAsync(Sample("AUTH-1", "ممنوع")));
        if (role == null)
        {
            Assert.Equal(SignInRequired, create.Message);
            var list = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _cycles.ListCyclesAsync());
            Assert.Equal(SignInRequired, list.Message);
        }
        else
        {
            Assert.Equal(PeopleDenied, create.Message);
            Assert.Empty(await _cycles.ListCyclesAsync());
        }

        await using var fresh = _store.Open();
        Assert.Equal(0, await fresh.EvaluationCycles.CountAsync());
    }

    [Fact]
    public void Constructor_RejectsNullFactory()
        => Assert.Throws<ArgumentNullException>(() => new EvaluationCycleService(null!));

    [Fact]
    public void DbScript_ContainsIdempotentEvaluationExecutionSchema()
    {
        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        Assert.Contains("IF OBJECT_ID(N'dbo.EvaluationCycle', N'U') IS NULL", script, StringComparison.Ordinal);
        Assert.Contains("IF OBJECT_ID(N'dbo.AttemptDimensionScore', N'U') IS NULL", script, StringComparison.Ordinal);
        Assert.Contains("COL_LENGTH(N'dbo.AssessmentAssignment', N'ProjectId')", script, StringComparison.Ordinal);
        Assert.Contains("COL_LENGTH(N'dbo.AssessmentAttempt', N'AttemptNumber')", script, StringComparison.Ordinal);
        Assert.Contains("COL_LENGTH(N'dbo.Assessment', N'MaxAttempts')", script, StringComparison.Ordinal);
        Assert.Contains("FK_AssessmentAssignment_AssessmentAttempt_CompletedAttemptId", script, StringComparison.Ordinal);
        Assert.Contains("UX_EvaluationCycle_Code", script, StringComparison.Ordinal);
        Assert.Contains("CK_AttemptDimensionScore_NormalizedScore", script, StringComparison.Ordinal);

        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        foreach (var batch in SqlFixtureSafety.SplitSqlBatches(script))
        {
            if (SqlFixtureSafety.ShouldSkipSchemaBatch(batch))
                continue;
            SqlFixtureSafety.AssertSchemaBatchIsSafe(batch, owned, SqlFixtureSafety.LegacyDatabasePrefix);
        }
    }

    private static EvaluationCycleRecord Sample(string code, string title, Guid? id = null) => new()
    {
        Id = id ?? Guid.Empty,
        Code = code,
        Title = title,
        StartDate = new DateTime(2026, 1, 1),
        EndDate = new DateTime(2026, 3, 31),
        Status = EvaluationCycleStatuses.Planned,
        IsActive = true
    };

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
