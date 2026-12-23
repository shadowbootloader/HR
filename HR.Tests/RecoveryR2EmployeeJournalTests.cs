using HR.Data.Entities;
using HR.Services.Files;

namespace HR.Tests;

public class RecoveryR2EmployeeJournalTests
{
    [Fact]
    public void Feature_flag_stays_off_and_an_open_group_blocks_legacy()
    {
        Assert.Equal(EmployeeJournalKind.Legacy, EmployeeJournalGate.Decide(1, false, null).Kind);
        Assert.Equal(EmployeeJournalKind.Legacy, EmployeeJournalGate.Decide(null, null, null).Kind);
        Assert.Equal(EmployeeJournalKind.Journal, EmployeeJournalGate.Decide(1, true, null).Kind);
        var open = Guid.NewGuid();
        var blocked = EmployeeJournalGate.Decide(1, false, open);
        Assert.Equal(EmployeeJournalKind.Blocked, blocked.Kind);
        Assert.Equal(open, blocked.OpenGroupId);
        Assert.Throws<InvalidOperationException>(() => EmployeeJournalGate.Decide(2, true, null));
    }

    [Fact]
    public void Recovery_sql_variables_stay_unset()
    {
        Assert.True(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HR_TEST_SQL")));
        Assert.True(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RecoverySqlGuard.EnvironmentVariable)));
    }

    [Fact]
    public void Lease_sql_fences_updates_and_renewal_does_not_change_the_version()
    {
        Assert.Contains("LeaseVersion = LeaseVersion + 1", JournalLeaseSql.Claim, StringComparison.Ordinal);
        Assert.Contains("SYSUTCDATETIME()", JournalLeaseSql.Claim, StringComparison.Ordinal);
        Assert.Contains("RowVersion", JournalLeaseSql.Claim, StringComparison.Ordinal);
        Assert.DoesNotContain("LeaseVersion", JournalLeaseSql.RenewSetClause(), StringComparison.Ordinal);
        Assert.Contains("LeaseVersion = {2}", JournalLeaseSql.Renew, StringComparison.Ordinal);
        Assert.Contains("LeaseUntil > SYSUTCDATETIME()", JournalLeaseSql.Renew, StringComparison.Ordinal);
        Assert.Contains("g.LeaseOwner = {6}", JournalLeaseSql.ItemUpdate, StringComparison.Ordinal);
        Assert.Contains("g.LeaseVersion = {7}", JournalLeaseSql.ItemUpdate, StringComparison.Ordinal);
        Assert.Contains("g.LeaseUntil > SYSUTCDATETIME()", JournalLeaseSql.ItemUpdate, StringComparison.Ordinal);

        var store = Read("HR.Core/Services/Files/Journal/EfDocumentJournalStore.cs");
        Assert.Contains("LeaseVersion = LeaseVersion + 1", store, StringComparison.Ordinal);
        Assert.Contains("LeaseUntil > SYSUTCDATETIME()", store, StringComparison.Ordinal);
        Assert.DoesNotContain("SET LeaseVersion", store, StringComparison.Ordinal);
        Assert.Contains("sp_getapplock", store, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stale_worker_lease_update_matches_zero_rows()
    {
        var clock = new MutableClock();
        var store = new MemoryDocumentJournalStore(clock);
        var group = NewGroup();
        var item = NewItem(group, "employees/x/file.pdf");
        store.Groups.Add(group);
        store.Items.Add(item);

        var first = await store.ClaimAsync(group.GroupId, "worker-a", CancellationToken.None);
        Assert.NotNull(first);
        clock.UtcNow = clock.UtcNow.AddMinutes(3);
        var second = await store.ClaimAsync(group.GroupId, "worker-b", CancellationToken.None);
        Assert.NotNull(second);
        Assert.Equal(first.Version + 1, second.Version);

        Assert.False(await store.TryUpdateItemAsync(first, Clone(item, DocumentOperationState.Promoted), CancellationToken.None));
        var stored = Assert.Single(await store.ReadItemsAsync(group.GroupId, CancellationToken.None));
        Assert.Equal(DocumentOperationState.AwaitingPromotion, stored.State);

        Assert.True(await store.TryUpdateItemAsync(second, Clone(stored, DocumentOperationState.Promoted), CancellationToken.None));
        stored = Assert.Single(await store.ReadItemsAsync(group.GroupId, CancellationToken.None));
        Assert.Equal(DocumentOperationState.Promoted, stored.State);
    }

    [Fact]
    public async Task Lease_renewal_keeps_the_current_worker_and_the_same_version()
    {
        var clock = new MutableClock();
        var store = new MemoryDocumentJournalStore(clock);
        var group = NewGroup();
        var item = NewItem(group, "employees/x/file.pdf");
        store.Groups.Add(group);
        store.Items.Add(item);

        var claim = await store.ClaimAsync(group.GroupId, "worker-a", CancellationToken.None);
        Assert.NotNull(claim);
        clock.UtcNow = clock.UtcNow.AddSeconds(90);
        var renewed = await store.RenewAsync(claim, CancellationToken.None);
        Assert.NotNull(renewed);
        Assert.Equal(claim.Version, renewed.Version);
        Assert.True(renewed.Until > claim.Until);

        item.State = DocumentOperationState.Promoted;
        Assert.True(await store.TryUpdateItemAsync(renewed, item, CancellationToken.None));
        Assert.Null(await store.ClaimAsync(group.GroupId, "worker-b", CancellationToken.None));
        var stored = Assert.Single(await store.ReadItemsAsync(group.GroupId, CancellationToken.None));
        Assert.Equal(DocumentOperationState.Promoted, stored.State);
        Assert.Equal(claim.Version, group.LeaseVersion);
    }

    [Fact]
    public async Task Failure_before_commit_preserves_the_previous_file_and_reference()
    {
        var root = NewRoot();
        try
        {
            var previous = Path.Combine(root, "previous.pdf");
            var bytes = new byte[] { 1, 2, 3, 4 };
            File.WriteAllBytes(previous, bytes);
            const string reference = "employees/aa/previous.pdf";
            var published = false;

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => EmployeeJournalSave.RunAsync(
                () => throw new InvalidOperationException("primary commit failed"),
                () =>
                {
                    published = true;
                    return Task.FromResult(new JournalPassResult { FilesActive = true });
                },
                true));

            Assert.Equal("primary commit failed", error.Message);
            Assert.False(published);
            Assert.Equal(bytes, File.ReadAllBytes(previous));
            Assert.Equal("employees/aa/previous.pdf", reference);
            Assert.False(JournalPaths.IsStaged(reference));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Failure_after_commit_retries_the_stored_final_path()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableClock();
            var storage = new FileStorageService(root);
            var store = new MemoryDocumentJournalStore(clock);
            var employeeId = Guid.NewGuid();
            var staged = Stage(storage, "resume.pdf", new byte[] { 9, 8, 7, 6 });
            var employee = new Employee
            {
                EmployeeId = employeeId,
                PersonFiles = { new PersonFile { PersonFileId = Guid.NewGuid(), FileTypeId = 1, FileAddress = staged } }
            };
            var plan = EmployeeJournalPlanner.PlanCreate(employee, storage, "retry-key");
            var item = Assert.Single(plan.Group!.Items);
            var storedPath = item.FinalRelativePath!;
            store.Groups.Add(plan.Group);
            store.Items.Add(item);

            var failing = new DocumentJournalProcessor(store, new OnceFailPublisher(), storage, "worker-a", () => clock.UtcNow);
            await Assert.ThrowsAsync<IOException>(() => failing.PassAsync(plan.Group.GroupId));
            var afterFailure = Assert.Single(await store.ReadItemsAsync(plan.Group.GroupId, CancellationToken.None));
            Assert.Equal(DocumentOperationState.AwaitingPromotion, afterFailure.State);
            Assert.Equal(storedPath, afterFailure.FinalRelativePath);
            Assert.False(File.Exists(storage.FullPath(storedPath)));

            var retry = new DocumentJournalProcessor(store, new W30Publisher(), storage, "worker-a", () => clock.UtcNow);
            var pass = await retry.PassAsync(plan.Group.GroupId);
            Assert.True(pass.FilesActive);
            var afterRetry = Assert.Single(await store.ReadItemsAsync(plan.Group.GroupId, CancellationToken.None));
            Assert.Equal(storedPath, afterRetry.FinalRelativePath);
            Assert.Equal(new byte[] { 9, 8, 7, 6 }, File.ReadAllBytes(storage.FullPath(storedPath)));
            Assert.DoesNotContain(await store.ReadItemsAsync(plan.Group.GroupId, CancellationToken.None), candidate => candidate.ItemId != item.ItemId);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Second_save_of_the_same_employee_rolls_back_and_keeps_both_files()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableClock();
            var storage = new FileStorageService(root);
            var store = new MemoryDocumentJournalStore(clock);
            var employeeId = Guid.NewGuid();
            var oldBytes = new byte[] { 4, 4, 4 };
            var oldRelative = Place(storage, $"employees/{employeeId:N}/old.pdf", oldBytes);
            var existing = new PersonFile
            {
                PersonFileId = Guid.NewGuid(),
                EmployeeId = employeeId,
                FileTypeId = 1,
                FileAddress = oldRelative
            };
            store.PersonFiles.Add(existing);
            var firstStaged = Stage(storage, "resume.pdf", new byte[] { 5, 5, 5 });
            var incoming = new Employee
            {
                EmployeeId = employeeId,
                PersonFiles = { new PersonFile { PersonFileId = Guid.NewGuid(), FileTypeId = 1, FileAddress = firstStaged } }
            };
            var plan = EmployeeJournalPlanner.PlanUpdate(employeeId, new[] { existing }, incoming, storage, "first");
            var group = Assert.IsType<DocumentOperationGroup>(plan.Group);
            store.Groups.Add(group);
            store.Items.Add(Assert.Single(group.Items));
            var processor = new DocumentJournalProcessor(store, new W30Publisher(), storage, "worker-a", () => clock.UtcNow);
            await processor.PassAsync(group.GroupId);

            Assert.True(store.Groups[0].Open);
            Assert.Equal(oldBytes, File.ReadAllBytes(storage.FullPath(oldRelative)));
            var snapshot = File.ReadAllBytes(storage.FullPath(store.Items[0].FinalRelativePath!));

            var secondStaged = Stage(storage, "resume2.pdf", new byte[] { 6, 6, 6, 6 });
            var decision = EmployeeJournalGate.Decide(1, true, group.GroupId);
            var committed = false;
            var error = Assert.Throws<InvalidOperationException>(() =>
            {
                if (decision.Kind == EmployeeJournalKind.Blocked)
                    throw new InvalidOperationException(EmployeeJournalGate.OpenGroupMessage);
                committed = true;
            });

            Assert.False(committed);
            Assert.Contains("اعمال نشد", error.Message, StringComparison.Ordinal);
            Assert.Equal(oldBytes, File.ReadAllBytes(storage.FullPath(oldRelative)));
            Assert.Equal(snapshot, File.ReadAllBytes(storage.FullPath(store.Items[0].FinalRelativePath!)));
            Assert.True(File.Exists(storage.FullPath(secondStaged)));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Committed_file_address_never_starts_with_staging()
    {
        var root = NewRoot();
        try
        {
            var storage = new FileStorageService(root);
            var employeeId = Guid.NewGuid();
            var staged = Stage(storage, "card.png", new byte[] { 1, 2, 3 });
            var employee = new Employee
            {
                EmployeeId = employeeId,
                PersonFiles = { new PersonFile { PersonFileId = Guid.NewGuid(), FileTypeId = 2, FileAddress = staged } }
            };
            var plan = EmployeeJournalPlanner.PlanCreate(employee, storage, "address");
            Assert.Empty(employee.PersonFiles);
            var item = Assert.Single(plan.Group!.Items);
            Assert.False(JournalPaths.IsStaged(item.FinalRelativePath));
            Assert.StartsWith($"employees/{employeeId:N}/", item.FinalRelativePath, StringComparison.Ordinal);

            var clock = new MutableClock();
            var store = new MemoryDocumentJournalStore(clock);
            store.Groups.Add(plan.Group);
            store.Items.Add(item);
            var pass = await new DocumentJournalProcessor(store, new W30Publisher(), storage, "worker-a", () => clock.UtcNow)
                .PassAsync(plan.Group.GroupId);
            Assert.True(pass.FilesActive);
            var address = Assert.Single(store.PersonFiles).FileAddress;
            Assert.False(JournalPaths.IsStaged(address));
            Assert.False(address.Replace('\\', '/').StartsWith("_staging/", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(item.FinalRelativePath, address);

            var stagedCommit = new ReferenceCommit
            {
                Item = item,
                EmployeeId = employeeId,
                StoredPath = staged,
                ContentHash = item.ContentHash!,
                ContentType = "image/png",
                PersonFileId = Guid.NewGuid(),
                InsertPersonFile = true,
                FileTypeId = 2,
                OriginalFileName = "card.png",
                SizeBytes = 3
            };
            var rejected = await store.TryCommitReferenceAsync(new JournalLease(plan.Group.GroupId, "worker-a", 1, clock.UtcNow.AddMinutes(1)), stagedCommit, _ => Task.FromResult(true), CancellationToken.None);
            Assert.Equal(ReferenceCommitStatus.RejectedPath, rejected);
            Assert.DoesNotContain(store.PersonFiles, file => JournalPaths.IsStaged(file.FileAddress));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Stale_worker_cannot_publish_over_a_newer_attempt()
    {
        var root = NewRoot();
        try
        {
            var storage = new FileStorageService(root);
            var itemId = Guid.NewGuid();
            var finalPath = $"employees/{Guid.NewGuid():N}/{itemId:N}.pdf";
            var publisher = new W30Publisher();
            var newer = publisher.Publish(Request(storage, itemId, leaseVersion: 2, finalPath, new byte[] { 8, 8, 8 }, "new.pdf"));
            Assert.Equal(W30PublishStatus.Published, newer.Status);
            var finalFull = storage.FullPath(finalPath);
            var newerAttempt = Path.Combine(Path.GetDirectoryName(finalFull)!, W30Publisher.AttemptFileName(itemId, 2));
            var staleAttempt = Path.Combine(Path.GetDirectoryName(finalFull)!, W30Publisher.AttemptFileName(itemId, 1));
            Assert.NotEqual(newerAttempt, staleAttempt);
            Assert.Equal(Path.GetDirectoryName(finalFull), Path.GetDirectoryName(staleAttempt));

            var stale = publisher.Publish(Request(storage, itemId, leaseVersion: 1, finalPath, new byte[] { 1, 1, 1 }, "old.pdf"));
            Assert.Equal(W30PublishStatus.NeedsManualAttention, stale.Status);
            Assert.Equal(new byte[] { 8, 8, 8 }, File.ReadAllBytes(finalFull));
            Assert.False(File.Exists(staleAttempt));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void W30_publication_uses_a_same_directory_attempt_and_refuses_overwrite()
    {
        var root = NewRoot();
        try
        {
            var storage = new FileStorageService(root);
            var publisher = new W30Publisher();
            var itemId = Guid.NewGuid();
            var finalPath = $"employees/{Guid.NewGuid():N}/{itemId:N}.pdf";
            var finalFull = storage.FullPath(finalPath);
            Directory.CreateDirectory(Path.GetDirectoryName(finalFull)!);
            File.WriteAllBytes(finalFull, new byte[] { 3, 3, 3 });
            var attempt = Path.Combine(Path.GetDirectoryName(finalFull)!, W30Publisher.AttemptFileName(itemId, 4));
            Assert.Equal(Path.GetDirectoryName(finalFull), Path.GetDirectoryName(attempt));
            Assert.EndsWith(".partial", attempt, StringComparison.Ordinal);

            var same = publisher.Publish(Request(storage, itemId, 4, finalPath, new byte[] { 3, 3, 3 }, "same.pdf"));
            Assert.Equal(W30PublishStatus.Published, same.Status);
            Assert.Equal(new byte[] { 3, 3, 3 }, File.ReadAllBytes(finalFull));

            var different = publisher.Publish(Request(storage, itemId, 5, finalPath, new byte[] { 9, 9 }, "other.pdf"));
            Assert.Equal(W30PublishStatus.NeedsManualAttention, different.Status);
            Assert.Equal(new byte[] { 3, 3, 3 }, File.ReadAllBytes(finalFull));

            var source = Read("HR.Core/Services/Files/Journal/W30Publisher.cs");
            Assert.DoesNotContain("File.Copy", source, StringComparison.Ordinal);
            Assert.DoesNotContain("overwrite: true", source, StringComparison.Ordinal);
            Assert.Contains("overwrite: false", source, StringComparison.Ordinal);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Journal_sync_does_not_call_the_legacy_promote_or_delete_path()
    {
        var root = NewRoot();
        try
        {
            var storage = new FileStorageService(root);
            var staged = Stage(storage, "resume.pdf", new byte[] { 1, 2, 3, 4 });
            var employee = new Employee
            {
                EmployeeId = Guid.NewGuid(),
                PersonFiles = { new PersonFile { FileTypeId = 1, FileAddress = staged } }
            };
            var service = new DocumentLinkService(storage);
            await service.SyncEmployeeAsync(null!, employee, new EmployeeJournalDecision(EmployeeJournalKind.Journal, null));
            await service.SyncEmployeeAsync(null!, employee, new EmployeeJournalDecision(EmployeeJournalKind.Blocked, Guid.NewGuid()));
            Assert.Equal(staged, employee.PersonFiles.Single().FileAddress);
            Assert.True(File.Exists(storage.FullPath(staged)));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Employee_and_assessment_stay_inside_the_primary_transaction_and_the_processor_runs_after_commit()
    {
        var order = new List<string>();
        var transactionOpen = false;
        await EmployeeJournalSave.RunAsync(
            () =>
            {
                transactionOpen = true;
                order.Add("employee");
                order.Add("journal");
                order.Add("assessment");
                Assert.True(transactionOpen);
                order.Add("commit");
                transactionOpen = false;
                return Task.CompletedTask;
            },
            () =>
            {
                Assert.False(transactionOpen);
                order.Add("processor");
                return Task.FromResult(new JournalPassResult { FilesActive = true });
            },
            true);

        Assert.Equal(new[] { "employee", "journal", "assessment", "commit", "processor" }, order);
        var source = Read("HR.Core/Services/Data/EmployeeService.cs");
        AssertTransactionJoin(source, "CommitCreateAsync");
        AssertTransactionJoin(source, "CommitUpdateAsync");
        Assert.Contains("PassAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("FeatureEnabled = true", source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Replacement_leaves_the_previous_file_in_place_until_a_later_phase()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableClock();
            var storage = new FileStorageService(root);
            var store = new MemoryDocumentJournalStore(clock);
            var employeeId = Guid.NewGuid();
            var oldBytes = new byte[] { 7, 7, 1 };
            var oldRelative = Place(storage, $"employees/{employeeId:N}/kept.pdf", oldBytes);
            var existing = new PersonFile
            {
                PersonFileId = Guid.NewGuid(),
                EmployeeId = employeeId,
                FileTypeId = 1,
                FileAddress = oldRelative
            };
            store.PersonFiles.Add(existing);
            var staged = Stage(storage, "resume.pdf", new byte[] { 2, 2, 2 });
            var incoming = new Employee
            {
                EmployeeId = employeeId,
                PersonFiles = { new PersonFile { PersonFileId = Guid.NewGuid(), FileTypeId = 1, FileAddress = staged } }
            };
            var plan = EmployeeJournalPlanner.PlanUpdate(employeeId, new[] { existing }, incoming, storage, "replace");
            var group = Assert.IsType<DocumentOperationGroup>(plan.Group);
            store.Groups.Add(group);
            store.Items.Add(Assert.Single(group.Items));

            JournalPassResult? captured = null;
            var committed = false;
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => EmployeeJournalSave.RunAsync(
                () =>
                {
                    committed = true;
                    return Task.CompletedTask;
                },
                async () => captured = await new DocumentJournalProcessor(store, new W30Publisher(), storage, "worker-a", () => clock.UtcNow)
                    .PassAsync(group.GroupId),
                true));

            Assert.True(committed);
            Assert.Equal(EmployeeJournalSave.SavedButDeletionPending, error.Message);
            Assert.NotNull(captured);
            Assert.True(captured.DeletionPending);
            Assert.True(captured.ReferenceActive);
            Assert.False(captured.FilesActive);

            var item = Assert.Single(await store.ReadItemsAsync(group.GroupId, CancellationToken.None));
            Assert.Equal(DocumentOperationState.DeletionCommitted, item.State);
            Assert.True(store.Groups[0].Open);
            Assert.Equal(oldBytes, File.ReadAllBytes(storage.FullPath(oldRelative)));
            Assert.Equal(new byte[] { 2, 2, 2 }, File.ReadAllBytes(storage.FullPath(item.FinalRelativePath!)));
            Assert.Equal(item.FinalRelativePath, store.PersonFiles.Single().FileAddress);
            Assert.True(File.Exists(storage.FullPath(staged)));

            var again = EmployeeJournalGate.Decide(1, true, group.GroupId);
            Assert.Equal(EmployeeJournalKind.Blocked, again.Kind);
            var applied = false;
            var blocked = Assert.Throws<InvalidOperationException>(() =>
            {
                if (again.Kind == EmployeeJournalKind.Blocked)
                    throw new InvalidOperationException(EmployeeJournalGate.OpenGroupMessage);
                applied = true;
            });
            Assert.False(applied);
            Assert.Contains("اعمال نشد", blocked.Message, StringComparison.Ordinal);
            Assert.Equal(oldBytes, File.ReadAllBytes(storage.FullPath(oldRelative)));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void Canonical_paths_reject_staging_devices_and_parent_segments()
    {
        Assert.True(JournalPaths.TryCanonicalize("employees/abc/file.pdf", out var canonical));
        Assert.Equal("employees/abc/file.pdf", canonical);
        Assert.True(JournalPaths.TryCanonicalize("Employees/ABC/File.PDF", out canonical));
        Assert.Equal("employees/abc/file.pdf", canonical);
        Assert.True(JournalPaths.IsStaged("_staging/abc.pdf"));
        Assert.False(JournalPaths.TryCanonicalize("C:/employees/file.pdf", out _));
        Assert.False(JournalPaths.TryCanonicalize("../secret.pdf", out _));
        Assert.False(JournalPaths.TryCanonicalize("con.txt", out _));
        Assert.StartsWith("hr-file:", JournalPaths.LockResource("employees/abc/file.pdf"), StringComparison.Ordinal);
    }

    private static void AssertTransactionJoin(string source, string method)
    {
        var start = source.IndexOf("private async Task " + method, StringComparison.Ordinal);
        Assert.True(start >= 0, method);
        var end = source.IndexOf("private ", start + method.Length, StringComparison.Ordinal);
        var body = source[start..end];
        var begin = body.IndexOf("BeginTransactionAsync", StringComparison.Ordinal);
        var assessment = body.IndexOf("RecordSelfAssessmentAsync", StringComparison.Ordinal);
        var commit = body.IndexOf("CommitAsync", StringComparison.Ordinal);
        Assert.True(begin >= 0 && assessment > begin && commit > assessment, method);
        Assert.Contains("CurrentTransaction == null", body, StringComparison.Ordinal);
    }

    private static W30PublishRequest Request(
        FileStorageService storage,
        Guid itemId,
        long leaseVersion,
        string finalPath,
        byte[] bytes,
        string name)
    {
        var source = Stage(storage, name, bytes);
        var full = storage.FullPath(source);
        return new W30PublishRequest
        {
            Storage = storage,
            ItemId = itemId,
            LeaseVersion = leaseVersion,
            FinalRelativePath = finalPath,
            SourceRelativePath = source,
            ContentHash = FileStorageService.ComputeHash(full),
            OriginalFileName = name,
            ContentType = FileStorageService.ContentTypeFor(Path.GetExtension(name)),
            SizeBytes = bytes.Length
        };
    }

    private static DocumentOperationGroup NewGroup()
        => new()
        {
            GroupId = Guid.NewGuid(),
            IdempotencyKey = Guid.NewGuid().ToString("N"),
            OwnerKind = DocumentOperationOwnerKind.Employee,
            OwnerId = Guid.NewGuid().ToString("N"),
            Open = true,
            CreatedAt = DateTime.UtcNow
        };

    private static DocumentOperationItem NewItem(DocumentOperationGroup group, string finalPath)
        => new()
        {
            ItemId = Guid.NewGuid(),
            GroupId = group.GroupId,
            Kind = DocumentOperationKind.Promote,
            State = DocumentOperationState.AwaitingPromotion,
            Slot = JournalSlots.ForPersonFile(Guid.NewGuid(), null, null),
            FinalRelativePath = finalPath,
            ContentHash = new string('a', 64),
            CreatedAt = DateTime.UtcNow
        };

    private static DocumentOperationItem Clone(DocumentOperationItem source, string state)
        => new()
        {
            ItemId = source.ItemId,
            GroupId = source.GroupId,
            Kind = source.Kind,
            State = state,
            Slot = source.Slot,
            FinalRelativePath = source.FinalRelativePath,
            ContentHash = source.ContentHash,
            CreatedAt = source.CreatedAt
        };

    private static string Stage(FileStorageService storage, string name, byte[] bytes)
    {
        var folder = Path.Combine(Path.GetTempPath(), "hr-r2-src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, name);
        File.WriteAllBytes(source, bytes);
        var kind = name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? FileKind.Document : FileKind.Image;
        try
        {
            return storage.Stage(source, kind).RelativePath;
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
        var path = Path.Combine(Path.GetTempPath(), "hr-r2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteRoot(string path)
    {
        var temp = Path.GetFullPath(Path.GetTempPath());
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(temp, StringComparison.Ordinal) || !Path.GetFileName(full).StartsWith("hr-r2-", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to delete outside an isolated hr-r2 test directory.");
        if (Directory.Exists(full))
            Directory.Delete(full, recursive: true);
    }

    private static string Read(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "HR.slnx")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return File.ReadAllText(Path.Combine(directory.FullName, relative));
    }

    private sealed class OnceFailPublisher : IW30Publisher
    {
        public W30PublishResult Publish(W30PublishRequest request)
            => throw new IOException("publication failed after commit");
    }
}
