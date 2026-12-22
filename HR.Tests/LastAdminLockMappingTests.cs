using HR.Services.Auth;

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

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void SuccessfulAppLockCodes_AreNotClassifiedAsFailures(int code)
    {
        var classified = AuthConcurrency.ClassifyAppLockResult(code, AuthLockCatalog.LastActiveAdmin);
        var error = Assert.IsType<ArgumentOutOfRangeException>(classified);
        Assert.Equal(code, error.ActualValue);
        Assert.False(classified is AuthLockTimeoutException or AuthLockDeadlockException or AuthLockParameterException);
        Assert.False(classified is OperationCanceledException);
    }

    [Fact]
    public void TimeoutMinusOne_OnLastAdmin_MapsToLastAdminLockFailedMessage()
    {
        var classified = AuthConcurrency.ClassifyAppLockResult(-1, AuthLockCatalog.LastActiveAdmin);
        var timeout = Assert.IsType<AuthLockTimeoutException>(classified);
        Assert.IsNotType<OperationCanceledException>(classified);
        Assert.Equal(AuthService.LastActiveAdminLockFailedMessage, timeout.Message);

        var mapped = AuthService.MapAdminMutationLockFailure(timeout);
        Assert.Equal(AuthService.LastActiveAdminLockFailedMessage, mapped.Message);
        Assert.Same(timeout, mapped.InnerException);
        Assert.True(AuthService.IsAdminMutationLockFailure(mapped));
    }

    [Fact]
    public void TimeoutMinusOne_OnLoginUserLock_UsesLoginTimeoutMessage()
    {
        var classified = AuthConcurrency.ClassifyAppLockResult(
            -1,
            AuthLockCatalog.AppUser(Guid.NewGuid()),
            AuthLockCatalog.LoginTimeoutMs);
        var timeout = Assert.IsType<AuthLockTimeoutException>(classified);
        Assert.Equal(AuthConcurrency.LoginLockTimeoutMessage, timeout.Message);
        Assert.NotEqual(AuthService.LastActiveAdminLockFailedMessage, timeout.Message);
    }

    [Fact]
    public void CancelMinusTwo_IsOperationCanceled_AndIsNotATimeoutMessage()
    {
        var classified = AuthConcurrency.ClassifyAppLockResult(-2, AuthLockCatalog.LastActiveAdmin);
        Assert.IsType<OperationCanceledException>(classified);
        Assert.NotEqual(AuthService.LastActiveAdminLockFailedMessage, classified.Message);
        Assert.NotEqual(AuthConcurrency.LoginLockTimeoutMessage, classified.Message);
    }

    [Fact]
    public void DeadlockMinusThree_IsClassifiedSeparately_AndJoinedRetryIsDisabled()
    {
        var classified = AuthConcurrency.ClassifyAppLockResult(-3, AuthLockCatalog.RoleCatalog);
        var deadlock = Assert.IsType<AuthLockDeadlockException>(classified);
        Assert.Equal(AuthConcurrency.LockDeadlockMessage, deadlock.Message);
        Assert.True(AuthConcurrency.IsRetryableOwnedFailure(deadlock));
    }

    [Theory]
    [InlineData(-999)]
    [InlineData(-42)]
    public void ParameterAndUnknownNegativeCodes_FailClosedWithoutRetry(int code)
    {
        var classified = AuthConcurrency.ClassifyAppLockResult(code, AuthLockCatalog.AppUserCreate);
        var parameter = Assert.IsType<AuthLockParameterException>(classified);
        Assert.Equal(AuthConcurrency.LockParameterMessage, parameter.Message);
        Assert.False(AuthConcurrency.IsRetryableOwnedFailure(parameter));
    }

    [Fact]
    public void UnrelatedSqlFailure_IsNotClassifiedAsApplicationLockTimeout()
    {
        var original = new InvalidOperationException("provider failure");
        var mapped = AuthService.MapAdminMutationLockFailure(original);

        Assert.Equal(AuthService.AdminMutationSqlFailedMessage, mapped.Message);
        Assert.NotEqual(AuthService.LastActiveAdminLockFailedMessage, mapped.Message);
        Assert.Same(original, mapped.InnerException);
        Assert.False(AuthService.IsAdminMutationLockFailure(original));
    }
}
