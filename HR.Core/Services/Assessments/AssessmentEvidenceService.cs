using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// مخزن مدارک ارزیابی و ثبت عوامل مانع عملکرد، شامل تفکیک موانع فردی از موانع بیرونی/سیستمی.
    /// </summary>
    public sealed class AssessmentEvidenceService
    {
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string MissingAttemptMessage = "تلاش ارزیابی یافت نشد.";
        public const string AttemptEmployeeMismatchMessage = "تلاش ارزیابی به این کارمند تعلق ندارد.";
        public const string MissingProjectMessage = "پروژه یافت نشد.";
        public const string MissingCompetencyMessage = "شایستگی یافت نشد.";
        public const string MissingCycleMessage = "چرخه ارزیابی یافت نشد.";
        public const string MissingEvidenceMessage = "مدرک ارزیابی یافت نشد.";
        public const string MissingBarrierMessage = "عامل مانع عملکرد یافت نشد.";
        public const string MissingTitleMessage = "عنوان مدرک الزامی است.";
        public const string MissingDescriptionMessage = "شرح عامل مانع الزامی است.";
        public const string InvalidEvidenceTypeMessage = "نوع مدرک معتبر نیست.";
        public const string InvalidVerificationStatusMessage = "وضعیت راستی‌آزمایی معتبر نیست.";
        public const string InvalidReviewStatusMessage = "وضعیت بررسی باید تأیید یا رد باشد.";
        public const string InvalidValidUntilMessage = "تاریخ اعتبار نمی‌تواند قبل از زمان ثبت باشد.";
        public const string InvalidCategoryMessage = "دسته عامل مانع معتبر نیست.";
        public const string InvalidSeverityMessage = "شدت عامل مانع باید بین ۱ تا ۵ باشد.";
        public const string InvalidMinimumRequiredMessage = "حداقل تعداد مدارک لازم باید بزرگ‌تر یا مساوی صفر باشد.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public AssessmentEvidenceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public async Task<AssessmentEvidence> RecordEvidenceAsync(
            Guid employeeId,
            string evidenceType,
            string title,
            Guid? attemptId = null,
            int? projectId = null,
            Guid? competencyId = null,
            string? description = null,
            string? referencePathOrUrl = null,
            DateTime? validUntil = null)
        {
            AccessGuard.RequirePeopleManagement();
            var type = NormalizeRequired(evidenceType, InvalidEvidenceTypeMessage);
            if (!EvidenceTypes.IsDefined(type))
                throw new InvalidOperationException(InvalidEvidenceTypeMessage);
            var normalizedTitle = NormalizeRequired(title, MissingTitleMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePeopleManagement();

            await EnsureEmployeeAsync(db, employeeId);
            await EnsureAttemptForEmployeeAsync(db, attemptId, employeeId);
            await EnsureProjectAsync(db, projectId);
            await EnsureCompetencyAsync(db, competencyId);

            var recordedAt = DateTime.UtcNow;
            var normalizedValidUntil = NormalizeUtc(validUntil);
            if (normalizedValidUntil is DateTime until && until < recordedAt)
                throw new InvalidOperationException(InvalidValidUntilMessage);

            var evidence = new AssessmentEvidence
            {
                EmployeeId = employeeId,
                AttemptId = attemptId,
                ProjectId = projectId,
                CompetencyId = competencyId,
                EvidenceType = type,
                Title = normalizedTitle,
                Description = NormalizeOptional(description),
                ReferencePathOrUrl = NormalizeOptional(referencePathOrUrl),
                RecordedAt = recordedAt,
                RecordedBy = AuthSession.ActorName,
                VerificationStatus = EvidenceVerificationStatuses.Pending,
                VerifiedBy = null,
                VerifiedAt = null,
                ValidUntil = normalizedValidUntil
            };

            db.AssessmentEvidences.Add(evidence);
            await db.SaveChangesAsync();
            AppLog.Info("evidence.record", "شاهد ارزیابی ثبت شد.", new Dictionary<string, string?>
            {
                ["employeeId"] = employeeId.ToString("D"),
                ["evidenceType"] = type,
                ["evidenceId"] = evidence.Id.ToString()
            });
            return evidence;
        }

        public async Task<AssessmentEvidence> VerifyEvidenceAsync(
            int evidenceId,
            string verificationStatus,
            string? reviewer = null)
        {
            AccessGuard.RequirePeopleManagement();
            var status = NormalizeRequired(verificationStatus, InvalidReviewStatusMessage);
            if (!EvidenceVerificationStatuses.IsReviewOutcome(status))
                throw new InvalidOperationException(InvalidReviewStatusMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePeopleManagement();

            var evidence = await db.AssessmentEvidences.FirstOrDefaultAsync(item => item.Id == evidenceId)
                ?? throw new InvalidOperationException(MissingEvidenceMessage);

            evidence.VerificationStatus = status;
            evidence.VerifiedBy = string.IsNullOrWhiteSpace(reviewer) ? AuthSession.ActorName : reviewer.Trim();
            evidence.VerifiedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            AppLog.Info("evidence.verify", "وضعیت شاهد ارزیابی به‌روز شد.", new Dictionary<string, string?>
            {
                ["evidenceId"] = evidence.Id.ToString(),
                ["status"] = status
            });
            return evidence;
        }

        public async Task<List<AssessmentEvidence>> ListEvidenceAsync(
            Guid? employeeId = null,
            Guid? attemptId = null,
            int? projectId = null,
            Guid? competencyId = null,
            string? verificationStatus = null)
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (!string.IsNullOrWhiteSpace(verificationStatus)
                && !EvidenceVerificationStatuses.IsDefined(verificationStatus.Trim()))
            {
                throw new InvalidOperationException(InvalidVerificationStatusMessage);
            }

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var query = db.AssessmentEvidences.AsNoTracking().AsQueryable();
            if (employeeId is Guid empId)
                query = query.Where(item => item.EmployeeId == empId);
            if (attemptId is Guid attId)
                query = query.Where(item => item.AttemptId == attId);
            if (projectId is int projId)
                query = query.Where(item => item.ProjectId == projId);
            if (competencyId is Guid compId)
                query = query.Where(item => item.CompetencyId == compId);
            if (!string.IsNullOrWhiteSpace(verificationStatus))
            {
                var status = verificationStatus.Trim();
                query = query.Where(item => item.VerificationStatus == status);
            }

            return await query
                .OrderBy(item => item.RecordedAt)
                .ThenBy(item => item.Id)
                .ToListAsync();
        }

        public async Task<EvidenceCoverageResult> CheckEvidenceCoverageAsync(
            Guid attemptId,
            int minimumRequired = 1)
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (minimumRequired < 0)
                throw new InvalidOperationException(InvalidMinimumRequiredMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (!await db.AssessmentAttempts.AsNoTracking().AnyAsync(item => item.AttemptId == attemptId))
                throw new InvalidOperationException(MissingAttemptMessage);

            var rows = await db.AssessmentEvidences.AsNoTracking()
                .Where(item => item.AttemptId == attemptId)
                .Select(item => new { item.VerificationStatus, item.ValidUntil })
                .ToListAsync();

            var now = DateTime.UtcNow;
            var pending = rows.Count(item => item.VerificationStatus == EvidenceVerificationStatuses.Pending);
            var verified = rows.Count(item => item.VerificationStatus == EvidenceVerificationStatuses.Verified);
            var rejected = rows.Count(item => item.VerificationStatus == EvidenceVerificationStatuses.Rejected);
            var activeVerified = rows.Count(item =>
                item.VerificationStatus == EvidenceVerificationStatuses.Verified
                && (item.ValidUntil == null || item.ValidUntil >= now));

            return new EvidenceCoverageResult
            {
                AttemptId = attemptId,
                TotalCount = rows.Count,
                PendingCount = pending,
                VerifiedCount = verified,
                RejectedCount = rejected,
                ActiveVerifiedCount = activeVerified,
                MinimumRequired = minimumRequired,
                IsRequirementMet = activeVerified >= minimumRequired
            };
        }

        public async Task<PerformanceBarrierFactor> RecordBarrierFactorAsync(
            Guid employeeId,
            string category,
            int severity,
            string description,
            Guid? evaluationCycleId = null,
            Guid? attemptId = null,
            string? impactNote = null)
        {
            AccessGuard.RequirePeopleManagement();
            var normalizedCategory = NormalizeRequired(category, InvalidCategoryMessage);
            if (!BarrierFactorCategories.IsDefined(normalizedCategory))
                throw new InvalidOperationException(InvalidCategoryMessage);
            if (severity < 1 || severity > 5)
                throw new InvalidOperationException(InvalidSeverityMessage);
            var normalizedDescription = NormalizeRequired(description, MissingDescriptionMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePeopleManagement();

            await EnsureEmployeeAsync(db, employeeId);
            await EnsureCycleAsync(db, evaluationCycleId);
            await EnsureAttemptForEmployeeAsync(db, attemptId, employeeId);

            var factor = new PerformanceBarrierFactor
            {
                EmployeeId = employeeId,
                EvaluationCycleId = evaluationCycleId,
                AttemptId = attemptId,
                Category = normalizedCategory,
                Severity = severity,
                Description = normalizedDescription,
                ImpactNote = NormalizeOptional(impactNote),
                RecordedAt = DateTime.UtcNow,
                RecordedBy = AuthSession.ActorName,
                ResolvedAt = null
            };

            db.PerformanceBarrierFactors.Add(factor);
            await db.SaveChangesAsync();
            return factor;
        }

        public async Task<PerformanceBarrierFactor> ResolveBarrierFactorAsync(int factorId)
        {
            AccessGuard.RequirePeopleManagement();
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePeopleManagement();

            var factor = await db.PerformanceBarrierFactors.FirstOrDefaultAsync(item => item.Id == factorId)
                ?? throw new InvalidOperationException(MissingBarrierMessage);

            if (factor.ResolvedAt == null)
            {
                factor.ResolvedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }

            return factor;
        }

        public async Task<List<PerformanceBarrierFactor>> ListBarrierFactorsAsync(
            Guid employeeId,
            Guid? cycleId = null,
            bool includeResolved = true)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            await EnsureEmployeeAsync(db, employeeId);
            if (cycleId is Guid cycle)
                await EnsureCycleAsync(db, cycle);

            var query = db.PerformanceBarrierFactors.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId);
            if (cycleId is Guid evaluationCycleId)
                query = query.Where(item => item.EvaluationCycleId == evaluationCycleId);
            if (!includeResolved)
                query = query.Where(item => item.ResolvedAt == null);

            return await query
                .OrderBy(item => item.RecordedAt)
                .ThenBy(item => item.Id)
                .ToListAsync();
        }

        public async Task<ExternalBarrierSummary> GetExternalBarrierSummaryAsync(
            Guid employeeId,
            Guid? cycleId = null)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            await EnsureEmployeeAsync(db, employeeId);
            if (cycleId is Guid cycle)
                await EnsureCycleAsync(db, cycle);

            var query = db.PerformanceBarrierFactors.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId);
            if (cycleId is Guid evaluationCycleId)
                query = query.Where(item => item.EvaluationCycleId == evaluationCycleId);

            var rows = await query
                .Select(item => new { item.Category, item.Severity, item.ResolvedAt })
                .ToListAsync();

            var individual = rows.Where(item => item.Category == BarrierFactorCategories.Individual).ToList();
            var external = rows.Where(item => BarrierFactorCategories.IsExternalSystemic(item.Category)).ToList();

            return new ExternalBarrierSummary
            {
                EmployeeId = employeeId,
                EvaluationCycleId = cycleId,
                Individual = Summarize(individual.Select(item => (item.Severity, item.ResolvedAt))),
                ExternalSystemic = Summarize(external.Select(item => (item.Severity, item.ResolvedAt))),
                ManagerialCount = external.Count(item => item.Category == BarrierFactorCategories.Managerial),
                ProcessCount = external.Count(item => item.Category == BarrierFactorCategories.Process),
                ResourceCount = external.Count(item => item.Category == BarrierFactorCategories.Resource),
                ExternalCount = external.Count(item => item.Category == BarrierFactorCategories.External),
                HasActiveExternalBarriers = external.Any(item => item.ResolvedAt == null)
            };
        }

        private static BarrierGroupSummary Summarize(IEnumerable<(int Severity, DateTime? ResolvedAt)> rows)
        {
            var list = rows.ToList();
            if (list.Count == 0)
            {
                return new BarrierGroupSummary();
            }

            var active = list.Count(item => item.ResolvedAt == null);
            return new BarrierGroupSummary
            {
                TotalCount = list.Count,
                ActiveCount = active,
                ResolvedCount = list.Count - active,
                MaxSeverity = list.Max(item => item.Severity),
                AverageSeverity = list.Average(item => item.Severity)
            };
        }

        private static async Task EnsureEmployeeAsync(PersonnelDbContext db, Guid employeeId)
        {
            if (employeeId == Guid.Empty
                || !await db.Employees.AsNoTracking().AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted))
            {
                throw new InvalidOperationException(MissingEmployeeMessage);
            }
        }

        private static async Task EnsureAttemptForEmployeeAsync(
            PersonnelDbContext db,
            Guid? attemptId,
            Guid employeeId)
        {
            if (attemptId is not Guid id)
                return;

            var attempt = await db.AssessmentAttempts.AsNoTracking()
                .Where(item => item.AttemptId == id)
                .Select(item => new { item.EmployeeId })
                .FirstOrDefaultAsync()
                ?? throw new InvalidOperationException(MissingAttemptMessage);

            if (attempt.EmployeeId != employeeId)
                throw new InvalidOperationException(AttemptEmployeeMismatchMessage);
        }

        private static async Task EnsureProjectAsync(PersonnelDbContext db, int? projectId)
        {
            if (projectId is not int id)
                return;
            if (!await db.Projects.AsNoTracking().AnyAsync(item => item.Id == id))
                throw new InvalidOperationException(MissingProjectMessage);
        }

        private static async Task EnsureCompetencyAsync(PersonnelDbContext db, Guid? competencyId)
        {
            if (competencyId is not Guid id)
                return;
            if (!await db.Competencies.AsNoTracking().AnyAsync(item => item.Id == id))
                throw new InvalidOperationException(MissingCompetencyMessage);
        }

        private static async Task EnsureCycleAsync(PersonnelDbContext db, Guid? cycleId)
        {
            if (cycleId is not Guid id)
                return;
            if (!await db.EvaluationCycles.AsNoTracking().AnyAsync(item => item.Id == id))
                throw new InvalidOperationException(MissingCycleMessage);
        }

        private static string NormalizeRequired(string? value, string message)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException(message);
            return value.Trim();
        }

        private static string? NormalizeOptional(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static DateTime? NormalizeUtc(DateTime? value)
        {
            if (value is not DateTime raw)
                return null;
            return raw.Kind switch
            {
                DateTimeKind.Utc => raw,
                DateTimeKind.Local => raw.ToUniversalTime(),
                _ => DateTime.SpecifyKind(raw, DateTimeKind.Utc)
            };
        }
    }
}
