using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Services;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

internal static class DiLifetimeSupport
{
    public const string DummySql =
        "Server=127.0.0.1,1;Database=unused;Connect Timeout=1;Pooling=false;TrustServerCertificate=True";

    public static void SignInHr()
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "di-lifetime",
            DisplayName = "آزمون عمر زمینه",
            Roles = new[] { AppRoles.Hr }
        });

    public static Employee ValidEmployee(string nationalCode, string personnelCode, string emailLocal)
        => new()
        {
            EmployeeId = Guid.NewGuid(),
            FirstName = "آوا",
            LastName = "عمر",
            FatherName = "رضا",
            NationalCode = nationalCode,
            BirthCertificateNumber = "12",
            BirthDate = new DateTime(1992, 3, 4),
            IssueDate = new DateTime(1992, 3, 5),
            Email = emailLocal + "@example.com",
            InsuranceNumber = "1234567890",
            GenderId = 2,
            MaritalStatusId = 1,
            Supplement = new EmployeeSupplement
            {
                PositionTitle = "کارشناس",
                PersonnelCode = personnelCode,
                InsuranceTypeId = 1,
                CooperationTypeId = 1,
                StartDate = new DateTime(2020, 1, 1),
                Salary = 0
            }
        };

    private static int _nationalSeed = 200000000;

    public static string NextNationalCode()
    {
        while (true)
        {
            var n = Interlocked.Increment(ref _nationalSeed);
            if (n >= 999999999)
                throw new InvalidOperationException("کد ملی معتبر ساخته نشد.");

            var nine = n.ToString("D9");
            var sum = 0;
            for (var i = 0; i < 9; i++)
                sum += (nine[i] - '0') * (10 - i);
            var remainder = sum % 11;
            var check = remainder < 2 ? remainder : 11 - remainder;
            var code = nine + check;
            if (NationalCode.IsValid(code))
                return code;
        }
    }
}

internal sealed class TrackingFactory : IDbContextFactory<PersonnelDbContext>, IDisposable
{
    private readonly Func<TrackingContext> _create;
    private int _createCalls;

    public TrackingFactory(Func<TrackingContext>? create = null)
    {
        _create = create ?? (() => new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: false));
    }

    public int CreateCalls => _createCalls;
    public bool Disposed { get; private set; }
    public List<TrackingContext> Created { get; } = new();
    public Exception? CreateError { get; set; }
    public Action? BeforeReturn { get; set; }
    public TaskCompletionSource<TrackingContext>? CreatedSignal { get; set; }

    public PersonnelDbContext CreateDbContext()
    {
        Interlocked.Increment(ref _createCalls);
        if (CreateError != null)
            throw CreateError;

        var context = _create();
        lock (Created)
            Created.Add(context);
        CreatedSignal?.TrySetResult(context);
        BeforeReturn?.Invoke();
        return context;
    }

    public void Dispose() => Disposed = true;
}

internal sealed class TrackingContext : PersonnelDbContext
{
    public TrackingContext(string connectionString, bool useHierarchyId, params IInterceptor[] interceptors)
        : base(Build(connectionString, useHierarchyId, interceptors))
    {
    }

    public int DisposeCalls { get; private set; }
    public int DisposeAsyncCalls { get; private set; }
    public int SaveChangesCalls { get; private set; }
    public Func<int, Exception?>? SaveChangesError { get; set; }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        SaveChangesCalls++;
        var error = SaveChangesError?.Invoke(SaveChangesCalls);
        if (error != null) throw error;
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        SaveChangesCalls++;
        var error = SaveChangesError?.Invoke(SaveChangesCalls);
        if (error != null) throw error;
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override void Dispose()
    {
        DisposeCalls++;
        base.Dispose();
    }

    public override ValueTask DisposeAsync()
    {
        DisposeAsyncCalls++;
        DisposeCalls++;
        return base.DisposeAsync();
    }

    public bool IsDisposed
    {
        get
        {
            try
            {
                _ = Database.GetDbConnection();
                return false;
            }
            catch (ObjectDisposedException)
            {
                return true;
            }
        }
    }

    private static DbContextOptions<PersonnelDbContext> Build(
        string connectionString,
        bool useHierarchyId,
        IInterceptor[] interceptors)
    {
        var builder = new DbContextOptionsBuilder<PersonnelDbContext>();
        builder.UseSqlServer(connectionString, sql =>
        {
            if (useHierarchyId)
                sql.UseHierarchyId();
        });
        if (interceptors.Length > 0)
            builder.AddInterceptors(interceptors);
        return builder.Options;
    }
}

internal sealed class HoldAndCancelInterceptor : DbCommandInterceptor, IDbConnectionInterceptor
{
    private readonly TaskCompletionSource<DbContext> _entered;
    private readonly Task _release;
    private readonly CancellationToken _cancellation;

    public HoldAndCancelInterceptor(
        TaskCompletionSource<DbContext> entered,
        Task release,
        CancellationToken cancellation = default)
    {
        _entered = entered;
        _release = release;
        _cancellation = cancellation;
    }

    public InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
        => result;

    public async ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context != null)
            _entered.TrySetResult(eventData.Context);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cancellation);
        await _release.WaitAsync(linked.Token);
        linked.Token.ThrowIfCancellationRequested();
        return result;
    }
}

internal sealed class RecordingInterceptor : DbCommandInterceptor, IDbTransactionInterceptor
{
    public List<DbContext> CommandContexts { get; } = new();
    public List<string> CommandTexts { get; } = new();
    public List<bool> CommandHadTransaction { get; } = new();
    public int TransactionStarts { get; private set; }
    public int TransactionCommits { get; private set; }
    public int TransactionRollbacks { get; private set; }
    public Exception? CommitError { get; set; }
    public Exception? TransactionStartError { get; set; }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        Record(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Record(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result)
    {
        Record(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Record(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result)
    {
        Record(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        Record(command, eventData);
        return ValueTask.FromResult(result);
    }

    public ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection,
        TransactionStartingEventData eventData,
        InterceptionResult<DbTransaction> result,
        CancellationToken cancellationToken = default)
    {
        if (TransactionStartError != null)
            throw TransactionStartError;
        return ValueTask.FromResult(result);
    }

    public DbTransaction TransactionStarted(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result)
    {
        TransactionStarts++;
        return result;
    }

    public ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        TransactionStarts++;
        return ValueTask.FromResult(result);
    }

    public ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        if (CommitError != null)
            throw CommitError;
        return ValueTask.FromResult(result);
    }

    public void TransactionCommitted(
        DbTransaction transaction,
        TransactionEndEventData eventData)
        => TransactionCommits++;

    public Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        TransactionCommits++;
        return Task.CompletedTask;
    }

    public void TransactionRolledBack(
        DbTransaction transaction,
        TransactionEndEventData eventData)
        => TransactionRollbacks++;

    public Task TransactionRolledBackAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        TransactionRollbacks++;
        return Task.CompletedTask;
    }

    private void Record(DbCommand command, CommandEventData eventData)
    {
        if (eventData.Context == null) return;
        lock (CommandContexts)
        {
            CommandContexts.Add(eventData.Context);
            CommandTexts.Add(command.CommandText);
            CommandHadTransaction.Add(eventData.Context.Database.CurrentTransaction != null);
        }
    }
}
