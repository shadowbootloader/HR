using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Compensation;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// WP-M11: appeal and calibration corrections create a new published aggregate version.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AppealResultVersioningTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private GovernanceAndIdpService _governance = null!;
    private AggregationPolicyService _policies = null!;
    private EvaluationCycleAggregationPolicyService _attach = null!;
    private EvaluationAggregationService _aggregation = null!;
    private NineBoxTalentService _talent = null!;
    private ShadowPaySimulationService _shadow = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        EncryptedAudit.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        var factory = _store.Factory();
        _governance = new GovernanceAndIdpService(factory);
        _policies = new AggregationPolicyService(factory);
        _attach = new EvaluationCycleAggregationPolicyService(factory);
        _aggregation = new EvaluationAggregationService(factory);
        _talent = new NineBoxTalentService(factory);
        _shadow = new ShadowPaySimulationService(factory);
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task AppealAdjusted_WhenPublishedAggregateExists_VersionsResultAndLeavesAttemptScore()
    {
        var world = await SeedPublishedWorldAsync("appeal-ver");
        var originalAttemptScore = await ReadAttemptScoreAsync(world.ManagerAttemptId);
        await StampExcludedReasonAsync(world.PublishedId, "stale-exclusion");

        var appeal = await SubmitAndAssignAsync(world, "نمره مدیر نیاز به اصلاح دارد");
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Adjusted,
            ReviewNotes = "پس از بازبینی مستقل نمره اصلاح شد.",
            NewScore = 91.25m,
            AdjustmentReason = "اصلاح نمره پس از اعتراض",
            ApprovedBy = "کمیته اعتراض"
        });

        Assert.Equal(AppealStatuses.Adjusted, resolved.Status);
        Assert.Equal(originalAttemptScore, resolved.AttemptTotalScore);
        Assert.True(resolved.IsVersionedAggregateCorrection);
        Assert.Equal(world.PublishedId, resolved.PreviousAggregateId);
        Assert.NotNull(resolved.ResultAggregateId);
        Assert.NotEqual(world.PublishedId, resolved.ResultAggregateId);

        await using var db = _store.Open();
        var attempt = await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == world.ManagerAttemptId);
        Assert.Equal(originalAttemptScore, attempt.TotalScore);

        var prior = await db.EvaluationAggregates.SingleAsync(item => item.Id == world.PublishedId);
        Assert.Equal(EvaluationAggregateStatuses.Superseded, prior.Status);

        var current = await db.EvaluationAggregates.SingleAsync(item => item.Id == resolved.ResultAggregateId);
        Assert.Equal(EvaluationAggregateStatuses.Published, current.Status);
        Assert.Equal(91.25, current.Score);
        Assert.Equal(world.PublishedId, current.PreviousAggregateId);
        Assert.Equal(world.CycleId, current.EvaluationCycleId);
        Assert.Equal(world.EmployeeId, current.EmployeeId);
        Assert.Equal(prior.PolicyVersionId, current.PolicyVersionId);
        Assert.Equal(prior.JobProfileVersionId, current.JobProfileVersionId);

        var priorComponents = await db.EvaluationAggregateComponents
            .Where(item => item.AggregateId == world.PublishedId)
            .OrderBy(item => item.AttemptId)
            .ToListAsync();
        var copied = await db.EvaluationAggregateComponents
            .Where(item => item.AggregateId == current.Id)
            .OrderBy(item => item.AttemptId)
            .ToListAsync();
        Assert.NotEmpty(priorComponents);
        Assert.Equal(priorComponents.Count, copied.Count);
        Assert.Empty(priorComponents.Select(item => item.Id).Intersect(copied.Select(item => item.Id)));
        Assert.Equal(
            priorComponents.Select(item => (item.AttemptId, item.EvaluationType, item.RawScore, item.Included)),
            copied.Select(item => (item.AttemptId, item.EvaluationType, item.RawScore, item.Included)));

        var document = EvaluationAggregationBreakdown.Read(current.BreakdownJson);
        Assert.NotNull(document);
        Assert.Equal(91.25m, document!.TotalScore);
        Assert.Null(document.ExcludedReason);
        Assert.Equal(AppealResultVersioning.AppealKind, document.CorrectionKind);
        Assert.Equal(appeal.Id, document.CorrectionAppealId);
        Assert.Equal(world.PublishedId, document.PreviousAggregateId);
        Assert.Equal(91.25m, document.AdjustedScore);
        Assert.Equal("اصلاح نمره پس از اعتراض", document.CorrectionReason);
        Assert.Equal("کمیته اعتراض", document.CorrectionApprovedBy);
        Assert.NotNull(document.PublishedAt);
        Assert.False(string.IsNullOrWhiteSpace(document.PublishedBy));

        var scoreAudit = Assert.Single(await db.ScoreAdjustmentAudits.Where(item => item.AppealId == appeal.Id).ToListAsync());
        Assert.Equal(world.ManagerAttemptId, scoreAudit.AttemptId);
        Assert.Equal(Math.Round((decimal)world.PublishedScore, 2, MidpointRounding.AwayFromZero), scoreAudit.OldScore);
        Assert.Equal(91.25m, scoreAudit.NewScore);
        Assert.False(scoreAudit.IsCalibrationAdjustment);

        var listed = Assert.Single(await _governance.ListAppealsAsync(attemptId: world.ManagerAttemptId));
        Assert.True(listed.IsVersionedAggregateCorrection);
        Assert.Equal(current.Id, listed.ResultAggregateId);
        Assert.Equal(world.PublishedId, listed.PreviousAggregateId);

        var history = Assert.Single(await _governance.ListScoreAuditHistoryAsync(appealId: appeal.Id));
        Assert.True(history.IsVersionedAggregateCorrection);
        Assert.Equal(current.Id, history.ResultAggregateId);

        var versioned = Assert.Single(audit.Entries, item =>
            item.Operation == "Resolve"
            && item.Outcome == "success"
            && item.Context != null
            && item.Context.ContainsKey("resultAggregateId"));
        Assert.Equal(current.Id.ToString(), versioned.Context!["resultAggregateId"]);
        Assert.Equal(world.PublishedId.ToString(), versioned.Context["previousAggregateId"]);
    }

    [Fact]
    public async Task DownstreamReaders_PickUpVersionedPublishedScore()
    {
        var world = await SeedPublishedWorldAsync("readers");
        await SeedSecondPerformanceCycleAsync(world, 70);
        await SeedPotentialAsync(world.EmployeeId, 88);
        await SeedShadowPayScopeAsync(world.EmployeeId);

        var appeal = await SubmitAndAssignAsync(world, "اعتراض برای خواننده‌های بعدی");
        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Adjusted,
            ReviewNotes = "نمره تجمیع اصلاح شد.",
            NewScore = 90m,
            AdjustmentReason = "اصلاح پس از اعتراض",
            ApprovedBy = "کمیته"
        });

        var hr = Assert.IsType<EvaluationAggregateHrView>(
            await _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
        Assert.Equal(resolved.ResultAggregateId, hr.AggregateId);
        Assert.Equal(90m, hr.TotalScore);
        Assert.Equal(world.PublishedId, hr.PreviousAggregateId);
        Assert.NotEmpty(hr.Components);

        var views = await _talent.GetEmployeeThreeViewsAsync(world.EmployeeId);
        Assert.Equal(80, views.PerformanceView.Score);
        var published = Assert.Single(views.PerformanceView.PublishedAggregates, item => item.EvaluationCycleId == world.CycleId);
        Assert.Equal(resolved.ResultAggregateId, published.AggregateId);
        Assert.Equal(90, published.Score);

        var scenario = await _shadow.RunAsync(new ShadowPayScenarioDraft
        {
            Title = "سایه پس از اعتراض",
            EvaluationCycleId = world.CycleId,
            AsOfDateUtc = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc)
        });
        var row = Assert.Single(scenario.Employees, item => item.EmployeeId == world.EmployeeId);
        Assert.Equal(ShadowPayInputScoreSources.PublishedAggregate, row.InputScoreSource);
        Assert.Equal(90, row.InputScore);
    }

    [Fact]
    public async Task ChainedAppealThenCalibration_BuildsVersionChainAndLeavesAttemptScore()
    {
        var world = await SeedPublishedWorldAsync("chain");
        var originalAttemptScore = await ReadAttemptScoreAsync(world.ManagerAttemptId);

        var appeal = await SubmitAndAssignAsync(world, "اعتراض زنجیره‌ای");
        var first = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Adjusted,
            ReviewNotes = "نسخه دوم",
            NewScore = 84m,
            AdjustmentReason = "تعدیل اعتراض",
            ApprovedBy = "کمیته اعتراض"
        });

        var calibration = await _governance.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
        {
            AttemptId = world.ManagerAttemptId,
            NewScore = 86.5m,
            Reason = "کالیبراسیون پس از اعتراض",
            ApprovedBy = "کمیته کالیبراسیون"
        });

        Assert.True(first.IsVersionedAggregateCorrection);
        Assert.True(calibration.IsVersionedAggregateCorrection);
        Assert.Equal(first.ResultAggregateId, calibration.PreviousAggregateId);
        Assert.NotEqual(first.ResultAggregateId, calibration.ResultAggregateId);

        await using var db = _store.Open();
        Assert.Equal(originalAttemptScore, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == world.ManagerAttemptId)).TotalScore);

        var v1 = await db.EvaluationAggregates.SingleAsync(item => item.Id == world.PublishedId);
        var v2 = await db.EvaluationAggregates.SingleAsync(item => item.Id == first.ResultAggregateId);
        var v3 = await db.EvaluationAggregates.SingleAsync(item => item.Id == calibration.ResultAggregateId);
        Assert.Equal(EvaluationAggregateStatuses.Superseded, v1.Status);
        Assert.Equal(EvaluationAggregateStatuses.Superseded, v2.Status);
        Assert.Equal(EvaluationAggregateStatuses.Published, v3.Status);
        Assert.Equal(v1.Id, v2.PreviousAggregateId);
        Assert.Equal(v2.Id, v3.PreviousAggregateId);
        Assert.Equal(86.5, v3.Score);
        Assert.Equal(1, await db.EvaluationAggregates.CountAsync(item =>
            item.EmployeeId == world.EmployeeId
            && item.EvaluationCycleId == world.CycleId
            && item.Status == EvaluationAggregateStatuses.Published));
    }

    [Fact]
    public async Task Calibration_WhenPublishedAggregateExists_VersionsWithCalibrationKind()
    {
        var world = await SeedPublishedWorldAsync("calib");
        var originalAttemptScore = await ReadAttemptScoreAsync(world.ManagerAttemptId);

        var audit = await _governance.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
        {
            AttemptId = world.ManagerAttemptId,
            NewScore = 77.5m,
            Reason = "هم‌ترازی کالیبراسیون",
            ApprovedBy = "رئیس کمیته"
        });

        Assert.True(audit.IsCalibrationAdjustment);
        Assert.True(audit.IsVersionedAggregateCorrection);
        Assert.Equal(world.PublishedId, audit.PreviousAggregateId);
        Assert.NotNull(audit.ResultAggregateId);
        Assert.Equal(Math.Round((decimal)world.PublishedScore, 2, MidpointRounding.AwayFromZero), audit.OldScore);
        Assert.Equal(77.5m, audit.NewScore);

        await using var db = _store.Open();
        Assert.Equal(originalAttemptScore, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == world.ManagerAttemptId)).TotalScore);
        Assert.Equal(EvaluationAggregateStatuses.Superseded,
            (await db.EvaluationAggregates.SingleAsync(item => item.Id == world.PublishedId)).Status);

        var current = await db.EvaluationAggregates.SingleAsync(item => item.Id == audit.ResultAggregateId);
        Assert.Equal(EvaluationAggregateStatuses.Published, current.Status);
        Assert.Equal(77.5, current.Score);
        var document = EvaluationAggregationBreakdown.Read(current.BreakdownJson);
        Assert.Equal(AppealResultVersioning.CalibrationKind, document!.CorrectionKind);
        Assert.Null(document.CorrectionAppealId);
        Assert.Equal("هم‌ترازی کالیبراسیون", document.CorrectionReason);

        var listed = Assert.Single(await _governance.ListScoreAuditHistoryAsync(attemptId: world.ManagerAttemptId, isCalibrationOnly: true));
        Assert.True(listed.IsVersionedAggregateCorrection);
        Assert.Equal(current.Id, listed.ResultAggregateId);
    }

    [Fact]
    public async Task NoPublishedAggregate_AndNullCycle_StayBackwardCompatible()
    {
        var employeeId = await SeedEmployeeAsync("بدون", "انتشار");
        var evaluatorId = await SeedEmployeeAsync("ارزیاب", "قدیمی");
        var reviewerId = await SeedEmployeeAsync("بازبین", "قدیمی");
        var cycleId = await SeedCycleAsync("CYC-DRAFT-ONLY");
        var assessmentId = await SeedAssessmentAsync("legacy-cycle", EvaluationAxes.Performance);
        var cycleAttemptId = await SeedAttemptAsync(assessmentId, employeeId, 64, cycleId, EvaluationTypes.Manager, evaluatorId);
        var looseAssessmentId = await SeedAssessmentAsync("legacy-none", EvaluationAxes.Performance);
        var looseAttemptId = await SeedAttemptAsync(looseAssessmentId, employeeId, 61, cycleId: null, EvaluationTypes.Manager, evaluatorId);

        var policyVersionId = await PublishPolicyAsync("AGG-DRAFT");
        await InsertAggregateAsync(employeeId, cycleId, policyVersionId, 70, EvaluationAggregateStatuses.Draft);

        var cycleAppeal = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = cycleAttemptId,
            Reason = "اعتراض پیش‌نویس"
        });
        await _governance.AssignReviewerAsync(cycleAppeal.Id, reviewerId);
        var cycleResolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = cycleAppeal.Id,
            Status = AppealStatuses.Adjusted,
            ReviewNotes = "هنوز انتشاری نیست",
            NewScore = 72m
        });
        Assert.False(cycleResolved.IsVersionedAggregateCorrection);
        Assert.Equal(72, cycleResolved.AttemptTotalScore);

        var looseAppeal = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = looseAttemptId,
            Reason = "اعتراض بدون دوره"
        });
        await _governance.AssignReviewerAsync(looseAppeal.Id, reviewerId);
        var looseResolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = looseAppeal.Id,
            Status = AppealStatuses.Adjusted,
            ReviewNotes = "بدون دوره",
            NewScore = 67m
        });
        Assert.False(looseResolved.IsVersionedAggregateCorrection);
        Assert.Equal(67, looseResolved.AttemptTotalScore);

        var calibration = await _governance.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
        {
            AttemptId = looseAttemptId,
            NewScore = 69m,
            Reason = "کالیبراسیون بدون انتشار",
            ApprovedBy = "کمیته"
        });
        Assert.False(calibration.IsVersionedAggregateCorrection);
        Assert.Equal(67m, calibration.OldScore);
        Assert.Equal(69m, calibration.NewScore);

        await using var db = _store.Open();
        Assert.Equal(72, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == cycleAttemptId)).TotalScore);
        Assert.Equal(69, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == looseAttemptId)).TotalScore);
        Assert.Equal(EvaluationAggregateStatuses.Draft,
            (await db.EvaluationAggregates.SingleAsync(item => item.EvaluationCycleId == cycleId)).Status);
        Assert.Equal(0, await db.EvaluationAggregates.CountAsync(item => item.Status == EvaluationAggregateStatuses.Published));
    }

    [Fact]
    public async Task LegacyAuditAndBreakdown_RemainReadable()
    {
        var world = await SeedPublishedWorldAsync("legacy-read");
        await using (var db = _store.Open())
        {
            var published = await db.EvaluationAggregates.SingleAsync(item => item.Id == world.PublishedId);
            published.BreakdownJson = """{"version":1,"policyVersionId":"aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa","totalScore":80.5,"publishedBy":"legacy","publishedAt":"2026-06-01T00:00:00Z"}""";
            db.ScoreAdjustmentAudits.Add(new ScoreAdjustmentAudit
            {
                AttemptId = world.ManagerAttemptId,
                AppealId = null,
                OldScore = 70m,
                NewScore = 71m,
                Reason = "تعدیل قدیمی",
                ChangedBy = "legacy",
                ChangedAt = DateTime.UtcNow.AddDays(-10),
                ApprovedBy = "legacy",
                IsCalibrationAdjustment = true
            });
            await db.SaveChangesAsync();
        }

        var hr = Assert.IsType<EvaluationAggregateHrView>(
            await _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
        Assert.Equal(world.PublishedScore, (double)hr.TotalScore!.Value);
        Assert.Equal("legacy", hr.PublishedBy);

        var history = Assert.Single(await _governance.ListScoreAuditHistoryAsync(attemptId: world.ManagerAttemptId));
        Assert.Equal(71m, history.NewScore);
        Assert.False(history.IsVersionedAggregateCorrection);
        Assert.Null(history.ResultAggregateId);

        var document = EvaluationAggregationBreakdown.Read(
            """{"version":1,"totalScore":80.5,"correctionKind":"Appeal","excludedReason":null}""");
        Assert.NotNull(document);
        Assert.Equal(80.5m, document!.TotalScore);
        Assert.Equal("Appeal", document.CorrectionKind);
        Assert.Empty(document.Sources);
        Assert.Empty(document.Components);
    }

    [Fact]
    public async Task IndependenceAndPermissions_StillBlockUnauthorizedActors()
    {
        var world = await SeedPublishedWorldAsync("guards");
        var appeal = await SubmitAndAssignAsync(world, "اعتراض دسترسی");

        SignIn(AppRoles.Viewer);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal.Id,
                Status = AppealStatuses.Adjusted,
                ReviewNotes = "بیننده",
                NewScore = 99m
            }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
            {
                AttemptId = world.ManagerAttemptId,
                NewScore = 99m,
                Reason = "بیننده",
                ApprovedBy = "بیننده"
            }));

        SignIn(AppRoles.Hr, world.ManagerId);
        var scorer = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _governance.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal.Id,
                Status = AppealStatuses.Adjusted,
                ReviewNotes = "نمره‌دهنده اصلی",
                NewScore = 99m
            }));
        Assert.Equal(GovernanceAndIdpService.OriginalScorerCannotReviewAppealMessage, scorer.Message);

        SignIn(AppRoles.Hr, world.EmployeeId);
        var appellant = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _governance.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal.Id,
                Status = AppealStatuses.Adjusted,
                ReviewNotes = "خود معترض",
                NewScore = 99m
            }));
        Assert.Equal(GovernanceAndIdpService.AppellantCannotReviewAppealMessage, appellant.Message);

        await using var db = _store.Open();
        Assert.Equal(world.PublishedScore,
            (await db.EvaluationAggregates.SingleAsync(item => item.Id == world.PublishedId)).Score);
        Assert.Equal(EvaluationAggregateStatuses.Published,
            (await db.EvaluationAggregates.SingleAsync(item => item.Id == world.PublishedId)).Status);
        Assert.Empty(await db.ScoreAdjustmentAudits.ToListAsync());
    }

    private async Task<World> SeedPublishedWorldAsync(string suffix)
    {
        SignInHr();
        var employeeId = await SeedEmployeeAsync("آوا", "نتیجه" + suffix);
        var managerId = await SeedEmployeeAsync("مدیر", "مستقیم" + suffix);
        var reviewerId = await SeedEmployeeAsync("بازبین", "مستقل" + suffix);
        await SeedAppealReviewerAccountAsync(reviewerId);
        var peers = new[]
        {
            await SeedEmployeeAsync("همتا", "یک" + suffix),
            await SeedEmployeeAsync("همتا", "دو" + suffix),
            await SeedEmployeeAsync("همتا", "سه" + suffix)
        };

        var cycleId = await SeedCycleAsync("CY-" + suffix + "-" + (++_seq));
        var policyVersionId = await PublishPolicyAsync("AGG-" + suffix + "-" + _seq);
        await _attach.SetAsync(cycleId, policyVersionId);
        await SeedSnapshotAsync(cycleId, employeeId);

        var selfAssessment = await SeedAssessmentAsync("self-" + suffix + "-" + _seq, EvaluationAxes.Performance);
        var managerAssessment = await SeedAssessmentAsync("mgr-" + suffix + "-" + _seq, EvaluationAxes.Performance);
        var peerAssessment = await SeedAssessmentAsync("peer-" + suffix + "-" + _seq, EvaluationAxes.Performance);
        await SeedAttemptAsync(selfAssessment, employeeId, 80, cycleId, EvaluationTypes.Self, employeeId);
        var managerAttemptId = await SeedAttemptAsync(managerAssessment, employeeId, 90, cycleId, EvaluationTypes.Manager, managerId);
        var peerScores = new[] { 70d, 60d, 65d };
        for (var i = 0; i < peers.Length; i++)
            await SeedAttemptAsync(peerAssessment, employeeId, peerScores[i], cycleId, EvaluationTypes.Peer, peers[i]);

        var draft = await _aggregation.ComputeAsync(cycleId, employeeId);
        var published = await _aggregation.PublishAsync(draft.AggregateId);
        return new World(
            cycleId,
            employeeId,
            managerId,
            reviewerId,
            managerAttemptId,
            published.Aggregate.AggregateId,
            (double)published.Aggregate.TotalScore!.Value,
            managerAssessment);
    }

    private async Task SeedSecondPerformanceCycleAsync(World world, double managerScore)
    {
        var cycleId = await SeedCycleAsync("CY-B-" + (++_seq));
        await SeedAttemptAsync(world.ManagerAssessmentId, world.EmployeeId, managerScore, cycleId, EvaluationTypes.Manager, world.ManagerId);
    }

    private async Task SeedPotentialAsync(Guid employeeId, double score)
    {
        var cycleId = await SeedCycleAsync("CY-POT-" + (++_seq));
        var assessmentId = await SeedAssessmentAsync("pot-" + _seq, EvaluationAxes.Potential);
        await SeedAttemptAsync(assessmentId, employeeId, score, cycleId, EvaluationTypes.Peer, evaluatorId: null);
    }

    private async Task SeedShadowPayScopeAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        if (!await db.InsuranceTypes.AnyAsync())
        {
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }

        var dept = new Department { Title = "سایه-" + (++_seq), IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2021, 1, 1),
            Salary = 45_000_000m,
            PersonnelCode = "V-" + _seq,
            DepartmentId = dept.DepartmentId
        });
        if (!await db.CompensationPolicyRules.AnyAsync())
        {
            db.CompensationPolicyRules.Add(new CompensationPolicyRule
            {
                Id = Guid.NewGuid(),
                Name = "پایه ثابت نسخه",
                RuleType = CompensationRuleTypes.BaseSalaryByPosition,
                CalculationMode = CompensationCalculationModes.FixedAmount,
                ElementCode = CompensationElementCodes.BaseSalary,
                ElementTitle = "حقوق پایه",
                Amount = 40_000_000m,
                Multiplier = 1m,
                Priority = 10,
                IsActive = true,
                EffectiveFrom = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                CreatedAt = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync();
    }

    private async Task<AssessmentAppealDto> SubmitAndAssignAsync(World world, string reason)
    {
        SignInHr();
        var appeal = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = world.EmployeeId,
            AttemptId = world.ManagerAttemptId,
            Reason = reason
        });
        await _governance.AssignReviewerAsync(appeal.Id, world.ReviewerId);
        return appeal;
    }

    private async Task StampExcludedReasonAsync(Guid aggregateId, string reason)
    {
        await using var db = _store.Open();
        var aggregate = await db.EvaluationAggregates.SingleAsync(item => item.Id == aggregateId);
        var document = EvaluationAggregationBreakdown.Read(aggregate.BreakdownJson)
            ?? new EvaluationAggregationBreakdownDocument();
        document.ExcludedReason = reason;
        aggregate.BreakdownJson = EvaluationAggregationBreakdown.Write(document);
        await db.SaveChangesAsync();
    }

    private async Task<double?> ReadAttemptScoreAsync(Guid attemptId)
    {
        await using var db = _store.Open();
        return await db.AssessmentAttempts.Where(item => item.AttemptId == attemptId).Select(item => item.TotalScore).SingleAsync();
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var seq = ++_seq;
        var emp = SqlitePersonnelStore.NewEmployee($"340000{seq:D4}", $"appeal-ver-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task SeedAppealReviewerAccountAsync(Guid reviewerId)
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

        var roleId = await db.Roles.Where(item => item.Name == AppRoles.Hr).Select(item => item.RoleId).SingleAsync();
        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = "appeal-ver-reviewer-" + (++_seq),
            DisplayName = "بازبین نسخه",
            EmployeeId = reviewerId,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedAssessmentAsync(string code, string axis)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = code,
            Title = code,
            Category = "عملکرد",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            EvaluationAxis = axis,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private async Task<Guid> SeedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        double totalScore,
        Guid? cycleId,
        string evaluationType,
        Guid? evaluatorId)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            EvaluatorEmployeeId = evaluatorId,
            Status = "Completed",
            StartedAt = new DateTime(2026, 6, 1),
            SubmittedAt = new DateTime(2026, 6, 15, 12, 0, 0),
            TotalScore = totalScore,
            EvaluationCycleId = cycleId,
            EvaluationType = evaluationType,
            AttemptNumber = 1
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task<Guid> SeedCycleAsync(string code)
    {
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = code,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2027, 3, 20),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "appeal-ver-test"
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private async Task<Guid> PublishPolicyAsync(string code)
    {
        var draft = AggregationPolicyDraft.CreateStartingDraft(code, code);
        draft.MinPeerCount = 3;
        draft.ConfirmLowPeerCount = false;
        return (await _policies.PublishVersionAsync(draft)).VersionId;
    }

    private async Task SeedSnapshotAsync(Guid cycleId, Guid employeeId)
    {
        await using var db = _store.Open();
        var profile = new JobProfileVersion
        {
            Id = Guid.NewGuid(),
            JobProfileId = Guid.NewGuid(),
            VersionNumber = 1,
            Code = "JP-" + (++_seq),
            Title = "شغل",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 1,
            PublishedAt = DateTime.UtcNow,
            PublishedBy = "test"
        };
        db.JobProfiles.Add(new JobProfile
        {
            Id = profile.JobProfileId,
            Code = profile.Code,
            Title = profile.Title,
            JobFamily = profile.JobFamily,
            CareerTrack = profile.CareerTrack,
            Level = profile.Level,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.JobProfileVersions.Add(profile);
        var snapshot = new EvaluationCycleSnapshot
        {
            Id = Guid.NewGuid(),
            EvaluationCycleId = cycleId,
            TakenAt = DateTime.UtcNow,
            TakenBy = "test"
        };
        db.EvaluationCycleSnapshots.Add(snapshot);
        db.EvaluationCycleEmployeeSnapshots.Add(new EvaluationCycleEmployeeSnapshot
        {
            Id = Guid.NewGuid(),
            CycleSnapshotId = snapshot.Id,
            EmployeeId = employeeId,
            JobProfileVersionId = profile.Id
        });
        await db.SaveChangesAsync();
    }

    private async Task InsertAggregateAsync(
        Guid employeeId,
        Guid cycleId,
        Guid policyVersionId,
        double? score,
        string status)
    {
        await using var db = _store.Open();
        db.EvaluationAggregates.Add(new EvaluationAggregate
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            EvaluationCycleId = cycleId,
            PolicyVersionId = policyVersionId,
            Score = score,
            Status = status,
            ComputedAt = DateTime.UtcNow,
            ComputedBy = "appeal-ver-test"
        });
        await db.SaveChangesAsync();
    }

    private static void SignInHr() => SignIn(AppRoles.Hr);

    private static void SignIn(string role, Guid? employeeId = null)
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "appeal-ver-" + role,
            DisplayName = "نسخه نتیجه",
            Roles = new[] { role },
            EmployeeId = employeeId
        });
    }

    private sealed record World(
        Guid CycleId,
        Guid EmployeeId,
        Guid ManagerId,
        Guid ReviewerId,
        Guid ManagerAttemptId,
        Guid PublishedId,
        double PublishedScore,
        Guid ManagerAssessmentId);

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Entries { get; } = new();

        public EncryptedLoggingStatus GetStatus() => new() { Enabled = true, HasPublicKey = true, IsOperational = true };

        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);

        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void ReloadSettings()
        {
        }

        public void Dispose()
        {
        }
    }
}
