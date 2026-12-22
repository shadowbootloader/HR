using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using HR.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace HR.Services.Data
{
    /// <summary>
    /// Isolates a borrowed <see cref="PersonnelDbContext"/> write from caller-owned
    /// pending work. Success restores parked caller changes. Failure restores the
    /// pre-call tracker, including unrelated pending entities, and drops only the
    /// failed operation's mutations.
    /// </summary>
    internal static class BorrowedContextTracker
    {
        private static readonly AsyncLocal<int> Depth = new();

        public static Task ExecuteAsync(PersonnelDbContext db, bool isolate, Func<Task> action)
            => ExecuteAsync(db, isolate, async () =>
            {
                await action();
                return true;
            });

        public static async Task<T> ExecuteAsync<T>(PersonnelDbContext db, bool isolate, Func<Task<T>> action)
        {
            if (!isolate || Depth.Value > 0)
                return await action();

            Depth.Value++;
            db.ChangeTracker.DetectChanges();
            var snapshot = ChangeTrackerSnapshot.Capture(db);
            var parked = CallerPendingChanges.Park(db);
            try
            {
                var result = await action();
                parked.Restore(db);
                return result;
            }
            catch
            {
                snapshot.Restore(db);
                throw;
            }
            finally
            {
                Depth.Value--;
            }
        }

        private sealed class ChangeTrackerSnapshot
        {
            private readonly List<TrackedEntrySnapshot> _entries;

            private ChangeTrackerSnapshot(List<TrackedEntrySnapshot> entries) => _entries = entries;

            public static ChangeTrackerSnapshot Capture(DbContext db)
            {
                db.ChangeTracker.DetectChanges();
                var entries = db.ChangeTracker.Entries()
                    .Select(TrackedEntrySnapshot.From)
                    .ToList();
                return new ChangeTrackerSnapshot(entries);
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

        private sealed class CallerPendingChanges
        {
            private readonly List<TrackedEntrySnapshot> _entries;

            private CallerPendingChanges(List<TrackedEntrySnapshot> entries) => _entries = entries;

            public static CallerPendingChanges Park(DbContext db)
            {
                db.ChangeTracker.DetectChanges();
                var pending = db.ChangeTracker.Entries()
                    .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                    .Select(TrackedEntrySnapshot.From)
                    .ToList();

                foreach (var snapshot in pending)
                    snapshot.Park(db);

                return new CallerPendingChanges(pending);
            }

            public void Restore(DbContext db)
            {
                foreach (var snapshot in _entries)
                {
                    if (snapshot.State != EntityState.Added &&
                        OperationMutated(db, snapshot))
                    {
                        // The write committed different values for this row.
                        // Keep the operation result so a later SaveChanges cannot
                        // overwrite it with the caller's earlier pending edit.
                        continue;
                    }

                    if (snapshot.State == EntityState.Added &&
                        OperationPersistedClone(db, snapshot.Entity))
                    {
                        // The write inserted a detached payload clone of this added
                        // row. Keep the saved clone instead of reattaching the
                        // caller's parked instance as Added.
                        continue;
                    }

                    snapshot.Restore(db);
                }
            }

            private static bool OperationPersistedClone(DbContext db, object parked)
            {
                var parkedEntry = db.Entry(parked);
                if (parkedEntry.State != EntityState.Detached)
                    return false;

                var key = parkedEntry.Metadata.FindPrimaryKey();
                if (key == null)
                    return false;

                foreach (var other in db.ChangeTracker.Entries())
                {
                    if (ReferenceEquals(other.Entity, parked) ||
                        other.Metadata.ClrType != parkedEntry.Metadata.ClrType ||
                        other.State == EntityState.Detached)
                    {
                        continue;
                    }

                    var sameKey = true;
                    foreach (var property in key.Properties)
                    {
                        if (!Equals(
                                parkedEntry.Property(property.Name).CurrentValue,
                                other.Property(property.Name).CurrentValue))
                        {
                            sameKey = false;
                            break;
                        }
                    }

                    if (sameKey && other.State == EntityState.Unchanged)
                        return true;
                }

                return false;
            }

            private static bool OperationMutated(DbContext db, TrackedEntrySnapshot snapshot)
            {
                var entry = db.Entry(snapshot.Entity);
                if (entry.State == EntityState.Detached)
                    return false;
                if (entry.State is EntityState.Added or EntityState.Deleted)
                    return true;
                if (snapshot.OriginalValues == null)
                    return entry.State == EntityState.Modified;

                foreach (var property in entry.Properties)
                {
                    var current = property.CurrentValue;
                    var original = snapshot.OriginalValues[property.Metadata.Name];
                    if (!Equals(current, original))
                        return true;
                }

                return false;
            }
        }

        private sealed class TrackedEntrySnapshot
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
            internal EntityState State { get; }
            private PropertyValues CurrentValues { get; }
            internal PropertyValues? OriginalValues { get; }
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
                DetachConflictingKey(db, Entity);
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

            private static void DetachConflictingKey(DbContext db, object entity)
            {
                var incoming = db.Entry(entity);
                var key = incoming.Metadata.FindPrimaryKey();
                if (key == null)
                    return;

                foreach (var other in db.ChangeTracker.Entries().ToList())
                {
                    if (ReferenceEquals(other.Entity, entity) ||
                        other.Metadata.ClrType != incoming.Metadata.ClrType)
                    {
                        continue;
                    }

                    var sameKey = true;
                    foreach (var property in key.Properties)
                    {
                        if (!Equals(
                                incoming.Property(property.Name).CurrentValue,
                                other.Property(property.Name).CurrentValue))
                        {
                            sameKey = false;
                            break;
                        }
                    }

                    if (sameKey)
                        other.State = EntityState.Detached;
                }
            }
        }
    }
}
