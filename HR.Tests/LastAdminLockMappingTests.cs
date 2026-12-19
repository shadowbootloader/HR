using System.Reflection;
using HR.Services.Auth;
using Microsoft.Data.SqlClient;

namespace HR.Tests;

/// <summary>
/// Offline mapping tests for SQL Server application-lock diagnostics.
/// These tests do not connect to SQL Server, LocalDB, or Personnel.
/// Live sp_getapplock execution is NOT RUN in this environment.
/// </summary>
public class LastAdminLockMappingTests
{
    [Fact]
    public void LockFailure_MapsToStableDomainMessage_AndPreservesOriginalException()
    {
        var original = new InvalidOperationException(AuthService.LastActiveAdminLockFailedMessage);
        var mapped = AuthService.MapAdminMutationLockFailure(original);

        Assert.Same(original, mapped);
        Assert.Equal(AuthService.LastActiveAdminLockFailedMessage, mapped.Message);
        Assert.True(AuthService.IsAdminMutationLockFailure(original));
    }

    [Fact]
    public void SqlError50001_IsClassifiedAsLockAcquisitionFailure()
    {
        var original = CreateSqlException(
            AuthService.SqlServerAdminMutationLockErrorNumber,
            "batch failed");

        Assert.Equal(AuthService.SqlServerAdminMutationLockErrorNumber, original.Number);

        var mapped = AuthService.MapAdminMutationLockFailure(original);

        Assert.Equal(AuthService.LastActiveAdminLockFailedMessage, mapped.Message);
        Assert.Same(original, mapped.InnerException);
        Assert.True(AuthService.IsAdminMutationLockFailure(original));
        Assert.DoesNotContain("batch failed", mapped.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sp_getapplock", mapped.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnrelatedSqlFailure_IsNotClassifiedAsApplicationLockTimeout()
    {
        const string sqlDetail = "The SELECT permission was denied on the object 'AppUser'.";
        var original = CreateSqlException(229, sqlDetail);

        Assert.Equal(229, original.Number);
        Assert.NotEqual(AuthService.SqlServerAdminMutationLockErrorNumber, original.Number);

        var mapped = AuthService.MapAdminMutationLockFailure(original);

        Assert.Equal(AuthService.AdminMutationSqlFailedMessage, mapped.Message);
        Assert.NotEqual(AuthService.LastActiveAdminLockFailedMessage, mapped.Message);
        Assert.Same(original, mapped.InnerException);
        Assert.False(AuthService.IsAdminMutationLockFailure(original));
        Assert.DoesNotContain("SELECT permission", mapped.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUser", mapped.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NestedUnrelatedSqlFailure_KeepsOriginalException_AndHidesSqlDetailsFromTheDomainMessage()
    {
        const string sqlDetail = "A network-related or instance-specific error occurred while establishing a connection to SQL Server.";
        var inner = CreateSqlException(53, sqlDetail);
        var wrapped = new InvalidOperationException("provider failure", inner);

        var mapped = AuthService.MapAdminMutationLockFailure(wrapped);

        Assert.Equal(AuthService.AdminMutationSqlFailedMessage, mapped.Message);
        Assert.Same(wrapped, mapped.InnerException);
        Assert.Same(inner, mapped.InnerException!.InnerException);
        Assert.DoesNotContain("SQL Server", mapped.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("network-related", mapped.Message, StringComparison.Ordinal);
        Assert.False(AuthService.IsAdminMutationLockFailure(wrapped));
    }

    private static SqlException CreateSqlException(int number, string message)
    {
        var collection = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
        var errorConstructor = typeof(SqlError)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(constructor => constructor.GetParameters().Length == 8);
        var error = errorConstructor.Invoke(
            new object?[] { number, (byte)0, (byte)0, "server", message, "procedure", 1, null });

        typeof(SqlErrorCollection)
            .GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(collection, new[] { error });

        var exceptionConstructor = typeof(SqlException).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            types: new[] { typeof(string), typeof(SqlErrorCollection), typeof(Exception), typeof(Guid) },
            modifiers: null);
        Assert.NotNull(exceptionConstructor);

        return (SqlException)exceptionConstructor.Invoke(
            new object?[] { message, collection, null, Guid.NewGuid() })!;
    }
}
