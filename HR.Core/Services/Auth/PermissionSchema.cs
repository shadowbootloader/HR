using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Auth
{
    /// <summary>
    /// ایجاد ایدمپوتنت جدول‌های مجوز و بذر پیش‌فرض نقش. پایگاه واقعی Personnel از این عامل لمس نمی‌شود؛
    /// این مسیر فقط هنگام ورود در محیط خود برنامه اجرا می‌شود.
    /// </summary>
    public static class PermissionSchema
    {
        private static readonly ConcurrentDictionary<string, byte> Ready = new(StringComparer.Ordinal);

        public static async Task EnsureAsync(PersonnelDbContext db, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(db);
            var provider = db.Database.ProviderName ?? string.Empty;
            if (provider.Contains("Sqlite", StringComparison.OrdinalIgnoreCase)
                || provider.Contains("InMemory", StringComparison.OrdinalIgnoreCase))
            {
                await SeedDefaultsAsync(db, cancellationToken);
                return;
            }

            var key = ReadyKey(db);
            if (Ready.ContainsKey(key))
                return;

            await db.Database.ExecuteSqlRawAsync(SqlServerEnsureSql, cancellationToken);
            await SeedDefaultsAsync(db, cancellationToken);
            Ready[key] = 0;
        }

        public static async Task SeedDefaultsAsync(PersonnelDbContext db, CancellationToken cancellationToken = default)
        {
            var existing = await db.RolePermissionRules
                .Select(item => item.RoleName + "\n" + item.PermissionKey)
                .ToListAsync(cancellationToken);
            var known = existing.ToHashSet(StringComparer.Ordinal);
            var now = DateTime.UtcNow;
            var added = false;

            foreach (var role in AppRoles.All)
            {
                PermissionCatalog.DefaultRoleGrants.TryGetValue(role, out var grants);
                grants ??= new HashSet<string>(StringComparer.Ordinal);
                foreach (var key in PermissionKeys.All)
                {
                    var stamp = role + "\n" + key;
                    if (!known.Add(stamp))
                        continue;

                    db.RolePermissionRules.Add(new RolePermissionRule
                    {
                        Id = Guid.NewGuid(),
                        RoleName = role,
                        PermissionKey = key,
                        IsGranted = grants.Contains(key),
                        UpdatedAt = now,
                        UpdatedBy = "سامانه"
                    });
                    added = true;
                }
            }

            if (added)
                await db.SaveChangesAsync(cancellationToken);
        }

        /// <summary>
        /// آزمون‌ها پایگاه تازه می‌سازند؛ پرچم آماده‌بودن باید بین آزمون‌ها پاک شود.
        /// </summary>
        internal static void ResetReadyForTests() => Ready.Clear();

        private static string ReadyKey(PersonnelDbContext db)
        {
            var provider = db.Database.ProviderName ?? string.Empty;
            if (!db.Database.IsRelational())
                return provider + "#nonrelational#" + RuntimeHelpers.GetHashCode(db);

            var connection = db.Database.GetDbConnection();
            if (provider.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
                return provider + "#" + RuntimeHelpers.GetHashCode(connection);

            return provider + "#" + (connection.ConnectionString ?? string.Empty);
        }

        internal const string SqlServerEnsureSql = """
IF OBJECT_ID(N'dbo.RolePermissionRule', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[RolePermissionRule](
        [Id] [uniqueidentifier] NOT NULL,
        [RoleName] [nvarchar](32) NOT NULL,
        [PermissionKey] [nvarchar](80) NOT NULL,
        [IsGranted] [bit] NOT NULL,
        [UpdatedAt] [datetime2] NOT NULL,
        [UpdatedBy] [nvarchar](100) NULL,
        CONSTRAINT [PK_RolePermissionRule] PRIMARY KEY CLUSTERED ([Id] ASC),
        CONSTRAINT [UX_RolePermissionRule_RoleKey] UNIQUE ([RoleName], [PermissionKey])
    );
END
IF OBJECT_ID(N'dbo.UserPermissionOverride', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[UserPermissionOverride](
        [Id] [uniqueidentifier] NOT NULL,
        [AppUserId] [uniqueidentifier] NOT NULL,
        [PermissionKey] [nvarchar](80) NOT NULL,
        [Effect] [nvarchar](16) NOT NULL,
        [UpdatedAt] [datetime2] NOT NULL,
        [UpdatedBy] [nvarchar](100) NULL,
        CONSTRAINT [PK_UserPermissionOverride] PRIMARY KEY CLUSTERED ([Id] ASC),
        CONSTRAINT [UX_UserPermissionOverride_UserKey] UNIQUE ([AppUserId], [PermissionKey]),
        CONSTRAINT [CK_UserPermissionOverride_Effect] CHECK ([Effect] IN (N'Inherit', N'Allow', N'Deny')),
        CONSTRAINT [FK_UserPermissionOverride_AppUser_AppUserId] FOREIGN KEY ([AppUserId]) REFERENCES [dbo].[AppUser] ([AppUserId]) ON DELETE CASCADE
    );
END
IF OBJECT_ID(N'dbo.PermissionAuditLog', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PermissionAuditLog](
        [Id] [uniqueidentifier] NOT NULL,
        [ActorUserId] [uniqueidentifier] NULL,
        [ActorName] [nvarchar](100) NOT NULL,
        [TargetKind] [nvarchar](16) NOT NULL,
        [TargetKey] [nvarchar](80) NOT NULL,
        [PermissionKey] [nvarchar](80) NOT NULL,
        [OldValue] [nvarchar](32) NOT NULL,
        [NewValue] [nvarchar](32) NOT NULL,
        [OccurredAt] [datetime2] NOT NULL,
        CONSTRAINT [PK_PermissionAuditLog] PRIMARY KEY CLUSTERED ([Id] ASC),
        CONSTRAINT [CK_PermissionAuditLog_TargetKind] CHECK ([TargetKind] IN (N'Role', N'User'))
    );
END
IF OBJECT_ID(N'dbo.PermissionAuditLog', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PermissionAuditLog_OccurredAt' AND object_id = OBJECT_ID(N'dbo.PermissionAuditLog'))
    CREATE NONCLUSTERED INDEX [IX_PermissionAuditLog_OccurredAt] ON [dbo].[PermissionAuditLog] ([OccurredAt] DESC);
""";
    }
}
