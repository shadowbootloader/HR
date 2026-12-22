using HR.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Compensation
{
    /// <summary>
    /// قلاب محاسبه مجدد پس از تغییر سمت یا شرایط. عملیات اصلی منابع انسانی را به‌خاطر نبود جدول قدیمی نمی‌شکند.
    /// </summary>
    public static class CompensationAutoRecalc
    {
        public static async Task AfterEmployeeChangeAsync(
            PersonnelDbContext db,
            Guid employeeId,
            string triggerReason,
            CancellationToken ct = default)
        {
            if (employeeId == Guid.Empty)
                return;

            try
            {
                var service = new CompensationPolicyService(db);
                await service.RecalculateEmployeeOnContextAsync(db, employeeId, triggerReason, forceLog: false, ct);
            }
            catch (Exception ex) when (IsMissingCompensationSchema(ex))
            {
                // پایگاه هنوز ارتقا نیافته است. تغییر پرونده نباید به‌خاطر جدول جدید شکست بخورد.
            }
        }

        public static async Task AfterEmployeeChangeAsync(
            IDbContextFactory<PersonnelDbContext> factory,
            Guid employeeId,
            string triggerReason,
            CancellationToken ct = default)
        {
            if (employeeId == Guid.Empty)
                return;

            try
            {
                await using var db = await factory.CreateDbContextAsync(ct);
                await AfterEmployeeChangeAsync(db, employeeId, triggerReason, ct);
            }
            catch (Exception ex) when (IsMissingCompensationSchema(ex))
            {
            }
        }

        public static async Task AfterJobProfileChangeAsync(
            IDbContextFactory<PersonnelDbContext> factory,
            Guid jobProfileId,
            string triggerReason,
            CancellationToken ct = default)
        {
            if (jobProfileId == Guid.Empty)
                return;

            try
            {
                await using var db = await factory.CreateDbContextAsync(ct);
                var service = new CompensationPolicyService(db);
                await service.RecalculateForJobProfileOnContextAsync(db, jobProfileId, triggerReason, ct);
            }
            catch (Exception ex) when (IsMissingCompensationSchema(ex))
            {
            }
        }

        private static bool IsMissingCompensationSchema(Exception ex)
        {
            var text = ex.GetBaseException().Message ?? string.Empty;
            return text.Contains("CompensationPolicyRule", StringComparison.OrdinalIgnoreCase)
                || text.Contains("EmployeeCompensationSnapshot", StringComparison.OrdinalIgnoreCase)
                || text.Contains("CompensationAdjustmentLog", StringComparison.OrdinalIgnoreCase)
                || text.Contains("no such table", StringComparison.OrdinalIgnoreCase);
        }
    }
}
