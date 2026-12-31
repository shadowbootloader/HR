using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using HR.Data;
using HR.Data.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HR.Services.Auth
{
    /// <summary>
    /// Unified SERIALIZABLE / READ COMMITTED + transaction-owned applock protocol.
    /// SQLite skips <c>sp_getapplock</c> and uses process gates that mirror catalog names.
    /// Live SQL Server execution is not claimed by this helper.
    /// </summary>
    internal static class AuthConcurrency
    {
        public const string JoinedLastAdminIsolationMessage =
            "تغییر مدیران سامانه باید داخل تراکنش Serializable انجام شود.";
        public const string LockOrderViolationMessage =
            "ترتیب قفل همزمانی رعایت نشد.";
        public const string IncompleteCatalogMessage =
            "نقش ناشناخته است. نقش‌های مجاز: مدیر، منابع انسانی، بیننده.";
        public const string CatalogChangedMessage =
            "کاتالوگ نقش‌ها هم‌زمان تغییر کرد. دوباره تلاش کنید.";
        public const string LoginLockTimeoutMessage =
            "قفل ورود گرفته نشد. دوباره تلاش کنید.";
        public const string GenericLockTimeoutMessage =
            "قفل همزمانی گرفته نشد. دوباره تلاش کنید.";
        public const string LockDeadlockMessage =
            "تعارض همزمانی رخ داد. دوباره تلاش کنید.";
        public const string LockParameterMessage =
            "پیکربندی قفل همزمانی نامعتبر است.";
        public const string HardDeleteSetChangedMessage =
            "پیوند کاربران این کارمند هم‌زمان تغییر کرد. دوباره تلاش کنید.";

        private static readonly ConcurrentDictionary<string, SemaphoreSlim> ProcessGates = new(StringComparer.Ordinal);
        private static readonly ConditionalWeakTable<DbContext, TransactionLedger> Ledgers = new();

        static AuthConcurrency()
        {
            DbContextLifetime.Disposed += ReleaseContext;
        }

        internal static readonly AsyncLocal<Func<string, string, int, CancellationToken, Task<int>>?> AppLockOverride = new();
        internal static readonly AsyncLocal<List<AuthLockTraceEntry>?> Trace = new();
        internal static readonly AsyncLocal<int> OwnedAttempts = new();

        public static IDisposable BeginTrace(List<AuthLockTraceEntry> entries)
        {
            var previous = Trace.Value;
            Trace.Value = entries;
            return new TraceScope(previous);
        }

        public static async Task<bool> ObserveRoleCatalogCompleteAsync(
            PersonnelDbContext db,
            CancellationToken cancellationToken)
        {
            if (db.Database.CurrentTransaction != null)
            {
                throw new InvalidOperationException(
                    "Role catalog completeness observation must run before BeginTransaction.");
            }

            RecordSql("ObserveRoleCatalogComplete");
            var names = await db.Roles
                .AsNoTracking()
                .Select(role => role.Name)
                .ToListAsync(cancellationToken);
            return AppRoles.All.All(required => names.Contains(required, StringComparer.Ordinal));
        }

        public static async Task<RoleCatalogGrant> AcquireRoleCatalogAsync(
            PersonnelDbContext db,
            bool joined,
            bool? observedComplete,
            bool seederMayInsert,
            int timeoutMs,
            CancellationToken cancellationToken)
        {
            AuthLockMode mode;
            if (joined)
            {
                mode = seederMayInsert ? AuthLockMode.Exclusive : AuthLockMode.Shared;
            }
            else if (observedComplete == true)
            {
                mode = AuthLockMode.Shared;
            }
            else
            {
                mode = AuthLockMode.Exclusive;
            }

            await AcquireAsync(
                db,
                new AuthLockRequest(
                    AuthLockCatalog.OrderRoleCatalog,
                    AuthLockCatalog.RoleCatalog,
                    mode,
                    timeoutMs),
                cancellationToken);

            return new RoleCatalogGrant(mode, joined, seederMayInsert);
        }

        public static async Task ApplyRoleCatalogAfterGrantAsync(
            PersonnelDbContext db,
            RoleCatalogGrant grant,
            bool adminRecheckOnly,
            CancellationToken cancellationToken)
        {
            RecordSql("RoleCatalogReRead");
            var names = await db.Roles
                .AsNoTracking()
                .Select(role => role.Name)
                .ToListAsync(cancellationToken);
            var complete = AppRoles.All.All(required => names.Contains(required, StringComparer.Ordinal));

            if (complete)
                return;

            if (adminRecheckOnly || grant.Mode == AuthLockMode.Shared)
            {
                if (grant.Mode == AuthLockMode.Shared)
                    throw new RoleCatalogRetryableException(CatalogChangedMessage);

                throw new InvalidOperationException(IncompleteCatalogMessage);
            }

            await InsertMissingRolesAsync(db, names, cancellationToken);
        }

        public static Task AcquireLastActiveAdminAsync(PersonnelDbContext db, CancellationToken cancellationToken)
            => AcquireAsync(
                db,
                new AuthLockRequest(
                    AuthLockCatalog.OrderLastActiveAdmin,
                    AuthLockCatalog.LastActiveAdmin,
                    AuthLockMode.Exclusive,
                    AuthLockCatalog.DefaultTimeoutMs),
                cancellationToken);

        public static Task AcquireInitialAdminAsync(PersonnelDbContext db, CancellationToken cancellationToken)
            => AcquireAsync(
                db,
                new AuthLockRequest(
                    AuthLockCatalog.OrderInitialAdmin,
                    AuthLockCatalog.InitialAdmin,
                    AuthLockMode.Exclusive,
                    AuthLockCatalog.DefaultTimeoutMs),
                cancellationToken);

        public static Task AcquireAppUserCreateAsync(PersonnelDbContext db, CancellationToken cancellationToken)
            => AcquireAsync(
                db,
                new AuthLockRequest(
                    AuthLockCatalog.OrderAppUserCreate,
                    AuthLockCatalog.AppUserCreate,
                    AuthLockMode.Exclusive,
                    AuthLockCatalog.DefaultTimeoutMs),
                cancellationToken);

        public static Task AcquireEmployeeAsync(
            PersonnelDbContext db,
            Guid employeeId,
            CancellationToken cancellationToken)
            => AcquireAsync(
                db,
                new AuthLockRequest(
                    AuthLockCatalog.OrderEmployee,
                    AuthLockCatalog.Employee(employeeId),
                    AuthLockMode.Exclusive,
                    AuthLockCatalog.DefaultTimeoutMs),
                cancellationToken);

        public static Task AcquireAppUserAsync(
            PersonnelDbContext db,
            Guid appUserId,
            int timeoutMs,
            CancellationToken cancellationToken)
            => AcquireAsync(
                db,
                new AuthLockRequest(
                    AuthLockCatalog.OrderAppUser,
                    AuthLockCatalog.AppUser(appUserId),
                    AuthLockMode.Exclusive,
                    timeoutMs,
                    appUserId),
                cancellationToken);

        public static async Task AcquireAppUsersAscendingAsync(
            PersonnelDbContext db,
            IEnumerable<Guid> appUserIds,
            int timeoutMs,
            CancellationToken cancellationToken)
        {
            foreach (var id in appUserIds.Distinct().OrderBy(item => item))
                await AcquireAppUserAsync(db, id, timeoutMs, cancellationToken);
        }

        public static bool LedgerHoldsAnyAppUserLock(PersonnelDbContext db)
        {
            var ledger = GetLedger(db);
            ledger.Sync(db);
            return ledger.Held.Any(item => item.Order == AuthLockCatalog.OrderAppUser);
        }

        public static async Task ProveSerializableIfJoinedAsync(
            PersonnelDbContext db,
            CancellationToken cancellationToken)
        {
            var transaction = db.Database.CurrentTransaction
                ?? throw new InvalidOperationException(JoinedLastAdminIsolationMessage);

            if (db.Database.IsSqlServer())
            {
                var level = await db.Database
                    .SqlQueryRaw<int>(
                        """
                        SELECT transaction_isolation_level AS [Value]
                        FROM sys.dm_exec_sessions
                        WHERE session_id = @@SPID
                        """)
                    .SingleAsync(cancellationToken);
                if (level != 4)
                    throw new InvalidOperationException(JoinedLastAdminIsolationMessage);
                return;
            }

            if (string.Equals(db.Database.ProviderName, "Microsoft.EntityFrameworkCore.Sqlite", StringComparison.Ordinal))
            {
                var dbTransaction = transaction.GetDbTransaction();
                if (dbTransaction.IsolationLevel != IsolationLevel.Serializable)
                    throw new InvalidOperationException(JoinedLastAdminIsolationMessage);

                var pragma = await ReadSqlitePragmaAsync(db, "read_uncommitted", cancellationToken);
                if (pragma != 0)
                    throw new InvalidOperationException(JoinedLastAdminIsolationMessage);
                return;
            }

            throw new InvalidOperationException(JoinedLastAdminIsolationMessage);
        }

        public static async Task<T> ExecuteOwnedRetryAsync<T>(
            PersonnelDbContext db,
            Func<Task<T>> action,
            CancellationToken cancellationToken)
        {
            var owns = db.Database.CurrentTransaction == null;
            var attempt = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                attempt++;
                OwnedAttempts.Value = attempt;
                try
                {
                    return await action();
                }
                catch (Exception ex) when (owns && attempt < AuthLockCatalog.OwnedRetryLimit && IsRetryableOwnedFailure(ex))
                {
                    ReleaseOwnedProcessGates(db);
                }
            }
        }

        public static Task ExecuteOwnedRetryAsync(
            PersonnelDbContext db,
            Func<Task> action,
            CancellationToken cancellationToken)
            => ExecuteOwnedRetryAsync(db, async () =>
            {
                await action();
                return true;
            }, cancellationToken);

        public static bool IsRetryableOwnedFailure(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is AuthLockTimeoutException or AuthLockDeadlockException or RoleCatalogRetryableException)
                    return true;
                if (current is SqlException sql && SqlExceptionIsDeadlock(sql))
                    return true;
            }

            return false;
        }

        internal static bool ExceptionIsSqlDeadlock(Exception? exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is SqlException sql && SqlExceptionIsDeadlock(sql))
                    return true;
            }

            return false;
        }

        public static Exception ClassifyAppLockResult(int code, string resource, int timeoutMs = AuthLockCatalog.DefaultTimeoutMs)
        {
            return code switch
            {
                -1 => new AuthLockTimeoutException(resource, TimeoutMessage(resource, timeoutMs)),
                -2 => new OperationCanceledException("Application lock acquisition was canceled."),
                -3 => new AuthLockDeadlockException(resource, LockDeadlockMessage),
                -999 => new AuthLockParameterException(resource, LockParameterMessage),
                < 0 => new AuthLockParameterException(resource, LockParameterMessage),
                _ => new ArgumentOutOfRangeException(nameof(code), code, "Successful applock codes are 0 and 1.")
            };
        }

        public static Exception ClassifySqlFailure(Exception exception, string resource, CancellationToken cancellationToken)
        {
            if (exception is OperationCanceledException)
                return exception;

            if (cancellationToken.IsCancellationRequested)
                return new OperationCanceledException(cancellationToken);

            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is SqlException sql)
                {
                    if (SqlExceptionIsCancel(sql))
                        return new OperationCanceledException("SQL command was canceled.", sql, cancellationToken);
                    if (SqlExceptionIsDeadlock(sql))
                        return new AuthLockDeadlockException(resource, LockDeadlockMessage, sql);
                }
            }

            return exception;
        }

        public static void ReleaseOwnedProcessGates(PersonnelDbContext db)
        {
            var ledger = GetLedger(db);
            ledger.ReleaseProcessGates();
            ledger.Clear();
        }

        public static void ReleaseContext(DbContext db)
        {
            if (!Ledgers.TryGetValue(db, out var ledger))
                return;

            ledger.ReleaseProcessGates();
            ledger.Clear();
        }

        public static async Task<(AppUser? User, IReadOnlyList<string> RoleNames)> LoadFreshLoginStateAsync(
            PersonnelDbContext db,
            Guid appUserId,
            CancellationToken cancellationToken)
        {
            var tracked = db.ChangeTracker.Entries<AppUser>()
                .FirstOrDefault(entry => entry.Entity.AppUserId == appUserId);

            AppUser? user;
            if (tracked != null)
            {
                await tracked.ReloadAsync(cancellationToken);
                if (tracked.State == EntityState.Detached)
                    return (null, Array.Empty<string>());
                user = tracked.Entity;
            }
            else
            {
                user = await db.AppUsers
                    .FirstOrDefaultAsync(item => item.AppUserId == appUserId, cancellationToken);
                if (user == null)
                    return (null, Array.Empty<string>());
            }

            RecordSql("LoginRoleProjection");
            var roleNames = await db.UserRoles
                .AsNoTracking()
                .Where(link => link.AppUserId == appUserId)
                .Select(link => link.Role.Name)
                .ToListAsync(cancellationToken);

            return (user, roleNames);
        }

        public static async Task<AppUser?> ReloadTrackedUserWithRolesAsync(
            PersonnelDbContext db,
            Guid appUserId,
            CancellationToken cancellationToken)
        {
            foreach (var roleEntry in db.ChangeTracker.Entries<UserRole>()
                         .Where(entry => entry.Entity.AppUserId == appUserId)
                         .ToList())
            {
                roleEntry.State = EntityState.Detached;
            }

            var tracked = db.ChangeTracker.Entries<AppUser>()
                .FirstOrDefault(entry => entry.Entity.AppUserId == appUserId);

            if (tracked == null)
            {
                RecordSql("AdminUserRoleLoad");
                return await db.AppUsers
                    .Include(user => user.Roles)
                    .ThenInclude(link => link.Role)
                    .FirstOrDefaultAsync(user => user.AppUserId == appUserId, cancellationToken);
            }

            await tracked.ReloadAsync(cancellationToken);
            if (tracked.State == EntityState.Detached)
                return null;

            var user = tracked.Entity;
            user.Roles ??= new List<UserRole>();
            user.Roles.Clear();

            var collection = db.Entry(user).Collection(item => item.Roles);
            collection.IsLoaded = false;
            RecordSql("AdminUserRoleLoad");
            await collection.Query()
                .Include(link => link.Role)
                .LoadAsync(cancellationToken);

            return user;
        }

        public static async Task<AppUser?> ReloadTrackedUserAsync(
            PersonnelDbContext db,
            Guid appUserId,
            CancellationToken cancellationToken)
        {
            var tracked = db.ChangeTracker.Entries<AppUser>()
                .FirstOrDefault(entry => entry.Entity.AppUserId == appUserId);
            if (tracked != null)
            {
                await tracked.ReloadAsync(cancellationToken);
                return tracked.State == EntityState.Detached ? null : tracked.Entity;
            }

            return await db.AppUsers.FirstOrDefaultAsync(user => user.AppUserId == appUserId, cancellationToken);
        }

        public static async Task<Guid?> DiscoverUserIdByUsernameAsync(
            PersonnelDbContext db,
            string username,
            CancellationToken cancellationToken)
        {
            RecordSql("LoginIdentityLookup");
            return await db.AppUsers
                .AsNoTracking()
                .Where(user => user.Username == username)
                .Select(user => (Guid?)user.AppUserId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public static async Task<List<Guid>> DiscoverLinkedUserIdsAsync(
            PersonnelDbContext db,
            Guid employeeId,
            CancellationToken cancellationToken)
        {
            return await db.AppUsers
                .AsNoTracking()
                .Where(user => user.EmployeeId == employeeId)
                .Select(user => user.AppUserId)
                .ToListAsync(cancellationToken);
        }

        private static async Task AcquireAsync(
            PersonnelDbContext db,
            AuthLockRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (db.Database.CurrentTransaction == null)
            {
                throw new InvalidOperationException(
                    "Application locks require an open transaction.");
            }

            var ledger = GetLedger(db);
            ledger.Sync(db);
            ledger.EnsureCanAcquire(request);

            if (ledger.Holds(request.Resource))
            {
                Record(request, granted: true, reentrant: true, code: 0);
                return;
            }

            Record(request, granted: false, reentrant: false, code: null);

            int code;
            SemaphoreSlim? processGate = null;
            try
            {
                if (AppLockOverride.Value != null)
                {
                    if (!db.Database.IsSqlServer())
                    {
                        processGate = ProcessGates.GetOrAdd(request.Resource, _ => new SemaphoreSlim(1, 1));
                        await processGate.WaitAsync(cancellationToken);
                    }

                    code = await AppLockOverride.Value(
                        request.Resource,
                        request.Mode == AuthLockMode.Shared ? AuthLockCatalog.ModeShared : AuthLockCatalog.ModeExclusive,
                        request.TimeoutMs,
                        cancellationToken);
                }
                else if (db.Database.IsSqlServer())
                {
                    code = await ExecuteSqlServerAppLockAsync(db, request, cancellationToken);
                }
                else
                {
                    processGate = ProcessGates.GetOrAdd(request.Resource, _ => new SemaphoreSlim(1, 1));
                    await processGate.WaitAsync(cancellationToken);
                    code = 0;
                }
            }
            catch (Exception ex)
            {
                processGate?.Release();
                throw ClassifySqlFailure(ex, request.Resource, cancellationToken);
            }

            if (code is 0 or 1)
            {
                ledger.Record(request, processGate);
                Record(request, granted: true, reentrant: false, code: code);
                return;
            }

            processGate?.Release();
            Record(request, granted: false, reentrant: false, code: code);
            throw ClassifyAppLockResult(code, request.Resource, request.TimeoutMs);
        }

        private static async Task<int> ExecuteSqlServerAppLockAsync(
            PersonnelDbContext db,
            AuthLockRequest request,
            CancellationToken cancellationToken)
        {
            var mode = request.Mode == AuthLockMode.Shared
                ? AuthLockCatalog.ModeShared
                : AuthLockCatalog.ModeExclusive;

            var rows = await db.Database
                .SqlQueryRaw<int>(
                    """
                    DECLARE @lockResult int;
                    EXEC @lockResult = sys.sp_getapplock
                        @Resource = {0},
                        @LockMode = {1},
                        @LockOwner = N'Transaction',
                        @LockTimeout = {2},
                        @DbPrincipal = N'public';
                    SELECT @lockResult AS [Value];
                    """,
                    request.Resource,
                    mode,
                    request.TimeoutMs)
                .ToListAsync(cancellationToken);

            if (rows.Count != 1)
                throw new AuthLockParameterException(request.Resource, LockParameterMessage);

            return rows[0];
        }

        private static async Task InsertMissingRolesAsync(
            PersonnelDbContext db,
            List<string> existing,
            CancellationToken cancellationToken)
        {
            var nextId = (byte)((await db.Roles.Select(role => (int?)role.RoleId).MaxAsync(cancellationToken) ?? 0) + 1);
            foreach (var name in AppRoles.All)
            {
                if (existing.Contains(name, StringComparer.Ordinal))
                    continue;
                db.Roles.Add(new Role { RoleId = nextId++, Name = name });
            }

            if (db.ChangeTracker.HasChanges())
                await db.SaveChangesAsync(cancellationToken);
        }

        private static async Task<long> ReadSqlitePragmaAsync(
            PersonnelDbContext db,
            string pragma,
            CancellationToken cancellationToken)
        {
            var connection = db.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
                await connection.OpenAsync(cancellationToken);

            await using var command = connection.CreateCommand();
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = "PRAGMA " + pragma + ";";
            var value = await command.ExecuteScalarAsync(cancellationToken);
            return Convert.ToInt64(value);
        }

        private static TransactionLedger GetLedger(DbContext db)
            => Ledgers.GetValue(db, _ => new TransactionLedger());

        private static string TimeoutMessage(string resource, int timeoutMs)
        {
            if (resource == AuthLockCatalog.LastActiveAdmin)
                return AuthService.LastActiveAdminLockFailedMessage;
            if (timeoutMs == AuthLockCatalog.LoginTimeoutMs &&
                resource.StartsWith(AuthLockCatalog.AppUserPrefix, StringComparison.Ordinal))
            {
                return LoginLockTimeoutMessage;
            }

            return GenericLockTimeoutMessage;
        }

        private static bool SqlExceptionIsDeadlock(SqlException exception)
        {
            if (exception.Number == 1205)
                return true;
            foreach (SqlError error in exception.Errors)
            {
                if (error.Number == 1205)
                    return true;
            }

            return false;
        }

        private static bool SqlExceptionIsCancel(SqlException exception)
        {
            foreach (SqlError error in exception.Errors)
            {
                if (error.Number == 0 &&
                    error.Message.Contains("Operation cancelled by user", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (error.Number == 3980)
                    return true;
            }

            return exception.Message.Contains("Operation cancelled by user", StringComparison.OrdinalIgnoreCase);
        }

        private static void Record(AuthLockRequest request, bool granted, bool reentrant, int? code)
        {
            Trace.Value?.Add(new AuthLockTraceEntry(
                "lock",
                request.Order,
                request.Resource,
                request.Mode.ToString(),
                granted,
                reentrant,
                code));
        }

        private static void RecordSql(string name)
        {
            Trace.Value?.Add(new AuthLockTraceEntry("sql", 0, name, string.Empty, true, false, null));
        }

        private sealed class TraceScope : IDisposable
        {
            private readonly List<AuthLockTraceEntry>? _previous;

            public TraceScope(List<AuthLockTraceEntry>? previous) => _previous = previous;

            public void Dispose() => Trace.Value = _previous;
        }

        private sealed class TransactionLedger
        {
            private IDbContextTransaction? _transaction;
            public List<HeldLock> Held { get; } = new();

            public void Sync(DbContext db)
            {
                var current = db.Database.CurrentTransaction;
                if (!ReferenceEquals(_transaction, current))
                {
                    ReleaseProcessGates();
                    Held.Clear();
                    _transaction = current;
                }
            }

            public bool Holds(string resource)
                => Held.Any(item => item.Resource == resource);

            public void EnsureCanAcquire(AuthLockRequest request)
            {
                if (Held.Count == 0)
                    return;

                var highest = Held.Max(item => item.Order);
                if (request.Order < highest)
                    throw new InvalidOperationException(LockOrderViolationMessage);

                if (request.Resource == AuthLockCatalog.RoleCatalog)
                {
                    var existing = Held.FirstOrDefault(item => item.Resource == AuthLockCatalog.RoleCatalog);
                    if (existing != null && existing.Mode != request.Mode)
                        throw new InvalidOperationException(LockOrderViolationMessage);
                }

                if (request.Order == AuthLockCatalog.OrderAppUser && request.AppUserId is Guid requested)
                {
                    var heldIds = Held
                        .Where(item => item.Order == AuthLockCatalog.OrderAppUser && item.AppUserId.HasValue)
                        .Select(item => item.AppUserId!.Value)
                        .ToList();
                    if (heldIds.Count > 0 && heldIds.Any(id => AuthLockCatalog.CompareAppUserIds(requested, id) < 0) &&
                        !heldIds.Contains(requested))
                    {
                        throw new InvalidOperationException(LockOrderViolationMessage);
                    }
                }
            }

            public void Record(AuthLockRequest request, SemaphoreSlim? processGate)
            {
                Held.Add(new HeldLock(request.Order, request.Resource, request.Mode, request.AppUserId, processGate));
            }

            public void ReleaseProcessGates()
            {
                foreach (var held in Held)
                    held.ProcessGate?.Release();
            }

            public void Clear()
            {
                Held.Clear();
                _transaction = null;
            }
        }

        private sealed record HeldLock(
            int Order,
            string Resource,
            AuthLockMode Mode,
            Guid? AppUserId,
            SemaphoreSlim? ProcessGate);
    }

    internal readonly record struct RoleCatalogGrant(AuthLockMode Mode, bool Joined, bool SeederMayInsert);

    public sealed record AuthLockTraceEntry(
        string Kind,
        int Order,
        string Resource,
        string Mode,
        bool Granted,
        bool Reentrant,
        int? Code);
}
