using System.Reflection;
using HR.Services.Data;
using Microsoft.Data.SqlClient;

namespace HR.Tests;

/// <summary>
/// Permanent-delete race handling must recognize SQL Server foreign-key
/// wording, including a refused DELETE, and must ignore CHECK failures.
/// </summary>
public class EmployeeHardDeleteForeignKeyMessageTests
{
    [Theory]
    [InlineData("The DELETE statement conflicted with the REFERENCE constraint \"FK_AssessmentEvidence_Employee_EmployeeId\". The conflict occurred in database \"Personnel\", table \"dbo.AssessmentEvidence\", column 'EmployeeId'.")]
    [InlineData("The INSERT statement conflicted with the FOREIGN KEY constraint \"FK_AssessmentEvidence_Employee_EmployeeId\". The conflict occurred in database \"Personnel\", table \"dbo.Employee\", column 'EmployeeId'.")]
    [InlineData("The UPDATE statement conflicted with the FOREIGN KEY constraint \"FK_AssessmentEvidence_Employee_EmployeeId\". The conflict occurred in database \"Personnel\", table \"dbo.Employee\", column 'EmployeeId'.")]
    [InlineData("The UPDATE statement conflicted with the FOREIGN KEY SAME TABLE constraint \"FK_Employee_Employee_ManagerEmployeeId\". The conflict occurred in database \"Personnel\", table \"dbo.Employee\", column 'ManagerEmployeeId'.")]
    [InlineData("The DELETE statement conflicted with the SAME TABLE REFERENCE constraint \"FK_Employee_Employee_ManagerEmployeeId\". The conflict occurred in database \"Personnel\", table \"dbo.Employee\", column 'ManagerEmployeeId'.")]
    [InlineData("FOREIGN KEY constraint failed")]
    [InlineData("the delete statement conflicted with the reference constraint \"FK_AssessmentEvidence_Employee_EmployeeId\".")]
    [InlineData("the insert statement conflicted with the foreign key constraint \"FK_AssessmentEvidence_Employee_EmployeeId\".")]
    public void ForeignKeyMessages_AreRecognized(string message)
        => Assert.True(EmployeeHardDeleteBlockers.IsForeignKeyFailureMessage(message));

    [Theory]
    [InlineData("The INSERT statement conflicted with the CHECK constraint \"CK_Employee_Status\". The conflict occurred in database \"Personnel\", table \"dbo.Employee\", column 'Status'.")]
    [InlineData("The INSERT statement conflicted with the CHECK constraint \"CK_Employee_REFERENCE\". The conflict occurred in database \"Personnel\", table \"dbo.Employee\", column 'Status'.")]
    [InlineData("The UPDATE statement conflicted with the CHECK constraint \"CK_FOREIGN_KEY_Status\". The conflict occurred in database \"Personnel\", table \"dbo.REFERENCE\", column 'FOREIGN KEY'.")]
    public void CheckConstraintMessages_AreNotTreatedAsForeignKeyFailures(string message)
        => Assert.False(EmployeeHardDeleteBlockers.IsForeignKeyFailureMessage(message));

    [Fact]
    public void SqlException547_DeleteReference_IsForeignKeyFailure()
    {
        var sql = CreateSqlException(
            547,
            "The DELETE statement conflicted with the REFERENCE constraint \"FK_AssessmentEvidence_Employee_EmployeeId\". The conflict occurred in database \"Personnel\", table \"dbo.AssessmentEvidence\", column 'EmployeeId'.");
        Assert.Equal(547, sql.Number);
        Assert.True(EmployeeHardDeleteBlockers.IsForeignKeyFailure(sql));
        Assert.True(EmployeeHardDeleteBlockers.IsForeignKeyFailure(new InvalidOperationException("save failed", sql)));
    }

    [Fact]
    public void SqlExceptionOtherNumber_WithForeignKeyWording_IsNotForeignKeyFailure()
    {
        var sql = CreateSqlException(
            2627,
            "The INSERT statement conflicted with the FOREIGN KEY constraint \"FK_AssessmentEvidence_Employee_EmployeeId\".");
        Assert.Equal(2627, sql.Number);
        Assert.False(EmployeeHardDeleteBlockers.IsForeignKeyFailure(sql));
    }

    [Fact]
    public void SqlException547_CheckConstraint_IsNotForeignKeyFailure()
    {
        var sql = CreateSqlException(
            547,
            "The INSERT statement conflicted with the CHECK constraint \"CK_Employee_REFERENCE\". The conflict occurred in database \"Personnel\", table \"dbo.Employee\", column 'Status'.");
        Assert.Equal(547, sql.Number);
        Assert.False(EmployeeHardDeleteBlockers.IsForeignKeyFailure(sql));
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
}
