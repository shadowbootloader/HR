using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// انتشار نسخه‌های تغییرناپذیر سیاست تجمیع. هر تغییر یک نسخه تازه است.
    /// نوشتن به مجوز ویرایش چرخه ارزیابی و نقش منابع انسانی یا مدیر نیاز دارد.
    /// </summary>
    public sealed class AggregationPolicyService : IAggregationPolicyService
    {
        public const string RoleDeniedMessage =
            "انتشار و مشاهده سیاست تجمیع فقط برای نقش منابع انسانی یا مدیر مجاز است.";
        public const string TitleMismatchMessage =
            "عنوان سیاست تجمیع با عنوان ثبت‌شده یکی نیست.";
        public const string InactivePolicyMessage =
            "سیاست تجمیع غیرفعال قابل انتشار نیست.";
        public const string ConcurrentPublishMessage =
            "انتشار هم‌زمان همین سیاست انجام شد. لطفاً دوباره منتشر کنید.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public AggregationPolicyService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public Task<AggregationPolicyVersionRecord> PublishVersionAsync(
            AggregationPolicyDraft draft,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.AggregationPolicy",
                "Publish",
                "AggregationPolicyVersion",
                () => PublishVersionCoreAsync(draft, ct),
                context: draft == null
                    ? null
                    : new Dictionary<string, string>
                    {
                        ["lowPeerCountWarningConfirmed"] = LowPeerWarningWasConfirmed(draft) ? "true" : "false"
                    });

        public async Task<AggregationPolicyVersionRecord?> GetPublishedAsync(
            string policyCode,
            CancellationToken ct = default)
        {
            RequirePolicyAccess();
            var normalized = AggregationPolicyRules.NormalizeCode(policyCode);
            if (normalized.Length == 0)
                return null;

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequirePolicyAccess();

            var policy = await FindPolicyByNormalizedCodeAsync(db, normalized, tracking: false, ct);
            if (policy == null)
                return null;

            var version = await db.AggregationPolicyVersions.AsNoTracking()
                .Where(item => item.PolicyId == policy.Id && item.PublishedAt != null)
                .OrderByDescending(item => item.VersionNumber)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync(ct);
            if (version == null)
                return null;

            var weights = await db.AggregationPolicySourceWeights.AsNoTracking()
                .Where(item => item.PolicyVersionId == version.Id)
                .ToListAsync(ct);
            return ToRecord(policy, version, weights);
        }

        private async Task<AggregationPolicyVersionRecord> PublishVersionCoreAsync(
            AggregationPolicyDraft draft,
            CancellationToken ct)
        {
            RequirePolicyAccess();
            ArgumentNullException.ThrowIfNull(draft);
            var prepared = AggregationPolicyRules.Normalize(draft);
            prepared.ConfirmLowPeerCount = draft.ConfirmLowPeerCount;
            AggregationPolicyRules.ValidateForPublish(prepared);
            CanonicalizeSources(prepared);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequirePolicyAccess();

            var now = DateTime.UtcNow;
            var actor = AuthSession.ActorName;
            var policy = await FindPolicyByNormalizedCodeAsync(
                db, AggregationPolicyRules.NormalizeCode(prepared.Code), tracking: true, ct);
            if (policy == null)
            {
                policy = new AggregationPolicy
                {
                    Id = Guid.NewGuid(),
                    Code = prepared.Code,
                    Title = prepared.Title,
                    IsActive = true,
                    CreatedAt = now,
                    CreatedBy = actor
                };
                db.AggregationPolicies.Add(policy);
            }
            else
            {
                if (!policy.IsActive)
                    throw new InvalidOperationException(InactivePolicyMessage);
                if (!string.Equals(policy.Title, prepared.Title, StringComparison.Ordinal))
                    throw new InvalidOperationException(TitleMismatchMessage);
            }

            var nextNumber = 1;
            var latest = await db.AggregationPolicyVersions
                .Where(item => item.PolicyId == policy.Id)
                .Select(item => (int?)item.VersionNumber)
                .MaxAsync(ct);
            if (latest is int current)
                nextNumber = current + 1;

            var version = new AggregationPolicyVersion
            {
                Id = Guid.NewGuid(),
                PolicyId = policy.Id,
                VersionNumber = nextNumber,
                EvaluationTypeScope = prepared.EvaluationTypeScope,
                MinPeerCount = prepared.MinPeerCount,
                MinCoveragePercent = prepared.MinCoveragePercent,
                MissingSourcePolicy = prepared.MissingSourcePolicy,
                LateResponsePolicy = prepared.LateResponsePolicy,
                DisagreementThreshold = prepared.DisagreementThreshold,
                PublishedAt = now,
                PublishedBy = actor,
                IsImmutable = true
            };
            db.AggregationPolicyVersions.Add(version);

            var weightRows = new List<AggregationPolicySourceWeight>(prepared.Sources.Count);
            foreach (var source in prepared.Sources)
            {
                var row = new AggregationPolicySourceWeight
                {
                    Id = Guid.NewGuid(),
                    PolicyVersionId = version.Id,
                    EvaluationType = source.EvaluationType,
                    WeightPercent = source.WeightPercent
                };
                weightRows.Add(row);
                db.AggregationPolicySourceWeights.Add(row);
            }

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsPublishUniquenessConflict(ex))
            {
                throw new InvalidOperationException(ConcurrentPublishMessage);
            }

            return ToRecord(policy, version, weightRows);
        }

        private static async Task<AggregationPolicy?> FindPolicyByNormalizedCodeAsync(
            PersonnelDbContext db,
            string normalizedCode,
            bool tracking,
            CancellationToken ct)
        {
            var query = tracking ? db.AggregationPolicies.AsQueryable() : db.AggregationPolicies.AsNoTracking();
            var policies = await query.ToListAsync(ct);
            return policies.FirstOrDefault(item =>
                AggregationPolicyRules.NormalizeCode(item.Code) == normalizedCode);
        }

        internal static bool LowPeerWarningWasConfirmed(AggregationPolicyDraft draft)
        {
            var prepared = AggregationPolicyRules.Normalize(draft);
            return draft.ConfirmLowPeerCount
                && AggregationPolicyRules.ListsPeer(prepared)
                && prepared.MinPeerCount is 1 or 2;
        }

        private static void RequirePolicyAccess()
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            if (!AppRoles.CanManagePeople(AuthSession.Current?.Roles))
            {
                var denied = new UnauthorizedAccessException(RoleDeniedMessage);
                EncryptedAudit.AccessDenied("AggregationPolicyService.RequirePolicyAccess", denied);
                throw denied;
            }
        }

        private static void CanonicalizeSources(AggregationPolicyDraft draft)
        {
            foreach (var source in draft.Sources)
            {
                if (AggregationPolicyRules.TryCanonicalSourceType(source.EvaluationType, out var canonical))
                    source.EvaluationType = canonical;
            }
        }

        internal static bool IsPublishUniquenessConflict(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                var message = current.Message ?? string.Empty;
                if (!LooksLikeUniqueConstraint(message))
                    continue;
                if (MentionsPublishUniqueTarget(message))
                    return true;
            }

            return false;
        }

        private static bool LooksLikeUniqueConstraint(string message)
            => message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
                || message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
                || message.Contains("2627", StringComparison.Ordinal)
                || message.Contains("2601", StringComparison.Ordinal);

        private static bool MentionsPublishUniqueTarget(string message)
            => message.Contains("AggregationPolicy", StringComparison.OrdinalIgnoreCase)
                || message.Contains("UX_AggregationPolicy_Code", StringComparison.OrdinalIgnoreCase)
                || message.Contains("UX_AggregationPolicyVersion_PolicyVersion", StringComparison.OrdinalIgnoreCase)
                || message.Contains("AggregationPolicy.Code", StringComparison.OrdinalIgnoreCase)
                || message.Contains("AggregationPolicyVersion.PolicyId", StringComparison.OrdinalIgnoreCase);

        private static AggregationPolicyVersionRecord ToRecord(
            AggregationPolicy policy,
            AggregationPolicyVersion version,
            IReadOnlyList<AggregationPolicySourceWeight> weights)
            => new()
            {
                PolicyId = policy.Id,
                VersionId = version.Id,
                Code = policy.Code,
                Title = policy.Title,
                IsActive = policy.IsActive,
                VersionNumber = version.VersionNumber,
                EvaluationTypeScope = version.EvaluationTypeScope,
                MinPeerCount = version.MinPeerCount,
                MinCoveragePercent = version.MinCoveragePercent,
                MissingSourcePolicy = version.MissingSourcePolicy,
                LateResponsePolicy = version.LateResponsePolicy,
                DisagreementThreshold = version.DisagreementThreshold,
                PublishedAt = version.PublishedAt,
                PublishedBy = version.PublishedBy,
                IsImmutable = version.IsImmutable,
                Sources = weights
                    .OrderBy(item => SourceOrder(item.EvaluationType))
                    .ThenBy(item => item.EvaluationType, StringComparer.Ordinal)
                    .Select(item => new AggregationPolicySourceWeightRecord
                    {
                        Id = item.Id,
                        EvaluationType = item.EvaluationType,
                        WeightPercent = item.WeightPercent
                    })
                    .ToList()
            };

        private static int SourceOrder(string evaluationType)
        {
            for (var i = 0; i < EvaluationTypes.All.Length; i++)
            {
                if (string.Equals(EvaluationTypes.All[i], evaluationType, StringComparison.Ordinal))
                    return i;
            }

            return EvaluationTypes.All.Length;
        }
    }
}
