using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// اتصال نسخه سیاست تجمیع به چرخه. هیچ محاسبه‌ای را خودکار شروع نمی‌کند.
    /// </summary>
    public sealed class EvaluationCycleAggregationPolicyService : IEvaluationCycleAggregationPolicyService
    {
        public const string RoleDeniedMessage =
            "اتصال سیاست تجمیع فقط برای نقش منابع انسانی یا مدیر مجاز است.";
        public const string MissingCycleMessage = "چرخه ارزیابی یافت نشد.";
        public const string ClosedCycleMessage =
            "چرخه بسته‌شده است و سیاست تجمیع آن قابل تغییر نیست.";
        public const string PublishedResultsMessage =
            "نتایج این چرخه قبلاً با همین سیاست منتشر شده‌اند. تغییر سیاست باعث می‌شود نتایج یک چرخه قابل مقایسه نباشند.";
        public const string MissingVersionMessage = "نسخه سیاست تجمیع یافت نشد.";
        public const string UnpublishedVersionMessage = "فقط نسخه منتشرشده سیاست تجمیع قابل اتصال است.";
        public const string InactivePolicyMessage = "سیاست تجمیع غیرفعال قابل اتصال نیست.";
        public const string InvalidScopeMessage = "دامنه نوع ارزیابی نسخه سیاست باید «همه» باشد.";
        public const string WeightSumMessage = "جمع وزن منابع نسخه سیاست باید دقیقاً برابر ۱۰۰ باشد.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public EvaluationCycleAggregationPolicyService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public Task SetAsync(Guid cycleId, Guid? policyVersionId, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.Aggregation",
                "AttachPolicy",
                "EvaluationCycle",
                () => SetCoreAsync(cycleId, policyVersionId, ct),
                cycleId.ToString());

        private async Task SetCoreAsync(Guid cycleId, Guid? policyVersionId, CancellationToken ct)
        {
            RequireAttachAccess();
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireAttachAccess();

            await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, cycleId, async () =>
            {
                var cycle = await db.EvaluationCycles.FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                    ?? throw new InvalidOperationException(MissingCycleMessage);

                if (cycle.AggregationPolicyVersionId == policyVersionId)
                    return;

                if (EvaluationCycleStatuses.IsClosed(cycle.Status))
                    throw new InvalidOperationException(ClosedCycleMessage);

                if (string.Equals(cycle.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal)
                    && await HasPublishedAggregateAsync(db, cycleId, ct))
                {
                    throw new InvalidOperationException(PublishedResultsMessage);
                }

                if (policyVersionId is Guid versionId)
                    await RequireAttachableVersionAsync(db, versionId, ct);

                var drafts = await db.EvaluationAggregates
                    .Where(item => item.EvaluationCycleId == cycleId
                        && item.Status == EvaluationAggregateStatuses.Draft)
                    .ToListAsync(ct);
                foreach (var draft in drafts)
                    draft.Status = EvaluationAggregateStatuses.Superseded;

                var previous = cycle.AggregationPolicyVersionId;
                cycle.AggregationPolicyVersionId = policyVersionId;
                EvaluationCycleEventWriter.Append(
                    db,
                    cycle.Id,
                    cycle.Status,
                    cycle.Status,
                    AttachReason(previous, policyVersionId));
                await db.SaveChangesAsync(ct);
            });
        }

        internal static string AttachReason(Guid? previous, Guid? next)
            => "سیاست تجمیع چرخه از "
                + (previous?.ToString() ?? "بدون سیاست")
                + " به "
                + (next?.ToString() ?? "بدون سیاست")
                + " تغییر کرد.";

        private static async Task<bool> HasPublishedAggregateAsync(
            PersonnelDbContext db,
            Guid cycleId,
            CancellationToken ct)
        {
            var rows = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycleId)
                .Select(item => new { item.Status, item.BreakdownJson })
                .ToListAsync(ct);
            foreach (var row in rows)
            {
                if (row.Status == EvaluationAggregateStatuses.Published)
                    return true;
                if (EvaluationAggregationBreakdown.HasPublishTime(row.BreakdownJson))
                    return true;
            }

            return false;
        }

        private static async Task RequireAttachableVersionAsync(
            PersonnelDbContext db,
            Guid versionId,
            CancellationToken ct)
        {
            var version = await db.AggregationPolicyVersions.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == versionId, ct)
                ?? throw new InvalidOperationException(MissingVersionMessage);
            if (version.PublishedAt == null || !version.IsImmutable)
                throw new InvalidOperationException(UnpublishedVersionMessage);
            if (!string.Equals(version.EvaluationTypeScope, AggregationPolicyScopes.All, StringComparison.Ordinal))
                throw new InvalidOperationException(InvalidScopeMessage);

            var policy = await db.AggregationPolicies.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == version.PolicyId, ct)
                ?? throw new InvalidOperationException(MissingVersionMessage);
            if (!policy.IsActive)
                throw new InvalidOperationException(InactivePolicyMessage);

            var weights = await db.AggregationPolicySourceWeights.AsNoTracking()
                .Where(item => item.PolicyVersionId == versionId)
                .Select(item => item.WeightPercent)
                .ToListAsync(ct);
            if (weights.Count == 0 || weights.Sum() != 100m)
                throw new InvalidOperationException(WeightSumMessage);
        }

        private static void RequireAttachAccess()
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            if (!AppRoles.CanManagePeople(AuthSession.Current?.Roles))
            {
                var denied = new UnauthorizedAccessException(RoleDeniedMessage);
                EncryptedAudit.AccessDenied("EvaluationCycleAggregationPolicyService.RequireAttachAccess", denied);
                throw denied;
            }
        }
    }
}
