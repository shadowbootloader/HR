using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Compensation;
using HR.Services.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Offline checks for the assignment job-profile lock and SQL deadlock 1205 mapping.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
public class AssignmentProfileDeadlockTests
{
    [Fact]
    public async Task SqliteAssignmentLock_IsSkipped_AndAssignmentStillSaves()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "hr",
            Roles = new[] { AppRoles.Hr }
        });
        await using var store = await SqlitePersonnelStore.CreateAsync();
        try
        {
            var profiles = new JobProfileService(store.Factory());
            var employeeId = await SeedEmployeeAsync(store);
            var current = await profiles.CreateJobProfileAsync(Profile("JP-SQLI-C", "جاری"));
            var destination = await profiles.CreateJobProfileAsync(Profile("JP-SQLI-D", "مقصد"));
            await profiles.AssignEmployeeJobProfileAsync(employeeId, current.Id, new DateTime(2025, 1, 1), true);

            var commands = new List<string>();
            await using (var db = store.Open(new CaptureSqlInterceptor(commands)))
            {
                Assert.False(db.Database.IsSqlServer());
                await using var tx = await db.Database.BeginTransactionAsync();
                await CompensationAutoRecalc.LockJobProfilesForAssignmentSaveAsync(db, employeeId, destination.Id);
                await CompensationAutoRecalc.LockCurrentJobProfileForEmployeeSaveAsync(db, employeeId);
                await CompensationAutoRecalc.LockForJobProfileChangeAsync(db, destination.Id);
                await tx.CommitAsync();
            }

            Assert.DoesNotContain(commands, sql => sql.Contains("UPDLOCK", StringComparison.OrdinalIgnoreCase));

            var assigned = await profiles.AssignEmployeeJobProfileAsync(
                employeeId, destination.Id, new DateTime(2026, 1, 1), true);
            Assert.Equal(destination.Id, assigned.JobProfileId);

            await using var verify = store.Open();
            var open = await verify.EmployeeJobAssignments.SingleAsync(item =>
                item.EmployeeId == employeeId && item.IsPrimary && item.EffectiveTo == null);
            Assert.Equal(destination.Id, open.JobProfileId);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task AssignmentLock_WithoutTransaction_DoesNotRun()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var commands = new List<string>();
        await using var db = store.Open(new CaptureSqlInterceptor(commands));
        await CompensationAutoRecalc.LockJobProfilesForAssignmentSaveAsync(db, Guid.NewGuid(), Guid.NewGuid());
        Assert.Empty(commands);
        Assert.Null(db.Database.CurrentTransaction);
    }

    [Fact]
    public void AssignmentSave_TakesJobProfileLockBeforeFirstWrite()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Assessments", "JobProfileService.cs"));
        var method = source.IndexOf("public async Task<EmployeeJobAssignmentRecord> AssignEmployeeJobProfileAsync(", StringComparison.Ordinal);
        Assert.True(method >= 0);
        var body = source[method..];
        var next = body.IndexOf("public async Task<EmployeeJobAssignmentRecord?> GetEmployeeActiveJobProfileAsync(", StringComparison.Ordinal);
        Assert.True(next > 0);
        body = body[..next];

        var begin = body.IndexOf("BeginTransactionAsync", StringComparison.Ordinal);
        var lockCall = body.IndexOf("LockJobProfilesForAssignmentSaveAsync", StringComparison.Ordinal);
        var firstWrite = body.IndexOf("SaveChangesAsync", StringComparison.Ordinal);
        Assert.True(begin >= 0 && lockCall > begin && firstWrite > lockCall);

        var helper = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Compensation", "CompensationAutoRecalc.cs"));
        Assert.Contains("LockJobProfilesForAssignmentSaveAsync", helper, StringComparison.Ordinal);
        Assert.Contains("IsSqlServer()", helper, StringComparison.Ordinal);
        Assert.Contains("CurrentTransaction == null", helper, StringComparison.Ordinal);
        Assert.Contains("UPDLOCK, HOLDLOCK, ROWLOCK", helper, StringComparison.Ordinal);
        Assert.Contains("OPENJSON", helper, StringComparison.Ordinal);
        Assert.Contains("INDEX(PK_JobProfile)", helper, StringComparison.Ordinal);
        Assert.Contains("ids.Sort()", helper, StringComparison.Ordinal);
    }

    [Fact]
    public void AssignmentPathDeadlock_MapsToNothingSavedRetryMessage()
    {
        var sql = CreateSqlException(1205,
            "Transaction (Process ID 53) was deadlocked on lock resources with another process and has been chosen as the deadlock victim. Rerun the transaction.");
        var wrapped = new InvalidOperationException("assignment failed", new DbUpdateException("save failed", sql));
        Assert.True(EmployeeSaveDeadlock.IsSqlDeadlock(sql));
        Assert.True(EmployeeSaveDeadlock.IsSqlDeadlock(wrapped));
        Assert.Equal(
            "ذخیره انجام نشد و هیچ تغییری ثبت نشد. لطفاً دوباره تلاش کنید.",
            AssignmentSaveErrorText(wrapped));

        var other = new InvalidOperationException(JobProfileService.InactiveProfileMessage);
        Assert.False(EmployeeSaveDeadlock.IsSqlDeadlock(other));
        Assert.Equal(JobProfileService.InactiveProfileMessage, AssignmentSaveErrorText(other));
    }

    [Fact]
    public void AssignmentPages_MapDeadlockAndKeepTheForm()
    {
        var pages = Directory.GetFiles(Path.Combine(FindRepoRoot(), "HR", "Pages"), "*.xaml.cs");
        var assignmentPages = pages
            .Select(path => (path, text: File.ReadAllText(path)))
            .Where(item => item.text.Contains("AssignEmployeeJobProfileAsync", StringComparison.Ordinal))
            .ToList();

        foreach (var page in assignmentPages)
        {
            Assert.Contains("EmployeeSaveDeadlock.IsSqlDeadlock", page.text, StringComparison.Ordinal);
            Assert.Contains("EmployeeSaveDeadlock.NothingSavedRetryMessage", page.text, StringComparison.Ordinal);
        }

        var service = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Assessments", "JobProfileService.cs"));
        Assert.Contains("AssignEmployeeJobProfileAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("EmployeeSaveDeadlock.NothingSavedRetryMessage", service, StringComparison.Ordinal);
    }

    private static string AssignmentSaveErrorText(Exception ex)
        => EmployeeSaveDeadlock.IsSqlDeadlock(ex)
            ? EmployeeSaveDeadlock.NothingSavedRetryMessage
            : ex.Message;

    private static JobProfileRecord Profile(string code, string title)
        => new()
        {
            Code = code,
            Title = title,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            IsActive = true
        };

    private static async Task<Guid> SeedEmployeeAsync(SqlitePersonnelStore store)
    {
        await using var db = store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var employee = SqlitePersonnelStore.NewEmployee("3100009001", "assign-lock@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private static SqlException CreateSqlException(int number, string message)
    {
        var collection = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
        var error = (SqlError)typeof(SqlError)
            .GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Single(ctor => ctor.GetParameters().Length == 8)
            .Invoke([number, (byte)1, (byte)16, "server", message, "proc", 1, null]);
        typeof(SqlErrorCollection)
            .GetMethod("Add", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(collection, [error]);
        return (SqlException)typeof(SqlException)
            .GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Single(ctor => ctor.GetParameters().Length == 4 && ctor.GetParameters()[1].ParameterType == typeof(SqlErrorCollection))
            .Invoke([message, collection, null, Guid.NewGuid()]);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    private sealed class CaptureSqlInterceptor : DbCommandInterceptor
    {
        private readonly List<string> _commands;

        public CaptureSqlInterceptor(List<string> commands) => _commands = commands;

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            _commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            _commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result)
        {
            _commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            _commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}
