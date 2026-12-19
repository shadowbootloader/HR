using System;
using System.Collections.Generic;
using System.Threading;

namespace HR.Services.Files
{
    /// <summary>
    /// Journals filesystem promotions and deferred deletions for one SQL unit of work.
    /// Existing files are never deleted before commit. Promoted copies can be removed
    /// on rollback. Staging sources stay in place until commit succeeds.
    /// </summary>
    internal sealed class FileConsistencyScope : IDisposable
    {
        private static readonly AsyncLocal<FileConsistencyScope?> Ambient = new();

        private readonly FileConsistencyScope? _parent;
        private readonly bool _ownsAmbient;
        private readonly bool _completeOnSuccess;
        private readonly List<Promotion> _promotions = new();
        private readonly List<PendingDelete> _deleteAfterCommit = new();
        private bool _finished;

        private FileConsistencyScope(
            FileConsistencyScope? parent,
            bool ownsAmbient,
            bool completeOnSuccess)
        {
            _parent = parent;
            _ownsAmbient = ownsAmbient;
            _completeOnSuccess = completeOnSuccess;
        }

        public static FileConsistencyScope? Current => Ambient.Value;

        public bool JoinOnly => _parent != null;

        /// <summary>
        /// Starts a filesystem unit of work, or joins the ambient one.
        /// When <paramref name="completeOnSuccess"/> is false the caller is joining
        /// an outer SQL transaction, so success neither deletes old files nor
        /// compensates copies that the outer caller may still commit.
        /// </summary>
        public static FileConsistencyScope Enter(bool completeOnSuccess)
        {
            var current = Ambient.Value;
            if (current != null)
                return new FileConsistencyScope(current, ownsAmbient: false, completeOnSuccess: false);

            var scope = new FileConsistencyScope(parent: null, ownsAmbient: true, completeOnSuccess);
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

        public void Succeed()
        {
            if (JoinOnly || _finished)
                return;

            _finished = true;
            if (_completeOnSuccess)
                RunPostCommitCleanup();
        }

        public void Fail()
        {
            if (JoinOnly || _finished)
                return;

            _finished = true;
            CompensatePromotions();
        }

        public void Dispose()
        {
            if (!_finished && !JoinOnly)
                Fail();

            if (_ownsAmbient)
                Ambient.Value = null;
        }

        private FileConsistencyScope Owner => _parent ?? this;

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
