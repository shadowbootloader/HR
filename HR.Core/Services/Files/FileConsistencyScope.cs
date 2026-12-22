using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using HR.Data;

namespace HR.Services.Files
{
    /// <summary>
    /// Who owns the SQL transaction that the filesystem journal is paired with.
    /// </summary>
    internal enum FileConsistencyOwnership
    {
        /// <summary>
        /// The same method owns begin/commit/rollback. Filesystem completion
        /// runs immediately after the confirmed SQL outcome.
        /// </summary>
        OwnedTransaction,

        /// <summary>
        /// The caller owns the SQL transaction. Inner success or failure must
        /// not delete promoted copies or retired originals. Completion waits
        /// for an explicit caller commit or rollback signal.
        /// </summary>
        CallerOwnedTransaction
    }

    /// <summary>
    /// Confirmed or unknown SQL outcome for a filesystem journal.
    /// </summary>
    internal enum FileConsistencyOutcome
    {
        Pending,
        Committed,
        RolledBack,
        UnknownPreserved
    }

    /// <summary>
    /// Recoverable snapshot of filesystem actions that were not applied because
    /// the SQL outcome was unknown. No promoted or original file is deleted
    /// while this state is outstanding.
    /// </summary>
    internal sealed class FileConsistencyPendingState
    {
        public FileConsistencyOutcome Outcome { get; init; }
        public IReadOnlyList<string> PromotedDestinations { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> DeferredDeletes { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> StagingSources { get; init; } = Array.Empty<string>();
        public bool InnerWriteFailed { get; init; }
    }

    /// <summary>
    /// Journals filesystem promotions and deferred deletions for one SQL unit of work.
    /// Existing files are never deleted before commit. Promoted copies can be removed
    /// only after a confirmed SQL rollback. Staging sources stay in place until commit
    /// succeeds. Caller-owned transactions never complete this journal until the
    /// caller signals commit or rollback.
    /// </summary>
    internal sealed class FileConsistencyScope : IDisposable
    {
        private static readonly AsyncLocal<FileConsistencyScope?> Ambient = new();
        private static readonly ConditionalWeakTable<PersonnelDbContext, FileConsistencyScope> CallerOwnedByContext = new();
        private static readonly object AbandonedGate = new();
        private static readonly List<FileConsistencyPendingState> AbandonedPending = new();

        private readonly FileConsistencyScope? _parent;
        private readonly bool _ownsAmbient;
        private readonly bool _clearsAmbientOnDispose;
        private readonly FileConsistencyOwnership _ownership;
        private readonly PersonnelDbContext? _context;
        private readonly List<Promotion> _promotions = new();
        private readonly List<PendingDelete> _deleteAfterCommit = new();
        private bool _finished;
        private bool _innerWriteFailed;
        private FileConsistencyOutcome _outcome = FileConsistencyOutcome.Pending;

        private FileConsistencyScope(
            FileConsistencyScope? parent,
            bool ownsAmbient,
            bool clearsAmbientOnDispose,
            FileConsistencyOwnership ownership,
            PersonnelDbContext? context)
        {
            _parent = parent;
            _ownsAmbient = ownsAmbient;
            _clearsAmbientOnDispose = clearsAmbientOnDispose;
            _ownership = ownership;
            _context = context;
        }

        public static FileConsistencyScope? Current => Ambient.Value;

        public bool JoinOnly => _parent != null;

        public FileConsistencyOwnership Ownership => Owner._ownership;

        public FileConsistencyOutcome Outcome => Owner._outcome;

        public bool IsPending => !Owner._finished && Owner._outcome == FileConsistencyOutcome.Pending;

        /// <summary>
        /// Starts a filesystem unit of work, or joins the ambient one.
        /// Owned transactions complete files after their own commit or rollback.
        /// Caller-owned transactions attach the journal to <paramref name="db"/>
        /// and leave completion to <see cref="CompleteCallerOwned"/>.
        /// </summary>
        public static FileConsistencyScope EnterFor(PersonnelDbContext db, bool ownsTransaction)
        {
            if (db == null)
                throw new ArgumentNullException(nameof(db));

            var current = Ambient.Value;
            if (current != null)
                return new FileConsistencyScope(current, ownsAmbient: false, clearsAmbientOnDispose: false, current.Ownership, db);

            if (!ownsTransaction && CallerOwnedByContext.TryGetValue(db, out var pending) && !pending._finished)
            {
                Ambient.Value = pending;
                return new FileConsistencyScope(pending, ownsAmbient: false, clearsAmbientOnDispose: true, pending._ownership, db);
            }

            var ownership = ownsTransaction
                ? FileConsistencyOwnership.OwnedTransaction
                : FileConsistencyOwnership.CallerOwnedTransaction;
            var scope = new FileConsistencyScope(
                parent: null,
                ownsAmbient: true,
                clearsAmbientOnDispose: true,
                ownership,
                db);
            Ambient.Value = scope;
            if (!ownsTransaction)
                CallerOwnedByContext.AddOrUpdate(db, scope);
            return scope;
        }

        /// <summary>
        /// Compatibility entry used by older call sites. Prefer <see cref="EnterFor"/>.
        /// </summary>
        public static FileConsistencyScope Enter(bool completeOnSuccess)
        {
            var current = Ambient.Value;
            if (current != null)
                return new FileConsistencyScope(current, ownsAmbient: false, clearsAmbientOnDispose: false, current.Ownership, current._context);

            var ownership = completeOnSuccess
                ? FileConsistencyOwnership.OwnedTransaction
                : FileConsistencyOwnership.CallerOwnedTransaction;
            var scope = new FileConsistencyScope(
                parent: null,
                ownsAmbient: true,
                clearsAmbientOnDispose: true,
                ownership,
                context: null);
            Ambient.Value = scope;
            return scope;
        }

        public void RegisterPromotion(FileStorageService storage, string destinationRelative, string? stagingSourceRelative)
        {
            Owner._promotions.Add(new Promotion(storage, destinationRelative, stagingSourceRelative));
        }

        public void RegisterDeleteAfterCommit(FileStorageService storage, string? storedPath)
        {
            if (string.IsNullOrWhiteSpace(storedPath))
                return;

            Owner._deleteAfterCommit.Add(new PendingDelete(storage, storedPath));
        }

        /// <summary>
        /// Owned path: SQL committed, so deferred deletes and staging cleanup run.
        /// Caller-owned path: inner write succeeded, but files stay pending until
        /// the caller signals commit. Cleanup is not skipped silently.
        /// </summary>
        public void Succeed()
        {
            if (JoinOnly || _finished)
                return;

            if (_ownership == FileConsistencyOwnership.CallerOwnedTransaction)
                return;

            CompleteCommitted();
        }

        /// <summary>
        /// Owned path: SQL rolled back, so promoted copies are compensated.
        /// Caller-owned path: never compensates while the caller transaction can
        /// still commit references to those copies.
        /// </summary>
        public void Fail()
        {
            if (JoinOnly || _finished)
                return;

            if (_ownership == FileConsistencyOwnership.CallerOwnedTransaction)
            {
                _innerWriteFailed = true;
                return;
            }

            CompleteRolledBack();
        }

        /// <summary>
        /// Completes a caller-owned journal after the caller confirmed SQL commit
        /// or rollback. Unknown outcomes must use <see cref="AbandonCallerOwned"/>.
        /// </summary>
        public static FileConsistencyPendingState? CompleteCallerOwned(PersonnelDbContext db, bool committed)
        {
            if (db == null)
                throw new ArgumentNullException(nameof(db));

            if (!CallerOwnedByContext.TryGetValue(db, out var scope))
                return Ambient.Value is { _ownership: FileConsistencyOwnership.CallerOwnedTransaction } ambient
                    ? CompleteScope(ambient, committed)
                    : null;

            var pending = CompleteScope(scope, committed);
            CallerOwnedByContext.Remove(db);
            if (ReferenceEquals(Ambient.Value, scope))
                Ambient.Value = null;
            return pending;
        }

        /// <summary>
        /// Caller-owned transaction ended without a confirmed commit or rollback.
        /// Promoted copies and original files are preserved and a recoverable
        /// pending snapshot is recorded.
        /// </summary>
        public static FileConsistencyPendingState AbandonCallerOwned(PersonnelDbContext db)
        {
            if (db == null)
                throw new ArgumentNullException(nameof(db));

            FileConsistencyScope? scope = null;
            if (CallerOwnedByContext.TryGetValue(db, out var attached))
                scope = attached;
            else if (Ambient.Value is { _ownership: FileConsistencyOwnership.CallerOwnedTransaction } ambient)
                scope = ambient;

            if (scope == null)
            {
                return new FileConsistencyPendingState
                {
                    Outcome = FileConsistencyOutcome.UnknownPreserved
                };
            }

            var pending = scope.PreserveUnknown();
            CallerOwnedByContext.Remove(db);
            if (ReferenceEquals(Ambient.Value, scope))
                Ambient.Value = null;
            RecordAbandoned(pending);
            return pending;
        }

        public static FileConsistencyPendingState? PeekCallerOwned(PersonnelDbContext db)
        {
            if (db == null)
                throw new ArgumentNullException(nameof(db));

            if (!CallerOwnedByContext.TryGetValue(db, out var scope) || scope._finished)
                return null;

            return scope.Snapshot(FileConsistencyOutcome.Pending);
        }

        public static IReadOnlyList<FileConsistencyPendingState> AbandonedPendingStates
        {
            get
            {
                lock (AbandonedGate)
                    return AbandonedPending.ToList();
            }
        }

        public static void ClearAbandonedPendingStates()
        {
            lock (AbandonedGate)
                AbandonedPending.Clear();
        }

        public FileConsistencyPendingState SnapshotPending()
            => Owner.Snapshot(Owner._finished ? Owner._outcome : FileConsistencyOutcome.Pending);

        public void Dispose()
        {
            if (JoinOnly)
            {
                if (_clearsAmbientOnDispose && ReferenceEquals(Ambient.Value, Owner))
                    Ambient.Value = null;
                return;
            }

            if (!_finished)
            {
                if (_ownership == FileConsistencyOwnership.OwnedTransaction)
                {
                    CompleteRolledBack();
                }
                else
                {
                    // Inner caller-owned handle ended. Keep the journal pending
                    // for the caller. Do not compensate or clean up.
                }
            }

            if (_clearsAmbientOnDispose && ReferenceEquals(Ambient.Value, this))
                Ambient.Value = null;
        }

        private FileConsistencyScope Owner => _parent ?? this;

        private static FileConsistencyPendingState? CompleteScope(FileConsistencyScope scope, bool committed)
        {
            if (scope._finished)
                return scope._outcome == FileConsistencyOutcome.UnknownPreserved
                    ? scope.Snapshot(scope._outcome)
                    : null;

            if (committed)
                scope.CompleteCommitted();
            else
                scope.CompleteRolledBack();
            return null;
        }

        private void CompleteCommitted()
        {
            if (_finished)
                return;

            _finished = true;
            _outcome = FileConsistencyOutcome.Committed;
            RunPostCommitCleanup();
        }

        private void CompleteRolledBack()
        {
            if (_finished)
                return;

            _finished = true;
            _outcome = FileConsistencyOutcome.RolledBack;
            CompensatePromotions();
        }

        private FileConsistencyPendingState PreserveUnknown()
        {
            if (!_finished)
            {
                _finished = true;
                _outcome = FileConsistencyOutcome.UnknownPreserved;
            }

            return Snapshot(_outcome);
        }

        private FileConsistencyPendingState Snapshot(FileConsistencyOutcome outcome)
        {
            return new FileConsistencyPendingState
            {
                Outcome = outcome,
                PromotedDestinations = _promotions.Select(item => item.DestinationRelative).ToList(),
                DeferredDeletes = _deleteAfterCommit.Select(item => item.StoredPath).ToList(),
                StagingSources = _promotions
                    .Select(item => item.StagingSourceRelative)
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Cast<string>()
                    .ToList(),
                InnerWriteFailed = _innerWriteFailed
            };
        }

        private static void RecordAbandoned(FileConsistencyPendingState pending)
        {
            lock (AbandonedGate)
                AbandonedPending.Add(pending);
        }

        private void CompensatePromotions()
        {
            foreach (var promotion in _promotions)
            {
                try
                {
                    promotion.Storage.TryDelete(promotion.DestinationRelative);
                }
                catch (Exception)
                {
                    // Compensation is best-effort. Staging sources and previously
                    // committed files are left untouched so retry remains possible.
                }
            }
        }

        private void RunPostCommitCleanup()
        {
            foreach (var pending in _deleteAfterCommit)
            {
                try
                {
                    pending.Storage.TryDelete(pending.StoredPath);
                }
                catch (Exception)
                {
                    // A cleanup failure after commit must not undo the save or
                    // delete the newly committed destination files.
                }
            }

            foreach (var promotion in _promotions)
            {
                if (string.IsNullOrWhiteSpace(promotion.StagingSourceRelative))
                    continue;

                try
                {
                    promotion.Storage.TryDelete(promotion.StagingSourceRelative);
                }
                catch (Exception)
                {
                    // Staging leftovers after a committed save are safe. The
                    // committed destination file remains the live copy.
                }
            }
        }

        private readonly record struct Promotion(
            FileStorageService Storage,
            string DestinationRelative,
            string? StagingSourceRelative);

        private readonly record struct PendingDelete(
            FileStorageService Storage,
            string StoredPath);
    }
}
