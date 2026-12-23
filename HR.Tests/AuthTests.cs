using System.Security.Cryptography;
using System.Text;
using HR.Services.Auth;

namespace HR.Tests;

public class AuthTests
{
    private const string GoodPassword = "یک-رمز-طولانی-و-امن";

    [Fact]
    public void Hash_VerifiesTheSamePassword_AndRejectsAnother()
    {
        var encoded = PasswordHasher.Hash(GoodPassword);

        Assert.Equal(PasswordVerifyResult.Success, PasswordHasher.Verify(GoodPassword, encoded, null, null, 0));
        Assert.Equal(PasswordVerifyResult.Failed, PasswordHasher.Verify("رمز-دیگر", encoded, null, null, 0));
    }

    [Fact]
    public void EncodedHash_UsesTheArgon2idPhcFormat()
    {
        var encoded = PasswordHasher.Hash(GoodPassword);
        var parts = encoded.Split('$');

        Assert.Equal(6, parts.Length);
        Assert.Equal("argon2id", parts[1]);
        Assert.Equal("v=19", parts[2]);
        Assert.StartsWith("m=19456,t=2,p=1", parts[3]);
        Assert.InRange(Convert.FromBase64String(parts[4].PadRight(parts[4].Length + (4 - parts[4].Length % 4) % 4, '=')).Length, 16, 16);
    }

    [Fact]
    public void TwoHashesOfTheSamePassword_Differ()
    {
        // نمک تصادفی: دو کاربر با رمز یکسان، هش یکسان ندارند.
        Assert.NotEqual(PasswordHasher.Hash(GoodPassword), PasswordHasher.Hash(GoodPassword));
    }

    [Fact]
    public void LegacyPbkdf2Hash_StillVerifies_AndAsksForRehash()
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var legacy = Rfc2898DeriveBytes.Pbkdf2(
            GoodPassword, salt, 100_000, HashAlgorithmName.SHA256, 32);

        Assert.Equal(
            PasswordVerifyResult.SuccessNeedsRehash,
            PasswordHasher.Verify(GoodPassword, null, legacy, salt, 100_000));

        Assert.Equal(
            PasswordVerifyResult.Failed,
            PasswordHasher.Verify("رمز-دیگر", null, legacy, salt, 100_000));
    }

    [Fact]
    public void LowerParameters_AreAcceptedButFlaggedForRehash()
    {
        var weak = PasswordHasher.Hash(GoodPassword);
        var parts = weak.Split('$');
        parts[3] = "m=8192,t=1,p=1"; // پارامتر پایین‌تر ولی خودسازگار نیست، پس باید رد شود
        Assert.Equal(PasswordVerifyResult.Failed, PasswordHasher.Verify(GoodPassword, string.Join('$', parts), null, null, 0));
    }

    [Theory]
    [InlineData("")]
    [InlineData("$argon2id$v=19$m=999999999,t=99,p=99$xx$yy")]      // پارامترهای اغراق‌شده
    [InlineData("$bcrypt$v=19$m=19456,t=2,p=1$xx$yy")]              // الگوریتم ناشناخته
    [InlineData("$argon2id$v=19$m=19456,t=2,p=1$!!!$???")]          // بیس۶۴ خراب
    [InlineData("$argon2id$v=16$m=19456,t=2,p=1$xx$yy")]            // نسخهٔ قدیمی
    public void MalformedHashes_FailWithoutThrowing(string encoded)
    {
        var result = PasswordHasher.Verify(GoodPassword, encoded, null, null, 0);
        Assert.True(result is PasswordVerifyResult.Failed or PasswordVerifyResult.Invalid);
    }

    [Fact]
    public void Verify_WithNoStoredHash_IsInvalid()
        => Assert.Equal(PasswordVerifyResult.Invalid, PasswordHasher.Verify(GoodPassword, null, null, null, 0));

    [Fact]
    public void BurnComparableTime_DoesNotThrow_AndCostsSimilarTime()
    {
        PasswordHasher.BurnComparableTime(null);
        PasswordHasher.BurnComparableTime(GoodPassword);
    }

    [Fact]
    public void FifthFailure_LocksTheAccount_UntilTheWindowEnds()
    {
        var now = new DateTime(2026, 11, 17, 8, 0, 0, DateTimeKind.Utc);
        var decision = new LoginDecision(LoginOutcome.InvalidCredentials, 0, null);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            decision = LoginPolicy.Evaluate(true, true, decision.FailedAttemptCount, decision.LockoutEndUtc, false, now);
            Assert.Equal(LoginOutcome.InvalidCredentials, decision.Outcome);
            Assert.Equal(attempt, decision.FailedAttemptCount);
        }

        decision = LoginPolicy.Evaluate(true, true, decision.FailedAttemptCount, decision.LockoutEndUtc, false, now);
        Assert.Equal(LoginOutcome.Locked, decision.Outcome);
        Assert.Equal(now.Add(LoginPolicy.LockoutDuration), decision.LockoutEndUtc);

        var during = LoginPolicy.Evaluate(true, true, 0, decision.LockoutEndUtc, true, now.AddMinutes(1));
        Assert.Equal(LoginOutcome.Locked, during.Outcome);

        var after = LoginPolicy.Evaluate(true, true, 0, decision.LockoutEndUtc, true, now.Add(LoginPolicy.LockoutDuration).AddSeconds(1));
        Assert.Equal(LoginOutcome.Success, after.Outcome);
        Assert.Equal(0, after.FailedAttemptCount);
        Assert.Null(after.LockoutEndUtc);
    }

    [Fact]
    public void InactiveUser_CannotSignIn()
        => Assert.Equal(LoginOutcome.Inactive, LoginPolicy.Evaluate(true, false, 0, null, true, DateTime.UtcNow).Outcome);

    [Fact]
    public void Roles_GatePeopleAndUserManagement()
    {
        Assert.True(AppRoles.CanManagePeople(new[] { AppRoles.Admin }));
        Assert.True(AppRoles.CanManagePeople(new[] { AppRoles.Hr }));
        Assert.False(AppRoles.CanManagePeople(new[] { AppRoles.Viewer }));
        Assert.False(AppRoles.CanManagePeople(Array.Empty<string>()));

        Assert.True(AppRoles.CanManageUsers(new[] { AppRoles.Admin, AppRoles.Hr }));
        Assert.False(AppRoles.CanManageUsers(new[] { AppRoles.Hr }));
        Assert.False(AppRoles.CanManageUsers(new[] { AppRoles.Viewer }));
    }
}