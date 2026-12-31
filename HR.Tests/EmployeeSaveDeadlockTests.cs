using System.Reflection;
using HR.Services.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Offline detection of SQL Server deadlock 1205, including wrapped saves.
/// Other SQL errors must keep their original messages.
/// </summary>
public class EmployeeSaveDeadlockTests
{
    private const string DeadlockText =
        "Transaction (Process ID 53) was deadlocked on lock resources with another process and has been chosen as the deadlock victim. Rerun the transaction.";

    [Fact]
    public void DirectSql1205_IsDeadlock()
    {
        var sql = CreateSqlException(1205, DeadlockText);
        Assert.Equal(1205, sql.Number);
        Assert.True(EmployeeSaveDeadlock.IsSqlDeadlock(sql));
    }

    [Fact]
    public void DbUpdateExceptionWrapping1205_IsDeadlock()
    {
        var sql = CreateSqlException(1205, DeadlockText);
        var wrapped = new DbUpdateException("An error occurred while saving the entity changes.", sql);
        Assert.True(EmployeeSaveDeadlock.IsSqlDeadlock(wrapped));
    }

    [Fact]
    public void InvalidOperationExceptionWrappingDbUpdateAnd1205_IsDeadlock()
    {
        var sql = CreateSqlException(1205, DeadlockText);
        var update = new DbUpdateException("An error occurred while saving the entity changes.", sql);
        var wrapped = new InvalidOperationException("خطا در ذخیره در پایگاه داده: " + DeadlockText, update);
        Assert.True(EmployeeSaveDeadlock.IsSqlDeadlock(wrapped));
    }

    [Fact]
    public void InvalidOperationExceptionWrappingSql1205_IsDeadlock()
    {
        var sql = CreateSqlException(1205, DeadlockText);
        Assert.True(EmployeeSaveDeadlock.IsSqlDeadlock(new InvalidOperationException("save failed", sql)));
    }

    [Theory]
    [InlineData(547, "The UPDATE statement conflicted with the FOREIGN KEY constraint \"FK_Employee_Department\".")]
    [InlineData(2601, "Cannot insert duplicate key row in object 'dbo.Employee' with unique index 'UX_Employee_NationalCode'.")]
    [InlineData(2627, "Violation of UNIQUE KEY constraint 'UQ_Employee_NationalCode'.")]
    [InlineData(1204, "The instance of the SQL Server Database Engine cannot obtain a LOCK resource at this time.")]
    [InlineData(-2, "Timeout expired.")]
    public void OtherSqlErrors_AreNotDeadlocks(int number, string message)
    {
        var sql = CreateSqlException(number, message);
        Assert.Equal(number, sql.Number);
        Assert.False(EmployeeSaveDeadlock.IsSqlDeadlock(sql));
        Assert.False(EmployeeSaveDeadlock.IsSqlDeadlock(new DbUpdateException(message, sql)));
        Assert.False(EmployeeSaveDeadlock.IsSqlDeadlock(new InvalidOperationException(message, sql)));
    }

    [Fact]
    public void DeadlockWordingWithoutSql1205_IsNotMatched()
    {
        var sql = CreateSqlException(50000, DeadlockText);
        Assert.False(EmployeeSaveDeadlock.IsSqlDeadlock(sql));
        Assert.False(EmployeeSaveDeadlock.IsSqlDeadlock(new InvalidOperationException(DeadlockText)));
    }

    [Fact]
    public void PersianMessage_SaysNothingWasSavedAndAskToRetry()
    {
        Assert.Equal(
            "ذخیره انجام نشد و هیچ تغییری ثبت نشد. لطفاً دوباره تلاش کنید.",
            EmployeeSaveDeadlock.NothingSavedRetryMessage);
        Assert.Contains("هیچ تغییری ثبت نشد", EmployeeSaveDeadlock.NothingSavedRetryMessage, StringComparison.Ordinal);
        Assert.Contains("دوباره تلاش کنید", EmployeeSaveDeadlock.NothingSavedRetryMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void EmployeeAndJobProfilePages_UseTheDeadlockHelper()
    {
        var employeePage = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "AddEmployeePage.xaml.cs"));
        Assert.Contains("EmployeeSaveDeadlock.IsSqlDeadlock(ex)", employeePage, StringComparison.Ordinal);
        Assert.Contains("EmployeeSaveDeadlock.NothingSavedRetryMessage", employeePage, StringComparison.Ordinal);
        Assert.Contains("ClearPendingDrafts()", employeePage, StringComparison.Ordinal);
        var saveCatch = employeePage.IndexOf("if (EmployeeSaveDeadlock.IsSqlDeadlock(ex))", StringComparison.Ordinal);
        var lastClear = employeePage.LastIndexOf("interviewSection?.ClearPendingDrafts();", StringComparison.Ordinal);
        Assert.True(lastClear >= 0 && saveCatch > lastClear, "Pending interview drafts must be cleared only after a successful save.");
        Assert.DoesNotContain("ClearPendingDrafts", employeePage[saveCatch..], StringComparison.Ordinal);

        var profilePage = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "JobProfilesPage.xaml.cs"));
        Assert.Contains("EmployeeSaveDeadlock.IsSqlDeadlock(ex)", profilePage, StringComparison.Ordinal);
        Assert.Contains("EmployeeSaveDeadlock.NothingSavedRetryMessage", profilePage, StringComparison.Ordinal);
    }

    private static SqlException CreateSqlException(int number, string message)
    {
        var collection = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
        var error = (SqlError)typeof(SqlError)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(ctor => ctor.GetParameters().Length == 8)
            .Invoke([number, (byte)1, (byte)16, "server", message, "proc", 1, null]);
        typeof(SqlErrorCollection)
            .GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(collection, [error]);
        return (SqlException)typeof(SqlException)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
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
}
