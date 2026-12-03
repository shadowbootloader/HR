using HR.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HR.Composition
{
    /// <summary>
    /// ریشه ترکیب. فقط factory زمینه را ثبت می‌کند و هیچ سرویس صفحه‌ای را جایگزین نمی‌کند.
    /// </summary>
    public static class AppComposition
    {
        public static ServiceProvider Build()
        {
            var services = new ServiceCollection();
            services.AddDbContextFactory<PersonnelDbContext>(Configure, ServiceLifetime.Singleton);
            // ثبت پیش‌فرض، خود زمینه را scoped هم می‌کند. حل آن از ریشه، یک زمینه برای کل فرآیند نگه می‌داشت.
            var shared = services.FirstOrDefault(item => item.ServiceType == typeof(PersonnelDbContext));
            if (shared != null)
                services.Remove(shared);
            return services.BuildServiceProvider();
        }

        /// <summary>
        /// همان اتصال و hierarchyid که OnConfiguring در حالت پیکربندی‌نشده می‌گذارد.
        /// </summary>
        public static void Configure(DbContextOptionsBuilder options)
        {
            options.UseSqlServer(PersonnelConnection.Resolve(), sql =>
            {
                sql.UseHierarchyId();
            });
        }
    }
}
