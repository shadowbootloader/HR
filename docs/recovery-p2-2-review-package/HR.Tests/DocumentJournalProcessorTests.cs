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
        var processor = new DocumentJournalProcessor(store, () => clock);
        var begun = await processor.BeginAsync("save-a", "Employee", "emp-a", OnePromote());
        var claim = await processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-a");
        clock = clock.Add(DocumentJournalProcessor.LeaseDuration).AddSeconds(1);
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
        var processor = new DocumentJournalProcessor(store, () => clock);
        var begun = await processor.BeginAsync("save-a", "Employee", "emp-a", OnePromote());
        var claim = await processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-a");
        clock = clock.Add(DocumentJournalProcessor.LeaseDuration).AddSeconds(1);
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
            DocumentOperationTransitions.Promoted,
            new TransitionEvidence(LeaseVersionMatches: true));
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
            group.GroupId, item.ItemId, group.RowVersion, "worker-a", "admin", "retry"));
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
            group.GroupId, item.ItemId, group.RowVersion, "worker-a", "admin", "retry");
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
        var result = await processor.AuthorizeRetryPhysicalDeleteAsync(
            group.GroupId, item.ItemId, group.RowVersion, "worker-a", "admin", "retry");
        Assert.Equal(JournalCommandStatus.InvalidTransition, result.Status);
        Assert.True(result.LiveReferenceCheckExecuted);
        Assert.True(result.LiveReferenceStoresPath);
        Assert.Equal(DocumentOperationTransitions.NeedsManualAttention,
            (await store.FindGroupAsync(group.GroupId, CancellationToken.None))!.Items[0].State);
    }

    [Fact]
    public async Task No_live_reference_authorizes_the_state_and_does_not_delete_a_file()
    {
        var (processor, store, group, item) = await ManualDelete();
        var result = await processor.AuthorizeRetryPhysicalDeleteAsync(
            group.GroupId, item.ItemId, group.RowVersion, "worker-a", "admin", "retry");
        Assert.Equal(JournalCommandStatus.Applied, result.Status);
        Assert.True(result.LiveReferenceCheckExecuted);
        Assert.False(result.LiveReferenceStoresPath);
        Assert.Equal(DocumentOperationTransitions.DeletionCommitted, result.ItemState);
        Assert.Equal(1, store.LiveQueries);
    }

    private static MemoryDocumentJournalStore Store(int schema, bool enabled)
    {
        var store = new MemoryDocumentJournalStore();
        store.SetControl(schema, enabled);
        return store;
    }

    private static DocumentJournalProcessor Processor(MemoryDocumentJournalStore store)
        => new(store, () => Now);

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

    private static async Task<(DocumentJournalProcessor Processor, MemoryDocumentJournalStore Store, StoredGroup Group, StoredItem Item)> ManualDelete()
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
                PendingDeletePath: "employees/emp-a/old.pdf")]);
        var claim = await processor.ClaimAsync(begun.GroupId!.Value, begun.RowVersion!, "worker-a");
        var group = (await store.FindGroupAsync(begun.GroupId!.Value, CancellationToken.None))!;
        var manual = await processor.RecordUnrecoverableAsync(
            group.GroupId, group.Items[0].ItemId, claim.RowVersion!, "worker-a", "worker-a", "bytes missing");
        Assert.Equal(JournalCommandStatus.Applied, manual.Status);
        var updated = (await store.FindGroupAsync(group.GroupId, CancellationToken.None))!;
        return (processor, store, updated, updated.Items[0]);
    }
}
