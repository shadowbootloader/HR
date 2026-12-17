using HR.Services.Files;

namespace HR.Tests;

public class DocumentJournalProcessorTests
{
    private static readonly DateTime Now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Schema_other_than_1_refuses_and_does_not_insert()
    {
        var store = Store(schema: 2, enabled: true);
        var processor = Processor(store);
        var result = await processor.BeginAsync("save-1", "Employee", "emp-a", OnePromote());
        Assert.Equal(JournalCommandStatus.Refused, result.Status);
        Assert.Equal(DocumentRecoveryDecision.Refuse, result.Decision);
        Assert.Null(await store.FindGroupByIdempotencyAsync("save-1", CancellationToken.None));
    }

    [Fact]
    public async Task A_missing_control_row_refuses()
    {
        var store = new MemoryDocumentJournalStore();
        store.SetControl(null, null);
        var result = await Processor(store).BeginAsync("save-1", "Employee", "emp-a", OnePromote());
        Assert.Equal(JournalCommandStatus.Refused, result.Status);
    }

    [Fact]
    public async Task Flag_off_stays_on_the_legacy_path()
    {
        var store = Store(schema: 1, enabled: false);
        var result = await Processor(store).BeginAsync("save-1", "Employee", "emp-a", OnePromote());
        Assert.Equal(JournalCommandStatus.Legacy, result.Status);
        Assert.Null(await store.FindGroupByIdempotencyAsync("save-1", CancellationToken.None));
    }

    [Fact]
    public async Task An_open_group_for_one_employee_does_not_block_another()
    {
        var store = Store(schema: 1, enabled: true);
        var processor = Processor(store);
        var first = await processor.BeginAsync("save-a", "Employee", "emp-a", OnePromote());
        var second = await processor.BeginAsync("save-b", "Employee", "emp-b", OnePromote());
        var again = await processor.BeginAsync("save-a2", "  Employee  ", "  emp-a  ", OnePromote());
        Assert.Equal(JournalCommandStatus.Applied, first.Status);
        Assert.Equal(JournalCommandStatus.Applied, second.Status);
        Assert.Equal(JournalCommandStatus.Drain, again.Status);
        Assert.NotEqual(first.GroupId, second.GroupId);
    }

    [Fact]
    public async Task The_same_idempotency_key_returns_the_original_group()
    {
        var store = Store(schema: 1, enabled: true);
        var processor = Processor(store);
        var first = await processor.BeginAsync("save-a", "Employee", "emp-a", OnePromote());
        var retry = await processor.BeginAsync("save-a", " Employee ", " emp-a ", OnePromote());
        Assert.Equal(JournalCommandStatus.Idempotent, retry.Status);
        Assert.Equal(first.GroupId, retry.GroupId);
        Assert.Single(await store.ListOpenOwnersAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_reused_idempotency_key_for_another_owner_conflicts()
    {
        var store = Store(schema: 1, enabled: true);
        var processor = Processor(store);
        await processor.BeginAsync("save-a", "Employee", "emp-a", OnePromote());
        var other = await processor.BeginAsync("save-a", "Employee", "emp-b", OnePromote());
        Assert.Equal(JournalCommandStatus.IdempotencyConflict, other.Status);
    }

    [Fact]
    public async Task A_second_claim_with_the_same_rowversion_conflicts()
    {
        var (processor, store, begun) = await Begun();
        var first = await processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-a");
        var second = await processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-b");
        Assert.Equal(JournalCommandStatus.Applied, first.Status);
        Assert.Equal(1, first.LeaseVersion);
        Assert.Equal(JournalCommandStatus.RowVersionConflict, second.Status);
        Assert.Equal(1, (await store.FindGroupAsync(begun.GroupId!.Value, CancellationToken.None))!.LeaseVersion);
    }

    [Fact]
    public async Task Parallel_claims_allow_only_one_winner()
    {
        var (processor, _, begun) = await Begun();
        var claims = await Task.WhenAll(
            processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-a"),
            processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-b"));
        Assert.Equal(1, claims.Count(result => result.Status == JournalCommandStatus.Applied));
        Assert.Equal(1, claims.Count(result => result.Status == JournalCommandStatus.RowVersionConflict));
    }

    [Fact]
    public async Task An_unexpired_lease_blocks_the_other_worker()
    {
        var (processor, _, begun) = await Begun();
        var claim = await processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-a");
        var blocked = await processor.ClaimAsync(begun.GroupId!.Value, claim.RowVersion!, "worker-b");
        Assert.Equal(JournalCommandStatus.LeaseHeld, blocked.Status);
    }

    [Fact]
    public async Task An_expired_lease_can_be_claimed_and_increments_the_version()
    {
        var clock = Now;
        var store = Store(schema: 1, enabled: true);
        store.UtcNow = clock;
        var processor = new DocumentJournalProcessor(store);
        var begun = await processor.BeginAsync("save-a", "Employee", "emp-a", OnePromote());
        var claim = await processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-a");
        store.UtcNow = clock.Add(DocumentJournalProcessor.LeaseDuration).AddSeconds(1);
        var taken = await processor.ClaimAsync(begun.GroupId!.Value, claim.RowVersion!, "worker-b");
        Assert.Equal(JournalCommandStatus.Applied, taken.Status);
        Assert.Equal(2, taken.LeaseVersion);
    }

    [Fact]
    public async Task Renewal_keeps_the_lease_version()
    {
        var (processor, _, begun) = await Begun();
        var claim = await processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-a");
        var renewed = await processor.RenewAsync(begun.GroupId!.Value, claim.RowVersion!, "worker-a", claim.LeaseVersion!.Value);
        Assert.Equal(JournalCommandStatus.Applied, renewed.Status);
        Assert.Equal(claim.LeaseVersion, renewed.LeaseVersion);
        Assert.False(claim.RowVersion!.AsSpan().SequenceEqual(renewed.RowVersion));
    }

    [Fact]
    public async Task Renewal_after_expiry_is_rejected()
    {
        var clock = Now;
        var store = Store(schema: 1, enabled: true);
        store.UtcNow = clock;
        var processor = new DocumentJournalProcessor(store);
        var begun = await processor.BeginAsync("save-a", "Employee", "emp-a", OnePromote());
        var claim = await processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-a");
        store.UtcNow = clock.Add(DocumentJournalProcessor.LeaseDuration).AddSeconds(1);
        var renewed = await processor.RenewAsync(begun.GroupId!.Value, claim.RowVersion!, "worker-a", claim.LeaseVersion!.Value);
        Assert.Equal(JournalCommandStatus.LeaseExpired, renewed.Status);
    }

    [Fact]
    public async Task An_illegal_transition_does_not_change_the_item()
    {
        var (processor, store, begun) = await Claimed();
        var group = (await store.FindGroupAsync(begun.GroupId!.Value, CancellationToken.None))!;
        var item = group.Items[0];
        var result = await processor.ApplyAsync(
            group.GroupId,
            item.ItemId,
            group.RowVersion,
            "worker-a",
            group.LeaseVersion,
            DocumentOperationTransitions.Promoted,
            new TransitionEvidence(LeaseVersionMatches: false));
        var after = await store.FindGroupAsync(group.GroupId, CancellationToken.None);
        Assert.Equal(JournalCommandStatus.InvalidTransition, result.Status);
        Assert.Equal(DocumentOperationTransitions.AwaitingPromotion, after!.Items[0].State);
        Assert.True(group.RowVersion.AsSpan().SequenceEqual(after.RowVersion));
    }

    [Fact]
    public async Task Promotion_is_not_implemented_and_does_not_change_state()
    {
        var (processor, store, begun) = await Claimed();
        var before = await store.FindGroupAsync(begun.GroupId!.Value, CancellationToken.None);
        var result = await processor.PromoteAsync(begun.GroupId!.Value, before!.Items[0].ItemId, before.RowVersion, "worker-a");
        var after = await store.FindGroupAsync(begun.GroupId!.Value, CancellationToken.None);
        Assert.Equal(JournalCommandStatus.FilesystemNotImplemented, result.Status);
        Assert.Equal(before.Items[0].State, after!.Items[0].State);
        Assert.Throws<NotSupportedException>(() => RecoveryFileBoundary.Publish("attempt", "final"));
        Assert.Throws<NotSupportedException>(() => RecoveryFileBoundary.Delete("final"));
    }

    [Fact]
    public async Task A_failed_live_reference_query_does_not_authorize_deletion()
    {
        var (processor, store, group, item) = await ManualDelete();
        store.QueryFailure = new InvalidOperationException("query failed");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => processor.AuthorizeRetryPhysicalDeleteAsync(
            group.GroupId, item.ItemId, group.RowVersion, "worker-a", group.LeaseVersion, "admin", "retry"));
        var after = await store.FindGroupAsync(group.GroupId, CancellationToken.None);
        Assert.Equal("query failed", error.Message);
        Assert.Equal(DocumentOperationTransitions.NeedsManualAttention, after!.Items[0].State);
    }

    [Fact]
    public async Task An_incomplete_live_reference_query_does_not_set_the_evidence()
    {
        var (processor, store, group, item) = await ManualDelete();
        store.QueryCompleted = false;
        var result = await processor.AuthorizeRetryPhysicalDeleteAsync(
            group.GroupId, item.ItemId, group.RowVersion, "worker-a", group.LeaseVersion, "admin", "retry");
        Assert.Equal(JournalCommandStatus.QueryFailed, result.Status);
        Assert.False(result.LiveReferenceCheckExecuted);
        Assert.Equal(DocumentOperationTransitions.NeedsManualAttention,
            (await store.FindGroupAsync(group.GroupId, CancellationToken.None))!.Items[0].State);
    }

    [Fact]
    public async Task A_live_reference_rejects_physical_delete_after_the_query()
    {
        var (processor, store, group, item) = await ManualDelete();
        store.AddLivePath(item.PendingDeletePath!);
        var audits = store.Audits.Count;
        var result = await processor.AuthorizeRetryPhysicalDeleteAsync(
            group.GroupId, item.ItemId, group.RowVersion, "worker-a", group.LeaseVersion, "admin", "retry");
        Assert.Equal(JournalCommandStatus.FilesystemNotImplemented, result.Status);
        Assert.True(result.LiveReferenceCheckExecuted);
        Assert.True(result.LiveReferenceStoresPath);
        Assert.Equal(audits, store.Audits.Count);
        Assert.Equal(DocumentOperationTransitions.NeedsManualAttention,
            (await store.FindGroupAsync(group.GroupId, CancellationToken.None))!.Items[0].State);
    }

    [Fact]
    public async Task No_live_reference_authorizes_the_state_and_does_not_delete_a_file()
    {
        var (processor, store, group, item) = await ManualDelete();
        var audits = store.Audits.Count;
        var result = await processor.AuthorizeRetryPhysicalDeleteAsync(
            group.GroupId, item.ItemId, group.RowVersion, "worker-a", group.LeaseVersion, "admin", "retry");
        var after = await store.FindGroupAsync(group.GroupId, CancellationToken.None);
        Assert.Equal(JournalCommandStatus.FilesystemNotImplemented, result.Status);
        Assert.True(result.LiveReferenceCheckExecuted);
        Assert.False(result.LiveReferenceStoresPath);
        Assert.Equal(DocumentOperationTransitions.NeedsManualAttention, after!.Items[0].State);
        Assert.Equal(audits, store.Audits.Count);
        Assert.Equal(1, store.LiveQueries);
    }

    [Fact]
    public async Task A_stale_lease_version_does_not_apply_a_transition()
    {
        var (processor, store, claim) = await Claimed();
        var group = (await store.FindGroupAsync(claim.GroupId!.Value, CancellationToken.None))!;
        var result = await processor.ApplyAsync(
            group.GroupId,
            group.Items[0].ItemId,
            group.RowVersion,
            "worker-a",
            leaseVersion: 0,
            DocumentOperationTransitions.NeedsManualAttention,
            new TransitionEvidence(LeaseVersionMatches: true, ManualAttentionRequired: true));
        var after = await store.FindGroupAsync(group.GroupId, CancellationToken.None);
        Assert.Equal(JournalCommandStatus.LeaseHeld, result.Status);
        Assert.Equal(DocumentOperationTransitions.AwaitingPromotion, after!.Items[0].State);
        Assert.Empty(store.Audits);
    }

    [Fact]
    public async Task A_stale_lease_version_does_not_write_an_unrecoverable_audit()
    {
        var (processor, store, claim) = await Claimed();
        var group = (await store.FindGroupAsync(claim.GroupId!.Value, CancellationToken.None))!;
        var result = await processor.RecordUnrecoverableAsync(
            group.GroupId, group.Items[0].ItemId, group.RowVersion, "worker-a", 0, "worker-a", "bytes missing");
        Assert.Equal(JournalCommandStatus.LeaseHeld, result.Status);
        Assert.Empty(store.Audits);
        Assert.Empty(store.Alerts);
    }

    [Fact]
    public async Task Fake_serialized_same_owner_begins_leave_one_open_group()
    {
        var store = Store(schema: 1, enabled: true);
        var processor = Processor(store);
        var results = await Task.WhenAll(
            processor.BeginAsync("save-a", "Employee", "emp-a", OnePromote()),
            processor.BeginAsync("save-b", "Employee", "emp-a", OnePromote()));
        Assert.Equal(1, results.Count(result => result.Status == JournalCommandStatus.Applied));
        Assert.Equal(1, results.Count(result => result.Status == JournalCommandStatus.Drain));
        Assert.Single(await store.ListOpenOwnersAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Fake_serialized_same_key_begins_return_the_same_group()
    {
        var store = Store(schema: 1, enabled: true);
        var processor = Processor(store);
        var results = await Task.WhenAll(
            processor.BeginAsync("save-a", "Employee", "emp-a", OnePromote()),
            processor.BeginAsync("save-a", "Employee", "emp-a", OnePromote()));
        Assert.Contains(results, result => result.Status == JournalCommandStatus.Applied);
        Assert.Contains(results, result => result.Status == JournalCommandStatus.Idempotent);
        Assert.Equal(results[0].GroupId, results[1].GroupId);
    }

    [Theory]
    [InlineData("Document", "employees/a/file.pdf", false)]
    [InlineData("Document", "employees/a/file.pdf", true)]
    [InlineData("PersonFile", "employees/a/file.pdf", false)]
    [InlineData("Department", "departments/4/logo.png", false)]
    [InlineData("InterviewTranscript", "employees/a/interviews/t.txt", false)]
    [InlineData("InterviewAudio", "employees/a/interviews/a.wav", false)]
    public async Task A_stored_reference_blocks_the_same_path_including_a_soft_deleted_document(
        string source, string path, bool isDeleted)
    {
        var (processor, store, group, item) = await ManualDelete(path);
        store.AddReference(source, "  " + path.Replace('/', '\\') + "  ", isDeleted);
        var result = await processor.AuthorizeRetryPhysicalDeleteAsync(
            group.GroupId, item.ItemId, group.RowVersion, "worker-a", group.LeaseVersion, "admin", "retry");
        Assert.Equal(JournalCommandStatus.FilesystemNotImplemented, result.Status);
        Assert.True(result.LiveReferenceCheckExecuted);
        Assert.True(result.LiveReferenceStoresPath);
        Assert.Equal(item.State, (await store.FindGroupAsync(group.GroupId, CancellationToken.None))!.Items[0].State);
        Assert.DoesNotContain(store.Audits, audit => audit.Action == DocumentOperationTransitions.RetryPhysicalDelete);
    }

    [Fact]
    public async Task An_invalid_stored_path_does_not_count_as_a_reference()
    {
        var (processor, store, group, item) = await ManualDelete("employees/a/file.pdf");
        store.AddReference("Document", "—", isDeleted: true);
        store.AddReference("Document", "   ", isDeleted: false);
        store.AddReference("Document", @"C:\temp\employees\a\file.pdf", isDeleted: false);
        store.AddReference("PersonFile", "employees/a/../file.pdf", isDeleted: false);
        var result = await processor.AuthorizeRetryPhysicalDeleteAsync(
            group.GroupId, item.ItemId, group.RowVersion, "worker-a", group.LeaseVersion, "admin", "retry");
        Assert.Equal(JournalCommandStatus.FilesystemNotImplemented, result.Status);
        Assert.True(result.LiveReferenceCheckExecuted);
        Assert.False(result.LiveReferenceStoresPath);
        Assert.DoesNotContain(store.Audits, audit => audit.Action == DocumentOperationTransitions.RetryPhysicalDelete);
    }

    [Fact]
    public async Task IdempotencyExists_with_the_same_owner_returns_that_group()
    {
        var winner = Winner("Employee", "emp-a", DocumentOperationTransitions.Promote);
        var store = new IdempotencyRaceStore(winner);
        var result = await new DocumentJournalProcessor(store).BeginAsync(
            "save-a", " Employee ", " emp-a ", OnePromote());
        Assert.Equal(1, store.IdempotencyReads);
        Assert.Equal(1, store.Inserts);
        Assert.Equal(JournalCommandStatus.Idempotent, result.Status);
        Assert.Equal(winner.GroupId, result.GroupId);
    }

    [Fact]
    public async Task IdempotencyExists_for_another_owner_kind_does_not_return_that_group()
    {
        var winner = Winner("Department", "4", DocumentOperationTransitions.Promote);
        var store = new IdempotencyRaceStore(winner);
        var result = await new DocumentJournalProcessor(store).BeginAsync(
            "save-a", "Employee", "emp-a", OnePromote());
        Assert.Equal(1, store.IdempotencyReads);
        Assert.Equal(1, store.Inserts);
        Assert.Equal(JournalCommandStatus.IdempotencyConflict, result.Status);
        Assert.Null(result.GroupId);
    }

    [Fact]
    public async Task IdempotencyExists_for_another_owner_id_does_not_return_that_group()
    {
        var winner = Winner("Employee", "emp-b", DocumentOperationTransitions.Promote);
        var store = new IdempotencyRaceStore(winner);
        var result = await new DocumentJournalProcessor(store).BeginAsync(
            "save-a", "Employee", "emp-a", OnePromote());
        Assert.Equal(1, store.IdempotencyReads);
        Assert.Equal(1, store.Inserts);
        Assert.Equal(JournalCommandStatus.IdempotencyConflict, result.Status);
        Assert.Null(result.GroupId);
    }

    [Fact]
    public async Task IdempotencyExists_with_a_different_item_kind_keeps_the_original_group()
    {
        var winner = Winner("Employee", "emp-a", DocumentOperationTransitions.PhysicalDelete);
        var store = new IdempotencyRaceStore(winner);
        var result = await new DocumentJournalProcessor(store).BeginAsync(
            "save-a", "Employee", "emp-a", OnePromote());
        Assert.Equal(1, store.IdempotencyReads);
        Assert.Equal(1, store.Inserts);
        Assert.Equal(JournalCommandStatus.Idempotent, result.Status);
        Assert.Equal(winner.GroupId, result.GroupId);
        Assert.Equal(DocumentOperationTransitions.PhysicalDelete, winner.Items[0].Kind);
    }

    [Theory]
    [InlineData(2601, "IX_DocumentOperationGroup_IdempotencyKey", "IdempotencyKey")]
    [InlineData(2627, "UX_DocumentOperationGroup_Owner_Open", "OpenOwner")]
    public void Unique_index_errors_classify_by_number_and_index_name(
        int number, string index, string expected)
    {
        var error = SqlExceptionFactory.Create(number, $"Violation of unique index '{index}'.");
        var found = JournalUniqueConflict.TryClassify(error, out var kind);
        Assert.True(found);
        Assert.Equal(expected, kind.ToString());
    }

    private static MemoryDocumentJournalStore Store(int schema, bool enabled)
    {
        var store = new MemoryDocumentJournalStore();
        store.SetControl(schema, enabled);
        return store;
    }

    private static DocumentJournalProcessor Processor(MemoryDocumentJournalStore store)
    {
        store.UtcNow = Now;
        return new DocumentJournalProcessor(store);
    }

    private static IReadOnlyList<JournalBeginItem> OnePromote()
        => [new JournalBeginItem(DocumentOperationTransitions.Promote, DocumentOperationTransitions.AwaitingPromotion, "resume")];

    private static async Task<(DocumentJournalProcessor Processor, MemoryDocumentJournalStore Store, JournalCommandResult Begun)> Begun()
    {
        var store = Store(schema: 1, enabled: true);
        var processor = Processor(store);
        var begun = await processor.BeginAsync("save-a", "Employee", "emp-a", OnePromote());
        return (processor, store, begun);
    }

    private static async Task<(DocumentJournalProcessor Processor, MemoryDocumentJournalStore Store, JournalCommandResult Claim)> Claimed()
    {
        var (processor, store, begun) = await Begun();
        var claim = await processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-a");
        return (processor, store, claim);
    }

    private static Task<(DocumentJournalProcessor Processor, MemoryDocumentJournalStore Store, StoredGroup Group, StoredItem Item)> ManualDelete()
        => ManualDelete("employees/emp-a/old.pdf");

    private static async Task<(DocumentJournalProcessor Processor, MemoryDocumentJournalStore Store, StoredGroup Group, StoredItem Item)> ManualDelete(string path)
    {
        var store = Store(schema: 1, enabled: true);
        var processor = Processor(store);
        var begun = await processor.BeginAsync(
            "delete-a",
            "Employee",
            "emp-a",
            [new JournalBeginItem(
                DocumentOperationTransitions.PhysicalDelete,
                DocumentOperationTransitions.DeletionCommitted,
                "resume",
                PendingDeletePath: path)]);
        var claim = await processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-a");
        var group = (await store.FindGroupAsync(begun.GroupId!.Value, CancellationToken.None))!;
        var manual = await processor.RecordUnrecoverableAsync(
            group.GroupId, group.Items[0].ItemId, claim.RowVersion!, "worker-a", claim.LeaseVersion!.Value, "worker-a", "bytes missing");
        Assert.Equal(JournalCommandStatus.Applied, manual.Status);
        var updated = (await store.FindGroupAsync(group.GroupId, CancellationToken.None))!;
        return (processor, store, updated, updated.Items[0]);
    }

    private static StoredGroup Winner(string ownerKind, string ownerId, string itemKind)
        => new(
            Guid.NewGuid(),
            "save-a",
            ownerKind,
            ownerId,
            Open: true,
            LeaseOwner: null,
            LeaseUntil: null,
            LeaseVersion: 0,
            RowVersion: [9],
            CreatedAt: Now,
            [new StoredItem(Guid.NewGuid(), Guid.Empty, itemKind, DocumentOperationTransitions.AwaitingPromotion, "resume", null, null, 0)]);

    /// <summary>
    /// Pre-insert lookup stays empty. Insert reports the winning row.
    /// This is the unique-index recovery branch. It is not two SQL sessions.
    /// </summary>
    private sealed class IdempotencyRaceStore : IDocumentJournalStore
    {
        private readonly StoredGroup _winner;

        public IdempotencyRaceStore(StoredGroup winner) => _winner = winner;

        public int IdempotencyReads { get; private set; }
        public int Inserts { get; private set; }

        public Task<StoredControl?> ReadControlAsync(CancellationToken cancellationToken)
            => Task.FromResult<StoredControl?>(new StoredControl(1, true));

        public Task<IReadOnlyList<DocumentRecoveryOwner>> ListOpenOwnersAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<DocumentRecoveryOwner>>([]);

        public Task<StoredGroup?> FindGroupByIdempotencyAsync(string idempotencyKey, CancellationToken cancellationToken)
        {
            IdempotencyReads++;
            return Task.FromResult<StoredGroup?>(null);
        }

        public Task<StoredWrite<StoredGroup>> InsertGroupAsync(StoredGroup group, CancellationToken cancellationToken)
        {
            Inserts++;
            return Task.FromResult(new StoredWrite<StoredGroup>(StoredWriteStatus.IdempotencyExists, _winner));
        }

        public Task<DateTime> GetUtcNowAsync(CancellationToken cancellationToken)
            => Task.FromResult(Now);

        public Task<StoredGroup?> FindGroupAsync(Guid groupId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<StoredWrite<StoredGroup>> UpdateGroupAsync(Guid groupId, byte[] expectedRowVersion, Func<StoredGroup, GroupMutation> update, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task AddAlertAsync(StoredAlert alert, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task AddAuditAsync(StoredAudit audit, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<LiveReferenceQuery> QueryLiveReferenceAsync(string relativePath, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<T> InTransactionAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}
