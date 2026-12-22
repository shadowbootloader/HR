using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Real SQLite relational stand-in for <see cref="PersonnelDbContext"/>.
/// HierarchyId is stored as text, matching <see cref="OfflinePersonnelDbContext"/>.
/// This is not SQL Server and does not prove SQL Server transaction, lock, or type behavior.
/// </summary>
internal sealed class SqlitePersonnelStore : IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    private readonly List<OfflinePersonnelDbContext> _opened = new();

    private SqlitePersonnelStore(SqliteConnection connection, DbContextOptions<PersonnelDbContext> options)
    {
        _connection = connection;
        Options = options;
        Connection = connection;
    }

    public SqliteConnection Connection { get; }
    public DbContextOptions<PersonnelDbContext> Options { get; }

    public static async Task<SqlitePersonnelStore> CreateAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys = ON;";
            await pragma.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlite(connection)
            .Options;

        var store = new SqlitePersonnelStore(connection, options);
        await using var db = store.Open();
        await db.Database.EnsureCreatedAsync();
        return store;
    }

    public OfflinePersonnelDbContext Open()
    {
        var db = new OfflinePersonnelDbContext(Options);
        _opened.Add(db);
        return db;
    }

    public OfflinePersonnelDbContext Open(params IInterceptor[] interceptors)
    {
        var builder = new DbContextOptionsBuilder<PersonnelDbContext>().UseSqlite(Connection);
        if (interceptors.Length > 0)
            builder.AddInterceptors(interceptors);
        var db = new OfflinePersonnelDbContext(builder.Options);
        _opened.Add(db);
        return db;
    }

    public SqliteDbContextFactory Factory(params IInterceptor[] interceptors)
        => new(Connection, interceptors);

    public async Task BootstrapCatalogAsync()
    {
        await using var db = Open();
        await AssessmentCatalogBootstrap.RunAsync(db);
    }

    public async Task<(Guid EmployeeId, Guid AssessmentId)> SeedEmployeeAndManagerEvalAsync()
    {
        await using var db = Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            db.MilitaryStatuses.Add(new MilitaryStatus { MilitaryStatusId = 2, Title = "پایان خدمت" });
            await db.SaveChangesAsync();
        }

        var employee = NewEmployee("0499370899", "ava-assess@example.com");
        db.Employees.Add(employee);
        Assessment assessment;
        var existing = await db.Assessments.FirstOrDefaultAsync(item => item.Code == ManagerAssessmentSeed.Code);
        if (existing == null)
        {
            assessment = AssessmentService.ToEntity(ManagerAssessmentSeed.Create(), "seed");
            db.Assessments.Add(assessment);
        }
        else
        {
            assessment = existing;
        }

        await db.SaveChangesAsync();
        return (employee.EmployeeId, assessment.AssessmentId);
    }

    public static Employee NewEmployee(string nationalCode, string email, Guid? id = null)
        => new()
        {
            EmployeeId = id ?? Guid.NewGuid(),
            FirstName = "آوا",
            LastName = "آزمون",
            FatherName = "حسن",
            NationalCode = nationalCode,
            BirthCertificateNumber = "123",
            BirthDate = new DateTime(1992, 3, 4),
            IssueDate = new DateTime(1992, 3, 5),
            Email = email,
            InsuranceNumber = "1234567890",
            GenderId = 2,
            MaritalStatusId = 1
        };

    public async ValueTask DisposeAsync()
    {
        foreach (var db in _opened)
        {
            try { await db.DisposeAsync(); }
            catch (ObjectDisposedException) { }
        }

        await _connection.DisposeAsync();
    }
}

internal sealed class SqliteDbContextFactory : IDbContextFactory<PersonnelDbContext>
{
    private readonly DbContextOptions<PersonnelDbContext> _options;

    public SqliteDbContextFactory(SqliteConnection connection, IInterceptor[]? interceptors = null)
    {
        var builder = new DbContextOptionsBuilder<PersonnelDbContext>().UseSqlite(connection);
        if (interceptors is { Length: > 0 })
            builder.AddInterceptors(interceptors);
        _options = builder.Options;
    }

    public PersonnelDbContext CreateDbContext() => new OfflinePersonnelDbContext(_options);
}

internal sealed class FailOnSaveChangesInterceptor : SaveChangesInterceptor
{
    private readonly int _failOnCall;
    private int _calls;

    public FailOnSaveChangesInterceptor(int failOnCall) => _failOnCall = failOnCall;

    public int Calls => _calls;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ThrowIfDue();
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDue();
        return ValueTask.FromResult(result);
    }

    private void ThrowIfDue()
    {
        _calls++;
        if (_calls == _failOnCall)
            throw new InvalidOperationException("forced-assessment-persistence-failure");
    }
}

internal sealed class CountingSaveChangesInterceptor : SaveChangesInterceptor
{
    public int Calls { get; private set; }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Calls++;
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Calls++;
        return ValueTask.FromResult(result);
    }
}

internal sealed class FailOnceSaveChangesInterceptor : SaveChangesInterceptor
{
    private bool _failed;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ThrowOnce();
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ThrowOnce();
        return ValueTask.FromResult(result);
    }

    private void ThrowOnce()
    {
        if (_failed) return;
        _failed = true;
        throw new InvalidOperationException("forced-assessment-persistence-failure");
    }
}
