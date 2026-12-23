using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Files
{
    public sealed class InterviewDraft
    {
        public Guid InterviewId { get; set; }
        public DateTime HeldOn { get; set; }
        public string Interviewer { get; set; } = string.Empty;
        public string? Notes { get; set; }
        public string? TranscriptPath { get; set; }
        public string? AudioPath { get; set; }
    }

    public sealed class InterviewService : IDisposable
    {
        private readonly PersonnelDbContext? _owned;
        private readonly FileStorageService _storage;
        private readonly bool _owns;
        private readonly IDbContextFactory<PersonnelDbContext>? _factory;
        private readonly AsyncLocal<PersonnelDbContext?> _operation = new();

        private PersonnelDbContext Db => _operation.Value ?? _owned
            ?? throw new InvalidOperationException("زمینه مصاحبه در دسترس نیست.");

        private bool IsolateBorrowedTracker => _factory == null && !_owns;

        public InterviewService(PersonnelDbContext? db = null, FileStorageService? storage = null)
        {
            if (db == null)
            {
                _owned = new PersonnelDbContext();
                _owns = true;
            }
            else
            {
                _owned = db;
            }
            _storage = storage ?? FileStorageService.Load();
        }

        public InterviewService(IDbContextFactory<PersonnelDbContext> factory, FileStorageService? storage = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _storage = storage ?? FileStorageService.Load();
        }

        public async Task<IReadOnlyList<InterviewRecord>> ListAsync(Guid employeeId)
        {
            EmployeeReadAccess.RequireAuthenticated();
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            var rows = await ListCoreAsync(employeeId);
            EmployeeReadAccess.Apply(rows);
            return rows;
        }

        /// <summary>
        /// Reads existing interview rows and replaces the full set in one context
        /// and one transaction. Used by the employee form so list + replace cannot
        /// split across factory operations.
        /// </summary>
        public async Task AppendAsync(Guid employeeId, IReadOnlyList<InterviewDraft> drafts)
        {
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            if (drafts == null)
                throw new ArgumentNullException(nameof(drafts));
            if (drafts.Count == 0)
                return;

            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            await HR.Services.Data.BorrowedContextTracker.ExecuteAsync(Db, IsolateBorrowedTracker, async () =>
            {
                var ownsTransaction = Db.Database.CurrentTransaction == null;
                using var files = FileConsistencyScope.EnterFor(Db, ownsTransaction);
                await using var tx = ownsTransaction
                    ? await Db.Database.BeginTransactionAsync()
                    : null;
                try
                {
                    var existing = await ListCoreAsync(employeeId);
                    var all = existing.Select(item => new InterviewDraft
                    {
                        InterviewId = item.InterviewId,
                        HeldOn = item.HeldOn,
                        Interviewer = item.Interviewer,
                        Notes = item.Notes,
                        TranscriptPath = item.TranscriptPath,
                        AudioPath = item.AudioPath
                    }).Concat(drafts).ToList();
                    await ReplaceCoreAsync(employeeId, all);
                    if (tx != null)
                        await tx.CommitAsync();
                    files.Succeed();
                }
                catch
                {
                    if (tx != null)
                        await tx.RollbackAsync();
                    files.Fail();
                    throw;
                }
            });
        }

        public async Task ReplaceAsync(Guid employeeId, IReadOnlyList<InterviewDraft> drafts)
        {
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            await HR.Services.Data.BorrowedContextTracker.ExecuteAsync(Db, IsolateBorrowedTracker, () =>
                ReplaceCoreAsync(employeeId, drafts));
        }

        private async Task<IReadOnlyList<InterviewRecord>> ListCoreAsync(Guid employeeId)
        {
            return await Db.InterviewRecords.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId)
                .OrderByDescending(item => item.HeldOn)
                .ToListAsync();
        }

        private async Task ReplaceCoreAsync(Guid employeeId, IReadOnlyList<InterviewDraft> drafts)
        {
            foreach (var draft in drafts)
            {
                if (string.IsNullOrWhiteSpace(draft.Interviewer))
                    throw new InvalidOperationException("نام مصاحبه‌کننده الزامی است.");
            }

            var ownsTransaction = Db.Database.CurrentTransaction == null;
            using var files = FileConsistencyScope.EnterFor(Db, ownsTransaction);
            await using var tx = ownsTransaction
                ? await Db.Database.BeginTransactionAsync()
                : null;
            try
            {
                var existing = await Db.InterviewRecords.Where(item => item.EmployeeId == employeeId).ToListAsync();
                Db.InterviewRecords.RemoveRange(existing);
                await Db.SaveChangesAsync();

                foreach (var draft in drafts)
                {
                    Db.InterviewRecords.Add(new InterviewRecord
                    {
                        InterviewId = draft.InterviewId == Guid.Empty ? Guid.NewGuid() : draft.InterviewId,
                        EmployeeId = employeeId,
                        HeldOn = draft.HeldOn == default ? DateTime.Today : draft.HeldOn.Date,
                        Interviewer = draft.Interviewer.Trim(),
                        Notes = string.IsNullOrWhiteSpace(draft.Notes) ? null : draft.Notes.Trim(),
                        TranscriptPath = Promote(draft.TranscriptPath, employeeId),
                        AudioPath = Promote(draft.AudioPath, employeeId)
                    });
                }

                await Db.SaveChangesAsync();
                if (tx != null)
                    await tx.CommitAsync();
                files.Succeed();
            }
            catch
            {
                if (tx != null)
                    await tx.RollbackAsync();
                files.Fail();
                throw;
            }
        }

        private string? Promote(string? path, Guid employeeId)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var full = _storage.FullPath(path);
            if (!File.Exists(full))
            {
                if (_storage.IsStagingPath(path))
                {
                    throw new InvalidOperationException(
                        "فایل مرحله‌ای مصاحبه پیدا نشد. ذخیره را دوباره با همان فایل‌های انتخاب‌شده تکرار کنید.");
                }

                // Already-committed interview paths that are historically missing
                // keep the stored relative path so an unrelated edit can proceed.
                return path.Trim();
            }

            var promoted = _storage.PromotePreservingSource(path, $"employees/{employeeId:N}/interviews");
            var sourceRelative = path.Replace('\\', '/').TrimStart('/');
            if (!string.Equals(sourceRelative, promoted.RelativePath, StringComparison.OrdinalIgnoreCase))
            {
                FileConsistencyScope.Current?.RegisterPromotion(
                    _storage,
                    promoted.RelativePath,
                    _storage.IsStagingPath(path) ? sourceRelative : null);
            }

            return promoted.RelativePath;
        }

        public void Dispose()
        {
            if (_owns) _owned?.Dispose();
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
            private readonly InterviewService? _owner;
            private readonly PersonnelDbContext? _db;

            private OperationScope()
            {
            }

            public OperationScope(InterviewService owner, PersonnelDbContext db)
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
