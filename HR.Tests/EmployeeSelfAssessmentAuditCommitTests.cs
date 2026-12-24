using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data.Common;

namespace HR.Tests;

/// <summary>
/// Self-assessment recording audit is confirmed only after the owning transaction commits.
/// SQLite is not SQL Server. Recovery stays off.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class EmployeeSelfAssessmentAuditCommitTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private string _storage = null!;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        EncryptedAudit.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        await _store.SeedEmployeeAndManagerEvalAsync();
        await _store.BootstrapCatalogAsync();
        _storage = Path.Combine(Path.GetTempPath(), "hr-self-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_storage);
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, _storage);
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        AuthSession.ResetForTests();
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, null);
        if (Directory.Exists(_storage))
            Directory.Delete(_storage, recursive: true);
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task EmployeeService_CreateAndUpdate_ConfirmOnlyAfterCommit_AndRollbackLeavesNoSuccessEntry()
    {
        var created = Employee(DiLifetimeSupport.NextNationalCode(), "audit-create@example.com");
        var logger = new ConfirmingAuditLogger(true);
        EncryptedAudit.Current = logger;

        await using (var db = _store.Open())
        {
            logger.TransactionOpen = () => db.Database.CurrentTransaction != null;
            var employees = new EmployeeService(db);
            await employees.CreateAsync(Clone(created));
            Assert.Null(employees.LastSelfAssessmentAuditWarning);
            Assert.Null(employees.PendingSelfAssessmentAudit);
            Assert.False(logger.TransactionOpenWhenConfirming);
        }

        Assert.Single(SuccessEntries(logger));

        await using (var db = _store.Open(new FailOnCommitInterceptor()))
        {
            var employees = new EmployeeService(db);
            var update = await LoadForUpdateAsync(created.EmployeeId);
            update.SelfAssessment!.Discipline = 91;
            await Assert.ThrowsAnyAsync<Exception>(() => employees.UpdateAsync(update));
        }

        await using (var fresh = _store.Open())
        {
            var stored = await fresh.EmployeeSelfAssessments.SingleAsync(item => item.EmployeeId == created.EmployeeId);
            Assert.Equal((byte)80, stored.Discipline);
        }

        Assert.Single(SuccessEntries(logger));

        await using (var db = _store.Open())
        {
            logger.TransactionOpen = () => db.Database.CurrentTransaction != null;
            logger.TransactionOpenWhenConfirming = true;
            var employees = new EmployeeService(db);
            var update = await LoadForUpdateAsync(created.EmployeeId);
            update.SelfAssessment!.Discipline = 91;
            await employees.UpdateAsync(update);
            Assert.Null(employees.LastSelfAssessmentAuditWarning);
            Assert.False(logger.TransactionOpenWhenConfirming);
        }

        Assert.Equal(2, SuccessEntries(logger).Count);
    }

    [Fact]
    public async Task AtomicService_CreateAndUpdate_ConfirmOnlyAfterCommit_AndInterviewFailureLeavesNoSuccessEntry()
    {
        var created = Employee(DiLifetimeSupport.NextNationalCode(), "audit-atomic@example.com");
        var logger = new ConfirmingAuditLogger(true);
        EncryptedAudit.Current = logger;

        await using (var db = _store.Open())
        {
            logger.TransactionOpen = () => db.Database.CurrentTransaction != null;
            var writes = new EmployeeInterviewAtomicService(db, ownsContext: false);
            await writes.CreateAsync(Clone(created), new[] { Draft("اول", "ثبت") });
            Assert.Null(writes.LastSelfAssessmentAuditWarning);
            Assert.Null(writes.PendingSelfAssessmentAudit);
            Assert.False(logger.TransactionOpenWhenConfirming);
        }

        Assert.Single(SuccessEntries(logger));

        await using (var db = _store.Open(new FailOnInterviewInsertInterceptor()))
        {
            var writes = new EmployeeInterviewAtomicService(db, ownsContext: false);
            var update = await LoadForUpdateAsync(created.EmployeeId);
            update.SelfAssessment!.Discipline = 88;
            await Assert.ThrowsAnyAsync<Exception>(() =>
                writes.UpdateAsync(update, new[] { Draft("دوم", "نباید بماند") }));
        }

        await using (var fresh = _store.Open())
        {
            var stored = await fresh.EmployeeSelfAssessments.SingleAsync(item => item.EmployeeId == created.EmployeeId);
            Assert.Equal((byte)80, stored.Discipline);
            Assert.Equal(1, await fresh.AssessmentAttempts.CountAsync(item => item.EmployeeId == created.EmployeeId));
        }

        Assert.Single(SuccessEntries(logger));

        await using (var db = _store.Open())
        {
            logger.TransactionOpen = () => db.Database.CurrentTransaction != null;
            logger.TransactionOpenWhenConfirming = true;
            var writes = new EmployeeInterviewAtomicService(db, ownsContext: false);
            var update = await LoadForUpdateAsync(created.EmployeeId);
            update.SelfAssessment!.Discipline = 88;
            await writes.UpdateAsync(update, new[] { Draft("دوم", "ویرایش") });
            Assert.Null(writes.LastSelfAssessmentAuditWarning);
            Assert.False(logger.TransactionOpenWhenConfirming);
        }

        Assert.Equal(2, SuccessEntries(logger).Count);
    }

    [Fact]
    public async Task UnconfirmedAudit_KeepsSavedData_AndTheWarningIsClearedOnTheNextSave()
    {
        var created = Employee(DiLifetimeSupport.NextNationalCode(), "audit-warn@example.com");
        EncryptedAudit.Current = new ConfirmingAuditLogger(false);

        await using (var db = _store.Open())
        {
            var employees = new EmployeeService(db);
            await employees.CreateAsync(Clone(created));
            Assert.Equal(AssessmentAssessorPicker.SelfAssessmentAuditWarning, employees.LastSelfAssessmentAuditWarning);
        }

        await using (var fresh = _store.Open())
        {
            Assert.True(await fresh.Employees.AnyAsync(item => item.EmployeeId == created.EmployeeId && !item.IsDeleted));
            Assert.Equal(1, await fresh.AssessmentAttempts.CountAsync(item => item.EmployeeId == created.EmployeeId));
        }

        EncryptedAudit.Current = new ConfirmingAuditLogger(true);
        await using (var db = _store.Open())
        {
            var employees = new EmployeeService(db);
            var update = await LoadForUpdateAsync(created.EmployeeId);
            update.FirstName = "بدون";
            update.SelfAssessment = null;
            await employees.UpdateAsync(update);
            Assert.Null(employees.LastSelfAssessmentAuditWarning);
        }

        EncryptedAudit.Current = new ConfirmingAuditLogger(false);
        await using (var db = _store.Open())
        {
            var writes = new EmployeeInterviewAtomicService(db, ownsContext: false);
            var update = await LoadForUpdateAsync(created.EmployeeId);
            update.SelfAssessment = Self(77);
            await writes.UpdateAsync(update);
            Assert.Equal(AssessmentAssessorPicker.SelfAssessmentAuditWarning, writes.LastSelfAssessmentAuditWarning);
        }

        EncryptedAudit.Current = new ConfirmingAuditLogger(true);
        await using (var db = _store.Open())
        {
            var writes = new EmployeeInterviewAtomicService(db, ownsContext: false);
            var update = await LoadForUpdateAsync(created.EmployeeId);
            update.FirstName = "پاک";
            await writes.UpdateAsync(update);
            Assert.Null(writes.LastSelfAssessmentAuditWarning);
        }

        await using (var db = _store.Open())
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var assessments = new AssessmentService(db);
            var warning = await assessments.RecordSelfAssessmentAsync(created.EmployeeId, Scores(66));
            Assert.Null(warning);
            Assert.NotNull(assessments.PendingRecordingAudit);
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task EmployeeService_CreateFailureAfterSelfAssessment_LeavesNoSuccessEntry()
    {
        var created = Employee(DiLifetimeSupport.NextNationalCode(), "audit-create-fail@example.com");
        var logger = new ConfirmingAuditLogger(true);
        EncryptedAudit.Current = logger;

        await using (var db = _store.Open(new FailOnCommitInterceptor()))
        {
            var employees = new EmployeeService(db);
            await Assert.ThrowsAnyAsync<Exception>(() => employees.CreateAsync(Clone(created)));
        }

        await using var fresh = _store.Open();
        Assert.False(await fresh.Employees.AnyAsync(item => item.EmployeeId == created.EmployeeId));
        Assert.Equal(0, await fresh.AssessmentAttempts.CountAsync());
        Assert.Empty(SuccessEntries(logger));
    }

    [Fact]
    public async Task AtomicService_CreateInterviewFailureAfterSelfAssessment_LeavesNoSuccessEntry()
    {
        var created = Employee(DiLifetimeSupport.NextNationalCode(), "audit-atomic-fail@example.com");
        var logger = new ConfirmingAuditLogger(true);
        EncryptedAudit.Current = logger;

        await using (var db = _store.Open(new FailOnInterviewInsertInterceptor()))
        {
            var writes = new EmployeeInterviewAtomicService(db, ownsContext: false);
            await Assert.ThrowsAnyAsync<Exception>(() =>
                writes.CreateAsync(Clone(created), new[] { Draft("مصاحب", "شکست") }));
        }

        await using var fresh = _store.Open();
        Assert.False(await fresh.Employees.AnyAsync(item => item.EmployeeId == created.EmployeeId));
        Assert.Equal(0, await fresh.AssessmentAttempts.CountAsync());
        Assert.Empty(SuccessEntries(logger));
    }

    [Fact]
    public void JournalCommitPaths_ConfirmOnlyAfterCommit_AndRecoveryStaysOff()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Data", "EmployeeService.cs"));
        AssertConfirmAfterCommit(source, "CommitCreateAsync");
        AssertConfirmAfterCommit(source, "CommitUpdateAsync");
        Assert.DoesNotContain("FeatureEnabled = true", source, StringComparison.Ordinal);
        Assert.True(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HR_TEST_SQL")));
    }

    private static void AssertConfirmAfterCommit(string source, string method)
    {
        var start = source.IndexOf("private async Task " + method, StringComparison.Ordinal);
        Assert.True(start >= 0, method);
        var end = source.IndexOf("private ", start + method.Length, StringComparison.Ordinal);
        var body = source[start..end];
        var assessment = body.IndexOf("RecordSelfAssessmentAsync", StringComparison.Ordinal);
        var commit = body.IndexOf("CommitAsync", StringComparison.Ordinal);
        var confirm = body.IndexOf("ConfirmSelfAssessmentAuditIfOwnedAsync", StringComparison.Ordinal);
        Assert.True(assessment >= 0 && commit > assessment && confirm > commit, method);
    }

    private async Task<Employee> LoadForUpdateAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        var loaded = await new EmployeeService(db).GetByIdAsync(employeeId, includeDetails: true);
        return Clone(loaded!);
    }

    private static List<EncryptedAuditWrite> SuccessEntries(ConfirmingAuditLogger logger)
        => logger.Entries.Where(item =>
            item.Operation is "SelfEnteredForAnother" or "SelfRecord" && item.Outcome == "success").ToList();

    private static Employee Employee(string nationalCode, string email)
    {
        var employee = SqlitePersonnelStore.NewEmployee(nationalCode, email);
        employee.SelfAssessment = Self(80);
        employee.Supplement = new EmployeeSupplement
        {
            PositionTitle = "کارشناس",
            PersonnelCode = "P-" + nationalCode[^4..],
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 0
        };
        return employee;
    }

    private static EmployeeSelfAssessment Self(byte score) => new()
    {
        EmployeeSelfAssessmentId = Guid.NewGuid(),
        Discipline = score,
        Speed = score,
        Effort = score,
        Negotiation = score,
        Patience = score,
        Creativity = score,
        Punctuality = score,
        Teamwork = score,
        Accuracy = score,
        Planning = score
    };

    private static SelfAssessmentScores Scores(byte score) => new()
    {
        Discipline = score,
        Speed = score,
        Effort = score,
        Negotiation = score,
        Patience = score,
        Creativity = score,
        Punctuality = score,
        Teamwork = score,
        Accuracy = score,
        Planning = score
    };

    private static InterviewDraft Draft(string interviewer, string notes) => new()
    {
        HeldOn = new DateTime(2026, 11, 1),
        Interviewer = interviewer,
        Notes = notes
    };

    private static Employee Clone(Employee source) => new()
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
        SelfAssessment = source.SelfAssessment == null ? null : new EmployeeSelfAssessment
        {
            EmployeeSelfAssessmentId = source.SelfAssessment.EmployeeSelfAssessmentId,
            EmployeeId = source.EmployeeId,
            Discipline = source.SelfAssessment.Discipline,
            Speed = source.SelfAssessment.Speed,
            Effort = source.SelfAssessment.Effort,
            Negotiation = source.SelfAssessment.Negotiation,
            Patience = source.SelfAssessment.Patience,
            Creativity = source.SelfAssessment.Creativity,
            Punctuality = source.SelfAssessment.Punctuality,
            Teamwork = source.SelfAssessment.Teamwork,
            Accuracy = source.SelfAssessment.Accuracy,
            Planning = source.SelfAssessment.Planning
        }
    };

    private static void SignInHr()
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr-self-audit",
            DisplayName = "ممیزی خودارزیابی",
            Roles = new[] { AppRoles.Hr }
        });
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

    private sealed class ConfirmingAuditLogger : IEncryptedAuditLogger
    {
        private readonly bool _confirm;
        public List<EncryptedAuditWrite> Entries { get; } = new();
        public Func<bool>? TransactionOpen { get; set; }
        public bool TransactionOpenWhenConfirming { get; set; }
        public ConfirmingAuditLogger(bool confirm) => _confirm = confirm;
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);
        public Task<bool> WriteAndConfirmAsync(EncryptedAuditWrite entry, CancellationToken cancellationToken = default)
        {
            TransactionOpenWhenConfirming = TransactionOpen?.Invoke() == true;
            Entries.Add(entry);
            return Task.FromResult(_confirm);
        }
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }

    private sealed class FailOnCommitInterceptor : DbTransactionInterceptor
    {
        public override InterceptionResult TransactionCommitting(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result)
            => throw new InvalidOperationException("forced-commit-failure");

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("forced-commit-failure");
    }
}
