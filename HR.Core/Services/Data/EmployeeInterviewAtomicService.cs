using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Compensation;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Data
{
    /// <summary>
    /// Persists an employee create/update and the related interview rows as one
    /// SQL business transaction on a single <see cref="PersonnelDbContext"/>.
    /// Joins an ambient transaction when the borrowed context already has one;
    /// otherwise owns begin/commit/rollback. Filesystem promotions are copied
    /// before commit and compensated on SQL failure; durable deletes wait until
    /// after commit.
    /// </summary>
    public sealed class EmployeeInterviewAtomicService : IDisposable
    {
        private readonly PersonnelDbContext? _owned;
        private readonly bool _ownsContext;
        private readonly IDbContextFactory<PersonnelDbContext>? _factory;
        private readonly FileStorageService? _storage;
        private readonly AsyncLocal<PersonnelDbContext?> _operation = new();

        public string? LastSelfAssessmentAuditWarning { get; private set; }

        /// <summary>
        /// وقتی این سرویس به تراکنش فراخوان می‌پیوندد، ممیزی خودارزیابی اینجا می‌ماند تا مالک تراکنش پس از commit آن را تأیید کند.
        /// فراخواننده باید این عضو را پس از commit بخواند و تأیید کند؛ نباید بی‌صدا از دست برود.
        /// </summary>
        public PendingRecordingAudit? PendingSelfAssessmentAudit { get; private set; }

        private PersonnelDbContext Db => _operation.Value ?? _owned
            ?? throw new InvalidOperationException("زمینه ذخیره کارمند در دسترس نیست.");

        private bool IsolateBorrowedTracker => _factory == null && !_ownsContext;

        public EmployeeInterviewAtomicService(PersonnelDbContext db, bool ownsContext = false, FileStorageService? storage = null)
        {
            _owned = db ?? throw new ArgumentNullException(nameof(db));
            _ownsContext = ownsContext;
            _storage = storage;
        }

        public EmployeeInterviewAtomicService(IDbContextFactory<PersonnelDbContext> factory, FileStorageService? storage = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _storage = storage;
        }

        public async Task<Employee> CreateAsync(Employee employee, IReadOnlyList<InterviewDraft>? interviewDrafts = null)
        {
            await using var operation = Enter();
            ResetSelfAssessmentAuditState();
            return await ExecuteAsync(
                async () =>
                {
                    var employees = new EmployeeService(Db, ownsContext: false, storage: _storage);
                    var saved = await employees.CreateAsync(employee);
                    PendingSelfAssessmentAudit = employees.PendingSelfAssessmentAudit;
                    LastSelfAssessmentAuditWarning = employees.LastSelfAssessmentAuditWarning;
                    return saved;
                },
                employeeDrafts: interviewDrafts,
                employeeId: () => employee.EmployeeId);
        }

        public async Task<Employee> UpdateAsync(Employee employee, IReadOnlyList<InterviewDraft>? interviewDrafts = null)
        {
            await using var operation = Enter();
            ResetSelfAssessmentAuditState();
            if (employee == null) throw new ArgumentNullException(nameof(employee));
            // Snapshot before the outer borrowed tracker parks a tracked Employee.
            // Nested EmployeeService.UpdateAsync would otherwise clone the reverted instance.
            var payload = EmployeeUpdateGraph.Clone(employee);
            EmployeeChildGraph.StabilizeRemovedRequiredChildren(Db, payload.EmployeeId);
            return await ExecuteAsync(
                async () =>
                {
                    var employees = new EmployeeService(Db, ownsContext: false, storage: _storage);
                    var saved = await employees.UpdateAsync(payload);
                    PendingSelfAssessmentAudit = employees.PendingSelfAssessmentAudit;
                    LastSelfAssessmentAuditWarning = employees.LastSelfAssessmentAuditWarning;
                    return saved;
                },
                employeeDrafts: interviewDrafts,
                employeeId: () => payload.EmployeeId);
        }

        private async Task<Employee> ExecuteAsync(
            Func<Task<Employee>> persistEmployee,
            IReadOnlyList<InterviewDraft>? employeeDrafts,
            Func<Guid> employeeId)
        {
            return await BorrowedContextTracker.ExecuteAsync(Db, IsolateBorrowedTracker, async () =>
            {
                var ownsTransaction = Db.Database.CurrentTransaction == null;
                using var files = FileConsistencyScope.EnterFor(Db, ownsTransaction);
                var attempts = ownsTransaction ? CompensationAutoRecalc.MaxLockSetAttempts : 1;
                for (var attempt = 1; attempt <= attempts; attempt++)
                {
                    await using var tx = ownsTransaction
                        ? await Db.Database.BeginTransactionAsync()
                        : null;
                    try
                    {
                        if (await CompensationAutoRecalc.IsSchemaReadyAsync(Db))
                            await CompensationAutoRecalc.LockCurrentJobProfileForEmployeeSaveAsync(Db, employeeId());
                        var saved = await persistEmployee();
                        await PersistInterviewsAsync(employeeId(), employeeDrafts);
                        if (tx != null)
                            await tx.CommitAsync();
                        files.Succeed();
                        if (ownsTransaction)
                            await ConfirmSelfAssessmentAuditIfOwnedAsync();
                        return saved;
                    }
                    catch (Exception ex) when (ownsTransaction && CompensationAutoRecalc.IsLockSetChanged(ex))
                    {
                        if (tx != null)
                            await tx.RollbackAsync();
                        CompensationAutoRecalc.NoteLockSetRerun();
                        if (attempt == attempts)
                        {
                            files.Fail();
                            throw new InvalidOperationException(CompensationAutoRecalc.LockSetChangedMessage);
                        }
                    }
                    catch
                    {
                        if (tx != null)
                            await tx.RollbackAsync();
                        files.Fail();
                        throw;
                    }
                }

                throw new InvalidOperationException(CompensationAutoRecalc.LockSetChangedMessage);
            });
        }

        private void ResetSelfAssessmentAuditState()
        {
            LastSelfAssessmentAuditWarning = null;
            PendingSelfAssessmentAudit = null;
        }

        private async Task ConfirmSelfAssessmentAuditIfOwnedAsync()
        {
            if (Db.Database.CurrentTransaction != null || PendingSelfAssessmentAudit == null)
                return;

            try
            {
                LastSelfAssessmentAuditWarning = await AssessmentAssessorRules.ConfirmPendingRecordingAuditAsync(
                    PendingSelfAssessmentAudit);
            }
            catch (Exception)
            {
                LastSelfAssessmentAuditWarning = AssessmentAssessorPicker.SelfAssessmentAuditWarning;
            }

            PendingSelfAssessmentAudit = null;
        }

        private async Task PersistInterviewsAsync(Guid employeeId, IReadOnlyList<InterviewDraft>? drafts)
        {
            if (drafts == null || drafts.Count == 0)
                return;

            using var interviews = new InterviewService(Db, _storage);
            await interviews.AppendAsync(employeeId, drafts);
        }

        public void Dispose()
        {
            if (_ownsContext)
                _owned?.Dispose();
        }

        private OperationScope Enter()
        {
            if (_operation.Value != null || _factory == null)
                return OperationScope.None;

            var db = _factory.CreateDbContext();
            _operation.Value = db;
            return new OperationScope(this, db);
        }

        private sealed class OperationScope : IAsyncDisposable
        {
            private readonly EmployeeInterviewAtomicService? _owner;
            private readonly PersonnelDbContext? _db;

            private OperationScope()
            {
            }

            public OperationScope(EmployeeInterviewAtomicService owner, PersonnelDbContext db)
            {
                _owner = owner;
                _db = db;
            }

            public static OperationScope None { get; } = new();

            public async ValueTask DisposeAsync()
            {
                if (_owner == null || _db == null)
                    return;

                _owner._operation.Value = null;
                await _db.DisposeAsync();
            }
        }
    }
}
