using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace HR.Services.Auth
{
    internal enum AuthMutationKind
    {
        Login,
        ResetPassword,
        SetActive,
        UpdateDisplayName,
        AssignRoles,
        UpdateRolesAndDisplayName,
        DeleteUser,
        CreateUser,
        CreateInitialAdmin,
        EnsureRoles,
        HardDelete
    }

    /// <summary>
    /// Borrowed-context tracker rules: live conflict detection, selective park,
    /// snapshot restore, and rebase after a successful mutation.
    /// </summary>
    internal static class BorrowedContextTracker
    {
        public const string SameEntityConflictMessage =
            "این کاربر روی همین زمینه تغییرات ذخیره‌نشده دارد. ابتدا ذخیره یا لغو کنید.";

        public static void ThrowIfUserConflict(DbContext db, Guid userId, AuthMutationKind mutation)
        {
            db.ChangeTracker.DetectChanges();
            if (HasUserConflict(db, userId, mutation))
                throw new InvalidOperationException(SameEntityConflictMessage);
        }

        public static void ThrowIfCreateUserConflict(DbContext db, string username)
        {
            db.ChangeTracker.DetectChanges();
            var name = (username ?? string.Empty).Trim();
            foreach (var entry in db.ChangeTracker.Entries<AppUser>())
            {
                if (entry.State == EntityState.Added &&
                    string.Equals(entry.Entity.Username?.Trim(), name, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(SameEntityConflictMessage);
                }
            }
        }

        public static void ThrowIfInitialAdminConflict(DbContext db)
        {
            db.ChangeTracker.DetectChanges();
            if (db.ChangeTracker.Entries<AppUser>().Any(entry => entry.State == EntityState.Added))
                throw new InvalidOperationException(SameEntityConflictMessage);
        }

        public static HashSet<Guid> CollectHardDeleteCandidates(DbContext db, Guid employeeId)
        {
            db.ChangeTracker.DetectChanges();
            var ids = new HashSet<Guid>();
            foreach (var entry in db.ChangeTracker.Entries<AppUser>())
            {
                var current = entry.Entity.EmployeeId;
                Guid? original = null;
                if (entry.State is EntityState.Unchanged or EntityState.Modified or EntityState.Deleted)
                    original = entry.Property(user => user.EmployeeId).OriginalValue;

                if (original == employeeId || current == employeeId ||
                    (entry.State == EntityState.Added && current == employeeId))
                {
                    ids.Add(entry.Entity.AppUserId);
                }
            }

            return ids;
        }

        public static void ThrowIfHardDeleteConflict(DbContext db, Guid employeeId, IEnumerable<Guid> userIds)
        {
            db.ChangeTracker.DetectChanges();
            foreach (var entry in db.ChangeTracker.Entries<AppUser>())
            {
                if (entry.State == EntityState.Added && entry.Entity.EmployeeId == employeeId)
                    throw new InvalidOperationException(SameEntityConflictMessage);
            }

            foreach (var userId in userIds.Distinct())
            {
                var entry = db.ChangeTracker.Entries<AppUser>()
                    .FirstOrDefault(item => item.Entity.AppUserId == userId);
                if (entry == null)
                    continue;

                if (entry.State == EntityState.Deleted)
                    throw new InvalidOperationException(SameEntityConflictMessage);

                if (entry.State == EntityState.Added && entry.Entity.EmployeeId == employeeId)
                    throw new InvalidOperationException(SameEntityConflictMessage);

                if (entry.State == EntityState.Modified &&
                    entry.Property(user => user.EmployeeId).IsModified)
                {
                    throw new InvalidOperationException(SameEntityConflictMessage);
                }

                if (HasPendingUserRoleChange(db, userId) && entry.State == EntityState.Deleted)
                    throw new InvalidOperationException(SameEntityConflictMessage);
            }
        }

        public static bool HasUserConflict(DbContext db, Guid userId, AuthMutationKind mutation)
        {
            var userEntry = db.ChangeTracker.Entries<AppUser>()
                .FirstOrDefault(entry => entry.Entity.AppUserId == userId);

            if (userEntry != null)
            {
                if (userEntry.State == EntityState.Deleted)
                    return true;

                if (mutation == AuthMutationKind.DeleteUser &&
                    userEntry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                {
                    return true;
                }

                if (userEntry.State == EntityState.Modified)
                {
                    foreach (var property in WriteSet(mutation))
                    {
                        if (userEntry.Property(property).IsModified)
                            return true;
                    }
                }
            }

            if (WritesUserRoles(mutation) || mutation == AuthMutationKind.DeleteUser)
            {
                if (HasPendingUserRoleChange(db, userId))
                    return true;
            }

            if (mutation == AuthMutationKind.DeleteUser && HasPendingUserRoleChange(db, userId))
                return true;

            return false;
        }

        public static ChangeTrackerSnapshot Capture(DbContext db) => ChangeTrackerSnapshot.Capture(db);

        public static CallerPendingChanges ParkAll(DbContext db) => CallerPendingChanges.Park(db, parkUsers: true);

        public static CallerPendingChanges ParkExceptUsers(DbContext db)
            => CallerPendingChanges.Park(db, parkUsers: false);

        public static void RebaseRestore(
            DbContext db,
            CallerPendingChanges parked,
            Guid? targetUserId,
            AuthMutationKind mutation)
        {
            parked.RebaseRestore(db, targetUserId, mutation);
        }

        public static async Task RefreshTrackedEmployeeLinksAsync(
            PersonnelDbContext db,
            Guid employeeId,
            CancellationToken cancellationToken)
        {
            foreach (var entry in db.ChangeTracker.Entries<AppUser>().ToList())
            {
                if (entry.Entity.EmployeeId != employeeId &&
                    entry.Property(user => user.EmployeeId).OriginalValue != employeeId)
                {
                    continue;
                }

                if (entry.State == EntityState.Detached)
                    continue;

                await entry.ReloadAsync(cancellationToken);
            }
        }

        private static bool HasPendingUserRoleChange(DbContext db, Guid userId)
            => db.ChangeTracker.Entries<UserRole>().Any(entry =>
                entry.Entity.AppUserId == userId &&
                entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);

        private static bool WritesUserRoles(AuthMutationKind mutation)
            => mutation is AuthMutationKind.AssignRoles or AuthMutationKind.UpdateRolesAndDisplayName
                or AuthMutationKind.CreateUser or AuthMutationKind.CreateInitialAdmin;

        private static IReadOnlyList<string> WriteSet(AuthMutationKind mutation) => mutation switch
        {
            AuthMutationKind.Login => new[]
            {
                nameof(AppUser.FailedAttemptCount),
                nameof(AppUser.LockoutEndUtc),
                nameof(AppUser.LastLoginAt),
                nameof(AppUser.PasswordEncoded),
                nameof(AppUser.PasswordHash),
                nameof(AppUser.PasswordSalt),
                nameof(AppUser.Iterations)
            },
            AuthMutationKind.ResetPassword => new[]
            {
                nameof(AppUser.PasswordEncoded),
                nameof(AppUser.PasswordHash),
                nameof(AppUser.PasswordSalt),
                nameof(AppUser.Iterations),
                nameof(AppUser.FailedAttemptCount),
                nameof(AppUser.LockoutEndUtc)
            },
            AuthMutationKind.SetActive => new[] { nameof(AppUser.IsActive) },
            AuthMutationKind.UpdateDisplayName => new[] { nameof(AppUser.DisplayName) },
            AuthMutationKind.UpdateRolesAndDisplayName => new[] { nameof(AppUser.DisplayName) },
            AuthMutationKind.AssignRoles => Array.Empty<string>(),
            AuthMutationKind.DeleteUser => new[]
            {
                nameof(AppUser.Username),
                nameof(AppUser.DisplayName),
                nameof(AppUser.IsActive),
                nameof(AppUser.EmployeeId),
                nameof(AppUser.FailedAttemptCount),
                nameof(AppUser.LockoutEndUtc),
                nameof(AppUser.LastLoginAt),
                nameof(AppUser.PasswordEncoded),
                nameof(AppUser.PasswordHash)
            },
            AuthMutationKind.HardDelete => new[] { nameof(AppUser.EmployeeId) },
            _ => Array.Empty<string>()
        };

        internal sealed class ChangeTrackerSnapshot
        {
            private readonly List<TrackedEntrySnapshot> _entries;

            private ChangeTrackerSnapshot(List<TrackedEntrySnapshot> entries) => _entries = entries;

            public static ChangeTrackerSnapshot Capture(DbContext db)
            {
                db.ChangeTracker.DetectChanges();
                var entries = db.ChangeTracker.Entries()
                    .Select(entry => TrackedEntrySnapshot.From(entry))
                    .ToList();
                return new ChangeTrackerSnapshot(entries);
            }

            public bool HasUserConflict(Guid userId, AuthMutationKind mutation)
            {
                foreach (var snapshot in _entries)
                {
                    if (snapshot.Entity is AppUser user && user.AppUserId == userId)
                    {
                        if (snapshot.State == EntityState.Deleted)
                            return true;
                        if (mutation == AuthMutationKind.DeleteUser &&
                            snapshot.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                        {
                            return true;
                        }

                        if (snapshot.State == EntityState.Modified && snapshot.HasModifiedWriteSet(mutation))
                            return true;
                    }

                    if (snapshot.Entity is UserRole link &&
                        link.AppUserId == userId &&
                        snapshot.State is EntityState.Added or EntityState.Modified or EntityState.Deleted &&
                        (WritesUserRoles(mutation) || mutation == AuthMutationKind.DeleteUser ||
                         mutation == AuthMutationKind.Login))
                    {
                        if (mutation == AuthMutationKind.Login)
                            continue;
                        return true;
                    }
                }

                return false;
            }

            public void Restore(DbContext db)
            {
                var preserved = new HashSet<object>(
                    _entries.Select(entry => entry.Entity),
                    ReferenceEqualityComparer.Instance);

                foreach (var entry in db.ChangeTracker.Entries().ToList())
                {
                    if (!preserved.Contains(entry.Entity))
                        entry.State = EntityState.Detached;
                }

                foreach (var snapshot in _entries)
                    snapshot.Restore(db);
            }
        }

        internal sealed class CallerPendingChanges
        {
            private readonly List<TrackedEntrySnapshot> _entries;

            private CallerPendingChanges(List<TrackedEntrySnapshot> entries) => _entries = entries;

            public IReadOnlyList<TrackedEntrySnapshot> Entries => _entries;

            public static CallerPendingChanges Park(DbContext db, bool parkUsers)
            {
                db.ChangeTracker.DetectChanges();
                var pending = db.ChangeTracker.Entries()
                    .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                    .Where(entry => parkUsers || entry.Entity is not AppUser and not UserRole)
                    .Select(entry => TrackedEntrySnapshot.From(entry))
                    .ToList();

                foreach (var snapshot in pending)
                    snapshot.Park(db);

                return new CallerPendingChanges(pending);
            }

            public CallerPendingChanges ParkUsers(DbContext db)
            {
                db.ChangeTracker.DetectChanges();
                var pending = db.ChangeTracker.Entries()
                    .Where(entry => entry.Entity is AppUser or UserRole)
                    .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                    .Select(entry => TrackedEntrySnapshot.From(entry))
                    .ToList();

                foreach (var snapshot in pending)
                    snapshot.Park(db);

                _entries.AddRange(pending);
                return this;
            }

            public void Restore(DbContext db)
            {
                foreach (var snapshot in _entries)
                    snapshot.Restore(db);
            }

            /// <summary>
            /// After hard delete clears linked <see cref="AppUser.EmployeeId"/> values,
            /// rebase those parked users so EmployeeId stays at the post-delete database
            /// value while unrelated caller edits remain Modified.
            /// </summary>
            public void RebaseHardDeleteRestore(DbContext db, IReadOnlyCollection<Guid> linkedUserIds)
            {
                var linked = linkedUserIds as HashSet<Guid> ?? linkedUserIds.ToHashSet();
                var writeSet = WriteSet(AuthMutationKind.HardDelete);
                foreach (var snapshot in _entries)
                {
                    if (snapshot.Entity is AppUser user &&
                        linked.Contains(user.AppUserId) &&
                        snapshot.State == EntityState.Modified)
                    {
                        snapshot.RebaseSameTarget(db, writeSet);
                        continue;
                    }

                    snapshot.Restore(db);
                }
            }

            public void RebaseRestore(DbContext db, Guid? targetUserId, AuthMutationKind mutation)
            {
                foreach (var snapshot in _entries)
                {
                    if (targetUserId is Guid userId &&
                        snapshot.Entity is AppUser user &&
                        user.AppUserId == userId &&
                        snapshot.State == EntityState.Modified)
                    {
                        snapshot.RebaseSameTarget(db, WriteSet(mutation));
                        continue;
                    }

                    snapshot.Restore(db);
                }
            }
        }

        internal sealed class TrackedEntrySnapshot
        {
            private TrackedEntrySnapshot(
                object entity,
                EntityState state,
                PropertyValues currentValues,
                PropertyValues? originalValues,
                HashSet<string>? modifiedProperties)
            {
                Entity = entity;
                State = state;
                CurrentValues = currentValues;
                OriginalValues = originalValues;
                ModifiedProperties = modifiedProperties;
            }

            public object Entity { get; }
            public EntityState State { get; }
            private PropertyValues CurrentValues { get; }
            private PropertyValues? OriginalValues { get; }
            private HashSet<string>? ModifiedProperties { get; }

            public static TrackedEntrySnapshot From(EntityEntry entry)
            {
                PropertyValues? originalValues = null;
                if (entry.State is EntityState.Unchanged or EntityState.Modified or EntityState.Deleted)
                    originalValues = entry.OriginalValues.Clone();

                HashSet<string>? modifiedProperties = null;
                if (entry.State == EntityState.Modified)
                {
                    modifiedProperties = entry.Properties
                        .Where(property => property.IsModified)
                        .Select(property => property.Metadata.Name)
                        .ToHashSet(StringComparer.Ordinal);
                }

                return new TrackedEntrySnapshot(
                    entry.Entity,
                    entry.State,
                    entry.CurrentValues.Clone(),
                    originalValues,
                    modifiedProperties);
            }

            public void Park(DbContext db)
            {
                var entry = db.Entry(Entity);
                if (State == EntityState.Added)
                {
                    entry.State = EntityState.Detached;
                    return;
                }

                if (OriginalValues != null)
                    entry.CurrentValues.SetValues(OriginalValues);

                entry.State = EntityState.Unchanged;
            }

            public void Restore(DbContext db)
            {
                var entry = db.Entry(Entity);
                if (entry.State == EntityState.Detached)
                    db.Attach(Entity);

                entry = db.Entry(Entity);
                entry.CurrentValues.SetValues(CurrentValues);
                if (OriginalValues != null &&
                    entry.State is EntityState.Unchanged or EntityState.Modified or EntityState.Deleted)
                {
                    entry.OriginalValues.SetValues(OriginalValues);
                }

                entry.State = State;
                if (State == EntityState.Modified && ModifiedProperties != null)
                {
                    foreach (var property in entry.Properties)
                        property.IsModified = ModifiedProperties.Contains(property.Metadata.Name);
                }
            }

            public bool HasModifiedWriteSet(AuthMutationKind mutation)
            {
                if (ModifiedProperties == null)
                    return false;
                foreach (var property in WriteSet(mutation))
                {
                    if (ModifiedProperties.Contains(property))
                        return true;
                }

                return false;
            }

            public void RebaseSameTarget(DbContext db, IReadOnlyList<string> mutationWriteSet)
            {
                var entry = db.Entry(Entity);
                if (entry.State == EntityState.Detached)
                    db.Attach(Entity);

                entry = db.Entry(Entity);
                var databaseValues = entry.CurrentValues.Clone();
                entry.OriginalValues.SetValues(databaseValues);
                entry.CurrentValues.SetValues(databaseValues);

                if (ModifiedProperties == null)
                {
                    entry.State = EntityState.Unchanged;
                    return;
                }

                var restoredAny = false;
                foreach (var propertyName in ModifiedProperties)
                {
                    if (mutationWriteSet.Contains(propertyName, StringComparer.Ordinal))
                        continue;

                    entry.Property(propertyName).CurrentValue = CurrentValues[propertyName];
                    restoredAny = true;
                }

                entry.State = restoredAny ? EntityState.Modified : EntityState.Unchanged;
                if (!restoredAny)
                    return;

                foreach (var property in entry.Properties)
                {
                    var name = property.Metadata.Name;
                    property.IsModified = ModifiedProperties.Contains(name) &&
                                          !mutationWriteSet.Contains(name, StringComparer.Ordinal);
                }
            }
        }
    }
}
