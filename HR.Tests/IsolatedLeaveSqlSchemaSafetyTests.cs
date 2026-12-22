namespace HR.Tests;

/// <summary>
/// Offline checks for isolated leave DbScript preparation and catalog guards.
/// These tests never open SQL Server, LocalDB, Personnel, or HRSmoke.
/// </summary>
public class IsolatedLeaveSqlSchemaSafetyTests
{
    [Fact]
    public void IsolatedLeaveSqlDatabase_DoesNotUseEnsureCreated()
    {
        var source = File.ReadAllText(FindRepoFile("HR.Tests", "IsolatedLeaveSqlDatabase.cs"));
        Assert.DoesNotContain("EnsureCreated", source, StringComparison.Ordinal);
        Assert.Contains("PrepareExecutableSchemaBatches", source, StringComparison.Ordinal);
        Assert.Contains("DbScript", source, StringComparison.Ordinal);
    }

    [Fact]
    public void PreparedDbScript_SkipsPersonnelSetupAndKeepsLeaveSchema()
    {
        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        var batches = IsolatedLeaveSqlDatabase.PrepareExecutableSchemaBatches();
        var owned = IsolatedLeaveSqlDatabase.CreateUniqueDatabaseName();

        Assert.True(batches.Count > 100);
        Assert.Equal(batches, SqlFixtureSafety.PrepareExecutableSchemaBatches(script));

        var combined = string.Join("\nGO\n", batches);
        Assert.Contains("CREATE TABLE [dbo].[LeaveRecord]", combined, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE [dbo].[Employee]", combined, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE [dbo].[Gender]", combined, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE [dbo].[MaritalStatus]", combined, StringComparison.Ordinal);
        Assert.Contains("[LeaveId]", combined, StringComparison.Ordinal);
        Assert.Contains("[EmployeeId]", combined, StringComparison.Ordinal);
        Assert.Contains("[LeaveType]", combined, StringComparison.Ordinal);
        Assert.Contains("[StartDate]", combined, StringComparison.Ordinal);
        Assert.Contains("[EndDate]", combined, StringComparison.Ordinal);
        Assert.Contains("[IsCancelled]", combined, StringComparison.Ordinal);
        Assert.Contains("[CreatedAt]", combined, StringComparison.Ordinal);
        Assert.Contains("[CreatedBy]", combined, StringComparison.Ordinal);
        Assert.Contains("[IsDeleted]", combined, StringComparison.Ordinal);
        Assert.Contains("PK_LeaveRecord", combined, StringComparison.Ordinal);
        Assert.Contains("IX_LeaveRecord_Employee", combined, StringComparison.Ordinal);
        Assert.Contains("DF_LeaveRecord_IsCancelled", combined, StringComparison.Ordinal);
        Assert.Contains("DF_LeaveRecord_CreatedAt", combined, StringComparison.Ordinal);
        Assert.Contains("FK_LeaveRecord_Employee", combined, StringComparison.Ordinal);
        Assert.Contains("FK_Employee_Gender", combined, StringComparison.Ordinal);
        Assert.Contains("FK_Employee_MaritalStatus", combined, StringComparison.Ordinal);
        Assert.Contains("UQ_Employee_NationalCode", combined, StringComparison.Ordinal);
        Assert.Contains("INSERT [dbo].[Gender]", combined, StringComparison.Ordinal);
        Assert.Contains("INSERT [dbo].[MaritalStatus]", combined, StringComparison.Ordinal);
        Assert.Contains("FK_EmployeeLanguage_LanguageLevel", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("FK_EmployeeLanguage_SkillLevel_ReadingLevelId", combined, StringComparison.Ordinal);

        foreach (var batch in batches)
        {
            IsolatedLeaveSqlDatabase.AssertSchemaBatchIsSafe(batch, owned);
            Assert.DoesNotContain("USE [Personnel]", batch, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("USE Personnel", batch, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("CREATE DATABASE [Personnel]", batch, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("USE [HRSmoke]", batch, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("CREATE DATABASE [HRSmoke]", batch, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("USE [master]", batch, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("USE [Personnel]", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CREATE DATABASE [Personnel]", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("USE [Personnel]", combined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CREATE DATABASE [Personnel]", combined, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("USE [Personnel]")]
    [InlineData("USE Personnel")]
    [InlineData("USE [HRSmoke]")]
    [InlineData("CREATE DATABASE [Personnel]")]
    [InlineData("CREATE DATABASE [HRSmoke]")]
    [InlineData("ALTER DATABASE Personnel SET SINGLE_USER")]
    [InlineData("DROP DATABASE [HRSmoke]")]
    [InlineData("SELECT * FROM Personnel.dbo.Employee")]
    [InlineData("SELECT * FROM [HRSmoke].[dbo].[LeaveRecord]")]
    [InlineData("SELECT * FROM HRSmoke..Employee")]
    public void UnsafeSchemaBatches_AreRejectedWithoutConnecting(string sql)
    {
        var owned = IsolatedLeaveSqlDatabase.CreateUniqueDatabaseName();
        Assert.Throws<InvalidOperationException>(() =>
            IsolatedLeaveSqlDatabase.AssertSchemaBatchIsSafe(sql, owned));
    }

    [Theory]
    [InlineData("Personnel")]
    [InlineData("HRSmoke")]
    [InlineData("master")]
    [InlineData("model")]
    [InlineData("msdb")]
    [InlineData("tempdb")]
    [InlineData("")]
    public void OpenCatalogGuard_RejectsForbiddenAndMismatchedCatalogs(string openCatalog)
    {
        var owned = IsolatedLeaveSqlDatabase.CreateUniqueDatabaseName();
        Assert.Throws<InvalidOperationException>(() =>
            IsolatedLeaveSqlDatabase.AssertOpenThrowawayCatalog(openCatalog, owned));
        Assert.Throws<InvalidOperationException>(() =>
            IsolatedLeaveSqlDatabase.AssertSchemaBatchIsSafe("CREATE TABLE dbo.LeaveRecord (LeaveId uniqueidentifier NOT NULL);", openCatalog));
    }

    [Fact]
    public void OpenCatalogGuard_AcceptsMatchingThrowawayCatalog()
    {
        var owned = IsolatedLeaveSqlDatabase.CreateUniqueDatabaseName();
        IsolatedLeaveSqlDatabase.AssertOpenThrowawayCatalog(owned, owned);
        IsolatedLeaveSqlDatabase.AssertOpenThrowawayCatalog("[" + owned + "]", owned);
        IsolatedLeaveSqlDatabase.AssertSchemaBatchIsSafe(
            "CREATE TABLE [dbo].[LeaveRecord]([LeaveId] [uniqueidentifier] NOT NULL);",
            owned);
    }

    [Fact]
    public void SchemaApply_DoesNotRequireSelfAssessmentSeed()
    {
        var catalog = File.ReadAllText(FindRepoFile("HR.Tests", "DisposableSqlCatalog.cs"));
        var isolated = File.ReadAllText(FindRepoFile("HR.Tests", "IsolatedLeaveSqlDatabase.cs"));
        Assert.Contains("SeedSelfAssessmentLevelsAsync", catalog, StringComparison.Ordinal);
        Assert.DoesNotContain("SeedSelfAssessmentLevelsAsync", isolated, StringComparison.Ordinal);
        Assert.Contains("LoadExecutableSchemaBatches", catalog, StringComparison.Ordinal);
        Assert.Contains("LoadExecutableSchemaBatches", isolated, StringComparison.Ordinal);
    }

    private static string FindRepoFile(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(relativeParts).ToArray());
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException(string.Join("/", relativeParts) + " was not found.");
    }
}
