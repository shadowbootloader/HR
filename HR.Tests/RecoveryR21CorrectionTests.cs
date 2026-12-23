using HR.Data;
using HR.Data.Entities;
using HR.Services;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HR.Tests;

public class RecoveryR21CorrectionTests
{
    [Fact]
    public async Task Same_lease_sidecar_partial_is_reused_without_spending_the_attempt_budget()
    {
        var root = NewRoot();
        try
        {
            var (storage, store, group, item) = SeedCreate(root, new byte[] { 3, 1, 4, 1 });
            var publisher = new W30Publisher();
            var first = publisher.Publish(Request(storage, item, leaseVersion: 1));
            Assert.Equal(W30PublishStatus.Published, first.Status);

            var finalFull = storage.FullPath(item.FinalRelativePath!);
            var sidecar = finalFull + ".meta.json";
            var ownPartial = W30Publisher.SidecarPartialPath(finalFull, 1);
            var otherPartial = W30Publisher.SidecarPartialPath(finalFull, 9);
            File.Move(sidecar, ownPartial);
            File.WriteAllText(otherPartial, "other-lease");
            Assert.False(File.Exists(sidecar));

            store.Groups.Add(group);
            store.Items.Add(item);
            var pass = await new DocumentJournalProcessor(store, new W30Publisher(), storage, "worker-a", () => DateTime.UtcNow)
                .PassAsync(group.GroupId);

            var stored = Assert.Single(await store.ReadItemsAsync(group.GroupId, CancellationToken.None));
            Assert.Equal(0, stored.AttemptCount);
            Assert.NotEqual(DocumentOperationState.NeedsManualAttention, stored.State);
            Assert.True(pass.FilesActive);
            Assert.True(File.Exists(sidecar));
            Assert.False(File.Exists(ownPartial));
            Assert.Equal("other-lease", File.ReadAllText(otherPartial));
            Assert.Empty(store.Alerts);
            Assert.Equal(new byte[] { 3, 1, 4, 1 }, File.ReadAllBytes(finalFull));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void Mismatched_sidecar_partial_is_replaced_and_another_lease_file_stays()
    {
        var root = NewRoot();
        try
        {
            var (storage, _, _, item) = SeedCreate(root, new byte[] { 6, 6, 6 });
            var publisher = new W30Publisher();
            Assert.Equal(W30PublishStatus.Published, publisher.Publish(Request(storage, item, 4)).Status);

            var finalFull = storage.FullPath(item.FinalRelativePath!);
            var sidecar = finalFull + ".meta.json";
            var ownPartial = W30Publisher.SidecarPartialPath(finalFull, 4);
            var otherPartial = W30Publisher.SidecarPartialPath(finalFull, 2);
            File.Move(sidecar, ownPartial);
            File.WriteAllText(ownPartial, "{not-the-journal}");
            File.WriteAllText(otherPartial, "leave-me");
            var data = File.ReadAllBytes(finalFull);

            var again = publisher.Publish(Request(storage, item, 4));
            Assert.Equal(W30PublishStatus.Published, again.Status);
            Assert.Equal(data, File.ReadAllBytes(finalFull));
            Assert.True(File.Exists(sidecar));
            Assert.Contains(item.ContentHash!, File.ReadAllText(sidecar), StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(ownPartial));
            Assert.Equal("leave-me", File.ReadAllText(otherPartial));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Locked_same_lease_sidecar_partial_does_not_enter_manual_attention()
    {
        var root = NewRoot();
        try
        {
            var (storage, store, group, item) = SeedCreate(root, new byte[] { 2, 2, 9 });
            var publisher = new W30Publisher();
            Assert.Equal(W30PublishStatus.Published, publisher.Publish(Request(storage, item, 1)).Status);
            var finalFull = storage.FullPath(item.FinalRelativePath!);
            var sidecar = finalFull + ".meta.json";
            var ownPartial = W30Publisher.SidecarPartialPath(finalFull, 1);
            var otherPartial = W30Publisher.SidecarPartialPath(finalFull, 8);
            File.Move(sidecar, ownPartial);
            File.WriteAllText(otherPartial, "other");

            using (new FileStream(ownPartial, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var blocked = publisher.Publish(Request(storage, item, 1));
                Assert.Equal(W30PublishStatus.OwnSidecarPending, blocked.Status);
            }

            Assert.False(File.Exists(sidecar));
            Assert.True(File.Exists(ownPartial));
            Assert.Equal("other", File.ReadAllText(otherPartial));

            store.Groups.Add(group);
            store.Items.Add(item);
            using (new FileStream(ownPartial, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var pass = await new DocumentJournalProcessor(store, new W30Publisher(), storage, "worker-a", () => DateTime.UtcNow)
                    .PassAsync(group.GroupId);
                Assert.False(pass.FilesActive);
            }

            var stored = Assert.Single(store.Items);
            Assert.Equal(DocumentOperationState.AwaitingPromotion, stored.State);
            Assert.Equal(0, stored.AttemptCount);
            Assert.Empty(store.Alerts);
            Assert.NotEqual(DocumentOperationState.NeedsManualAttention, stored.State);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Reuse_hash_mismatch_stops_without_publishing_a_second_file()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableClock();
            var storage = new FileStorageService(root);
            var store = new MemoryDocumentJournalStore(clock);
            var employeeId = Guid.NewGuid();
            var stagedBytes = new byte[] { 1, 2, 3, 4 };
            var staged = Stage(storage, "resume.pdf", stagedBytes);
            var candidate = $"employees/{employeeId:N}/candidate.pdf";
            Place(storage, candidate, new byte[] { 9, 9, 9, 9 });
            var existing = new PersonFile
            {
                PersonFileId = Guid.NewGuid(),
                EmployeeId = employeeId,
                FileTypeId = 1,
                FileAddress = $"employees/{employeeId:N}/current.pdf"
            };
            Place(storage, existing.FileAddress, new byte[] { 4, 4, 4 });
            store.PersonFiles.Add(existing);
            var incoming = new Employee
            {
                EmployeeId = employeeId,
                PersonFiles = { new PersonFile { PersonFileId = Guid.NewGuid(), FileTypeId = 1, FileAddress = staged } }
            };
            var plan = EmployeeJournalPlanner.PlanUpdate(employeeId, new[] { existing }, incoming, storage, "mismatch");
            var group = plan.Group!;
            var item = Assert.Single(group.Items);
            store.Groups.Add(group);
            store.Items.Add(item);
            store.Documents.Add(new Document
            {
                DocumentId = Guid.NewGuid(),
                EmployeeId = employeeId,
                DocumentTypeId = 1,
                StoredRelativePath = candidate,
                Sha256 = item.ContentHash!,
                OriginalFileName = "candidate.pdf",
                ContentType = "application/pdf",
                SizeBytes = 4,
                IsDeleted = false
            });

            var pass = await new DocumentJournalProcessor(store, new W30Publisher(), storage, "worker-a", () => clock.UtcNow)
                .PassAsync(group.GroupId);

            var stored = Assert.Single(await store.ReadItemsAsync(group.GroupId, CancellationToken.None));
            Assert.Equal(DocumentOperationState.NeedsManualAttention, stored.State);
            Assert.False(pass.FilesActive);
            Assert.False(File.Exists(storage.FullPath(item.FinalRelativePath!)));
            Assert.Equal(new byte[] { 9, 9, 9, 9 }, File.ReadAllBytes(storage.FullPath(candidate)));
            Assert.Equal(existing.FileAddress, store.PersonFiles.Single().FileAddress);
            Assert.NotEmpty(store.Alerts);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Missing_reuse_candidate_with_matching_staged_bytes_publishes_the_stored_path()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableClock();
            var storage = new FileStorageService(root);
            var store = new MemoryDocumentJournalStore(clock);
            var employeeId = Guid.NewGuid();
            var staged = Stage(storage, "resume.pdf", new byte[] { 5, 5, 5, 5 });
            var employee = new Employee
            {
                EmployeeId = employeeId,
                PersonFiles = { new PersonFile { PersonFileId = Guid.NewGuid(), FileTypeId = 1, FileAddress = staged } }
            };
            var plan = EmployeeJournalPlanner.PlanCreate(employee, storage, "missing-candidate");
            var group = plan.Group!;
            var item = Assert.Single(group.Items);
            var missing = $"employees/{employeeId:N}/missing.pdf";
            store.Groups.Add(group);
            store.Items.Add(item);
            store.Documents.Add(new Document
            {
                DocumentId = Guid.NewGuid(),
                EmployeeId = employeeId,
                DocumentTypeId = 1,
                StoredRelativePath = missing,
                Sha256 = item.ContentHash!,
                OriginalFileName = "missing.pdf",
                ContentType = "application/pdf",
                SizeBytes = 4,
                IsDeleted = false
            });

            var pass = await new DocumentJournalProcessor(store, new W30Publisher(), storage, "worker-a", () => clock.UtcNow)
                .PassAsync(group.GroupId);

            Assert.True(pass.FilesActive);
            Assert.False(File.Exists(storage.FullPath(missing)));
            Assert.Equal(new byte[] { 5, 5, 5, 5 }, File.ReadAllBytes(storage.FullPath(item.FinalRelativePath!)));
            Assert.Equal(item.FinalRelativePath, store.PersonFiles.Single().FileAddress);
            var stored = Assert.Single(await store.ReadItemsAsync(group.GroupId, CancellationToken.None));
            Assert.NotEqual(DocumentOperationState.NeedsManualAttention, stored.State);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Omitted_person_file_is_journaled_and_not_deleted()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableClock();
            var storage = new FileStorageService(root);
            var store = new MemoryDocumentJournalStore(clock);
            var employeeId = Guid.NewGuid();
            var bytes = new byte[] { 8, 1, 8 };
            var relative = Place(storage, $"employees/{employeeId:N}/photo.png", bytes);
            var existing = new PersonFile
            {
                PersonFileId = Guid.NewGuid(),
                EmployeeId = employeeId,
                FileTypeId = 2,
                FileAddress = relative
            };
            var incoming = new Employee { EmployeeId = employeeId };
            var plan = EmployeeJournalPlanner.PlanUpdate(employeeId, new[] { existing }, incoming, storage, "omit");
            var item = Assert.Single(plan.Group!.Items);
            Assert.Equal(DocumentOperationKind.PhysicalDelete, item.Kind);
            Assert.Equal(DocumentOperationState.DeletionCommitted, item.State);
            Assert.Equal(relative, item.PendingDeletePath);
            Assert.Empty(plan.RemovePersonFileIds);

            store.Groups.Add(plan.Group);
            store.Items.Add(item);
            store.PersonFiles.Add(existing);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => EmployeeJournalSave.RunAsync(
                () => Task.CompletedTask,
                () => new DocumentJournalProcessor(store, new W30Publisher(), storage, "worker-a", () => clock.UtcNow)
                    .PassAsync(plan.Group.GroupId),
                plan.RequiresActiveFile));

            Assert.Equal(EmployeeJournalSave.SavedButDeletePending, error.Message);
            Assert.Equal(bytes, File.ReadAllBytes(storage.FullPath(relative)));
            Assert.True(store.Groups[0].Open);
            Assert.Equal(relative, store.PersonFiles.Single().FileAddress);
            Assert.Equal(DocumentOperationState.DeletionCommitted, store.Items.Single().State);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Lease_renews_during_the_copy_without_changing_the_version()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableClock();
            var storage = new FileStorageService(root);
            var inner = new MemoryDocumentJournalStore(clock);
            var spy = new LeaseSpy(inner, clock);
            var (group, item) = TrackCreate(storage, inner, new byte[] { 9, 8, 7, 6, 5 });
            var claimedUntil = clock.UtcNow.Add(JournalLeaseRules.Duration);
            var publisher = new W30Publisher { DuringCopy = () => clock.UtcNow = clock.UtcNow.AddSeconds(31) };
            var pass = await new DocumentJournalProcessor(spy, publisher, storage, "worker-a", () => clock.UtcNow)
                .PassAsync(group.GroupId);

            Assert.True(pass.FilesActive);
            Assert.True(spy.Renewals >= 1);
            Assert.True(spy.StateWrites >= 1);
            Assert.Equal(1, group.LeaseVersion);
            Assert.All(spy.RenewedVersions, version => Assert.Equal(1, version));
            Assert.True(group.LeaseUntil > claimedUntil);
            Assert.Equal(new byte[] { 9, 8, 7, 6, 5 }, File.ReadAllBytes(storage.FullPath(item.FinalRelativePath!)));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Lease_renews_before_the_filesystem_call_when_less_than_a_minute_remains()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableClock();
            var storage = new FileStorageService(root);
            var inner = new MemoryDocumentJournalStore(clock);
            var spy = new LeaseSpy(inner, clock) { ShortenTo = TimeSpan.FromSeconds(50) };
            var (group, _) = TrackCreate(storage, inner, new byte[] { 1, 1, 1, 1 });
            var pass = await new DocumentJournalProcessor(spy, new W30Publisher(), storage, "worker-a", () => clock.UtcNow)
                .PassAsync(group.GroupId);

            Assert.True(pass.FilesActive);
            Assert.True(spy.Renewals >= 1);
            Assert.Equal(1, group.LeaseVersion);
            Assert.All(spy.RenewedVersions, version => Assert.Equal(1, version));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Failed_lease_renewal_prevents_later_state_updates()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableClock();
            var storage = new FileStorageService(root);
            var inner = new MemoryDocumentJournalStore(clock);
            var spy = new LeaseSpy(inner, clock);
            var (group, item) = TrackCreate(storage, inner, new byte[] { 7, 7, 7, 7 });
            var publisher = new W30Publisher
            {
                DuringCopy = () =>
                {
                    clock.UtcNow = clock.UtcNow.AddSeconds(31);
                    spy.FailNextRenew = true;
                }
            };
            var pass = await new DocumentJournalProcessor(spy, publisher, storage, "worker-a", () => clock.UtcNow)
                .PassAsync(group.GroupId);

            Assert.True(pass.LostLease);
            Assert.True(spy.Renewals >= 1);
            Assert.Equal(0, spy.StateWrites);
            var stored = Assert.Single(await inner.ReadItemsAsync(group.GroupId, CancellationToken.None));
            Assert.Equal(DocumentOperationState.AwaitingPromotion, stored.State);
            Assert.Equal(0, stored.AttemptCount);
            Assert.Equal(item.FinalRelativePath, stored.FinalRelativePath);
            Assert.False(File.Exists(storage.FullPath(item.FinalRelativePath!)));
            Assert.Equal(1, group.LeaseVersion);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Shared_document_row_is_not_retargeted_while_another_reference_remains()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableClock();
            var storage = new FileStorageService(root);
            var store = new MemoryDocumentJournalStore(clock);
            var employeeId = Guid.NewGuid();
            var oldBytes = new byte[] { 7, 7, 1 };
            var sharedPath = Place(storage, $"employees/{employeeId:N}/shared.pdf", oldBytes);
            var kept = new PersonFile { PersonFileId = Guid.NewGuid(), EmployeeId = employeeId, FileTypeId = 2, FileAddress = sharedPath };
            var replaced = new PersonFile { PersonFileId = Guid.NewGuid(), EmployeeId = employeeId, FileTypeId = 1, FileAddress = sharedPath };
            store.PersonFiles.Add(kept);
            store.PersonFiles.Add(replaced);
            var catalog = new Document
            {
                DocumentId = Guid.NewGuid(),
                EmployeeId = employeeId,
                DocumentTypeId = 1,
                StoredRelativePath = sharedPath,
                Sha256 = "old-hash",
                OriginalFileName = "shared.pdf",
                ContentType = "application/pdf",
                SizeBytes = oldBytes.Length,
                IsDeleted = false
            };
            store.Documents.Add(catalog);
            var staged = Stage(storage, "resume.pdf", new byte[] { 2, 2, 2, 2 });
            var incoming = new Employee
            {
                EmployeeId = employeeId,
                PersonFiles =
                {
                    new PersonFile { PersonFileId = kept.PersonFileId, FileTypeId = 2, FileAddress = sharedPath },
                    new PersonFile { PersonFileId = Guid.NewGuid(), FileTypeId = 1, FileAddress = staged }
                }
            };
            var plan = EmployeeJournalPlanner.PlanUpdate(employeeId, new[] { kept, replaced }, incoming, storage, "shared");
            var group = plan.Group!;
            store.Groups.Add(group);
            store.Items.Add(Assert.Single(group.Items));

            await new DocumentJournalProcessor(store, new W30Publisher(), storage, "worker-a", () => clock.UtcNow)
                .PassAsync(group.GroupId);

            Assert.Equal(sharedPath, catalog.StoredRelativePath);
            Assert.False(catalog.IsDeleted);
            Assert.Equal("old-hash", catalog.Sha256);
            var inserted = Assert.Single(store.Documents, document => document.DocumentId != catalog.DocumentId);
            Assert.NotEqual(sharedPath, inserted.StoredRelativePath);
            Assert.False(inserted.IsDeleted);
            Assert.Equal(sharedPath, kept.FileAddress);
            Assert.Equal(inserted.StoredRelativePath, replaced.FileAddress);
            Assert.Equal(oldBytes, File.ReadAllBytes(storage.FullPath(sharedPath)));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Unshared_old_document_is_marked_deleted_without_changing_its_path()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableClock();
            var storage = new FileStorageService(root);
            var store = new MemoryDocumentJournalStore(clock);
            var employeeId = Guid.NewGuid();
            var oldBytes = new byte[] { 1, 3, 5 };
            var oldPath = Place(storage, $"employees/{employeeId:N}/only.pdf", oldBytes);
            var replaced = new PersonFile { PersonFileId = Guid.NewGuid(), EmployeeId = employeeId, FileTypeId = 1, FileAddress = oldPath };
            store.PersonFiles.Add(replaced);
            var catalog = new Document
            {
                DocumentId = Guid.NewGuid(),
                EmployeeId = employeeId,
                DocumentTypeId = 1,
                StoredRelativePath = oldPath,
                Sha256 = "previous",
                OriginalFileName = "only.pdf",
                ContentType = "application/pdf",
                SizeBytes = oldBytes.Length,
                IsDeleted = false
            };
            store.Documents.Add(catalog);
            var staged = Stage(storage, "resume.pdf", new byte[] { 9, 9, 9 });
            var incoming = new Employee
            {
                EmployeeId = employeeId,
                PersonFiles = { new PersonFile { FileTypeId = 1, FileAddress = staged } }
            };
            var plan = EmployeeJournalPlanner.PlanUpdate(employeeId, new[] { replaced }, incoming, storage, "unshared");
            var group = plan.Group!;
            store.Groups.Add(group);
            store.Items.Add(Assert.Single(group.Items));

            await new DocumentJournalProcessor(store, new W30Publisher(), storage, "worker-a", () => clock.UtcNow)
                .PassAsync(group.GroupId);

            Assert.Equal(oldPath, catalog.StoredRelativePath);
            Assert.True(catalog.IsDeleted);
            Assert.Equal("previous", catalog.Sha256);
            var inserted = Assert.Single(store.Documents, document => !document.IsDeleted);
            Assert.NotEqual(oldPath, inserted.StoredRelativePath);
            Assert.Equal(oldBytes, File.ReadAllBytes(storage.FullPath(oldPath)));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Department_logo_reference_keeps_the_catalog_row_through_the_processor()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableClock();
            var storage = new FileStorageService(root);
            var store = new MemoryDocumentJournalStore(clock);
            var employeeId = Guid.NewGuid();
            var oldBytes = new byte[] { 4, 0, 4 };
            var oldPath = Place(storage, $"departments/4/logo.png", oldBytes);
            var replaced = new PersonFile { PersonFileId = Guid.NewGuid(), EmployeeId = employeeId, FileTypeId = 1, FileAddress = oldPath };
            store.PersonFiles.Add(replaced);
            store.Departments.Add(new Department { DepartmentId = 4, Title = "مالی", LogoPath = oldPath });
            var catalog = new Document
            {
                DocumentId = Guid.NewGuid(),
                EmployeeId = employeeId,
                DocumentTypeId = 1,
                StoredRelativePath = oldPath,
                Sha256 = "logo",
                OriginalFileName = "logo.png",
                ContentType = "image/png",
                SizeBytes = oldBytes.Length,
                IsDeleted = false
            };
            store.Documents.Add(catalog);
            var staged = Stage(storage, "resume.pdf", new byte[] { 1, 1, 1 });
            var incoming = new Employee
            {
                EmployeeId = employeeId,
                PersonFiles = { new PersonFile { FileTypeId = 1, FileAddress = staged } }
            };
            var plan = EmployeeJournalPlanner.PlanUpdate(employeeId, new[] { replaced }, incoming, storage, "logo-share");
            var group = plan.Group!;
            store.Groups.Add(group);
            store.Items.Add(Assert.Single(group.Items));

            await new DocumentJournalProcessor(store, new W30Publisher(), storage, "worker-a", () => clock.UtcNow)
                .PassAsync(group.GroupId);

            Assert.Equal(oldPath, catalog.StoredRelativePath);
            Assert.False(catalog.IsDeleted);
            Assert.Equal(oldBytes, File.ReadAllBytes(storage.FullPath(oldPath)));
            Assert.Contains(store.Documents, document => document.DocumentId != catalog.DocumentId && !document.IsDeleted);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Reference_hash_runs_after_the_lock_and_does_not_change_rows_on_mismatch()
    {
        var clock = new MutableClock();
        var store = new MemoryDocumentJournalStore(clock);
        var group = new DocumentOperationGroup
        {
            GroupId = Guid.NewGuid(),
            IdempotencyKey = "hash-order",
            OwnerKind = DocumentOperationOwnerKind.Employee,
            OwnerId = Guid.NewGuid().ToString("N"),
            Open = true,
            CreatedAt = clock.UtcNow
        };
        var item = new DocumentOperationItem
        {
            ItemId = Guid.NewGuid(),
            GroupId = group.GroupId,
            Kind = DocumentOperationKind.Promote,
            State = DocumentOperationState.Promoted,
            Slot = JournalSlots.ForPersonFile(Guid.NewGuid(), null, null),
            FinalRelativePath = "employees/ab/file.pdf",
            ContentHash = new string('b', 64),
            CreatedAt = clock.UtcNow
        };
        store.Groups.Add(group);
        store.Items.Add(item);
        var personFileId = Guid.NewGuid();
        store.PersonFiles.Add(new PersonFile
        {
            PersonFileId = personFileId,
            EmployeeId = Guid.NewGuid(),
            FileTypeId = 1,
            FileAddress = "employees/ab/old.pdf"
        });
        store.Documents.Add(new Document
        {
            DocumentId = Guid.NewGuid(),
            StoredRelativePath = "employees/ab/old.pdf",
            Sha256 = "previous",
            IsDeleted = false
        });
        var lease = await store.ClaimAsync(group.GroupId, "worker-a", CancellationToken.None);
        Assert.NotNull(lease);
        var sawUnchangedRow = false;
        var status = await store.TryCommitReferenceAsync(
            lease,
            new ReferenceCommit
            {
                Item = item,
                EmployeeId = store.PersonFiles[0].EmployeeId!.Value,
                StoredPath = "employees/ab/file.pdf",
                ContentHash = item.ContentHash!,
                ContentType = "application/pdf",
                PersonFileId = personFileId,
                InsertPersonFile = false,
                FileTypeId = 1,
                OriginalFileName = "file.pdf",
                SizeBytes = 3,
                PendingDeletePath = "employees/ab/old.pdf"
            },
            _ =>
            {
                sawUnchangedRow = store.Documents.Single().StoredRelativePath == "employees/ab/old.pdf"
                    && store.Documents.Single().IsDeleted == false
                    && store.PersonFiles.Single().FileAddress == "employees/ab/old.pdf";
                return Task.FromResult(false);
            },
            CancellationToken.None);

        Assert.True(sawUnchangedRow);
        Assert.Equal(ReferenceCommitStatus.HashRejected, status);
        Assert.Equal("employees/ab/old.pdf", store.Documents.Single().StoredRelativePath);
        Assert.False(store.Documents.Single().IsDeleted);
        Assert.Equal("employees/ab/old.pdf", store.PersonFiles.Single().FileAddress);
        Assert.Equal(DocumentOperationState.Promoted, store.Items.Single().State);
    }

    [Fact]
    public void Catalog_plan_inserts_a_new_row_and_retires_an_unreferenced_old_row_in_place()
    {
        var oldPath = "employees/ab/old.pdf";
        var newPath = "employees/ab/new.pdf";
        var oldRow = new Document
        {
            DocumentId = Guid.NewGuid(),
            StoredRelativePath = oldPath,
            Sha256 = "previous",
            IsDeleted = false
        };
        var already = new Document
        {
            DocumentId = Guid.NewGuid(),
            StoredRelativePath = newPath,
            Sha256 = "kept",
            IsDeleted = false
        };
        var commit = new ReferenceCommit
        {
            Item = new DocumentOperationItem(),
            EmployeeId = Guid.NewGuid(),
            StoredPath = newPath,
            ContentHash = new string('c', 64),
            ContentType = "application/pdf",
            PersonFileId = Guid.NewGuid(),
            InsertPersonFile = false,
            FileTypeId = 1,
            OriginalFileName = "new.pdf",
            SizeBytes = 4,
            PendingDeletePath = oldPath
        };

        var shared = DocumentCatalog.Build(new[] { oldRow }, commit, newPath, pendingStillReferenced: true, 1, DateTime.UtcNow, "actor");
        Assert.NotNull(shared.Insert);
        Assert.Equal(newPath, shared.Insert.StoredRelativePath);
        Assert.Empty(shared.Retire);
        Assert.Equal(oldPath, oldRow.StoredRelativePath);
        Assert.False(oldRow.IsDeleted);

        var retired = DocumentCatalog.Build(new[] { oldRow }, commit, newPath, pendingStillReferenced: false, 1, DateTime.UtcNow, "actor");
        Assert.Equal(oldRow, Assert.Single(retired.Retire));
        Assert.Equal(oldPath, oldRow.StoredRelativePath);

        var present = DocumentCatalog.Build(new[] { oldRow, already }, commit, newPath, pendingStillReferenced: true, 1, DateTime.UtcNow, "actor");
        Assert.Null(present.Insert);
        Assert.Equal(newPath, already.StoredRelativePath);
        Assert.Equal("kept", already.Sha256);
    }

    [Fact]
    public void Department_logo_keeps_the_shared_catalog_row()
    {
        var path = "departments/4/logo.png";
        var row = new Document { DocumentId = Guid.NewGuid(), StoredRelativePath = path, Sha256 = "logo", IsDeleted = false };
        var referenced = DocumentCatalog.AnyReference(path, new string?[] { null, "employees/a/other.pdf", path });
        Assert.True(referenced);
        var plan = DocumentCatalog.Build(
            new[] { row },
            new ReferenceCommit
            {
                Item = new DocumentOperationItem(),
                EmployeeId = Guid.NewGuid(),
                StoredPath = "employees/ab/new.pdf",
                ContentHash = new string('d', 64),
                ContentType = "image/png",
                PersonFileId = Guid.NewGuid(),
                InsertPersonFile = false,
                FileTypeId = 1,
                OriginalFileName = "new.png",
                SizeBytes = 2,
                PendingDeletePath = path
            },
            "employees/ab/new.pdf",
            pendingStillReferenced: referenced,
            1,
            DateTime.UtcNow,
            null);
        Assert.Empty(plan.Retire);
        Assert.Equal(path, row.StoredRelativePath);
        Assert.False(row.IsDeleted);
    }

    [SkippableFact]
    public async Task SqlServer_claim_renew_and_fence_execute_on_the_isolated_recovery_database()
    {
        var configured = Environment.GetEnvironmentVariable(RecoverySqlGuard.EnvironmentVariable);
        Skip.If(
            string.IsNullOrWhiteSpace(configured),
            "NOT EXECUTED: HR_TEST_SQL_RECOVERY is unset. SQL claim, renew, overlapping claim, and stale fencing were not executed.");
        Assert.True(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HR_TEST_SQL")));

        var allowedServers = Environment.GetEnvironmentVariable(RecoverySqlGuard.AllowedServersVariable);
        var allowedIdentities = Environment.GetEnvironmentVariable(RecoverySqlGuard.AllowedServerIdentitiesVariable);
        var target = RecoverySqlGuard.EnsureIsolated(configured, allowedServers, allowedIdentities);
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(configured, sql => sql.UseHierarchyId())
            .Options;

        await using var db = new PersonnelDbContext(options);
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync();
        await RecoverySqlGuard.ExecuteAfterVerifiedIdentityAsync(
            connection,
            cancellation => RecoverySqlGuard.ReadServerIdentityAsync(connection, cancellation),
            target.Catalog,
            target.AllowedServerIdentities,
            async _ =>
            {
                await db.Database.MigrateAsync();
                var groupId = Guid.NewGuid();
                var itemId = Guid.NewGuid();
                db.DocumentOperationGroups.Add(new DocumentOperationGroup
                {
                    GroupId = groupId,
                    IdempotencyKey = "r21-" + groupId.ToString("N"),
                    OwnerKind = DocumentOperationOwnerKind.Employee,
                    OwnerId = Guid.NewGuid().ToString("N"),
                    Open = true,
                    CreatedAt = DateTime.UtcNow,
                    Items =
                    {
                        new DocumentOperationItem
                        {
                            ItemId = itemId,
                            GroupId = groupId,
                            Kind = DocumentOperationKind.Promote,
                            State = DocumentOperationState.AwaitingPromotion,
                            Slot = "personfile:" + Guid.NewGuid().ToString("N"),
                            FinalRelativePath = "employees/ab/file.pdf",
                            ContentHash = new string('a', 64),
                            CreatedAt = DateTime.UtcNow
                        }
                    }
                });
                await db.SaveChangesAsync();

                var store = new EfDocumentJournalStore(db);
                var first = await store.ClaimAsync(groupId, "worker-a", CancellationToken.None);
                Assert.NotNull(first);
                Assert.Null(await store.ClaimAsync(groupId, "worker-b", CancellationToken.None));
                var renewed = await store.RenewAsync(first, CancellationToken.None);
                Assert.NotNull(renewed);
                Assert.Equal(first.Version, renewed.Version);

                var stale = new JournalLease(groupId, first.Owner, first.Version + 50, renewed.Until);
                var item = await db.DocumentOperationItems.AsNoTracking().SingleAsync(row => row.ItemId == itemId);
                item.State = DocumentOperationState.Promoted;
                Assert.False(await store.TryUpdateItemAsync(stale, item, CancellationToken.None));
                Assert.Equal(
                    DocumentOperationState.AwaitingPromotion,
                    (await db.DocumentOperationItems.AsNoTracking().SingleAsync(row => row.ItemId == itemId)).State);

                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE DocumentOperationGroup SET LeaseUntil = DATEADD(minute, -5, SYSUTCDATETIME()) WHERE GroupId = {groupId}");
                var second = await store.ClaimAsync(groupId, "worker-b", CancellationToken.None);
                Assert.NotNull(second);
                Assert.Equal(first.Version + 1, second.Version);
                Assert.False(await store.TryUpdateItemAsync(first, item, CancellationToken.None));
                Assert.True(await store.TryUpdateItemAsync(second, item, CancellationToken.None));

                await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM DocumentOperationItem WHERE GroupId = {groupId}");
                await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM DocumentOperationGroup WHERE GroupId = {groupId}");
            });
    }

    private static (FileStorageService Storage, MemoryDocumentJournalStore Store, DocumentOperationGroup Group, DocumentOperationItem Item) SeedCreate(string root, byte[] bytes)
    {
        var storage = new FileStorageService(root);
        var store = new MemoryDocumentJournalStore(new MutableClock());
        var (group, item) = TrackCreate(storage, store, bytes);
        store.Groups.Remove(group);
        store.Items.Remove(item);
        return (storage, store, group, item);
    }

    private static (DocumentOperationGroup Group, DocumentOperationItem Item) TrackCreate(FileStorageService storage, MemoryDocumentJournalStore store, byte[] bytes)
    {
        var employeeId = Guid.NewGuid();
        var staged = Stage(storage, "resume.pdf", bytes);
        var employee = new Employee
        {
            EmployeeId = employeeId,
            PersonFiles = { new PersonFile { PersonFileId = Guid.NewGuid(), FileTypeId = 1, FileAddress = staged } }
        };
        var plan = EmployeeJournalPlanner.PlanCreate(employee, storage, "r21-" + Guid.NewGuid().ToString("N"));
        var group = plan.Group!;
        var item = Assert.Single(group.Items);
        store.Groups.Add(group);
        store.Items.Add(item);
        return (group, item);
    }

    private static W30PublishRequest Request(FileStorageService storage, DocumentOperationItem item, long leaseVersion)
        => new()
        {
            Storage = storage,
            ItemId = item.ItemId,
            LeaseVersion = leaseVersion,
            FinalRelativePath = item.FinalRelativePath!,
            SourceRelativePath = item.StagedRelativePath,
            ContentHash = item.ContentHash!,
            OriginalFileName = item.OriginalFileName ?? "resume.pdf",
            ContentType = FileStorageService.ContentTypeFor(Path.GetExtension(item.FinalRelativePath!)),
            SizeBytes = item.SizeBytes ?? 0
        };

    private static string Stage(FileStorageService storage, string name, byte[] bytes)
    {
        var folder = Path.Combine(Path.GetTempPath(), "hr-r21-src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, name);
        File.WriteAllBytes(source, bytes);
        try
        {
            return storage.Stage(source, FileKind.Document).RelativePath;
        }
        finally
        {
            DeleteRoot(folder);
        }
    }

    private static string Place(FileStorageService storage, string relative, byte[] bytes)
    {
        var full = storage.FullPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
        return relative;
    }

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "hr-r21-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteRoot(string path)
    {
        var temp = Path.GetFullPath(Path.GetTempPath());
        var full = Path.GetFullPath(path);
        var name = Path.GetFileName(full);
        if (!full.StartsWith(temp, StringComparison.Ordinal) || (!name.StartsWith("hr-r21-", StringComparison.Ordinal) && !name.StartsWith("hr-r21-src-", StringComparison.Ordinal)))
            throw new InvalidOperationException("Refusing to delete outside an isolated hr-r21 test directory.");
        if (Directory.Exists(full))
            Directory.Delete(full, recursive: true);
    }

    private sealed class LeaseSpy : IDocumentJournalStore
    {
        private readonly MemoryDocumentJournalStore _inner;
        private readonly MutableClock _clock;

        public LeaseSpy(MemoryDocumentJournalStore inner, MutableClock clock)
        {
            _inner = inner;
            _clock = clock;
        }

        public int Renewals { get; private set; }
        public int StateWrites { get; private set; }
        public bool FailNextRenew { get; set; }
        public TimeSpan? ShortenTo { get; set; }
        public List<long> RenewedVersions { get; } = new();

        public async Task<JournalLease?> ClaimAsync(Guid groupId, string leaseOwner, CancellationToken cancellationToken)
        {
            var lease = await _inner.ClaimAsync(groupId, leaseOwner, cancellationToken);
            if (lease == null || ShortenTo == null)
                return lease;
            var group = _inner.Groups.Single(candidate => candidate.GroupId == groupId);
            var until = _clock.UtcNow.Add(ShortenTo.Value);
            group.LeaseUntil = until;
            return new JournalLease(lease.GroupId, lease.Owner, lease.Version, until);
        }

        public async Task<JournalLease?> RenewAsync(JournalLease lease, CancellationToken cancellationToken)
        {
            Renewals++;
            if (FailNextRenew)
            {
                FailNextRenew = false;
                return null;
            }

            var renewed = await _inner.RenewAsync(lease, cancellationToken);
            if (renewed != null)
                RenewedVersions.Add(renewed.Version);
            return renewed;
        }

        public Task<DocumentOperationGroup?> ReadGroupAsync(Guid groupId, CancellationToken cancellationToken)
            => _inner.ReadGroupAsync(groupId, cancellationToken);

        public Task<IReadOnlyList<DocumentOperationItem>> ReadItemsAsync(Guid groupId, CancellationToken cancellationToken)
            => _inner.ReadItemsAsync(groupId, cancellationToken);

        public async Task<bool> TryUpdateItemAsync(JournalLease lease, DocumentOperationItem item, CancellationToken cancellationToken)
        {
            StateWrites++;
            return await _inner.TryUpdateItemAsync(lease, item, cancellationToken);
        }

        public async Task<bool> TryMarkNeedsAttentionAsync(JournalLease lease, DocumentOperationItem item, string priorState, string summary, CancellationToken cancellationToken)
        {
            StateWrites++;
            return await _inner.TryMarkNeedsAttentionAsync(lease, item, priorState, summary, cancellationToken);
        }

        public async Task<bool> TryCloseIfCompletedAsync(JournalLease lease, CancellationToken cancellationToken)
        {
            StateWrites++;
            return await _inner.TryCloseIfCompletedAsync(lease, cancellationToken);
        }

        public Task<string?> FindReusablePathAsync(Guid employeeId, string contentHash, CancellationToken cancellationToken)
            => _inner.FindReusablePathAsync(employeeId, contentHash, cancellationToken);

        public Task<byte?> ResolveDocumentTypeIdAsync(byte fileTypeId, CancellationToken cancellationToken)
            => _inner.ResolveDocumentTypeIdAsync(fileTypeId, cancellationToken);

        public async Task<ReferenceCommitStatus> TryCommitReferenceAsync(JournalLease lease, ReferenceCommit commit, Func<CancellationToken, Task<bool>> hashMatches, CancellationToken cancellationToken)
        {
            StateWrites++;
            return await _inner.TryCommitReferenceAsync(lease, commit, hashMatches, cancellationToken);
        }
    }
}

[CollectionDefinition("RecoveryR21Service", DisableParallelization = true)]
public sealed class RecoveryR21ServiceCollection;

[Collection("RecoveryR21Service")]
public class RecoveryR21ServiceTests
{
    [Fact]
    public void Feature_flag_seed_stays_false_without_opening_a_connection()
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(
                "Server=127.0.0.1,1;Database=HR_Recovery_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=1;Pooling=false",
                sql => sql.UseHierarchyId())
            .AddInterceptors(new RejectConnectionInterceptor())
            .Options;
        using var db = new PersonnelDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(DocumentStorageControl));
        var seed = Assert.Single(entity!.GetSeedData());
        Assert.Equal(1, seed["SchemaVersion"]);
        Assert.Equal(false, seed["FeatureEnabled"]);
    }

    [Fact]
    public async Task Save_that_throws_before_commit_keeps_the_previous_file_and_address()
    {
        var root = NewRoot();
        var previousRoot = Environment.GetEnvironmentVariable(FileStorageService.EnvironmentVariable);
        var previousUser = AuthSession.Current;
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, root);
        AuthSession.SignIn(new CurrentUser { Username = "r21", DisplayName = "بازیابی", Roles = new[] { AppRoles.Hr } });
        try
        {
            var interceptor = new ThrowOnSave();
            await using var connection = OpenConnection();
            await using var db = NewDb(connection, interceptor);
            await SeedAsync(db, featureEnabled: true);
            var storage = new FileStorageService(root);
            var employee = Person("قدیم");
            var oldBytes = new byte[] { 4, 4, 4, 4 };
            var oldRelative = Place(storage, $"employees/{employee.EmployeeId:N}/kept.pdf", oldBytes);
            employee.PersonFiles.Add(new PersonFile
            {
                PersonFileId = Guid.NewGuid(),
                EmployeeId = employee.EmployeeId,
                FileTypeId = 1,
                FileAddress = oldRelative,
                FileSize = oldBytes.Length
            });
            db.Employees.Add(employee);
            await db.SaveChangesAsync();

            var staged = Stage(storage, "resume.pdf", new byte[] { 8, 8, 8, 8 });
            var incoming = Person("جدید", employee.NationalCode);
            incoming.EmployeeId = employee.EmployeeId;
            incoming.PersonFiles.Add(new PersonFile { PersonFileId = Guid.NewGuid(), FileTypeId = 1, FileAddress = staged });

            interceptor.Armed = true;
            var service = new EmployeeService(db);
            var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateAsync(incoming));
            Assert.Contains("save refused", rejected.ToString(), StringComparison.OrdinalIgnoreCase);

            await using var verify = NewDb(connection, interceptor: null);
            var saved = await verify.Employees.Include(row => row.PersonFiles).SingleAsync();
            Assert.Equal("قدیم", saved.LastName);
            Assert.Equal(oldRelative, Assert.Single(saved.PersonFiles).FileAddress);
            Assert.Equal(oldBytes, File.ReadAllBytes(storage.FullPath(oldRelative)));
            Assert.False(await verify.DocumentOperationGroups.AnyAsync());
            Assert.Equal(oldBytes, File.ReadAllBytes(storage.FullPath(oldRelative)));
        }
        finally
        {
            Restore(previousRoot, previousUser);
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Committed_primary_transaction_retries_the_same_final_path_and_a_later_save_does_not_apply()
    {
        var root = NewRoot();
        var previousRoot = Environment.GetEnvironmentVariable(FileStorageService.EnvironmentVariable);
        var previousUser = AuthSession.Current;
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, root);
        AuthSession.SignIn(new CurrentUser { Username = "r21b", DisplayName = "بازیابی", Roles = new[] { AppRoles.Hr } });
        try
        {
            await using var connection = OpenConnection();
            await using var db = NewDb(connection, interceptor: null);
            await SeedAsync(db, featureEnabled: true);
            var storage = new FileStorageService(root);
            var employee = Person("قدیم");
            var oldBytes = new byte[] { 1, 2, 3, 4 };
            var oldRelative = Place(storage, $"employees/{employee.EmployeeId:N}/kept.pdf", oldBytes);
            employee.PersonFiles.Add(new PersonFile
            {
                PersonFileId = Guid.NewGuid(),
                EmployeeId = employee.EmployeeId,
                FileTypeId = 1,
                FileAddress = oldRelative,
                FileSize = oldBytes.Length
            });
            db.Employees.Add(employee);
            await db.SaveChangesAsync();

            var stagedBytes = new byte[] { 9, 8, 7, 6 };
            var staged = Stage(storage, "resume.pdf", stagedBytes);
            var incoming = Person("جدید", employee.NationalCode);
            incoming.EmployeeId = employee.EmployeeId;
            incoming.PersonFiles.Add(new PersonFile { PersonFileId = Guid.NewGuid(), FileTypeId = 1, FileAddress = staged });

            var service = new EmployeeService(db)
            {
                JournalPublisherFactory = () => new ThrowOncePublisher()
            };
            await Assert.ThrowsAnyAsync<Exception>(() => service.UpdateAsync(incoming));

            await using var verify = NewDb(connection, interceptor: null);
            var saved = await verify.Employees.Include(row => row.PersonFiles).SingleAsync();
            Assert.Equal("جدید", saved.LastName);
            Assert.Equal(oldRelative, Assert.Single(saved.PersonFiles).FileAddress);
            Assert.Equal(oldBytes, File.ReadAllBytes(storage.FullPath(oldRelative)));
            var item = Assert.Single(await verify.DocumentOperationItems.ToListAsync());
            Assert.False(string.IsNullOrWhiteSpace(item.FinalRelativePath));
            Assert.False(File.Exists(storage.FullPath(item.FinalRelativePath!)));
            Assert.Equal(DocumentOperationState.AwaitingPromotion, item.State);

            var published = new W30Publisher().Publish(new W30PublishRequest
            {
                Storage = storage,
                ItemId = item.ItemId,
                LeaseVersion = 1,
                FinalRelativePath = item.FinalRelativePath!,
                SourceRelativePath = item.StagedRelativePath,
                ContentHash = item.ContentHash!,
                OriginalFileName = item.OriginalFileName ?? "resume.pdf",
                ContentType = FileStorageService.ContentTypeFor(".pdf"),
                SizeBytes = item.SizeBytes ?? stagedBytes.Length
            });
            Assert.Equal(W30PublishStatus.Published, published.Status);
            Assert.Equal(stagedBytes, File.ReadAllBytes(storage.FullPath(item.FinalRelativePath!)));
            Assert.Equal(oldBytes, File.ReadAllBytes(storage.FullPath(oldRelative)));

            var later = Person("دوم", employee.NationalCode);
            later.EmployeeId = employee.EmployeeId;
            later.PersonFiles.Add(new PersonFile { PersonFileId = Guid.NewGuid(), FileTypeId = 1, FileAddress = oldRelative });
            var second = new EmployeeService(verify);
            await Assert.ThrowsAnyAsync<Exception>(() => second.UpdateAsync(later));

            await using var after = NewDb(connection, interceptor: null);
            var row = await after.Employees.AsNoTracking().SingleAsync();
            Assert.Equal("جدید", row.LastName);
            Assert.Equal(EmployeeJournalKind.Blocked, (await EmployeeJournalGate.DecideAsync(after, employee.EmployeeId)).Kind);
        }
        finally
        {
            Restore(previousRoot, previousUser);
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Assessment_joins_the_open_employee_transaction_and_does_not_commit_early()
    {
        var root = NewRoot();
        var previousRoot = Environment.GetEnvironmentVariable(FileStorageService.EnvironmentVariable);
        var previousUser = AuthSession.Current;
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, root);
        AuthSession.SignIn(new CurrentUser { Username = "r21c", DisplayName = "بازیابی", Roles = new[] { AppRoles.Hr } });
        try
        {
            await using var connection = OpenConnection();
            await using var db = NewDb(connection, interceptor: null);
            await SeedAsync(db, featureEnabled: false);
            var employee = Person("ارزیابی");
            employee.SelfAssessment = Scores();

            await using (var transaction = await db.Database.BeginTransactionAsync())
            {
                db.Employees.Add(employee);
                await db.SaveChangesAsync();
                Assert.NotNull(db.Database.CurrentTransaction);
                await new AssessmentService(db).RecordSelfAssessmentAsync(employee.EmployeeId, ToScores(employee.SelfAssessment));
                Assert.NotNull(db.Database.CurrentTransaction);
                Assert.True(await db.AssessmentAttempts.AnyAsync());
                await transaction.RollbackAsync();
            }

            Assert.False(await db.Employees.AnyAsync());
            Assert.False(await db.AssessmentAttempts.AnyAsync());

            var created = Person("ثبت");
            created.SelfAssessment = Scores();
            var service = new EmployeeService(db);
            var saved = await service.CreateAsync(created);
            Assert.NotNull(await db.Employees.SingleAsync(row => row.EmployeeId == saved.EmployeeId));
            Assert.Equal(1, await db.AssessmentAttempts.CountAsync(attempt => attempt.EmployeeId == saved.EmployeeId));
        }
        finally
        {
            Restore(previousRoot, previousUser);
            DeleteRoot(root);
        }
    }

    private static async Task SeedAsync(PersonnelDbContext db, bool featureEnabled)
    {
        await db.Database.EnsureCreatedAsync();
        await AssessmentCatalogBootstrap.RunAsync(db);
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.FileTypes.Add(new FileType { FileTypeId = 1, Title = "Resume" });
        db.DocumentTypes.Add(new DocumentType { DocumentTypeId = 1, Title = "Resume" });
        await db.SaveChangesAsync();
        var control = await db.DocumentStorageControls.SingleAsync();
        control.FeatureEnabled = featureEnabled;
        await db.SaveChangesAsync();
        Assert.Equal(featureEnabled, control.FeatureEnabled);
    }

    private static Employee Person(string lastName, string? nationalCode = null)
        => new()
        {
            EmployeeId = Guid.NewGuid(),
            FirstName = "آزاده",
            LastName = lastName,
            FatherName = "پدر",
            NationalCode = nationalCode ?? ValidNationalCode(),
            BirthCertificateNumber = "12345",
            BirthDate = new DateTime(1990, 1, 2),
            IssueDate = new DateTime(1990, 1, 3),
            Email = "user@example.com",
            InsuranceNumber = "123456",
            GenderId = 2,
            MaritalStatusId = 1
        };

    private static EmployeeSelfAssessment Scores()
        => new()
        {
            Discipline = 3,
            Speed = 3,
            Effort = 3,
            Negotiation = 3,
            Patience = 3,
            Creativity = 3,
            Punctuality = 3,
            Teamwork = 3,
            Accuracy = 3,
            Planning = 3
        };

    private static SelfAssessmentScores ToScores(EmployeeSelfAssessment source)
        => new()
        {
            Discipline = source.Discipline,
            Speed = source.Speed,
            Effort = source.Effort,
            Negotiation = source.Negotiation,
            Patience = source.Patience,
            Creativity = source.Creativity,
            Punctuality = source.Punctuality,
            Teamwork = source.Teamwork,
            Accuracy = source.Accuracy,
            Planning = source.Planning
        };

    private static string ValidNationalCode()
    {
        const string body = "049937089";
        var sum = 0;
        for (var i = 0; i < body.Length; i++)
            sum += (body[i] - '0') * (10 - i);
        var remainder = sum % 11;
        var check = remainder < 2 ? remainder : 11 - remainder;
        var code = body + check.ToString();
        Assert.True(NationalCode.IsValid(code));
        return code;
    }

    private static SqliteConnection OpenConnection()
    {
        var name = "hr21" + Guid.NewGuid().ToString("N");
        var connection = new SqliteConnection($"Data Source=file:{name}?mode=memory&cache=shared");
        connection.Open();
        return connection;
    }

    private static OfflinePersonnelContext NewDb(SqliteConnection connection, ThrowOnSave? interceptor)
    {
        var builder = new DbContextOptionsBuilder<PersonnelDbContext>().UseSqlite(connection);
        if (interceptor != null)
            builder.AddInterceptors(interceptor);
        return new OfflinePersonnelContext(builder.Options);
    }

    private static void Restore(string? previousRoot, CurrentUser? previousUser)
    {
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, previousRoot);
        if (previousUser == null)
            AuthSession.SignOut();
        else
            AuthSession.SignIn(previousUser);
    }

    private static string Stage(FileStorageService storage, string name, byte[] bytes)
    {
        var folder = Path.Combine(Path.GetTempPath(), "hr-r21-src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, name);
        File.WriteAllBytes(source, bytes);
        try
        {
            return storage.Stage(source, FileKind.Document).RelativePath;
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    private static string Place(FileStorageService storage, string relative, byte[] bytes)
    {
        var full = storage.FullPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
        return relative;
    }

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "hr-r21-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteRoot(string path)
    {
        var temp = Path.GetFullPath(Path.GetTempPath());
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(temp, StringComparison.Ordinal) || !Path.GetFileName(full).StartsWith("hr-r21-", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to delete outside an isolated hr-r21 test directory.");
        if (Directory.Exists(full))
            Directory.Delete(full, recursive: true);
    }

    private sealed class ThrowOncePublisher : IW30Publisher
    {
        public W30PublishResult Publish(W30PublishRequest request)
            => throw new IOException("publication failed after commit");
    }

    private sealed class ThrowOnSave : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            if (Armed)
                throw new DbUpdateException("forced", new InvalidOperationException("save refused"));
            return base.SavingChanges(eventData, result);
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed)
                throw new DbUpdateException("forced", new InvalidOperationException("save refused"));
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class RejectConnectionInterceptor : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(System.Data.Common.DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
            => throw new InvalidOperationException("A correction test attempted a SQL connection.");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(System.Data.Common.DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("A correction test attempted a SQL connection.");
    }

    private sealed class OfflinePersonnelContext : PersonnelDbContext
    {
        private static readonly ValueConverter<HierarchyId, string> HierarchyConverter = new(
            value => value.ToString()!,
            value => HierarchyId.Parse(value));

        public OfflinePersonnelContext(DbContextOptions<PersonnelDbContext> options) : base(options)
        {
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Ignore<HierarchyId>();
            foreach (var entity in modelBuilder.Model.GetEntityTypes())
            {
                // SQLite cannot parse the SQL Server check text. This test context keeps the
                // tables and replaces that text with a no-op. Production SQL is unchanged.
                foreach (var check in entity.GetCheckConstraints().ToList())
                {
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                    var sql = check.GetType().GetField("<Sql>k__BackingField", flags);
                    sql!.SetValue(check, "1=1");
                }

                foreach (var index in entity.GetIndexes())
                {
                    if (index.GetFilter() != null)
                        index.SetFilter(null);
                }

                foreach (var property in entity.GetProperties())
                {
                    if (property.GetComputedColumnSql() != null)
                        property.SetComputedColumnSql(null);
                    if (property.Name == "RowVersion" && property.ClrType == typeof(byte[]))
                        property.SetDefaultValue(new byte[] { 1, 0, 0, 0, 0, 0, 0, 0 });
                    if (property.ClrType == typeof(HierarchyId))
                        property.SetValueConverter(HierarchyConverter);
                }
            }
        }
    }
}
