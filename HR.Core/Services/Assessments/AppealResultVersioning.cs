using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Applies an appeal or calibration score correction.
    /// When a published aggregate exists, writes a new published version and leaves
    /// <see cref="AssessmentAttempt.TotalScore"/> unchanged. Otherwise keeps the
    /// historical in-place attempt score write.
    /// </summary>
    internal static class AppealResultVersioning
    {
        public const string AppealKind = "Appeal";
        public const string CalibrationKind = "Calibration";

        public static async Task<AppealResultCorrection> ApplyAsync(
            PersonnelDbContext db,
            AssessmentAttempt attempt,
            AssessmentAppeal? appeal,
            decimal newScore,
            string reason,
            string approvedBy,
            DateTime now,
            CancellationToken ct = default)
        {
            EvaluationAggregate? previous = null;
            if (attempt.EvaluationCycleId is Guid cycleId)
            {
                var published = await db.EvaluationAggregates
                    .Where(item => item.EmployeeId == attempt.EmployeeId
                        && item.EvaluationCycleId == cycleId
                        && item.Status == EvaluationAggregateStatuses.Published)
                    .OrderByDescending(item => item.ComputedAt)
                    .ThenByDescending(item => item.Id)
                    .ToListAsync(ct);
                previous = published.FirstOrDefault();
                if (previous != null)
                {
                    foreach (var row in published)
                        row.Status = EvaluationAggregateStatuses.Superseded;
                }
            }

            decimal oldScore;
            Guid? resultAggregateId = null;
            Guid? previousAggregateId = null;
            var versioned = previous != null;

            if (previous != null)
            {
                oldScore = RoundScore(previous.Score ?? attempt.TotalScore);
                previousAggregateId = previous.Id;
                resultAggregateId = await WritePublishedVersionAsync(
                    db,
                    previous,
                    appeal,
                    newScore,
                    oldScore,
                    reason,
                    approvedBy,
                    now,
                    ct);
            }
            else
            {
                oldScore = RoundScore(attempt.TotalScore);
                attempt.TotalScore = (double)newScore;
            }

            db.ScoreAdjustmentAudits.Add(new ScoreAdjustmentAudit
            {
                AttemptId = attempt.AttemptId,
                AppealId = appeal?.Id,
                OldScore = oldScore,
                NewScore = newScore,
                Reason = reason,
                ChangedBy = NormalizeActor(AuthSession.ActorName),
                ChangedAt = now,
                ApprovedBy = approvedBy,
                IsCalibrationAdjustment = appeal == null
            });

            return new AppealResultCorrection
            {
                OldScore = oldScore,
                ResultAggregateId = resultAggregateId,
                PreviousAggregateId = previousAggregateId,
                IsVersionedAggregateCorrection = versioned
            };
        }

        public static void WriteVersionedAudit(
            string category,
            string operation,
            string entityType,
            string entityId,
            AppealResultCorrection correction)
        {
            if (!correction.IsVersionedAggregateCorrection)
                return;

            var context = new Dictionary<string, string>(StringComparer.Ordinal);
            if (correction.ResultAggregateId is Guid resultId)
                context["resultAggregateId"] = resultId.ToString();
            if (correction.PreviousAggregateId is Guid previousId)
                context["previousAggregateId"] = previousId.ToString();

            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Level = "Information",
                Category = category,
                Operation = operation,
                EntityType = entityType,
                EntityId = entityId,
                Outcome = "success",
                Context = context
            });
        }

        public static async Task<AppealCorrectionIndex> LoadIndexAsync(
            PersonnelDbContext db,
            IReadOnlyCollection<Guid> attemptIds,
            CancellationToken ct = default)
        {
            if (attemptIds.Count == 0)
                return AppealCorrectionIndex.Empty;

            var attempts = await db.AssessmentAttempts.AsNoTracking()
                .Where(item => attemptIds.Contains(item.AttemptId))
                .Select(item => new { item.AttemptId, item.EmployeeId, item.EvaluationCycleId })
                .ToListAsync(ct);

            var cycleIds = attempts
                .Where(item => item.EvaluationCycleId != null)
                .Select(item => item.EvaluationCycleId!.Value)
                .Distinct()
                .ToList();
            if (cycleIds.Count == 0)
                return AppealCorrectionIndex.Empty;

            var employeeIds = attempts.Select(item => item.EmployeeId).Distinct().ToList();
            var aggregates = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => employeeIds.Contains(item.EmployeeId) && cycleIds.Contains(item.EvaluationCycleId))
                .Select(item => new
                {
                    item.Id,
                    item.EmployeeId,
                    item.EvaluationCycleId,
                    item.PreviousAggregateId,
                    item.BreakdownJson
                })
                .ToListAsync(ct);

            var byAppealId = new Dictionary<int, AppealResultCorrection>();
            var byCalibrationKey = new Dictionary<(Guid EmployeeId, Guid CycleId, DateTime At), AppealResultCorrection>();
            foreach (var row in aggregates)
            {
                var document = EvaluationAggregationBreakdown.Read(row.BreakdownJson);
                if (document?.CorrectionKind == null)
                    continue;

                var correction = new AppealResultCorrection
                {
                    ResultAggregateId = row.Id,
                    PreviousAggregateId = row.PreviousAggregateId ?? document.PreviousAggregateId,
                    IsVersionedAggregateCorrection = true
                };

                if (document.CorrectionAppealId is int appealId)
                    byAppealId[appealId] = correction;

                if (string.Equals(document.CorrectionKind, CalibrationKind, StringComparison.Ordinal)
                    && document.CorrectionAtUtc is DateTime at)
                {
                    byCalibrationKey[(row.EmployeeId, row.EvaluationCycleId, at)] = correction;
                }
            }

            var cycleByAttempt = attempts
                .Where(item => item.EvaluationCycleId != null)
                .ToDictionary(item => item.AttemptId, item => (item.EmployeeId, CycleId: item.EvaluationCycleId!.Value));

            return new AppealCorrectionIndex(byAppealId, byCalibrationKey, cycleByAttempt);
        }

        private static async Task<Guid> WritePublishedVersionAsync(
            PersonnelDbContext db,
            EvaluationAggregate previous,
            AssessmentAppeal? appeal,
            decimal newScore,
            decimal oldScore,
            string reason,
            string approvedBy,
            DateTime now,
            CancellationToken ct)
        {
            var actor = NormalizeActor(AuthSession.ActorName);
            var document = EvaluationAggregationBreakdown.Read(previous.BreakdownJson)
                ?? new EvaluationAggregationBreakdownDocument
                {
                    Version = EvaluationAggregationBreakdown.CurrentVersion,
                    PolicyVersionId = previous.PolicyVersionId
                };

            document.TotalScore = newScore;
            if (newScore >= 0m)
                document.ExcludedReason = null;
            document.PublishedAt = now;
            document.PublishedBy = actor;
            document.CorrectionKind = appeal == null ? CalibrationKind : AppealKind;
            document.CorrectionAppealId = appeal?.Id;
            document.PreviousAggregateId = previous.Id;
            document.PreviousScore = oldScore;
            document.AdjustedScore = newScore;
            document.CorrectionReason = reason;
            document.CorrectionApprovedBy = approvedBy;
            document.CorrectionBy = actor;
            document.CorrectionAtUtc = now;

            var created = new EvaluationAggregate
            {
                Id = Guid.NewGuid(),
                EmployeeId = previous.EmployeeId,
                EvaluationCycleId = previous.EvaluationCycleId,
                PolicyVersionId = previous.PolicyVersionId,
                JobProfileVersionId = previous.JobProfileVersionId,
                Score = (double)newScore,
                Status = EvaluationAggregateStatuses.Published,
                PreviousAggregateId = previous.Id,
                BreakdownJson = EvaluationAggregationBreakdown.Write(document),
                ComputedAt = now,
                ComputedBy = actor
            };
            db.EvaluationAggregates.Add(created);

            var components = await db.EvaluationAggregateComponents
                .Where(item => item.AggregateId == previous.Id)
                .ToListAsync(ct);
            foreach (var component in components)
            {
                db.EvaluationAggregateComponents.Add(new EvaluationAggregateComponent
                {
                    Id = Guid.NewGuid(),
                    AggregateId = created.Id,
                    AttemptId = component.AttemptId,
                    EvaluationType = component.EvaluationType,
                    RawScore = component.RawScore,
                    WeightApplied = component.WeightApplied,
                    Included = component.Included,
                    ExcludeReason = component.ExcludeReason
                });
            }

            return created.Id;
        }

        private static decimal RoundScore(double? score)
            => Math.Round((decimal)(score ?? 0d), 2, MidpointRounding.AwayFromZero);

        private static string NormalizeActor(string? actor)
        {
            var trimmed = string.IsNullOrWhiteSpace(actor) ? "کاربر سامانه" : actor.Trim();
            return trimmed.Length > 100 ? trimmed[..100] : trimmed;
        }
    }

    internal sealed class AppealResultCorrection
    {
        public decimal OldScore { get; init; }
        public Guid? ResultAggregateId { get; init; }
        public Guid? PreviousAggregateId { get; init; }
        public bool IsVersionedAggregateCorrection { get; init; }
    }

    internal sealed class AppealCorrectionIndex
    {
        public static AppealCorrectionIndex Empty { get; } = new(
            new Dictionary<int, AppealResultCorrection>(),
            new Dictionary<(Guid EmployeeId, Guid CycleId, DateTime At), AppealResultCorrection>(),
            new Dictionary<Guid, (Guid EmployeeId, Guid CycleId)>());

        private readonly Dictionary<int, AppealResultCorrection> _byAppealId;
        private readonly Dictionary<(Guid EmployeeId, Guid CycleId, DateTime At), AppealResultCorrection> _byCalibrationAt;
        private readonly Dictionary<Guid, (Guid EmployeeId, Guid CycleId)> _cycleByAttempt;

        public AppealCorrectionIndex(
            Dictionary<int, AppealResultCorrection> byAppealId,
            Dictionary<(Guid EmployeeId, Guid CycleId, DateTime At), AppealResultCorrection> byCalibrationAt,
            Dictionary<Guid, (Guid EmployeeId, Guid CycleId)> cycleByAttempt)
        {
            _byAppealId = byAppealId;
            _byCalibrationAt = byCalibrationAt;
            _cycleByAttempt = cycleByAttempt;
        }

        public bool TryGetForAppeal(int appealId, out AppealResultCorrection correction)
            => _byAppealId.TryGetValue(appealId, out correction!);

        public bool TryGetForCalibration(Guid attemptId, DateTime changedAt, out AppealResultCorrection correction)
        {
            correction = null!;
            if (!_cycleByAttempt.TryGetValue(attemptId, out var scope))
                return false;
            return _byCalibrationAt.TryGetValue((scope.EmployeeId, scope.CycleId, changedAt), out correction!);
        }
    }
}
