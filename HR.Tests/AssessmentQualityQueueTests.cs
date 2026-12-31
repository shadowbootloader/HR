using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Advisory quality-review queue. Flags never change AssessmentAttempt rows or scores.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentQualityQueueTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private AssessmentQualityQueueService _queue = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        EncryptedAudit.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _queue = new AssessmentQualityQueueService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Theory]
    [InlineData(AppRoles.Employee)]
    [InlineData(AppRoles.DepartmentManager)]
    [InlineData(AppRoles.Viewer)]
    public async Task NonHrAdmin_IsDeniedAccess(string role)
    {
        SignIn(role);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _queue.LoadQueueAsync());
        Assert.Equal(AssessmentQualityQueueService.RoleDeniedMessage, denied.Message);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _queue.LoadFlagAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest { EmployeeId = Guid.NewGuid() }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _queue.RunAdvisoryScanAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _queue.TransitionAsync(new AssessmentQualityTransitionRequest
            {
                FlagId = Guid.NewGuid(),
                ToStatus = AssessmentQualityFlagStatuses.InReview
            }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _queue.LoadEmployeeAttemptsAsync(Guid.NewGuid()));
        Assert.False(AssessmentQualityQueueService.CanOpenScreen);
    }

    [Fact]
    public async Task HrAndAdmin_CanOpenScreen()
    {
        SignIn(AppRoles.Hr);
        Assert.True(AssessmentQualityQueueService.CanOpenScreen);
        SignIn(AppRoles.Admin);
        Assert.True(AssessmentQualityQueueService.CanOpenScreen);
        var snapshot = await _queue.LoadQueueAsync();
        Assert.Empty(snapshot.Items);
        Assert.Equal(0, snapshot.Counts.Total);
    }

    [Fact]
    public async Task CreateManualFlag_ValidatesEmployeeAttemptCycleAndLengths()
    {
        var employeeId = await SeedEmployeeAsync("سارا", "کیفی");
        var otherId = await SeedEmployeeAsync("رضا", "دیگر");
        var deletedId = await SeedEmployeeAsync("حذف", "شده", deleted: true);
        var cycleId = await SeedCycleAsync("CYC-Q-1", "دوره کیفیت");
        var assessmentId = await SeedAssessmentWithQuestionsAsync("کیفیت دستی");
        var attemptId = await SeedAttemptAsync(assessmentId, employeeId, cycleId, 72, new[] { 2d, 3d, 4d });
        var otherAttemptId = await SeedAttemptAsync(assessmentId, otherId, cycleId, 80, new[] { 3d, 3d, 4d });

        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest { EmployeeId = Guid.NewGuid() }));
        Assert.Equal(AssessmentQualityQueueService.MissingEmployeeMessage, missing.Message);

        var deleted = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest { EmployeeId = deletedId }));
        Assert.Equal(AssessmentQualityQueueService.MissingEmployeeMessage, deleted.Message);

        var mismatch = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest
            {
                EmployeeId = employeeId,
                AttemptId = otherAttemptId
            }));
        Assert.Equal(AssessmentQualityQueueService.AttemptEmployeeMismatchMessage, mismatch.Message);

        var missingAttempt = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest
            {
                EmployeeId = employeeId,
                AttemptId = Guid.NewGuid()
            }));
        Assert.Equal(AssessmentQualityQueueService.MissingAttemptMessage, missingAttempt.Message);

        var missingCycle = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest
            {
                EmployeeId = employeeId,
                EvaluationCycleId = Guid.NewGuid()
            }));
        Assert.Equal(AssessmentQualityQueueService.MissingCycleMessage, missingCycle.Message);

        var tooLongDetail = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest
            {
                EmployeeId = employeeId,
                Detail = new string('د', AssessmentQualityQueueService.MaxDetailLength + 1)
            }));
        Assert.Equal(AssessmentQualityQueueService.DetailTooLongMessage, tooLongDetail.Message);

        var tooLongType = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest
            {
                EmployeeId = employeeId,
                FlagType = new string('A', AssessmentQualityQueueService.MaxFlagTypeLength + 1)
            }));
        Assert.Equal(AssessmentQualityQueueService.FlagTypeTooLongMessage, tooLongType.Message);

        var created = await _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest
        {
            EmployeeId = employeeId,
            EvaluationCycleId = cycleId,
            AttemptId = attemptId,
            Detail = "نیاز به بررسی دستی"
        });
        Assert.Equal(AssessmentQualityFlagStatuses.Open, created.Status);
        Assert.Equal(AssessmentQualityFlagTypes.ManualReview, created.FlagType);
        Assert.Equal(employeeId, created.EmployeeId);
        Assert.Equal(attemptId, created.AttemptId);
        Assert.Equal(cycleId, created.EvaluationCycleId);
        Assert.Equal("سارا کیفی", created.EmployeeName);
        Assert.Contains("کیفیت دستی", created.AssessmentName, StringComparison.Ordinal);
        Assert.Equal(72, created.Score);
        Assert.Null(created.ResolvedAt);
        Assert.True(created.CreatedAt <= DateTime.UtcNow.AddMinutes(1));
        Assert.True(created.CreatedAt >= DateTime.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task AdvisoryScan_DetectsSignals_IsIdempotent_AndLeavesAttemptsUntouched()
    {
        var employeeId = await SeedEmployeeAsync("مینا", "پویش");
        var cycleId = await SeedCycleAsync("CYC-Q-SCAN", "دوره پویش");
        var assessmentId = await SeedAssessmentWithQuestionsAsync("آزمون پویش");
        var flatId = await SeedAttemptAsync(assessmentId, employeeId, cycleId, 40, new[] { 3d, 3d, 3d });
        var extremeId = await SeedAttemptAsync(assessmentId, employeeId, cycleId, 100, new[] { 5d, 4d, 3d });
        var lowId = await SeedAttemptAsync(assessmentId, employeeId, cycleId, 55, new[] { 2d });
        var cleanId = await SeedAttemptAsync(assessmentId, employeeId, cycleId, 64, new[] { 2d, 3d, 4d });
        var incompleteId = await SeedAttemptAsync(
            assessmentId, employeeId, cycleId, 10, new[] { 1d, 1d, 1d },
            disposition: AssessmentResponseDispositions.NoResponse);

        var before = await CaptureAttemptsAsync();
        var first = await _queue.RunAdvisoryScanAsync(cycleId);
        Assert.Equal(4, first.InspectedAttemptCount);
        Assert.True(first.CreatedFlagCount >= 3);
        Assert.Equal(0, first.SkippedDuplicateCount);

        await using (var db = _store.Open())
        {
            var flags = await db.AssessmentQualityFlags.AsNoTracking().ToListAsync();
            Assert.Contains(flags, item => item.AttemptId == flatId && item.FlagType == AssessmentQualityFlagTypes.FlatResponse);
            Assert.Contains(flags, item => item.AttemptId == extremeId && item.FlagType == AssessmentQualityFlagTypes.ExtremeScore);
            Assert.Contains(flags, item => item.AttemptId == lowId && item.FlagType == AssessmentQualityFlagTypes.LowResponseCoverage);
            Assert.DoesNotContain(flags, item => item.AttemptId == cleanId);
            Assert.DoesNotContain(flags, item => item.AttemptId == incompleteId);
            Assert.All(flags, item => Assert.Equal(AssessmentQualityFlagStatuses.Open, item.Status));
        }

        var second = await _queue.RunAdvisoryScanAsync(cycleId);
        Assert.Equal(0, second.CreatedFlagCount);
        Assert.True(second.SkippedDuplicateCount >= first.CreatedFlagCount);

        await using (var db = _store.Open())
        {
            var flags = await db.AssessmentQualityFlags.AsNoTracking().ToListAsync();
            Assert.Equal(first.CreatedFlagCount, flags.Count);
        }

        var after = await CaptureAttemptsAsync();
        Assert.Equal(before.Count, after.Count);
        foreach (var pair in before)
        {
            Assert.True(after.TryGetValue(pair.Key, out var current));
            Assert.Equal(pair.Value, current);
        }
    }

    [Fact]
    public async Task AdvisoryScan_DoesNotRecreateDismissedOrConfirmedFlags()
    {
        var employeeId = await SeedEmployeeAsync("سارا", "بازبینی");
        var cycleId = await SeedCycleAsync("CYC-Q-RES", "دوره رسیدگی");
        var assessmentId = await SeedAssessmentWithQuestionsAsync("آزمون رسیدگی");
        var dismissedAttemptId = await SeedAttemptAsync(assessmentId, employeeId, cycleId, 100, new[] { 5d, 4d, 3d });
        var confirmedAttemptId = await SeedAttemptAsync(assessmentId, employeeId, cycleId, 40, new[] { 3d, 3d, 3d });

        var first = await _queue.RunAdvisoryScanAsync(cycleId);
        Assert.True(first.CreatedFlagCount >= 2);

        Guid dismissedFlagId;
        Guid confirmedFlagId;
        await using (var db = _store.Open())
        {
            dismissedFlagId = await db.AssessmentQualityFlags
                .Where(item => item.AttemptId == dismissedAttemptId && item.FlagType == AssessmentQualityFlagTypes.ExtremeScore)
                .Select(item => item.Id)
                .SingleAsync();
            confirmedFlagId = await db.AssessmentQualityFlags
                .Where(item => item.AttemptId == confirmedAttemptId && item.FlagType == AssessmentQualityFlagTypes.FlatResponse)
                .Select(item => item.Id)
                .SingleAsync();
        }

        await _queue.TransitionAsync(new AssessmentQualityTransitionRequest
        {
            FlagId = dismissedFlagId,
            ToStatus = AssessmentQualityFlagStatuses.Dismissed,
            ResolutionReason = "نمره مرزی واقعی است"
        });
        await _queue.TransitionAsync(new AssessmentQualityTransitionRequest
        {
            FlagId = confirmedFlagId,
            ToStatus = AssessmentQualityFlagStatuses.Confirmed,
            ResolutionReason = "پاسخ یکنواخت تأیید شد"
        });

        var rescan = await _queue.RunAdvisoryScanAsync(cycleId);
        Assert.Equal(0, rescan.CreatedFlagCount);
        Assert.True(rescan.SkippedDuplicateCount >= 2);

        await using (var db = _store.Open())
        {
            var flags = await db.AssessmentQualityFlags.AsNoTracking().ToListAsync();
            Assert.Equal(first.CreatedFlagCount, flags.Count);
            Assert.Equal(1, flags.Count(item =>
                item.AttemptId == dismissedAttemptId && item.FlagType == AssessmentQualityFlagTypes.ExtremeScore));
            Assert.Equal(1, flags.Count(item =>
                item.AttemptId == confirmedAttemptId && item.FlagType == AssessmentQualityFlagTypes.FlatResponse));
            Assert.Equal(AssessmentQualityFlagStatuses.Dismissed, flags.Single(item => item.Id == dismissedFlagId).Status);
            Assert.Equal(AssessmentQualityFlagStatuses.Confirmed, flags.Single(item => item.Id == confirmedFlagId).Status);
            Assert.DoesNotContain(flags, item =>
                item.AttemptId == dismissedAttemptId
                && item.FlagType == AssessmentQualityFlagTypes.ExtremeScore
                && item.Status == AssessmentQualityFlagStatuses.Open);
            Assert.DoesNotContain(flags, item =>
                item.AttemptId == confirmedAttemptId
                && item.FlagType == AssessmentQualityFlagTypes.FlatResponse
                && item.Status == AssessmentQualityFlagStatuses.Open);
        }
    }

    [Fact]
    public async Task StatusTransitions_RequireReason_StampResolution_ReopenAndAudit()
    {
        var logger = new CapturingAuditLogger();
        EncryptedAudit.Current = logger;
        SignIn(AppRoles.Hr, displayName: "کارشناس کیفیت");

        var employeeId = await SeedEmployeeAsync("نرگس", "رسیدگی");
        var created = await _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest
        {
            EmployeeId = employeeId,
            Detail = "بررسی دستی"
        });

        var invalid = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.TransitionAsync(new AssessmentQualityTransitionRequest
            {
                FlagId = created.Id,
                ToStatus = AssessmentQualityFlagStatuses.Open,
                ResolutionReason = "بازگشایی زودهنگام"
            }));
        Assert.Equal(AssessmentQualityQueueService.InvalidTransitionMessage, invalid.Message);

        var started = await _queue.TransitionAsync(new AssessmentQualityTransitionRequest
        {
            FlagId = created.Id,
            ToStatus = AssessmentQualityFlagStatuses.InReview
        });
        Assert.Equal(AssessmentQualityFlagStatuses.InReview, started.Status);
        Assert.Null(started.ResolvedAt);
        Assert.Null(started.ResolvedBy);
        Assert.True(started.CanConfirm);
        Assert.True(started.CanDismiss);
        Assert.True(started.CanReopen);

        var missingReason = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.TransitionAsync(new AssessmentQualityTransitionRequest
            {
                FlagId = created.Id,
                ToStatus = AssessmentQualityFlagStatuses.Confirmed
            }));
        Assert.Equal(AssessmentQualityQueueService.MissingResolutionReasonMessage, missingReason.Message);

        var tooLongReason = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.TransitionAsync(new AssessmentQualityTransitionRequest
            {
                FlagId = created.Id,
                ToStatus = AssessmentQualityFlagStatuses.Dismissed,
                ResolutionReason = new string('د', AssessmentQualityQueueService.MaxResolutionReasonLength + 1)
            }));
        Assert.Equal(AssessmentQualityQueueService.ReasonTooLongMessage, tooLongReason.Message);

        var confirmed = await _queue.TransitionAsync(new AssessmentQualityTransitionRequest
        {
            FlagId = created.Id,
            ToStatus = AssessmentQualityFlagStatuses.Confirmed,
            ResolutionReason = "الگوی پاسخ تأیید شد"
        });
        Assert.Equal(AssessmentQualityFlagStatuses.Confirmed, confirmed.Status);
        Assert.Equal("کارشناس کیفیت", confirmed.ResolvedBy);
        Assert.Equal("الگوی پاسخ تأیید شد", confirmed.ResolutionReason);
        Assert.NotNull(confirmed.ResolvedAt);
        Assert.True(confirmed.ResolvedAt <= DateTime.UtcNow.AddMinutes(1));
        Assert.False(confirmed.CanConfirm);
        Assert.True(confirmed.CanReopen);

        var reopenMissing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.TransitionAsync(new AssessmentQualityTransitionRequest
            {
                FlagId = created.Id,
                ToStatus = AssessmentQualityFlagStatuses.Open
            }));
        Assert.Equal(AssessmentQualityQueueService.MissingResolutionReasonMessage, reopenMissing.Message);

        var reopened = await _queue.TransitionAsync(new AssessmentQualityTransitionRequest
        {
            FlagId = created.Id,
            ToStatus = AssessmentQualityFlagStatuses.Open,
            ResolutionReason = "نیاز به بررسی دوباره"
        });
        Assert.Equal(AssessmentQualityFlagStatuses.Open, reopened.Status);
        Assert.Null(reopened.ResolvedAt);
        Assert.Null(reopened.ResolvedBy);
        Assert.Null(reopened.ResolutionReason);

        var dismissed = await _queue.TransitionAsync(new AssessmentQualityTransitionRequest
        {
            FlagId = created.Id,
            ToStatus = AssessmentQualityFlagStatuses.Dismissed,
            ResolutionReason = "سیگنال کیفیت معتبر نبود"
        });
        Assert.Equal(AssessmentQualityFlagStatuses.Dismissed, dismissed.Status);
        Assert.Equal("سیگنال کیفیت معتبر نبود", dismissed.ResolutionReason);

        var skip = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.TransitionAsync(new AssessmentQualityTransitionRequest
            {
                FlagId = created.Id,
                ToStatus = AssessmentQualityFlagStatuses.InReview
            }));
        Assert.Equal(AssessmentQualityQueueService.InvalidTransitionMessage, skip.Message);

        Assert.Contains(logger.Writes, item =>
            item.Category == "Assessments.Quality"
            && item.Operation == "Transition"
            && item.Outcome == "success"
            && item.EntityId == created.Id.ToString());
        Assert.Contains(logger.Writes, item =>
            item.Context != null
            && item.Context.TryGetValue("ToStatus", out var toStatus)
            && toStatus == AssessmentQualityFlagStatuses.Confirmed);
    }

    [Fact]
    public async Task FilteringAndStatusCounts_RespectCycleTypeSearchAndStatus()
    {
        var employeeA = await SeedEmployeeAsync("آوا", "صف");
        var employeeB = await SeedEmployeeAsync("بهرام", "صف");
        var cycleA = await SeedCycleAsync("CYC-QA", "دوره الف");
        var cycleB = await SeedCycleAsync("CYC-QB", "دوره ب");

        var openA = await _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest
        {
            EmployeeId = employeeA,
            EvaluationCycleId = cycleA,
            Detail = "پرچم آوا"
        });
        var reviewB = await _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest
        {
            EmployeeId = employeeB,
            EvaluationCycleId = cycleB,
            FlagType = AssessmentQualityFlagTypes.ExtremeScore,
            Detail = "نمره مرزی بهرام"
        });
        await _queue.TransitionAsync(new AssessmentQualityTransitionRequest
        {
            FlagId = reviewB.Id,
            ToStatus = AssessmentQualityFlagStatuses.InReview
        });
        var confirmedA = await _queue.CreateManualFlagAsync(new CreateManualQualityFlagRequest
        {
            EmployeeId = employeeA,
            EvaluationCycleId = cycleA,
            FlagType = AssessmentQualityFlagTypes.FlatResponse,
            Detail = "پاسخ یکنواخت آوا"
        });
        await _queue.TransitionAsync(new AssessmentQualityTransitionRequest
        {
            FlagId = confirmedA.Id,
            ToStatus = AssessmentQualityFlagStatuses.Confirmed,
            ResolutionReason = "تأیید شد"
        });

        var all = await _queue.LoadQueueAsync();
        Assert.Equal(3, all.Counts.Total);
        Assert.Equal(1, all.Counts.Open);
        Assert.Equal(1, all.Counts.InReview);
        Assert.Equal(1, all.Counts.Confirmed);
        Assert.Equal(0, all.Counts.Dismissed);
        Assert.Equal(3, all.Items.Count);

        var cycleFiltered = await _queue.LoadQueueAsync(new AssessmentQualityQueueFilter
        {
            EvaluationCycleId = cycleA
        });
        Assert.Equal(2, cycleFiltered.Counts.Total);
        Assert.Equal(1, cycleFiltered.Counts.Open);
        Assert.Equal(1, cycleFiltered.Counts.Confirmed);
        Assert.All(cycleFiltered.Items, item => Assert.Equal(cycleA, item.EvaluationCycleId));

        var typeFiltered = await _queue.LoadQueueAsync(new AssessmentQualityQueueFilter
        {
            FlagType = AssessmentQualityFlagTypes.ExtremeScore
        });
        Assert.Equal(1, typeFiltered.Counts.Total);
        Assert.Equal(reviewB.Id, Assert.Single(typeFiltered.Items).Id);

        var statusFiltered = await _queue.LoadQueueAsync(new AssessmentQualityQueueFilter
        {
            Status = AssessmentQualityFlagStatuses.Open
        });
        Assert.Equal(3, statusFiltered.Counts.Total);
        Assert.Equal(openA.Id, Assert.Single(statusFiltered.Items).Id);

        var searched = await _queue.LoadQueueAsync(new AssessmentQualityQueueFilter
        {
            SearchText = "بهرام"
        });
        Assert.Equal(1, searched.Counts.Total);
        Assert.Equal("بهرام صف", Assert.Single(searched.Items).EmployeeName);
        Assert.False(string.IsNullOrWhiteSpace(searched.Items[0].EmployeeCode));
    }

    [Fact]
    public void QualityQueuePage_IsWiredFromCyclesAndKeepsAttemptsAdvisory()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentQualityQueuePage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentQualityQueuePage.xaml.cs"));
        var cyclesXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationCyclesPage.xaml"));
        var cyclesCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationCyclesPage.xaml.cs"));
        var main = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var service = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "AssessmentQualityQueueService.cs"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
        Assert.Contains("صف بررسی کیفیت ارزیابی‌ها", xaml);
        Assert.Contains("_writeBusy", code);
        Assert.Contains("RunWriteAsync", code);
        Assert.Contains("_loadSeq", code);
        Assert.Contains("_detailLoadSeq", code);
        Assert.Contains("++_loadSeq", code);
        Assert.Contains("++_detailLoadSeq", code);
        Assert.Contains("صف بررسی کیفیت", cyclesXaml);
        Assert.Contains("new AssessmentQualityQueuePage(_dbContextFactory)", cyclesCode);
        Assert.Contains("AssessmentQualityQueuePage => \"صف بررسی کیفیت ارزیابی‌ها\"", main);
        Assert.Contains("AssessmentQualityQueuePage => AssessmentQualityQueueService.CanOpenScreen", main);
        Assert.Contains("EvaluationCyclesPage or EvaluationAggregationPage or AssessmentQualityQueuePage => EvaluationCyclesBtn", main);
        Assert.DoesNotContain("AssessmentAttempts.Remove", service);
        Assert.DoesNotContain("attempt.TotalScore =", service);
        Assert.DoesNotContain("IsDeleted = true", service);
    }

    private async Task<Dictionary<Guid, AttemptSnapshot>> CaptureAttemptsAsync()
    {
        await using var db = _store.Open();
        var attempts = await db.AssessmentAttempts.AsNoTracking()
            .Include(item => item.Answers)
            .ToListAsync();
        return attempts.ToDictionary(
            item => item.AttemptId,
            item => new AttemptSnapshot(
                item.EmployeeId,
                item.AssessmentId,
                item.Status,
                item.TotalScore,
                item.LevelLabel,
                item.Summary,
                item.EvaluationType,
                item.EvaluationCycleId,
                item.ResponseDisposition,
                item.SubmittedAt,
                item.Answers.Count,
                string.Join("|", item.Answers.OrderBy(answer => answer.AnswerId).Select(answer =>
                    answer.QuestionId + ":" + answer.NumericValue + ":" + answer.Score))));
    }

    private async Task<Guid> SeedEmployeeAsync(string first, string last, bool deleted = false)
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
            (3500000000 + n).ToString("0000000000"),
            "quality-" + n + "@example.com");
        employee.FirstName = first;
        employee.LastName = last;
        employee.IsDeleted = deleted;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task<Guid> SeedCycleAsync(string code, string title)
    {
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "quality-test"
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private async Task<Guid> SeedAssessmentWithQuestionsAsync(string title)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var assessment = new Assessment
        {
            AssessmentId = assessmentId,
            Code = "QLT-" + (++_seq),
            Title = title,
            Category = "عملکرد",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            EvaluationAxis = EvaluationAxes.Performance,
            IsActive = true,
            Version = 1,
            Status = AssessmentStatuses.Published
        };
        for (var i = 1; i <= 3; i++)
        {
            assessment.Questions.Add(new AssessmentQuestion
            {
                QuestionId = Guid.NewGuid(),
                AssessmentId = assessmentId,
                Code = "q" + i,
                SortOrder = i,
                QuestionType = "Likert",
                Text = "سؤال " + i,
                IsRequired = true,
                CountsTowardTotal = true,
                Weight = 1,
                MinValue = 1,
                MaxValue = 5
            });
        }

        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private async Task<Guid> SeedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        Guid cycleId,
        double score,
        IReadOnlyList<double> answers,
        string? disposition = null)
    {
        await using var db = _store.Open();
        var questions = await db.AssessmentQuestions
            .Where(item => item.AssessmentId == assessmentId)
            .OrderBy(item => item.SortOrder)
            .ToListAsync();
        var attemptId = Guid.NewGuid();
        var attempt = new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc),
            SubmittedAt = new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc),
            TotalScore = score,
            EvaluationType = EvaluationTypes.Manager,
            EvaluationCycleId = cycleId,
            AssessmentTitleSnapshot = (await db.Assessments.SingleAsync(item => item.AssessmentId == assessmentId)).Title,
            ResponseDisposition = disposition,
            AttemptNumber = 1
        };
        db.AssessmentAttempts.Add(attempt);
        for (var i = 0; i < answers.Count && i < questions.Count; i++)
        {
            db.AssessmentAnswers.Add(new AssessmentAnswer
            {
                AnswerId = Guid.NewGuid(),
                AttemptId = attemptId,
                QuestionId = questions[i].QuestionId,
                NumericValue = answers[i],
                Score = answers[i]
            });
        }

        await db.SaveChangesAsync();
        return attemptId;
    }

    private static void SignIn(string role, string? displayName = null)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = displayName ?? role,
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

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    private sealed record AttemptSnapshot(
        Guid EmployeeId,
        Guid AssessmentId,
        string Status,
        double? TotalScore,
        string? LevelLabel,
        string? Summary,
        string EvaluationType,
        Guid? EvaluationCycleId,
        string? ResponseDisposition,
        DateTime? SubmittedAt,
        int AnswerCount,
        string AnswerFingerprint);

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Writes { get; } = new();

        public EncryptedLoggingStatus GetStatus() => new();

        public void Write(EncryptedAuditWrite entry) => Writes.Add(entry);

        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void ReloadSettings()
        {
        }

        public void Dispose()
        {
        }
    }
}
