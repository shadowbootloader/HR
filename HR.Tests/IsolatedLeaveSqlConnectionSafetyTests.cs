namespace HR.Tests;

/// <summary>
/// Offline checks for the isolated leave SQL connection-string guard.
/// These tests never open SQL Server, LocalDB, Personnel, or HRSmoke.
/// </summary>
public class IsolatedLeaveSqlConnectionSafetyTests
{
    [Fact]
    public void ConnectionString_AllowsLocalDbHrSmokeInstance_WithUniqueThrowawayCatalog()
    {
        IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(
            @"Server=(localdb)\HRSmoke;Database=HR_LEAVE_CONCURRENCY_abc123;Trusted_Connection=True;TrustServerCertificate=True");

        var generated = IsolatedLeaveSqlDatabase.CreateUniqueDatabaseName();
        IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(
            @"Server=(localdb)\HRSmoke;Initial Catalog=" + generated + ";Trusted_Connection=True");
    }

    [Theory]
    [InlineData(@"Server=(localdb)\HRSmoke;Initial Catalog=Personnel;Trusted_Connection=True")]
    [InlineData(@"Server=localhost;Database=personnel;Trusted_Connection=True")]
    [InlineData(@"Data Source=127.0.0.1;Initial Catalog=PERSONNEL;Trusted_Connection=True")]
    [InlineData(@"Server=.\SQLEXPRESS;Database=[Personnel];Trusted_Connection=True")]
    public void ConnectionString_RejectsPersonnelCatalog_OnAnyServer(string connectionString)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(connectionString));
        Assert.Contains("Personnel", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(@"Server=(localdb)\HRSmoke;Initial Catalog=HRSmoke;Trusted_Connection=True")]
    [InlineData(@"Server=localhost;Database=hrsmoke;Trusted_Connection=True")]
    [InlineData(@"Data Source=127.0.0.1;Initial Catalog=HRSMOKE;Trusted_Connection=True")]
    [InlineData(@"Server=.\SQLEXPRESS;Database=[HRSmoke];Trusted_Connection=True")]
    public void ConnectionString_RejectsHrSmokeCatalog_OnAnyServer(string connectionString)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(connectionString));
        Assert.Contains("HRSmoke", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(@"Server=(localdb)\HRSmoke;Trusted_Connection=True")]
    [InlineData(@"Server=(localdb)\HRSmoke;Database=;Trusted_Connection=True")]
    [InlineData(@"Server=(localdb)\HRSmoke;Database=master;Trusted_Connection=True")]
    [InlineData(@"Server=(localdb)\HRSmoke;Initial Catalog=model;Trusted_Connection=True")]
    [InlineData(@"Server=(localdb)\HRSmoke;Database=msdb;Trusted_Connection=True")]
    [InlineData(@"Server=(localdb)\HRSmoke;Database=tempdb;Trusted_Connection=True")]
    public void ConnectionString_RejectsEmptyDefaultAndSystemCatalogs(string connectionString)
    {
        Assert.Throws<InvalidOperationException>(() =>
            IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(connectionString));
    }
}
