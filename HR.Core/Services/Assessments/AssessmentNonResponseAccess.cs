using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// چه کسی ردیف بدون پاسخ را می‌بیند. کارمند ارزیابی‌شده هیچ ردیفی درباره خودش نمی‌بیند.
    /// ردیف همتا و نوع ناشناخته فقط برای نقش منابع انسانی یا مدیر سامانه است.
    /// </summary>
    public static class AssessmentNonResponseAccess
    {
        public const string HiddenIdMessage = "این شناسه قابل استفاده نیست.";
        public const string HiddenRecordMessage = "این ثبت انجام نشد.";
        public const string ListDeniedMessage = "مشاهده ثبت‌های بدون پاسخ برای شما مجاز نیست.";

        public static bool IsAssessedEmployee(Guid employeeId)
            => AuthSession.Current?.EmployeeId == employeeId;

        public static bool IsHrOrAdmin()
            => AppRoles.CanManagePeople(AuthSession.Current?.Roles);

        public static async Task<bool> CanSeeAsync(
            PersonnelDbContext db,
            Guid employeeId,
            string? evaluationType)
        {
            ArgumentNullException.ThrowIfNull(db);
            if (IsAssessedEmployee(employeeId))
                return false;
            if (!PermissionRuntime.Has(PermissionKeys.AssessmentsWrite))
                return false;

            try
            {
                AssessmentAccess.RequireRecordAttempt(employeeId, evaluationType);
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }

            if (IsHrOrAdmin())
                return true;

            var type = EvaluationTypes.Normalize(evaluationType);
            if (!EvaluationTypes.IsDefined(type) || type == EvaluationTypes.Peer)
                return false;

            return await CanRecordTypeAsync(db, employeeId, type);
        }

        public static async Task<bool> CanRecordTypeAsync(
            PersonnelDbContext db,
            Guid employeeId,
            string? evaluationType)
        {
            ArgumentNullException.ThrowIfNull(db);
            try
            {
                AssessmentAccess.RequireRecordAttempt(employeeId, evaluationType);
                await AssessmentAssessorRules.PrepareRecordingAssessorAsync(db, employeeId, evaluationType);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        public static async Task RequireListAccessAsync(PersonnelDbContext db, Guid employeeId)
        {
            ArgumentNullException.ThrowIfNull(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (IsAssessedEmployee(employeeId))
                return;

            if (!await db.Employees.AsNoTracking().AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted))
                throw new InvalidOperationException("کارمند انتخاب‌شده وجود ندارد.");

            if (IsHrOrAdmin())
                return;

            foreach (var type in EvaluationTypes.All)
            {
                if (await CanRecordTypeAsync(db, employeeId, type))
                    return;
            }

            throw new UnauthorizedAccessException(ListDeniedMessage);
        }
    }
}
