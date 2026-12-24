using HR.Data;
using HR.Services.Data;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HR.Composition
{
    /// <summary>
    /// ریشه ترکیب. factory زمینه و سرویس داشبورد را ثبت می‌کند.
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
            services.AddTransient<DashboardWorkspaceService>();
            var logStore = new EncryptedLogStore();
            var auditLogger = new EncryptedAuditLoggerService(logStore);
            services.AddSingleton(logStore);
            services.AddSingleton(auditLogger);
            services.AddSingleton<IEncryptedAuditLogger>(auditLogger);
            services.AddSingleton(new EncryptedLoggingWorkspaceService(logStore, auditLogger));
            services.AddLogging(builder =>
            {
                builder.ClearProviders();
                builder.SetMinimumLevel(LogLevel.Information);
            });
            services.AddSingleton<ILoggerProvider>(new EncryptedLogProvider(auditLogger));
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
            options.AddInterceptors(DatabaseSaveActivityInterceptor.Instance);
        }
    }
}
