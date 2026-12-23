using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Files;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Isolated SQLite + temporary filesystem fixture. SQL Server is never used.
/// Temporary directories are deleted in <see cref="DisposeAsync"/>.
/// </summary>
internal sealed class OfflineFilesystemFixture : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    public string ConnectionString { get; private set; } = null!;
    public string StorageRoot { get; private set; } = null!;
    public FileStorageService Storage { get; private set; } = null!;
    public List<string> Scratch { get; } = new();

    public async Task InitializeAsync()
    {
        ConnectionString = "Data Source=file:hroff" + Guid.NewGuid().ToString("N") + "?mode=memory&cache=shared";
        _connection = new SqliteConnection(ConnectionString);
        await _connection.OpenAsync();
        StorageRoot = Path.Combine(Path.GetTempPath(), "hr-off-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(StorageRoot);
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, StorageRoot);
        Storage = new FileStorageService(StorageRoot);
        FileStorageService.TestBeforeDelete = null;
        FileConsistencyScope.ClearAbandonedPendingStates();

        await using var db = CreateWriterContext();
        await db.Database.EnsureCreatedAsync();
        await SeedLookupsAsync(db);
        DiLifetimeSupport.SignInHr();
    }

    public async Task DisposeAsync()
    {
        FileStorageService.TestBeforeDelete = null;
        FileConsistencyScope.ClearAbandonedPendingStates();
        AuthSession.SignOut();
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, null);
        await _connection.DisposeAsync();
        TryDeleteDirectory(StorageRoot);
        foreach (var folder in Scratch)
            TryDeleteDirectory(folder);
    }

    public SqlitePersonnelDbContext CreateWriterContext(params IInterceptor[] interceptors)
        => new(BuildOptions(interceptors));

    public SqliteReadDb CreateReadDb()
        => new(ConnectionString);

    public SqliteTrackingContext CreateTrackingContext(params IInterceptor[] interceptors)
        => new(BuildOptions(interceptors));

    public SqliteTrackingFactory CreateFactory(params IInterceptor[] interceptors)
        => new(_connection, interceptors);

    public DbContextOptions<PersonnelDbContext> BuildOptions(params IInterceptor[] interceptors)
    {
        var builder = new DbContextOptionsBuilder<PersonnelDbContext>().UseSqlite(_connection);
        if (interceptors.Length > 0)
            builder.AddInterceptors(interceptors);
        return builder.Options;
    }

    public string Stage(string name, byte[] bytes, FileKind kind)
    {
        var folder = Path.Combine(Path.GetTempPath(), "hr-off-src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Scratch.Add(folder);
        var source = Path.Combine(folder, name);
        File.WriteAllBytes(source, bytes);
        return Storage.Stage(source, kind).RelativePath;
    }

    public void AssertReadable(string relativePath, byte[] expected)
    {
        var full = Storage.FullPath(relativePath);
        Assert.True(File.Exists(full), "Expected file to exist: " + relativePath);
        Assert.Equal(expected, File.ReadAllBytes(full));
    }

    public static Employee NewEmployee(string tag)
    {
        var id = Guid.NewGuid();
        var national = DiLifetimeSupport.NextNationalCode();
        return new Employee
        {
            EmployeeId = id,
            FirstName = "آوا",
            LastName = "فایل",
            FatherName = "رضا",
            NationalCode = national,
            BirthCertificateNumber = "12",
            BirthDate = new DateTime(1992, 3, 4),
            IssueDate = new DateTime(1992, 3, 5),
            Email = tag + "-" + id.ToString("N")[..8] + "@example.com",
            InsuranceNumber = "1234567890",
            GenderId = 2,
            MaritalStatusId = 1,
            Supplement = new EmployeeSupplement
            {
                EmployeeSupplementId = Guid.NewGuid(),
                PositionTitle = "کارشناس",
                PersonnelCode = "FS-" + id.ToString("N")[..8],
                InsuranceTypeId = 1,
                CooperationTypeId = 1,
                StartDate = new DateTime(2020, 1, 1),
                Salary = 0
            }
        };
    }

    public static Employee Clone(Employee source) => new()
    {
        EmployeeId = source.EmployeeId,
        FirstName = source.FirstName,
        LastName = source.LastName,
        FatherName = source.FatherName,
        NationalCode = source.NationalCode,
        BirthCertificateNumber = source.BirthCertificateNumber,
        BirthDate = source.BirthDate,
        IssueDate = source.IssueDate,
        Email = source.Email,
        InsuranceNumber = source.InsuranceNumber,
        GenderId = source.GenderId,
        MaritalStatusId = source.MaritalStatusId,
        Supplement = source.Supplement == null ? null : new EmployeeSupplement
        {
            EmployeeSupplementId = source.Supplement.EmployeeSupplementId,
            EmployeeId = source.EmployeeId,
            PositionTitle = source.Supplement.PositionTitle,
            PersonnelCode = source.Supplement.PersonnelCode,
            InsuranceTypeId = source.Supplement.InsuranceTypeId,
            CooperationTypeId = source.Supplement.CooperationTypeId,
            StartDate = source.Supplement.StartDate,
            Salary = source.Supplement.Salary
        },
        PersonFiles = source.PersonFiles.Select(file => new PersonFile
        {
            PersonFileId = file.PersonFileId,
            EmployeeId = source.EmployeeId,
            FileTypeId = file.FileTypeId,
            FileAddress = file.FileAddress,
            FileSize = file.FileSize
        }).ToList()
    };

    public string AttachFile(Employee employee, string fileName, byte[] bytes, byte fileTypeId)
    {
        var kind = fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? FileKind.Image : FileKind.Document;
        var staged = Stage(fileName, bytes, kind);
        employee.PersonFiles.Add(new PersonFile
        {
            PersonFileId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            FileTypeId = fileTypeId,
            FileAddress = staged
        });
        return staged;
    }

    public static InterviewDraft NewDraft(
        string interviewer,
        string notes,
        string? transcript = null,
        string? audio = null) => new()
    {
        HeldOn = new DateTime(2026, 11, 1),
        Interviewer = interviewer,
        Notes = notes,
        TranscriptPath = transcript,
        AudioPath = audio
    };

    private static async Task SeedLookupsAsync(PersonnelDbContext db)
    {
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        db.FileTypes.Add(new FileType { FileTypeId = 1, Title = "رزومه" });
        db.FileTypes.Add(new FileType { FileTypeId = 2, Title = "عکس پرسنلی" });
        db.DocumentTypes.Add(new DocumentType { DocumentTypeId = 1, Title = "رزومه" });
        db.DocumentTypes.Add(new DocumentType { DocumentTypeId = 2, Title = "عکس پرسنلی" });
        db.DocumentTypes.Add(new DocumentType { DocumentTypeId = 3, Title = DocumentLinkService.LogoTypeTitle });
        await db.SaveChangesAsync();
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal sealed class FailOnSqlSubstringInterceptor : DbCommandInterceptor
{
    private readonly string _substring;
    private readonly string? _alsoContains;
    private readonly string _message;

    public FailOnSqlSubstringInterceptor(string substring, string message, string? alsoContains = null)
    {
        _substring = substring;
        _alsoContains = alsoContains;
        _message = message;
    }

    public bool SawMatch { get; private set; }

    public override InterceptionResult<int> NonQueryExecuting(
        System.Data.Common.DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result)
    {
        Inspect(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        System.Data.Common.DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Inspect(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<System.Data.Common.DbDataReader> ReaderExecuting(
        System.Data.Common.DbCommand command,
        CommandEventData eventData,
        InterceptionResult<System.Data.Common.DbDataReader> result)
    {
        Inspect(command);
        return result;
    }

    public override ValueTask<InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
        System.Data.Common.DbCommand command,
        CommandEventData eventData,
        InterceptionResult<System.Data.Common.DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Inspect(command);
        return ValueTask.FromResult(result);
    }

    private void Inspect(System.Data.Common.DbCommand command)
    {
        if (!command.CommandText.Contains(_substring, StringComparison.OrdinalIgnoreCase))
            return;
        if (_alsoContains != null &&
            !command.CommandText.Contains(_alsoContains, StringComparison.OrdinalIgnoreCase))
            return;

        SawMatch = true;
        throw new InvalidOperationException(_message);
    }
}
