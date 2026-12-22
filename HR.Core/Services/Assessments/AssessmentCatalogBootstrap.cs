using HR.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// تنها مسیر بدون نشست برای بذر کاتالوگ آزمون. خواندن‌ها این مسیر را صدا نمی‌زنند.
    /// بذر صریح مدیر از <see cref="AssessmentService.SeedCatalogAsync"/> است.
    /// </summary>
    public static class AssessmentCatalogBootstrap
    {
        private static readonly AsyncLocal<int> Depth = new();

        public static bool IsActive => Depth.Value > 0;

        public static void RequireSeedAuthorization()
        {
            if (IsActive)
                return;

            HR.Services.Auth.AccessGuard.RequireAdmin();
        }

        public static async Task RunAsync(IDbContextFactory<PersonnelDbContext> factory)
        {
            ArgumentNullException.ThrowIfNull(factory);
            Depth.Value++;
            try
            {
                using var service = new AssessmentService(factory);
                await service.SeedCatalogAsync();
            }
            finally
            {
                Depth.Value--;
            }
        }

        public static async Task RunAsync(PersonnelDbContext db)
        {
            ArgumentNullException.ThrowIfNull(db);
            Depth.Value++;
            try
            {
                using var service = new AssessmentService(db);
                await service.SeedCatalogAsync();
            }
            finally
            {
                Depth.Value--;
            }
        }
    }
}
