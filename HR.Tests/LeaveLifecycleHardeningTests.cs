using System.Text.RegularExpressions;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

public class LeaveDateHardeningTests
{
    private static readonly DateTime Day = new(2026, 6, 10);

    [Fact]
    public void UsableDates_RejectDefaultMinAndMax_AndAcceptCalendarDays()
    {
        Assert.False(LeaveService.IsUsableDate(default));
        Assert.False(LeaveService.IsUsableDate(DateTime.MinValue));
        Assert.False(LeaveService.IsUsableDate(DateTime.MaxValue));
        Assert.True(LeaveService.IsUsableDate(Day));
        Assert.True(LeaveService.IsUsableDate(Day.AddHours(21)));
    }

    [Fact]
    public void UiRange_RejectsMissingUnparseableUnusableAndReversedDates()
    {
        Assert.Equal(LeaveService.MissingDateMessage, LeaveService.ValidateUiRange(null, Day));
        Assert.Equal(LeaveService.MissingDateMessage, LeaveService.ValidateUiRange(Day, null));
        Assert.Equal(LeaveService.MissingDateMessage, LeaveService.ValidateUiRange(null, null, "", "  "));
        Assert.Equal(LeaveService.InvalidDateMessage, LeaveService.ValidateUiRange(null, Day, "not-a-date", "2026/06/10"));
        Assert.Equal(LeaveService.InvalidDateMessage, LeaveService.ValidateUiRange(Day, null, "2026/06/10", "۳۲/۱۳/۲۰۲۶"));
        Assert.Equal(LeaveService.InvalidDateMessage, LeaveService.ValidateUiRange(DateTime.MinValue, Day));
        Assert.Equal(LeaveService.InvalidDateMessage, LeaveService.ValidateUiRange(Day, DateTime.MaxValue));
        Assert.Equal(LeaveService.InvalidRangeMessage, LeaveService.ValidateUiRange(Day, Day.AddDays(-1)));
        Assert.Null(LeaveService.ValidateUiRange(Day, Day));
        Assert.Null(LeaveService.ValidateUiRange(Day, Day.AddDays(2)));
    }

    [Fact]
    public void AlreadyClosed_TreatsCancelledAndPastEndedLeavesAsClosed()
    {
        var today = Day;
        Assert.True(LeaveService.IsAlreadyClosed(new LeaveRecord
        {
            StartDate = today.AddDays(2),
            EndDate = today.AddDays(4),
            IsCancelled = true
        }, today));
        Assert.True(LeaveService.IsAlreadyClosed(new LeaveRecord
        {
            StartDate = today.AddDays(-5),
            EndDate = today.AddDays(-1),
            IsCancelled = false
        }, today));
        Assert.False(LeaveService.IsAlreadyClosed(new LeaveRecord
        {
            StartDate = today,
            EndDate = today.AddDays(2),
            IsCancelled = false
        }, today));
        Assert.False(LeaveService.IsAlreadyClosed(new LeaveRecord
        {
            StartDate = today.AddDays(3),
            EndDate = today.AddDays(5),
            IsCancelled = false
        }, today));
    }
}

public class LeaveSubmitGuardTests
{
    [Fact]
    public void Guard_AllowsOnlyOneInFlightSubmit_UntilExit()
    {
        var guard = new LeaveSubmitGuard();
        Assert.False(guard.IsBusy);
        Assert.True(guard.TryEnter());
        Assert.True(guard.IsBusy);
        Assert.False(guard.TryEnter());
        Assert.False(guard.TryEnter());
        guard.Exit();
        Assert.False(guard.IsBusy);
        Assert.True(guard.TryEnter());
        guard.Exit();
    }

    [Fact]
    public async Task Guard_RejectsConcurrentRepeatedSubmissions()
    {
        var guard = new LeaveSubmitGuard();
        var entered = 0;
        var rejected = 0;
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = Task.Run(async () =>
        {
            Assert.True(guard.TryEnter());
            Interlocked.Increment(ref entered);
            started.SetResult(true);
            await release.Task;
            guard.Exit();
        });

        await started.Task;
        var repeats = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            if (guard.TryEnter())
            {
                Interlocked.Increment(ref entered);
                guard.Exit();
            }
            else
            {
                Interlocked.Increment(ref rejected);
            }
        }));

        await Task.WhenAll(repeats);
        release.SetResult(true);
        await first;

        Assert.Equal(1, entered);
        Assert.Equal(8, rejected);
        Assert.False(guard.IsBusy);
    }
}

public class LeaveLifecycleUiSourceTests
{
    [Fact]
    public void LeaveWindow_ValidatesDates_GuardsSubmit_AndKeepsDialogOpenOnFailure()
    {
        var code = ReadRepoFile("HR", "Pages", "LeaveWindow.xaml.cs");
        var register = ExtractMethod(code, "Register_Click");
        var end = ExtractMethod(code, "End_Click");
        var load = ExtractMethod(code, "LoadCurrentAsync");

        Assert.Contains("LeaveService.ValidateUiRange", register);
        Assert.Contains("StartPicker.Text", register);
        Assert.Contains("EndPicker.Text", register);
        Assert.Contains("_submitGuard.TryEnter()", register);
        Assert.Contains("_submitGuard.TryEnter()", end);
        Assert.Contains("finally", register);
        Assert.Contains("finally", end);
        Assert.Contains("SetBusy(false)", register);
        Assert.Contains("SetBusy(false)", end);
        Assert.Contains("if (DialogResult != true)", register);
        Assert.Contains("if (DialogResult != true)", end);
        Assert.Contains("DialogResult = true;", register);
        Assert.Contains("DialogResult = true;", end);
        Assert.DoesNotContain("DialogResult = true;", ExtractCatch(register));
        Assert.DoesNotContain("DialogResult = true;", ExtractCatch(end));
        Assert.Contains("ErrorText.Text = ex.Message;", register);
        Assert.Contains("ErrorText.Text = ex.Message;", end);
        Assert.Contains("await LoadCurrentAsync();", register);
        Assert.Contains("await LoadCurrentAsync();", end);
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);", register);
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);", end);
        Assert.Contains("catch (Exception ex)", load);
    }

    [Fact]
    public void FailedLeaveDialog_DoesNotRefreshHost_AndSuccessfulCloseStillDoes()
    {
        var handler = ExtractMethod(ReadRepoFile("HR", "Controls", "EmployeeRowControl.xaml.cs"), "LeaveBtn_Click");
        Assert.Contains("if (_leaveDialogOpen) return;", handler);
        Assert.Contains("_leaveDialogOpen = true;", handler);
        Assert.Contains("if (window.ShowDialog() == true)", handler);
        Assert.Contains("ListRefreshRequested?.Invoke();", handler);
        Assert.Contains("finally", handler);
        Assert.Contains("_leaveDialogOpen = false;", handler);
        Assert.DoesNotContain("ShowDialog() != false", handler);
    }

    [Fact]
    public void LeaveWindow_DisablesWriteControlsWhileASubmitIsInFlight()
    {
        var apply = ExtractMethod(ReadRepoFile("HR", "Pages", "LeaveWindow.xaml.cs"), "ApplyWriteAccess");
        Assert.Contains("canWrite && !_submitGuard.IsBusy", apply);
        Assert.Contains("RegisterButton.IsEnabled = canSubmit;", apply);
        Assert.Contains("EndButton.IsEnabled = canSubmit && _openId != null;", apply);
    }

    private static string ExtractCatch(string methodBody)
    {
        var start = methodBody.IndexOf("catch (Exception ex)", StringComparison.Ordinal);
        Assert.True(start >= 0, "catch block not found");
        var brace = methodBody.IndexOf('{', start);
        var depth = 0;
        for (var i = brace; i < methodBody.Length; i++)
        {
            if (methodBody[i] == '{') depth++;
            else if (methodBody[i] == '}')
            {
                depth--;
                if (depth == 0)
                    return methodBody[brace..(i + 1)];
            }
        }

        throw new InvalidOperationException("catch block was not closed");
    }

    private static string ReadRepoFile(params string[] relativeParts)
    {
        var path = Path.Combine(new[] { RepoRoot() }.Concat(relativeParts).ToArray());
        Assert.True(File.Exists(path), "Missing source file: " + path);
        return File.ReadAllText(path);
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "HR.slnx")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("ریشه مخزن از مسیر آزمون پیدا نشد.");
    }

    private static string ExtractMethod(string source, string methodName)
    {
        var match = Regex.Match(
            source,
            @"(?:private|public|internal|protected)(?:\s+(?:static|async|override|sealed))*\s+\S+\s+" + Regex.Escape(methodName) + @"\s*\(",
            RegexOptions.Multiline);
        Assert.True(match.Success, "Method not found: " + methodName);

        var start = source.IndexOf('{', match.Index);
        Assert.True(start >= 0, "Method body not found: " + methodName);

        var depth = 0;
        for (var i = start; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                    return source[start..(i + 1)];
            }
        }

        throw new InvalidOperationException("بدنه متد بسته نشده است: " + methodName);
    }
}

[Collection("AuthSession")]
public class LeaveLifecycleServiceTests
{
    private const string AccessDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";

    [Fact]
    public async Task RegisterAndUpdate_RejectUnusableDates_WithoutMutatingStorage()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "3000000001");
            var leaves = new LeaveService(db);
            var day = Future(10);

            var missing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "استحقاقی", DateTime.MinValue, day));
            var unusableEnd = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "استحقاقی", day, DateTime.MaxValue));
            var reversed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "استحقاقی", day, day.AddDays(-1)));

            Assert.Equal(LeaveService.InvalidDateMessage, missing.Message);
            Assert.Equal(LeaveService.InvalidDateMessage, unusableEnd.Message);
            Assert.Equal(LeaveService.InvalidRangeMessage, reversed.Message);
            Assert.Equal(0, await db.LeaveRecords.CountAsync());

            var created = await leaves.RegisterAsync(employeeId, "استحقاقی", day, day.AddDays(1));
            var updateBad = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.UpdateAsync(created.LeaveId, "استحقاقی", DateTime.MinValue, day));
            Assert.Equal(LeaveService.InvalidDateMessage, updateBad.Message);

            var stored = await db.LeaveRecords.SingleAsync(item => item.LeaveId == created.LeaveId);
            Assert.Equal(day, stored.StartDate);
            Assert.Equal(day.AddDays(1), stored.EndDate);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task UnusableDates_AreRejectedBeforeAContextIsCreated()
    {
        SignInHr();
        try
        {
            var factory = new RejectingFactory();
            var leaves = new LeaveService(factory);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(Guid.NewGuid(), "استحقاقی", default, DateTime.Today));
            Assert.Equal(LeaveService.InvalidDateMessage, error.Message);
            Assert.Equal(0, factory.CreateCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task SecondLeave_WhileAnOpenLeaveCoversToday_IsRejectedForOverlapAndForDisjointFutureRanges()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "3000000002");
            var leaves = new LeaveService(db);
            var today = DateTime.Today;

            var open = await leaves.RegisterAsync(employeeId, "استحقاقی", today, today.AddDays(3));
            Assert.NotNull(await leaves.OpenAsync(employeeId, today));

            var overlapping = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "استعلاجی", today.AddDays(1), today.AddDays(2)));
            var disjointFuture = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "بدون حقوق", today.AddDays(10), today.AddDays(12)));
            var disjointPast = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "زایمان", today.AddDays(-8), today.AddDays(-6)));

            Assert.Equal(LeaveService.OverlapMessage, overlapping.Message);
            Assert.Equal(LeaveService.OpenLeaveMessage, disjointFuture.Message);
            Assert.Equal(LeaveService.OpenLeaveMessage, disjointPast.Message);
            Assert.Equal(1, await db.LeaveRecords.CountAsync());
            Assert.Equal(open.LeaveId, (await leaves.OpenAsync(employeeId, today))!.LeaveId);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task SecondLeave_IsAllowedWhenExistingLeavesDoNotCoverToday_AndDoNotOverlap()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "3000000003");
            var leaves = new LeaveService(db);
            var future = Future(20);

            await leaves.RegisterAsync(employeeId, "استحقاقی", future, future.AddDays(2));
            Assert.Null(await leaves.OpenAsync(employeeId, DateTime.Today));

            var later = await leaves.RegisterAsync(employeeId, "استعلاجی", future.AddDays(10), future.AddDays(12));
            var earlier = await leaves.RegisterAsync(employeeId, "بدون حقوق", future.AddDays(-6), future.AddDays(-4));

            Assert.Equal(future.AddDays(10), later.StartDate);
            Assert.Equal(future.AddDays(-4), earlier.EndDate);
            Assert.Equal(3, await db.LeaveRecords.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task EndAsync_IsIdempotentForMissingCancelledAlreadyEndedAndRepeatedCalls()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "3000000004");
            var leaves = new LeaveService(db);
            var today = DateTime.Today;

            await leaves.EndAsync(Guid.NewGuid(), today);
            Assert.Equal(0, await db.LeaveRecords.CountAsync());

            var future = await leaves.RegisterAsync(employeeId, "استحقاقی", today.AddDays(4), today.AddDays(6));
            await leaves.EndAsync(future.LeaveId, today);
            await leaves.EndAsync(future.LeaveId, today);
            await leaves.EndAsync(future.LeaveId, today.AddDays(1));
            var cancelled = await db.LeaveRecords.SingleAsync(item => item.LeaveId == future.LeaveId);
            Assert.True(cancelled.IsCancelled);
            Assert.Equal(today.AddDays(6), cancelled.EndDate);
            Assert.False(LeaveService.Covers(cancelled, today.AddDays(4)));
            Assert.Null(await leaves.OpenAsync(employeeId, today.AddDays(4)));

            var started = await leaves.RegisterAsync(employeeId, "استعلاجی", today.AddDays(-3), today.AddDays(2));
            await leaves.EndAsync(started.LeaveId, today);
            var afterFirstEnd = await db.LeaveRecords.SingleAsync(item => item.LeaveId == started.LeaveId);
            Assert.False(afterFirstEnd.IsCancelled);
            Assert.Equal(today.AddDays(-1), afterFirstEnd.EndDate);

            await leaves.EndAsync(started.LeaveId, today);
            await leaves.EndAsync(started.LeaveId, today.AddDays(1));
            var afterRepeat = await db.LeaveRecords.SingleAsync(item => item.LeaveId == started.LeaveId);
            Assert.False(afterRepeat.IsCancelled);
            Assert.Equal(today.AddDays(-1), afterRepeat.EndDate);
            Assert.False(LeaveService.Covers(afterRepeat, today));
            Assert.Null(await leaves.OpenAsync(employeeId, today));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task EndAsync_DoesNotExtendANaturallyFinishedPastLeave()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "3000000005");
            var leaves = new LeaveService(db);
            var today = DateTime.Today;
            var past = await leaves.RegisterAsync(employeeId, "استحقاقی", today.AddDays(-10), today.AddDays(-8));

            await leaves.EndAsync(past.LeaveId, today);
            var stored = await db.LeaveRecords.SingleAsync(item => item.LeaveId == past.LeaveId);
            Assert.False(stored.IsCancelled);
            Assert.Equal(today.AddDays(-8), stored.EndDate);
            Assert.Null(await leaves.OpenAsync(employeeId, today));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task CancelledLeave_IsHiddenFromOpenQueries_CannotBeEdited_AndAllowsReplacementRegistration()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "3000000006");
            var leaves = new LeaveService(db);
            var today = DateTime.Today;

            var created = await leaves.RegisterAsync(employeeId, "استحقاقی", today, today.AddDays(2));
            Assert.True(LeaveService.Covers(created, today));
            Assert.NotNull(await leaves.OpenAsync(employeeId, today));

            await leaves.EndAsync(created.LeaveId, today);
            var cancelled = await db.LeaveRecords.SingleAsync(item => item.LeaveId == created.LeaveId);
            Assert.True(cancelled.IsCancelled);
            Assert.False(LeaveService.Covers(cancelled, today));
            Assert.Null(await leaves.OpenAsync(employeeId, today));

            var edit = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.UpdateAsync(created.LeaveId, "استعلاجی", today, today.AddDays(1)));
            Assert.Equal(LeaveService.CancelledLeaveEditMessage, edit.Message);

            var replacement = await leaves.RegisterAsync(employeeId, "زایمان", today, today.AddDays(1));
            Assert.False(replacement.IsCancelled);
            var open = await leaves.OpenAsync(employeeId, today);
            Assert.NotNull(open);
            Assert.Equal(replacement.LeaveId, open!.LeaveId);
            Assert.Equal("زایمان", open.LeaveType);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task ShortenedActiveLeave_RemainsVisibleForRemainingDays_AndIsNotTreatedAsCancelled()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "3000000007");
            var leaves = new LeaveService(db);
            var today = DateTime.Today;
            var created = await leaves.RegisterAsync(employeeId, "استحقاقی", today.AddDays(-4), today.AddDays(3));

            await leaves.EndAsync(created.LeaveId, today);
            var stored = await db.LeaveRecords.SingleAsync(item => item.LeaveId == created.LeaveId);
            Assert.False(stored.IsCancelled);
            Assert.Equal(today.AddDays(-1), stored.EndDate);
            Assert.True(LeaveService.Covers(stored, today.AddDays(-1)));
            Assert.False(LeaveService.Covers(stored, today));
            Assert.Null(await leaves.OpenAsync(employeeId, today));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task OpenState_RefreshesAfterSuccessfulRegisterAndEnd_AndStaysUnchangedAfterFailedWrites()
    {
        SignInHr();
        try
        {
            var database = "leave-life-" + Guid.NewGuid().ToString("N");
            Guid employeeId;
            await using (var seed = CreateDb(database))
            {
                employeeId = await SeedEmployeeAsync(seed, "3000000008");
            }

            var leaves = new LeaveService(new OfflineLeaveFactory(database));
            var today = DateTime.Today;
            Assert.Null(await leaves.OpenAsync(employeeId, today));

            var created = await leaves.RegisterAsync(employeeId, "استحقاقی", today, today.AddDays(2));
            var afterRegister = await leaves.OpenAsync(employeeId, today);
            Assert.NotNull(afterRegister);
            Assert.Equal(created.LeaveId, afterRegister!.LeaveId);

            var failed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "استعلاجی", today.AddDays(8), today.AddDays(9)));
            Assert.Equal(LeaveService.OpenLeaveMessage, failed.Message);
            var afterFailedRegister = await leaves.OpenAsync(employeeId, today);
            Assert.Equal(created.LeaveId, afterFailedRegister!.LeaveId);

            await leaves.EndAsync(created.LeaveId, today);
            Assert.Null(await leaves.OpenAsync(employeeId, today));

            await leaves.EndAsync(created.LeaveId, today);
            Assert.Null(await leaves.OpenAsync(employeeId, today));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task ServiceWrites_RevalidateTheCurrentSession_AfterTheCallerWasAuthorized()
    {
        SignInHr();
        try
        {
            var database = "leave-reauth-" + Guid.NewGuid().ToString("N");
            Guid employeeId;
            Guid leaveId;
            await using (var seed = CreateDb(database))
            {
                employeeId = await SeedEmployeeAsync(seed, "3000000009");
                leaveId = (await new LeaveService(seed).RegisterAsync(
                    employeeId, "استحقاقی", DateTime.Today.AddDays(15), DateTime.Today.AddDays(16))).LeaveId;
            }

            var factory = new SessionMutatingFactory(database, () => AuthSession.SignOut());
            var leaves = new LeaveService(factory);

            var register = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                leaves.RegisterAsync(employeeId, "استعلاجی", DateTime.Today.AddDays(20), DateTime.Today.AddDays(21)));
            Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, register.Message);

            SignInHr();
            factory.OnCreate = () => SignIn(AppRoles.Viewer);
            var update = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                leaves.UpdateAsync(leaveId, "بدون حقوق", DateTime.Today.AddDays(15), DateTime.Today.AddDays(16)));
            Assert.Equal(AccessDenied, update.Message);

            SignInHr();
            factory.OnCreate = () => AuthSession.SignOut();
            var end = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                leaves.EndAsync(leaveId, DateTime.Today));
            Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, end.Message);

            await using var verify = CreateDb(database);
            Assert.Equal(1, await verify.LeaveRecords.CountAsync());
            var stored = await verify.LeaveRecords.SingleAsync(item => item.LeaveId == leaveId);
            Assert.Equal("استحقاقی", stored.LeaveType);
            Assert.False(stored.IsCancelled);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task DowngradeToViewerAfterHrSession_RejectsRegisterEndAndUpdate_WithoutMutation()
    {
        SignInHr();
        Guid employeeId;
        Guid leaveId;
        await using var db = CreateDb();
        try
        {
            employeeId = await SeedEmployeeAsync(db, "3000000010");
            var created = await new LeaveService(db).RegisterAsync(
                employeeId, "استحقاقی", DateTime.Today.AddDays(18), DateTime.Today.AddDays(19));
            leaveId = created.LeaveId;

            SignIn(AppRoles.Viewer);
            var leaves = new LeaveService(db);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                leaves.RegisterAsync(employeeId, "استعلاجی", DateTime.Today.AddDays(25), DateTime.Today.AddDays(26)));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                leaves.EndAsync(leaveId, DateTime.Today));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                leaves.UpdateAsync(leaveId, "زایمان", DateTime.Today.AddDays(18), DateTime.Today.AddDays(19)));

            var stored = await db.LeaveRecords.SingleAsync(item => item.LeaveId == leaveId);
            Assert.Equal("استحقاقی", stored.LeaveType);
            Assert.False(stored.IsCancelled);
            Assert.Equal(1, await db.LeaveRecords.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task SequentialRepeatedRegister_DoesNotCreateASecondOpenLeave()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "3000000011");
            var leaves = new LeaveService(db);
            var today = DateTime.Today;

            var first = await leaves.RegisterAsync(employeeId, "استحقاقی", today, today.AddDays(1));
            var second = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "استحقاقی", today, today.AddDays(1)));

            Assert.Equal(LeaveService.OverlapMessage, second.Message);
            Assert.Equal(1, await db.LeaveRecords.CountAsync());
            Assert.Equal(first.LeaveId, (await leaves.OpenAsync(employeeId, today))!.LeaveId);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private static DateTime Future(int daysAhead) => DateTime.Today.AddDays(daysAhead);

    private static void SignInHr() => SignIn(AppRoles.Hr);

    private static void SignIn(string role)
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "leave-life-" + role,
            DisplayName = "مرخصی",
            Roles = new[] { role }
        });
    }

    private static OfflinePersonnelDbContext CreateDb(string? name = null)
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseInMemoryDatabase(name ?? "leave-life-" + Guid.NewGuid().ToString("N"))
            .Options;
        return new OfflinePersonnelDbContext(options);
    }

    private static async Task<Guid> SeedEmployeeAsync(PersonnelDbContext db, string nationalCode)
    {
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        }

        var employeeId = Guid.NewGuid();
        db.Employees.Add(new Employee
        {
            EmployeeId = employeeId,
            FirstName = "آزمون",
            LastName = "چرخه",
            FatherName = "رضا",
            NationalCode = nationalCode,
            BirthCertificateNumber = "1",
            BirthDate = new DateTime(1990, 1, 1),
            IssueDate = new DateTime(1990, 1, 2),
            Email = nationalCode + "@example.com",
            InsuranceNumber = "1234567890",
            GenderId = 1,
            MaritalStatusId = 1
        });
        await db.SaveChangesAsync();
        return employeeId;
    }

    private sealed class RejectingFactory : IDbContextFactory<PersonnelDbContext>
    {
        public int CreateCalls { get; private set; }

        public PersonnelDbContext CreateDbContext()
        {
            CreateCalls++;
            throw new InvalidOperationException("ساخت زمینه در آزمون به پایگاه وصل نمی‌شود.");
        }
    }

    private sealed class SessionMutatingFactory : IDbContextFactory<PersonnelDbContext>
    {
        private readonly string _database;

        public SessionMutatingFactory(string database, Action onCreate)
        {
            _database = database;
            OnCreate = onCreate;
        }

        public Action OnCreate { get; set; }

        public PersonnelDbContext CreateDbContext()
        {
            OnCreate();
            var options = new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseInMemoryDatabase(_database)
                .Options;
            return new OfflinePersonnelDbContext(options);
        }
    }
}
