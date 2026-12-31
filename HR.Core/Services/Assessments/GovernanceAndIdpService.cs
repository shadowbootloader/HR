using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    public sealed class GovernanceAndIdpService
    {
        private readonly IDbContextFactory<PersonnelDbContext> _dbFactory;

        public GovernanceAndIdpService(IDbContextFactory<PersonnelDbContext> dbFactory)
        {
            _dbFactory = dbFactory ?? throw new ArgumentNullException(nameof(dbFactory));
        }

        public Task<AssessmentAppealDto> SubmitAppealAsync(
            SubmitAppealRequest request,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Assessments.Appeal", "Submit", "AssessmentAppeal", () => SubmitAppealCoreAsync(request, ct), request?.AttemptId.ToString());

        private async Task<AssessmentAppealDto> SubmitAppealCoreAsync(
            SubmitAppealRequest request,
            CancellationToken ct = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            RequireAppealView();
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireAppealView();

            if (request.EmployeeId == Guid.Empty)
                throw new ArgumentException("شناسه کارمند نامعتبر است.", nameof(request));
            if (request.AttemptId == Guid.Empty)
                throw new ArgumentException("شناسه آزمون انجام‌شده نامعتبر است.", nameof(request));
            if (EmployeeReadAccess.IsSelfScoped && AuthSession.Current?.EmployeeId != request.EmployeeId)
                throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);

            var reason = NormalizeRequired(request.Reason, "دلیل اعتراض", 1000);
            var evidenceSummary = NormalizeOptional(request.EvidenceSummary, 1000);

            var employee = await db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.EmployeeId == request.EmployeeId && !e.IsDeleted, ct)
                ?? throw new InvalidOperationException("کارمند مورد نظر یافت نشد.");

            var attempt = await db.AssessmentAttempts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.AttemptId == request.AttemptId, ct)
                ?? throw new InvalidOperationException("نتیجه آزمون مورد نظر یافت نشد.");

            if (!AssessmentAttemptResults.IsCompletedResultRow(attempt))
                throw new InvalidOperationException("نتیجه آزمون مورد نظر یافت نشد.");

            if (attempt.EmployeeId != request.EmployeeId)
                throw new InvalidOperationException("آزمون انتخاب‌شده متعلق به این کارمند نیست.");

            AppealWindow.EnsureOpen(await LoadCycleEndDateAsync(db, attempt.EvaluationCycleId, ct));

            var entity = new AssessmentAppeal
            {
                EmployeeId = request.EmployeeId,
                AttemptId = request.AttemptId,
                Reason = reason,
                EvidenceSummary = evidenceSummary,
                Status = AppealStatuses.Submitted,
                SubmittedAt = DateTime.UtcNow
            };

            await EvaluationCycleAggregationCoordinator.ExecuteForOptionalCycleAsync(
                db,
                attempt.EvaluationCycleId,
                async () =>
                {
                    RequireAppealView();
                    await EnsureCycleAcceptsNewAppealAsync(db, attempt.EvaluationCycleId, ct);
                    AppealWindow.EnsureOpen(await LoadCycleEndDateAsync(db, attempt.EvaluationCycleId, ct));
                    db.AssessmentAppeals.Add(entity);
                    await db.SaveChangesAsync(ct);
                });

            return MapAppeal(entity, FormatEmployeeName(employee), null, attempt.TotalScore, attempt);
        }

        public async Task<AssessmentAppealDto> AssignReviewerAsync(
            int appealId,
            Guid reviewerEmployeeId,
            CancellationToken ct = default,
            string? note = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (appealId <= 0)
                throw new ArgumentOutOfRangeException(nameof(appealId), "شناسه اعتراض نامعتبر است.");
            if (reviewerEmployeeId == Guid.Empty)
                throw new ArgumentException("شناسه بازبین نامعتبر است.", nameof(reviewerEmployeeId));

            var appeal = await db.AssessmentAppeals
                .Include(a => a.Employee)
                .Include(a => a.Attempt)
                .FirstOrDefaultAsync(a => a.Id == appealId, ct)
                ?? throw new InvalidOperationException("درخواست اعتراض یافت نشد.");

            if (AppealStatuses.IsResolved(appeal.Status))
                throw new InvalidOperationException("اعتراضی که قبلاً تعیین تکلیف شده قابل ارجاع مجدد نیست.");

            if (!AssessmentAttemptResults.IsCompletedResultRow(appeal.Attempt))
                throw new InvalidOperationException("نتیجه آزمون مورد نظر یافت نشد.");

            var reviewer = await db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.EmployeeId == reviewerEmployeeId && !e.IsDeleted, ct)
                ?? throw new InvalidOperationException("کارمند بازبین یافت نشد.");

            var scorerUnknown = IsOriginalScorerUnknown(appeal.Attempt);
            var oldStatus = appeal.Status;
            var selfReview = await EnsureAppealActorAllowedAsync(db, appeal, note);
            var namingSelf = AuthSession.Current?.EmployeeId == reviewerEmployeeId;

            if (!scorerUnknown && IsOriginalScorer(appeal.Attempt, reviewerEmployeeId) && !(selfReview.Allowed && namingSelf))
            {
                throw new InvalidOperationException("ارزیاب اصلی آزمون نمی‌تواند به‌عنوان بازبین مستقل اعتراض تعیین شود.");
            }

            if (appeal.EmployeeId == reviewerEmployeeId && !(selfReview.Allowed && namingSelf))
                throw new InvalidOperationException("کارمند معترض نمی‌تواند بازبین پرونده خودش باشد.");

            if (selfReview.Allowed)
                appeal.ReviewNotes = CombineReviewNotes(appeal.ReviewNotes, note);

            appeal.ReviewerEmployeeId = reviewerEmployeeId;
            appeal.Status = AppealStatuses.UnderReview;

            await EvaluationCycleAggregationCoordinator.ExecuteForOptionalCycleAsync(
                db,
                appeal.Attempt.EvaluationCycleId,
                () => db.SaveChangesAsync(ct));
            string? auditWarning = null;
            if (selfReview.Allowed)
            {
                var confirmed = await ConfirmAppealSelfReviewAuditAsync(
                    appeal, oldStatus, appeal.Status, note!, selfReview.Reason, scorerUnknown);
                if (!confirmed)
                {
                    auditWarning = AppealSelfReviewAssignAuditWarning;
                    WriteAppealSelfReviewAuditFailure(appeal, "Assign");
                }
            }
            if (scorerUnknown)
                WriteUnknownScorerAudit(appeal, oldStatus, appeal.Status, "Assign");

            return MapAppeal(
                appeal,
                FormatEmployeeName(appeal.Employee),
                FormatEmployeeName(reviewer),
                appeal.Attempt.TotalScore,
                appeal.Attempt,
                auditWarning);
        }

        public Task<AssessmentAppealDto> ResolveAppealAsync(
            ResolveAppealRequest request,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Assessments.Appeal", "Resolve", "AssessmentAppeal", () => ResolveAppealCoreAsync(request, ct), request?.AppealId.ToString());

        private async Task<AssessmentAppealDto> ResolveAppealCoreAsync(
            ResolveAppealRequest request,
            CancellationToken ct = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (request.AppealId <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "شناسه اعتراض نامعتبر است.");

            var targetStatus = AppealStatuses.Normalize(request.Status);
            if (!AppealStatuses.IsResolutionStatus(targetStatus))
                throw new InvalidOperationException("وضعیت نهایی اعتراض باید یکی از مقادیر Upheld، Adjusted یا Rejected باشد.");

            var reviewNotes = NormalizeRequired(request.ReviewNotes, "توضیحات بازبینی", 1000);
            var resolutionDecision = NormalizeOptional(request.ResolutionDecision, 500) ?? targetStatus;

            var appeal = await db.AssessmentAppeals
                .Include(a => a.Employee)
                .Include(a => a.ReviewerEmployee)
                .Include(a => a.Attempt)
                .FirstOrDefaultAsync(a => a.Id == request.AppealId, ct)
                ?? throw new InvalidOperationException("درخواست اعتراض یافت نشد.");

            if (AppealStatuses.IsResolved(appeal.Status))
                throw new InvalidOperationException("این درخواست اعتراض قبلاً تعیین تکلیف شده است.");

            if (!AssessmentAttemptResults.IsCompletedResultRow(appeal.Attempt))
                throw new InvalidOperationException("نتیجه آزمون مورد نظر یافت نشد.");

            var scorerUnknown = IsOriginalScorerUnknown(appeal.Attempt);
            var oldStatus = appeal.Status;
            var selfReview = await EnsureAppealActorAllowedAsync(db, appeal, reviewNotes);
            reviewNotes = CombineReviewNotes(appeal.ReviewNotes, reviewNotes) ?? reviewNotes;

            var now = DateTime.UtcNow;
            AppealResultCorrection? resolvedCorrection = null;

            if (string.Equals(targetStatus, AppealStatuses.Adjusted, StringComparison.Ordinal))
            {
                if (!request.NewScore.HasValue || request.NewScore.Value < 0m)
                    throw new InvalidOperationException("برای تعدیل نمره در نتیجه اعتراض، مقدار معتبر نمره جدید الزامی است.");

                var auditReason = NormalizeOptional(request.AdjustmentReason, 1000) ?? reviewNotes;
                var approvedBy = NormalizeOptional(request.ApprovedBy, 100) ?? AuthSession.ActorName;
                var newScore = Math.Round(request.NewScore.Value, 2, MidpointRounding.AwayFromZero);

                AppealResultCorrection correction;
                if (appeal.Attempt.EvaluationCycleId is Guid cycleId)
                {
                    correction = await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, cycleId, async () =>
                    {
                        if (AppealStatuses.IsResolved(appeal.Status))
                            throw new InvalidOperationException("این درخواست اعتراض قبلاً تعیین تکلیف شده است.");

                        appeal.Status = AppealStatuses.Adjusted;
                        appeal.ReviewNotes = reviewNotes;
                        appeal.ResolutionDecision = resolutionDecision;
                        appeal.ResolvedAt = now;

                        var applied = await AppealResultVersioning.ApplyAsync(
                            db,
                            appeal.Attempt,
                            appeal,
                            newScore,
                            auditReason,
                            approvedBy,
                            now,
                            ct);
                        await db.SaveChangesAsync(ct);
                        return applied;
                    });
                }
                else
                {
                    await using var tx = await db.Database.BeginTransactionAsync(ct);

                    appeal.Status = AppealStatuses.Adjusted;
                    appeal.ReviewNotes = reviewNotes;
                    appeal.ResolutionDecision = resolutionDecision;
                    appeal.ResolvedAt = now;

                    correction = await AppealResultVersioning.ApplyAsync(
                        db,
                        appeal.Attempt,
                        appeal,
                        newScore,
                        auditReason,
                        approvedBy,
                        now,
                        ct);

                    await db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                }

                AppealResultVersioning.WriteVersionedAudit(
                    "Assessments.Appeal",
                    "Resolve",
                    "AssessmentAppeal",
                    appeal.Id.ToString(),
                    correction);
                resolvedCorrection = correction;
            }
            else
            {
                appeal.Status = targetStatus;
                appeal.ReviewNotes = reviewNotes;
                appeal.ResolutionDecision = resolutionDecision;
                appeal.ResolvedAt = now;

                await EvaluationCycleAggregationCoordinator.ExecuteForOptionalCycleAsync(
                    db,
                    appeal.Attempt.EvaluationCycleId,
                    () => db.SaveChangesAsync(ct));
            }

            string? auditWarning = null;
            if (selfReview.Allowed)
            {
                var confirmed = await ConfirmAppealSelfReviewAuditAsync(
                    appeal, oldStatus, appeal.Status, request.ReviewNotes!.Trim(), selfReview.Reason, scorerUnknown);
                if (!confirmed)
                {
                    auditWarning = AppealSelfReviewDecideAuditWarning;
                    WriteAppealSelfReviewAuditFailure(appeal, "Resolve");
                }
            }
            if (scorerUnknown)
                WriteUnknownScorerAudit(appeal, oldStatus, appeal.Status, "Resolve");

            return MapAppeal(
                appeal,
                FormatEmployeeName(appeal.Employee),
                appeal.ReviewerEmployee == null ? null : FormatEmployeeName(appeal.ReviewerEmployee),
                appeal.Attempt.TotalScore,
                appeal.Attempt,
                auditWarning,
                resolvedCorrection);
        }

        public Task<ScoreAdjustmentAuditDto> RecordCalibrationAdjustmentAsync(
            CalibrationAdjustmentRequest request,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.Calibration",
                "Adjust",
                "ScoreAdjustmentAudit",
                () => RecordCalibrationAdjustmentCoreAsync(request, ct),
                request?.AttemptId.ToString());

        private async Task<ScoreAdjustmentAuditDto> RecordCalibrationAdjustmentCoreAsync(
            CalibrationAdjustmentRequest request,
            CancellationToken ct = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (request.AttemptId == Guid.Empty)
                throw new ArgumentException("شناسه آزمون نامعتبر است.", nameof(request));
            if (request.NewScore < 0m)
                throw new ArgumentOutOfRangeException(nameof(request), "نمره جدید نمی‌تواند منفی باشد.");

            var reason = NormalizeRequired(request.Reason, "دلیل کالیبراسیون", 1000);
            var approvedBy = NormalizeRequired(request.ApprovedBy, "تاییدکننده کالیبراسیون", 100);

            var attempt = await db.AssessmentAttempts
                .FirstOrDefaultAsync(a => a.AttemptId == request.AttemptId, ct)
                ?? throw new InvalidOperationException("نتیجه آزمون مورد نظر یافت نشد.");

            if (!AssessmentAttemptResults.IsCompletedResultRow(attempt))
                throw new InvalidOperationException("نتیجه آزمون مورد نظر یافت نشد.");

            await EnsureCalibrationCycleOpenAsync(db, attempt.EvaluationCycleId, ct);

            var newScore = Math.Round(request.NewScore, 2, MidpointRounding.AwayFromZero);
            var now = DateTime.UtcNow;
            AppealResultCorrection correction;
            ScoreAdjustmentAudit audit;

            if (attempt.EvaluationCycleId is Guid cycleId)
            {
                correction = await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, cycleId, async () =>
                {
                    var applied = await AppealResultVersioning.ApplyAsync(
                        db,
                        attempt,
                        appeal: null,
                        newScore,
                        reason,
                        approvedBy,
                        now,
                        ct);
                    await db.SaveChangesAsync(ct);
                    return applied;
                });
            }
            else
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                correction = await AppealResultVersioning.ApplyAsync(
                    db,
                    attempt,
                    appeal: null,
                    newScore,
                    reason,
                    approvedBy,
                    now,
                    ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }

            AppealResultVersioning.WriteVersionedAudit(
                "Assessments.Calibration",
                "Adjust",
                "ScoreAdjustmentAudit",
                attempt.AttemptId.ToString(),
                correction);
            audit = await db.ScoreAdjustmentAudits
                .Where(item => item.AttemptId == attempt.AttemptId && item.IsCalibrationAdjustment)
                .OrderByDescending(item => item.Id)
                .FirstAsync(ct);
            return MapAudit(audit, correction);
        }

        public async Task<IReadOnlyList<AssessmentAppealDto>> ListAppealsAsync(
            Guid? employeeId = null,
            string? status = null,
            Guid? attemptId = null,
            CancellationToken ct = default)
        {
            RequireAppealView();
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireAppealView();

            if (EmployeeReadAccess.IsSelfScoped)
            {
                var selfEmployeeId = AuthSession.Current?.EmployeeId;
                if (!selfEmployeeId.HasValue)
                    return Array.Empty<AssessmentAppealDto>();
                if (employeeId.HasValue && employeeId.Value != selfEmployeeId.Value)
                    throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);
                employeeId = selfEmployeeId.Value;
            }

            IQueryable<AssessmentAppeal> query = db.AssessmentAppeals
                .AsNoTracking()
                .Include(a => a.Employee)
                .Include(a => a.ReviewerEmployee)
                .Include(a => a.Attempt);

            if (employeeId.HasValue)
                query = query.Where(a => a.EmployeeId == employeeId.Value);

            if (attemptId.HasValue)
                query = query.Where(a => a.AttemptId == attemptId.Value);

            if (!string.IsNullOrWhiteSpace(status))
            {
                var normalizedStatus = AppealStatuses.Normalize(status);
                if (!AppealStatuses.IsDefined(normalizedStatus))
                    throw new InvalidOperationException("وضعیت فیلتر اعتراض نامعتبر است.");
                query = query.Where(a => a.Status == normalizedStatus);
            }

            var items = await query
                .OrderByDescending(a => a.SubmittedAt)
                .ThenByDescending(a => a.Id)
                .ToListAsync(ct);

            var corrections = await AppealResultVersioning.LoadIndexAsync(
                db,
                items.Select(item => item.AttemptId).Distinct().ToList(),
                ct);

            return items
                .Select(a =>
                {
                    corrections.TryGetForAppeal(a.Id, out var correction);
                    return MapAppeal(
                        a,
                        FormatEmployeeName(a.Employee),
                        a.ReviewerEmployee == null ? null : FormatEmployeeName(a.ReviewerEmployee),
                        a.Attempt.TotalScore,
                        a.Attempt,
                        correction: correction);
                })
                .ToList();
        }

        public async Task<IReadOnlyList<ScoreAdjustmentAuditDto>> ListScoreAuditHistoryAsync(
            Guid? attemptId = null,
            int? appealId = null,
            bool? isCalibrationOnly = null,
            CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            IQueryable<ScoreAdjustmentAudit> query = db.ScoreAdjustmentAudits.AsNoTracking();

            if (EmployeeReadAccess.IsSelfScoped)
            {
                var selfEmployeeId = AuthSession.Current?.EmployeeId;
                if (!selfEmployeeId.HasValue)
                    return Array.Empty<ScoreAdjustmentAuditDto>();
                query = query.Where(a => a.Attempt.EmployeeId == selfEmployeeId.Value);
            }

            if (attemptId.HasValue)
                query = query.Where(a => a.AttemptId == attemptId.Value);

            if (appealId.HasValue)
                query = query.Where(a => a.AppealId == appealId.Value);

            if (isCalibrationOnly.HasValue)
                query = query.Where(a => a.IsCalibrationAdjustment == isCalibrationOnly.Value);

            var rows = await query
                .OrderByDescending(a => a.ChangedAt)
                .ThenByDescending(a => a.Id)
                .ToListAsync(ct);

            var corrections = await AppealResultVersioning.LoadIndexAsync(
                db,
                rows.Select(item => item.AttemptId).Distinct().ToList(),
                ct);

            return rows.Select(row =>
            {
                AppealResultCorrection? correction = null;
                if (row.AppealId is int matchedAppealId
                    && corrections.TryGetForAppeal(matchedAppealId, out var appealCorrection))
                {
                    correction = appealCorrection;
                }
                else if (row.IsCalibrationAdjustment
                    && corrections.TryGetForCalibration(row.AttemptId, row.ChangedAt, out var calibrationCorrection))
                {
                    correction = calibrationCorrection;
                }

                return MapAudit(row, correction);
            }).ToList();
        }

        public async Task<IndividualDevelopmentPlanDto> CreateIdpAsync(
            CreateIdpRequest request,
            CancellationToken ct = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (request.EmployeeId == Guid.Empty)
                throw new ArgumentException("شناسه کارمند نامعتبر است.", nameof(request));

            var targetRoleTitle = NormalizeRequired(request.TargetRoleTitle, "عنوان نقش هدف", 150);

            var careerTrack = NormalizeCareerTrack(request.TargetCareerTrack);
            if (!CareerTracks.IsDefined(careerTrack))
                throw new InvalidOperationException("مسیر شغلی هدف نامعتبر است.");

            var readinessLevel = ReadinessLevels.Normalize(request.ReadinessLevel);
            if (!ReadinessLevels.IsDefined(readinessLevel))
                throw new InvalidOperationException("سطح آمادگی نامعتبر است.");

            var status = string.IsNullOrWhiteSpace(request.Status)
                ? IdpStatuses.Draft
                : IdpStatuses.Normalize(request.Status);
            if (!IdpStatuses.IsDefined(status))
                throw new InvalidOperationException("وضعیت برنامه توسعه فردی نامعتبر است.");

            var employee = await db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.EmployeeId == request.EmployeeId && !e.IsDeleted, ct)
                ?? throw new InvalidOperationException("کارمند مورد نظر یافت نشد.");

            EmployeeReadAccess.RequireEmployeeRecord(employee.EmployeeId);

            string? cycleTitle = null;
            if (request.EvaluationCycleId.HasValue)
            {
                var cycle = await db.EvaluationCycles
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == request.EvaluationCycleId.Value, ct)
                    ?? throw new InvalidOperationException("دوره ارزیابی انتخاب‌شده یافت نشد.");
                cycleTitle = cycle.Title;
            }

            var entity = new IndividualDevelopmentPlan
            {
                EmployeeId = request.EmployeeId,
                EvaluationCycleId = request.EvaluationCycleId,
                TargetRoleTitle = targetRoleTitle,
                TargetCareerTrack = careerTrack,
                ReadinessLevel = readinessLevel,
                Status = status,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = NormalizeActor(AuthSession.ActorName),
                NextReviewDate = request.NextReviewDate
            };

            db.IndividualDevelopmentPlans.Add(entity);
            await db.SaveChangesAsync(ct);

            return MapPlan(entity, FormatEmployeeName(employee), cycleTitle, Array.Empty<IdpActionItemDto>());
        }

        public async Task<IndividualDevelopmentPlanDto> UpdateReadinessAsync(
            UpdateReadinessRequest request,
            CancellationToken ct = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (request.PlanId <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "شناسه برنامه توسعه فردی نامعتبر است.");

            var readinessLevel = ReadinessLevels.Normalize(request.ReadinessLevel);
            if (!ReadinessLevels.IsDefined(readinessLevel))
                throw new InvalidOperationException("سطح آمادگی نامعتبر است.");

            string? normalizedStatus = null;
            if (!string.IsNullOrWhiteSpace(request.Status))
            {
                normalizedStatus = IdpStatuses.Normalize(request.Status);
                if (!IdpStatuses.IsDefined(normalizedStatus))
                    throw new InvalidOperationException("وضعیت برنامه توسعه فردی نامعتبر است.");
            }

            var plan = await db.IndividualDevelopmentPlans
                .Include(p => p.Employee)
                .Include(p => p.EvaluationCycle)
                .Include(p => p.ActionItems)
                    .ThenInclude(i => i.Competency)
                .FirstOrDefaultAsync(p => p.Id == request.PlanId, ct)
                ?? throw new InvalidOperationException("برنامه توسعه فردی یافت نشد.");

            EmployeeReadAccess.RequireEmployeeRecord(plan.EmployeeId);

            plan.ReadinessLevel = readinessLevel;
            if (normalizedStatus != null)
                plan.Status = normalizedStatus;
            if (request.NextReviewDate.HasValue)
                plan.NextReviewDate = request.NextReviewDate.Value;

            await db.SaveChangesAsync(ct);

            var actionDtos = plan.ActionItems
                .OrderBy(i => i.Id)
                .Select(i => MapActionItem(i, i.Competency?.Code, i.Competency?.Title))
                .ToList();

            return MapPlan(plan, FormatEmployeeName(plan.Employee), plan.EvaluationCycle?.Title, actionDtos);
        }

        public async Task<IndividualDevelopmentPlanDto> UpdateIdpAsync(
            UpdateIdpRequest request,
            CancellationToken ct = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (request.PlanId <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "شناسه برنامه توسعه فردی نامعتبر است.");

            var targetRoleTitle = NormalizeRequired(request.TargetRoleTitle, "عنوان نقش هدف", 150);
            var careerTrack = NormalizeCareerTrack(request.TargetCareerTrack);
            if (!CareerTracks.IsDefined(careerTrack))
                throw new InvalidOperationException("مسیر شغلی هدف نامعتبر است.");

            var readinessLevel = ReadinessLevels.Normalize(request.ReadinessLevel);
            if (!ReadinessLevels.IsDefined(readinessLevel))
                throw new InvalidOperationException("سطح آمادگی نامعتبر است.");

            string? normalizedStatus = null;
            if (!string.IsNullOrWhiteSpace(request.Status))
            {
                normalizedStatus = IdpStatuses.Normalize(request.Status);
                if (!IdpStatuses.IsDefined(normalizedStatus))
                    throw new InvalidOperationException("وضعیت برنامه توسعه فردی نامعتبر است.");
            }

            var plan = await db.IndividualDevelopmentPlans
                .Include(p => p.Employee)
                .Include(p => p.EvaluationCycle)
                .Include(p => p.ActionItems)
                    .ThenInclude(i => i.Competency)
                .FirstOrDefaultAsync(p => p.Id == request.PlanId, ct)
                ?? throw new InvalidOperationException("برنامه توسعه فردی یافت نشد.");

            EmployeeReadAccess.RequireEmployeeRecord(plan.EmployeeId);

            string? cycleTitle = plan.EvaluationCycle?.Title;
            if (request.EvaluationCycleId.HasValue)
            {
                var cycle = await db.EvaluationCycles
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == request.EvaluationCycleId.Value, ct)
                    ?? throw new InvalidOperationException("دوره ارزیابی انتخاب‌شده یافت نشد.");
                plan.EvaluationCycleId = cycle.Id;
                cycleTitle = cycle.Title;
            }
            else
            {
                plan.EvaluationCycleId = null;
                cycleTitle = null;
            }

            plan.TargetRoleTitle = targetRoleTitle;
            plan.TargetCareerTrack = careerTrack;
            plan.ReadinessLevel = readinessLevel;
            if (normalizedStatus != null)
                plan.Status = normalizedStatus;
            plan.NextReviewDate = request.NextReviewDate;

            await db.SaveChangesAsync(ct);

            var actionDtos = plan.ActionItems
                .OrderBy(i => i.Id)
                .Select(i => MapActionItem(i, i.Competency?.Code, i.Competency?.Title))
                .ToList();

            return MapPlan(plan, FormatEmployeeName(plan.Employee), cycleTitle, actionDtos);
        }

        public async Task<IdpActionItemDto> AddOrUpdateActionItemAsync(
            IdpActionItemInput input,
            CancellationToken ct = default)
        {
            if (input == null)
                throw new ArgumentNullException(nameof(input));

            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (input.PlanId <= 0)
                throw new ArgumentOutOfRangeException(nameof(input), "شناسه برنامه توسعه فردی نامعتبر است.");
            if (input.CurrentLevel < 1 || input.CurrentLevel > 5)
                throw new ArgumentOutOfRangeException(nameof(input), "سطح فعلی شایستگی باید بین ۱ تا ۵ باشد.");
            if (input.TargetLevel < 1 || input.TargetLevel > 5)
                throw new ArgumentOutOfRangeException(nameof(input), "سطح هدف شایستگی باید بین ۱ تا ۵ باشد.");

            var actionType = IdpActionTypes.Normalize(input.ActionType);
            if (!IdpActionTypes.IsDefined(actionType))
                throw new InvalidOperationException("نوع اقدام توسعه‌ای نامعتبر است.");

            var status = string.IsNullOrWhiteSpace(input.Status)
                ? IdpActionStatuses.Planned
                : IdpActionStatuses.Normalize(input.Status);
            if (!IdpActionStatuses.IsDefined(status))
                throw new InvalidOperationException("وضعیت اقدام توسعه‌ای نامعتبر است.");

            var description = NormalizeRequired(input.Description, "شرح اقدام توسعه‌ای", 1000);
            var ownerName = NormalizeOptional(input.OwnerName, 100);
            var successCriteria = NormalizeOptional(input.SuccessCriteria, 500);
            var effectivenessNote = NormalizeOptional(input.EffectivenessNote, 1000);

            IndividualDevelopmentPlan plan;
            IdpActionItem? existingItem = null;
            if (input.Id <= 0)
            {
                plan = await db.IndividualDevelopmentPlans
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == input.PlanId, ct)
                    ?? throw new InvalidOperationException("برنامه توسعه فردی یافت نشد.");
            }
            else
            {
                existingItem = await db.IdpActionItems
                    .FirstOrDefaultAsync(i => i.Id == input.Id && i.PlanId == input.PlanId, ct)
                    ?? throw new InvalidOperationException("اقدام توسعه‌ای مورد نظر در این برنامه یافت نشد.");

                plan = await db.IndividualDevelopmentPlans
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == existingItem.PlanId, ct)
                    ?? throw new InvalidOperationException("برنامه توسعه فردی یافت نشد.");
            }

            EmployeeReadAccess.RequireEmployeeRecord(plan.EmployeeId);

            Competency? competency = null;
            if (input.CompetencyId.HasValue)
            {
                competency = await db.Competencies
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == input.CompetencyId.Value, ct)
                    ?? throw new InvalidOperationException("شایستگی انتخاب‌شده یافت نشد.");
            }

            IdpActionItem entity;
            if (existingItem == null)
            {
                entity = new IdpActionItem
                {
                    PlanId = input.PlanId,
                    CompetencyId = input.CompetencyId,
                    CurrentLevel = input.CurrentLevel,
                    TargetLevel = input.TargetLevel,
                    ActionType = actionType,
                    Description = description,
                    OwnerName = ownerName,
                    DueDate = input.DueDate,
                    SuccessCriteria = successCriteria,
                    Status = status,
                    EffectivenessNote = effectivenessNote
                };
                db.IdpActionItems.Add(entity);
            }
            else
            {
                entity = existingItem;
                entity.CompetencyId = input.CompetencyId;
                entity.CurrentLevel = input.CurrentLevel;
                entity.TargetLevel = input.TargetLevel;
                entity.ActionType = actionType;
                entity.Description = description;
                entity.OwnerName = ownerName;
                entity.DueDate = input.DueDate;
                entity.SuccessCriteria = successCriteria;
                entity.Status = status;
                entity.EffectivenessNote = effectivenessNote;
            }

            await db.SaveChangesAsync(ct);

            return MapActionItem(entity, competency?.Code, competency?.Title);
        }

        public const string PlanEmployeeMismatchMessage = "برنامه توسعه فردی متعلق به این کارمند نیست.";
        public const string GapCompetencyRequiredMessage = "شایستگی شکاف برای اقدام توسعه‌ای الزامی است.";

        public async Task<IdpActionFromGapResult> AddOrUpdateActionItemFromGapAsync(
            IdpActionItemInput input,
            CancellationToken ct = default)
        {
            if (input == null)
                throw new ArgumentNullException(nameof(input));

            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);

            if (input.PlanId <= 0)
                throw new ArgumentOutOfRangeException(nameof(input), "شناسه برنامه توسعه فردی نامعتبر است.");
            if (!input.EmployeeId.HasValue || input.EmployeeId.Value == Guid.Empty)
                throw new ArgumentException("شناسه کارمند نامعتبر است.", nameof(input));
            if (!input.CompetencyId.HasValue || input.CompetencyId.Value == Guid.Empty)
                throw new InvalidOperationException(GapCompetencyRequiredMessage);
            if (input.CurrentLevel < 1 || input.CurrentLevel > 5)
                throw new ArgumentOutOfRangeException(nameof(input), "سطح فعلی شایستگی باید بین ۱ تا ۵ باشد.");
            if (input.TargetLevel < 1 || input.TargetLevel > 5)
                throw new ArgumentOutOfRangeException(nameof(input), "سطح هدف شایستگی باید بین ۱ تا ۵ باشد.");

            EmployeeReadAccess.RequireEmployeeRecord(input.EmployeeId.Value);

            var actionType = IdpActionTypes.Normalize(input.ActionType);
            if (!IdpActionTypes.IsDefined(actionType))
                throw new InvalidOperationException("نوع اقدام توسعه‌ای نامعتبر است.");

            var status = string.IsNullOrWhiteSpace(input.Status)
                ? IdpActionStatuses.Planned
                : IdpActionStatuses.Normalize(input.Status);
            if (!IdpActionStatuses.IsDefined(status))
                throw new InvalidOperationException("وضعیت اقدام توسعه‌ای نامعتبر است.");

            var description = NormalizeRequired(input.Description, "شرح اقدام توسعه‌ای", 1000);
            var ownerName = NormalizeOptional(input.OwnerName, 100);
            var successCriteria = NormalizeOptional(input.SuccessCriteria, 500);
            var effectivenessNote = NormalizeOptional(input.EffectivenessNote, 1000);

            await using var transaction = await db.Database.BeginTransactionAsync(ct);

            var plan = await db.IndividualDevelopmentPlans
                .FirstOrDefaultAsync(p => p.Id == input.PlanId, ct)
                ?? throw new InvalidOperationException("برنامه توسعه فردی یافت نشد.");
            if (plan.EmployeeId != input.EmployeeId.Value)
                throw new InvalidOperationException(PlanEmployeeMismatchMessage);

            EmployeeReadAccess.RequireEmployeeRecord(plan.EmployeeId);

            var competency = await db.Competencies
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == input.CompetencyId.Value, ct)
                ?? throw new InvalidOperationException("شایستگی انتخاب‌شده یافت نشد.");

            var duplicate = await FindOpenDuplicateActionAsync(
                db,
                plan.EmployeeId,
                competency.Id,
                input.Id,
                ct);
            if (duplicate != null && !input.ConfirmDuplicate)
            {
                await transaction.RollbackAsync(ct);
                return new IdpActionFromGapResult
                {
                    DuplicateWarning = true,
                    ExistingAction = MapActionItem(duplicate, duplicate.Competency?.Code, duplicate.Competency?.Title),
                    DuplicateWarningMessage = BuildDuplicateWarningMessage(duplicate)
                };
            }

            IdpActionItem entity;
            if (input.Id <= 0)
            {
                entity = new IdpActionItem
                {
                    PlanId = input.PlanId,
                    CompetencyId = input.CompetencyId,
                    CurrentLevel = input.CurrentLevel,
                    TargetLevel = input.TargetLevel,
                    ActionType = actionType,
                    Description = description,
                    OwnerName = ownerName,
                    DueDate = input.DueDate,
                    SuccessCriteria = successCriteria,
                    Status = status,
                    EffectivenessNote = effectivenessNote
                };
                db.IdpActionItems.Add(entity);
            }
            else
            {
                entity = await db.IdpActionItems
                    .FirstOrDefaultAsync(i => i.Id == input.Id && i.PlanId == input.PlanId, ct)
                    ?? throw new InvalidOperationException("اقدام توسعه‌ای مورد نظر در این برنامه یافت نشد.");

                entity.CompetencyId = input.CompetencyId;
                entity.CurrentLevel = input.CurrentLevel;
                entity.TargetLevel = input.TargetLevel;
                entity.ActionType = actionType;
                entity.Description = description;
                entity.OwnerName = ownerName;
                entity.DueDate = input.DueDate;
                entity.SuccessCriteria = successCriteria;
                entity.Status = status;
                entity.EffectivenessNote = effectivenessNote;
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return new IdpActionFromGapResult
            {
                Saved = MapActionItem(entity, competency.Code, competency.Title)
            };
        }

        private static async Task<IdpActionItem?> FindOpenDuplicateActionAsync(
            PersonnelDbContext db,
            Guid employeeId,
            Guid competencyId,
            int excludeActionId,
            CancellationToken ct)
        {
            return await db.IdpActionItems
                .Include(item => item.Plan)
                .Include(item => item.Competency)
                .Where(item => item.Plan.EmployeeId == employeeId
                    && item.CompetencyId == competencyId
                    && item.Id != excludeActionId
                    && (item.Status == IdpActionStatuses.Planned || item.Status == IdpActionStatuses.InProgress)
                    && (item.Plan.Status == IdpStatuses.Draft || item.Plan.Status == IdpStatuses.Active))
                .OrderBy(item => item.Id)
                .FirstOrDefaultAsync(ct);
        }

        private static string BuildDuplicateWarningMessage(IdpActionItem existing)
        {
            var name = string.IsNullOrWhiteSpace(existing.Description)
                ? (existing.Competency?.Title ?? "اقدام توسعه‌ای")
                : existing.Description.Trim();
            return "برای این شایستگی اقدام باز «" + name + "» وجود دارد. در صورت ادامه، اقدام دیگری ذخیره می‌شود.";
        }

        public async Task<IdpActionItemDto> CompleteActionItemAsync(
            int actionItemId,
            string? effectivenessNote = null,
            CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (actionItemId <= 0)
                throw new ArgumentOutOfRangeException(nameof(actionItemId), "شناسه اقدام توسعه‌ای نامعتبر است.");

            var entity = await db.IdpActionItems
                .Include(i => i.Competency)
                .Include(i => i.Plan)
                .FirstOrDefaultAsync(i => i.Id == actionItemId, ct)
                ?? throw new InvalidOperationException("اقدام توسعه‌ای مورد نظر یافت نشد.");

            EmployeeReadAccess.RequireEmployeeRecord(entity.Plan.EmployeeId);

            entity.Status = IdpActionStatuses.Completed;
            entity.EffectivenessNote = NormalizeOptional(effectivenessNote, 1000);

            await db.SaveChangesAsync(ct);

            return MapActionItem(entity, entity.Competency?.Code, entity.Competency?.Title);
        }

        public async Task<IReadOnlyList<IndividualDevelopmentPlanDto>> ListEmployeeIdpsAsync(
            Guid employeeId,
            CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (employeeId == Guid.Empty)
                throw new ArgumentException("شناسه کارمند نامعتبر است.", nameof(employeeId));
            if (EmployeeReadAccess.IsSelfScoped && AuthSession.Current?.EmployeeId != employeeId)
                throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);

            var plans = await db.IndividualDevelopmentPlans
                .AsNoTracking()
                .Include(p => p.Employee)
                .Include(p => p.EvaluationCycle)
                .Include(p => p.ActionItems)
                    .ThenInclude(i => i.Competency)
                .Where(p => p.EmployeeId == employeeId)
                .OrderByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.Id)
                .ToListAsync(ct);

            return plans
                .Select(plan => MapPlan(
                    plan,
                    FormatEmployeeName(plan.Employee),
                    plan.EvaluationCycle?.Title,
                    plan.ActionItems
                        .OrderBy(i => i.Id)
                        .Select(i => MapActionItem(i, i.Competency?.Code, i.Competency?.Title))
                        .ToList()))
                .ToList();
        }

        public async Task<IReadOnlyList<IndividualDevelopmentPlanDto>> ListIdpsAsync(
            Guid? employeeId = null,
            string? status = null,
            Guid? evaluationCycleId = null,
            CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (EmployeeReadAccess.IsSelfScoped)
            {
                var selfEmployeeId = AuthSession.Current?.EmployeeId;
                if (!selfEmployeeId.HasValue)
                    return Array.Empty<IndividualDevelopmentPlanDto>();
                if (employeeId.HasValue && employeeId.Value != selfEmployeeId.Value)
                    throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);
                employeeId = selfEmployeeId.Value;
            }

            IQueryable<IndividualDevelopmentPlan> query = db.IndividualDevelopmentPlans
                .AsNoTracking()
                .Include(p => p.Employee)
                .Include(p => p.EvaluationCycle)
                .Include(p => p.ActionItems)
                    .ThenInclude(i => i.Competency);

            if (employeeId.HasValue)
                query = query.Where(p => p.EmployeeId == employeeId.Value);

            if (evaluationCycleId.HasValue)
                query = query.Where(p => p.EvaluationCycleId == evaluationCycleId.Value);

            if (!string.IsNullOrWhiteSpace(status))
            {
                var normalizedStatus = IdpStatuses.Normalize(status);
                if (!IdpStatuses.IsDefined(normalizedStatus))
                    throw new InvalidOperationException("وضعیت برنامه توسعه فردی نامعتبر است.");
                query = query.Where(p => p.Status == normalizedStatus);
            }

            var plans = await query
                .OrderByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.Id)
                .ToListAsync(ct);

            return plans
                .Select(plan => MapPlan(
                    plan,
                    FormatEmployeeName(plan.Employee),
                    plan.EvaluationCycle?.Title,
                    plan.ActionItems
                        .OrderBy(i => i.Id)
                        .Select(i => MapActionItem(i, i.Competency?.Code, i.Competency?.Title))
                        .ToList()))
                .ToList();
        }

        private static AssessmentAppealDto MapAppeal(
            AssessmentAppeal entity,
            string employeeName,
            string? reviewerName,
            double? attemptTotalScore,
            AssessmentAttempt? attempt = null,
            string? auditWarning = null,
            AppealResultCorrection? correction = null)
        {
            var dto = new AssessmentAppealDto
            {
                Id = entity.Id,
                EmployeeId = entity.EmployeeId,
                EmployeeName = employeeName,
                AttemptId = entity.AttemptId,
                AttemptTotalScore = attemptTotalScore,
                Reason = entity.Reason,
                EvidenceSummary = entity.EvidenceSummary,
                Status = entity.Status,
                SubmittedAt = entity.SubmittedAt,
                ReviewerEmployeeId = entity.ReviewerEmployeeId,
                ReviewerEmployeeName = reviewerName,
                ReviewNotes = entity.ReviewNotes,
                ResolvedAt = entity.ResolvedAt,
                ResolutionDecision = entity.ResolutionDecision,
                OriginalScorerRecorded = attempt == null || !IsOriginalScorerUnknown(attempt),
                ScorerStatusLabel = attempt != null && IsOriginalScorerUnknown(attempt)
                    ? UnknownOriginalScorerLabel
                    : string.Empty,
                OriginalScorerEmployeeId = attempt == null
                    ? null
                    : ResolveOriginalScorerEmployeeId(attempt, out _),
                AssessorIdentityConfidential = false,
                AssessorIdentityLabel = string.Empty,
                AuditWarning = auditWarning,
                ResultAggregateId = correction?.ResultAggregateId,
                PreviousAggregateId = correction?.PreviousAggregateId,
                IsVersionedAggregateCorrection = correction?.IsVersionedAggregateCorrection == true
            };
            return HidePeerAssessorIfNeeded(dto, attempt);
        }

        private static AssessmentAppealDto HidePeerAssessorIfNeeded(AssessmentAppealDto dto, AssessmentAttempt? attempt)
        {
            if (attempt == null
                || !AssessmentAssessorRules.ShouldHidePeerAssessor(
                    attempt.EvaluationType, attempt.EmployeeId, dto.OriginalScorerEmployeeId))
            {
                return dto;
            }

            dto.OriginalScorerEmployeeId = null;
            dto.AssessorIdentityConfidential = true;
            dto.AssessorIdentityLabel = AssessmentAssessorRules.ConfidentialAssessorLabel;
            dto.ScorerStatusLabel = AssessmentAssessorRules.ConfidentialAssessorLabel;
            return dto;
        }

        private static ScoreAdjustmentAuditDto MapAudit(
            ScoreAdjustmentAudit entity,
            AppealResultCorrection? correction = null) => new()
        {
            Id = entity.Id,
            AttemptId = entity.AttemptId,
            AppealId = entity.AppealId,
            OldScore = entity.OldScore,
            NewScore = entity.NewScore,
            Reason = entity.Reason,
            ChangedBy = entity.ChangedBy,
            ChangedAt = entity.ChangedAt,
            ApprovedBy = entity.ApprovedBy,
            IsCalibrationAdjustment = entity.IsCalibrationAdjustment,
            ResultAggregateId = correction?.ResultAggregateId,
            PreviousAggregateId = correction?.PreviousAggregateId,
            IsVersionedAggregateCorrection = correction?.IsVersionedAggregateCorrection == true
        };

        private static IndividualDevelopmentPlanDto MapPlan(
            IndividualDevelopmentPlan entity,
            string employeeName,
            string? evaluationCycleTitle,
            IReadOnlyList<IdpActionItemDto> actionItems) => new()
        {
            Id = entity.Id,
            EmployeeId = entity.EmployeeId,
            EmployeeName = employeeName,
            EvaluationCycleId = entity.EvaluationCycleId,
            EvaluationCycleTitle = evaluationCycleTitle,
            TargetRoleTitle = entity.TargetRoleTitle,
            TargetCareerTrack = entity.TargetCareerTrack,
            ReadinessLevel = entity.ReadinessLevel,
            Status = entity.Status,
            CreatedAt = entity.CreatedAt,
            CreatedBy = entity.CreatedBy,
            NextReviewDate = entity.NextReviewDate,
            ActionItems = actionItems
        };

        private static IdpActionItemDto MapActionItem(
            IdpActionItem entity,
            string? competencyCode,
            string? competencyTitle) => new()
        {
            Id = entity.Id,
            PlanId = entity.PlanId,
            CompetencyId = entity.CompetencyId,
            CompetencyCode = competencyCode,
            CompetencyTitle = competencyTitle,
            CurrentLevel = entity.CurrentLevel,
            TargetLevel = entity.TargetLevel,
            ActionType = entity.ActionType,
            Description = entity.Description,
            OwnerName = entity.OwnerName,
            DueDate = entity.DueDate,
            SuccessCriteria = entity.SuccessCriteria,
            Status = entity.Status,
            EffectivenessNote = entity.EffectivenessNote
        };

        public const string OriginalScorerCannotReviewAppealMessage =
            "کسی که نمره اصلی را داده نمی‌تواند اعتراض مربوط به همان نمره را بررسی کند.";
        public const string UnknownOriginalScorerLabel = "نمره‌دهنده اصلی ثبت نشده است.";
        public const string AppellantCannotReviewAppealMessage =
            "کارمند معترض نمی‌تواند اعتراض خودش را بررسی کند.";
        public const string ScorerAndAppellantCannotReviewAppealMessage =
            "نمره‌دهنده و کارمند معترض نمی‌توانند این اعتراض را بررسی کنند.";
        public const string MissingAppealSelfReviewNoteMessage =
            "برای بررسی این اعتراض، ذکر یادداشت الزامی است.";
        public const string AppealSelfReviewHintMessage =
            "بازبین دیگری وجود ندارد؛ برای ارجاع یا تصمیم، یادداشت الزامی است.";
        public const string ReviewNotesTooLongMessage =
            "یادداشت بازبینی از ۱۰۰۰ نویسه بیشتر می‌شود و ذخیره نشد.";
        public const string ClosedCycleCalibrationRefusedMessage =
            "کالیبراسیون نمره برای دوره ارزیابی بسته‌شده مجاز نیست.";
        public const string FinalizedCycleAppealRefusedMessage =
            "چرخه ارزیابی نهایی‌شده درخواست اعتراض جدید نمی‌پذیرد.";
        public const string AppealSelfReviewAssignAuditWarning =
            "ارجاع ذخیره شد، اما ثبت آن در گزارش رمزنگاری‌شده تأیید نشد.";
        public const string AppealSelfReviewDecideAuditWarning =
            "تصمیم ذخیره شد، اما ثبت آن در گزارش رمزنگاری‌شده تأیید نشد.";
        public const int ReviewNotesMaxLength = 1000;
        public const int AppealWindowDays = AppealWindow.AppealWindowDays;

        private static void RequireAppealView()
        {
            AccessGuard.RequireAuthenticated();
            if (PermissionRuntime.Has(PermissionKeys.CareerDevelopmentRead) || EmployeeReadAccess.IsSelfScoped)
                return;

            throw new UnauthorizedAccessException(PermissionService.DeniedMessage);
        }

        /// <summary>
        /// نمره مورد اعتراض همان <see cref="AssessmentAttempt.TotalScore"/> است.
        /// اگر <see cref="AssessmentAttempt.EvaluatorEmployeeId"/> پر باشد همان ارزیاب نمره‌دهنده است.
        /// در خودارزیابی بدون ارزیاب، خود کارمند نمره را داده است.
        /// آزمون تخصصی بدون ارزیاب توسط سامانه نمره می‌گیرد و نمره‌دهنده انسانی ندارد.
        /// تعدیل یا کالیبراسیون بعدی فقط نام عامل را در ممیزی نگه می‌دارد و شناسه کارمند ندارد.
        /// </summary>
        internal static Guid? ResolveOriginalScorerEmployeeIdForReview(AssessmentAttempt attempt)
            => ResolveOriginalScorerEmployeeId(attempt, out _);

        private static Guid? ResolveOriginalScorerEmployeeId(AssessmentAttempt attempt, out bool missing)
        {
            if (attempt.EvaluatorEmployeeId is Guid evaluator && evaluator != Guid.Empty)
            {
                missing = false;
                return evaluator;
            }

            var evaluationType = EvaluationTypes.Normalize(attempt.EvaluationType);
            if (evaluationType == EvaluationTypes.Self)
            {
                missing = attempt.EmployeeId == Guid.Empty;
                return missing ? null : attempt.EmployeeId;
            }

            if (evaluationType == EvaluationTypes.TechnicalExam)
            {
                missing = false;
                return null;
            }

            missing = true;
            return null;
        }

        private static bool IsOriginalScorerUnknown(AssessmentAttempt attempt)
        {
            ResolveOriginalScorerEmployeeId(attempt, out var missing);
            return missing;
        }

        private async Task<(bool Allowed, string Reason)> EnsureAppealActorAllowedAsync(
            PersonnelDbContext db,
            AssessmentAppeal appeal,
            string? note)
        {
            var currentEmployeeId = AuthSession.Current?.EmployeeId;
            var isAppellant = currentEmployeeId == appeal.EmployeeId;
            var isScorer = currentEmployeeId is Guid employeeId && IsOriginalScorer(appeal.Attempt, employeeId);
            if (!isAppellant && !isScorer)
                return (false, string.Empty);

            var catalog = await new AssessmentEvidenceService(_dbFactory).LoadReviewerCatalogAsync();
            var scorerId = ResolveOriginalScorerEmployeeId(appeal.Attempt, out _);
            if (catalog.HasAnotherAppealReviewer(appeal.EmployeeId, scorerId))
            {
                if (isScorer && isAppellant)
                    throw new InvalidOperationException(ScorerAndAppellantCannotReviewAppealMessage);
                if (isScorer)
                    throw new InvalidOperationException(OriginalScorerCannotReviewAppealMessage);
                throw new InvalidOperationException(AppellantCannotReviewAppealMessage);
            }

            if (string.IsNullOrWhiteSpace(note))
                throw new InvalidOperationException(MissingAppealSelfReviewNoteMessage);

            var reason = isScorer && isAppellant ? "both" : isScorer ? "scorer" : "appellant";
            return (true, reason);
        }

        private static string? CombineReviewNotes(string? existing, string? incoming)
        {
            var next = string.IsNullOrWhiteSpace(incoming) ? null : incoming.Trim();
            var previous = string.IsNullOrWhiteSpace(existing) ? null : existing.Trim();
            if (previous == null)
                return RequireReviewNotesLength(next);
            if (next == null || string.Equals(previous, next, StringComparison.Ordinal))
                return RequireReviewNotesLength(previous);
            if (next.Contains(previous, StringComparison.Ordinal))
                return RequireReviewNotesLength(next);

            var combined = previous + "\n" + next;
            return RequireReviewNotesLength(combined);
        }

        private static string? RequireReviewNotesLength(string? value)
        {
            if (value != null && value.Length > ReviewNotesMaxLength)
                throw new InvalidOperationException(ReviewNotesTooLongMessage);
            return value;
        }

        private static EncryptedAuditWrite BuildAppealSelfReviewAudit(
            AssessmentAppeal appeal,
            string oldStatus,
            string newStatus,
            string note,
            string reason,
            bool scorerUnknown)
            => new()
            {
                Level = "Information",
                Category = "Assessments.Appeal",
                Operation = "SelfReview",
                EntityType = "AssessmentAppeal",
                EntityId = appeal.Id.ToString(),
                Outcome = "success",
                ActorUser = AuthSession.Current?.Username,
                ActorRole = AuthSession.Current?.RoleLabel,
                Context = new Dictionary<string, string>
                {
                    ["appealId"] = appeal.Id.ToString(),
                    ["attemptId"] = appeal.AttemptId.ToString(),
                    ["oldStatus"] = oldStatus,
                    ["newStatus"] = newStatus,
                    ["note"] = note.Trim(),
                    ["reason"] = reason,
                    ["selfReview"] = "true",
                    ["noOtherReviewer"] = "true",
                    ["scorerRecorded"] = scorerUnknown ? "false" : "true"
                }
            };

        private static async Task<bool> ConfirmAppealSelfReviewAuditAsync(
            AssessmentAppeal appeal,
            string oldStatus,
            string newStatus,
            string note,
            string reason,
            bool scorerUnknown)
        {
            try
            {
                return await EncryptedAudit.WriteAndConfirmAsync(
                    BuildAppealSelfReviewAudit(appeal, oldStatus, newStatus, note, reason, scorerUnknown));
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void WriteAppealSelfReviewAuditFailure(AssessmentAppeal appeal, string operation)
        {
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Level = "Error",
                Category = "Assessments.Appeal",
                Operation = operation,
                EntityType = "AssessmentAppeal",
                EntityId = appeal.Id.ToString(),
                Outcome = "failure",
                ActorUser = AuthSession.Current?.Username,
                ActorRole = AuthSession.Current?.RoleLabel,
                Message = "ثبت خودبازبینی اعتراض در گزارش رمزنگاری‌شده تأیید نشد.",
                Context = new Dictionary<string, string>
                {
                    ["appealId"] = appeal.Id.ToString(),
                    ["attemptId"] = appeal.AttemptId.ToString(),
                    ["selfReview"] = "true",
                    ["auditConfirmed"] = "false"
                }
            });
        }

        private static async Task EnsureCalibrationCycleOpenAsync(
            PersonnelDbContext db,
            Guid? evaluationCycleId,
            CancellationToken ct)
        {
            if (evaluationCycleId is not Guid cycleId)
                return;

            var cycle = await db.EvaluationCycles
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cycleId, ct);
            if (cycle != null && EvaluationCycleStatuses.IsClosed(cycle.Status))
                throw new InvalidOperationException(ClosedCycleCalibrationRefusedMessage);
        }

        private static async Task EnsureCycleAcceptsNewAppealAsync(
            PersonnelDbContext db,
            Guid? evaluationCycleId,
            CancellationToken ct)
        {
            if (evaluationCycleId is not Guid cycleId)
                return;

            var cycle = await db.EvaluationCycles
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cycleId, ct);
            if (cycle == null)
                return;
            if (EvaluationCycleStatuses.IsClosed(cycle.Status)
                || EvaluationCycleLifecycle.IsTerminal(EvaluationCycleLifecycle.Resolve(cycle)))
            {
                throw new InvalidOperationException(FinalizedCycleAppealRefusedMessage);
            }
        }

        private static async Task<DateTime?> LoadCycleEndDateAsync(
            PersonnelDbContext db,
            Guid? evaluationCycleId,
            CancellationToken ct)
        {
            if (evaluationCycleId is not Guid cycleId)
                return null;

            var cycle = await db.EvaluationCycles
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cycleId, ct);
            return cycle?.EndDate;
        }

        private static void WriteUnknownScorerAudit(
            AssessmentAppeal appeal,
            string oldStatus,
            string newStatus,
            string operation)
        {
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Level = "Information",
                Category = "Assessments.Appeal",
                Operation = operation,
                EntityType = "AssessmentAppeal",
                EntityId = appeal.Id.ToString(),
                Outcome = "success",
                ActorUser = AuthSession.Current?.Username,
                ActorRole = AuthSession.Current?.RoleLabel,
                Message = UnknownOriginalScorerLabel,
                Context = new Dictionary<string, string>
                {
                    ["appealId"] = appeal.Id.ToString(),
                    ["attemptId"] = appeal.AttemptId.ToString(),
                    ["oldStatus"] = oldStatus,
                    ["newStatus"] = newStatus,
                    ["scorerRecorded"] = "false"
                }
            });
        }

        private static bool IsOriginalScorer(AssessmentAttempt attempt, Guid employeeId)
        {
            var scorer = ResolveOriginalScorerEmployeeId(attempt, out var missing);
            return !missing && scorer.HasValue && scorer.Value == employeeId;
        }

        private static string FormatEmployeeName(Employee employee)
            => $"{employee.FirstName} {employee.LastName}".Trim();

        private static string NormalizeActor(string? actor)
        {
            var trimmed = string.IsNullOrWhiteSpace(actor) ? "کاربر سامانه" : actor.Trim();
            return trimmed.Length > 100 ? trimmed[..100] : trimmed;
        }

        private static string NormalizeCareerTrack(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            var trimmed = value.Trim();
            foreach (var item in CareerTracks.All)
            {
                if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
                    return item;
            }
            return trimmed;
        }

        private static string NormalizeRequired(string? value, string fieldLabel, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException($"{fieldLabel} الزامی است.");
            var trimmed = value.Trim();
            if (trimmed.Length > maxLength)
                throw new InvalidOperationException($"طول {fieldLabel} نباید بیشتر از {maxLength} کاراکتر باشد.");
            return trimmed;
        }

        private static string? NormalizeOptional(string? value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            var trimmed = value.Trim();
            if (trimmed.Length > maxLength)
                throw new InvalidOperationException($"طول متن نباید بیشتر از {maxLength} کاراکتر باشد.");
            return trimmed;
        }
    }
}
