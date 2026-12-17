using HR.Services.Files;

namespace HR.Tests;

public class DocumentOperationTransitionTests
{
    private const string EmployeeA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string EmployeeB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public void Legacy_is_schema_1_flag_off_and_no_open_group_for_this_owner()
    {
        var decision = Decide(schema: 1, enabled: false, EmployeeA, open: []);
        Assert.Equal(DocumentRecoveryDecision.Legacy, decision);
    }

    [Fact]
    public void Journal_is_schema_1_flag_on_and_no_open_group_for_this_owner()
    {
        var decision = Decide(schema: 1, enabled: true, EmployeeA, open: []);
        Assert.Equal(DocumentRecoveryDecision.Journal, decision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Drain_when_this_owner_has_an_open_group_regardless_of_the_flag(bool enabled)
    {
        var decision = Decide(schema: 1, enabled, EmployeeA, open: [Owner(EmployeeA)]);
        Assert.Equal(DocumentRecoveryDecision.Drain, decision);
    }

    [Fact]
    public void An_open_group_for_one_employee_does_not_drain_another()
    {
        var open = new[] { Owner(EmployeeA) };
        Assert.Equal(DocumentRecoveryDecision.Drain, Decide(1, true, EmployeeA, open));
        Assert.Equal(DocumentRecoveryDecision.Journal, Decide(1, true, EmployeeB, open));
        Assert.Equal(DocumentRecoveryDecision.Legacy, Decide(1, false, EmployeeB, open));
    }

    [Fact]
    public void An_employee_open_group_does_not_drain_the_same_id_as_a_department()
    {
        var open = new[] { new DocumentRecoveryOwner(DocumentRecoveryGate.EmployeeOwnerKind, "1") };
        var decision = Decide(
            1,
            true,
            new DocumentRecoveryOwner(DocumentRecoveryGate.DepartmentOwnerKind, "1"),
            open);
        Assert.Equal(DocumentRecoveryDecision.Journal, decision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(2)]
    [InlineData(99)]
    public void Schema_other_than_1_is_refused(int schema)
    {
        Assert.Equal(DocumentRecoveryDecision.Refuse, Decide(schema, false, EmployeeA, open: []));
        Assert.Equal(DocumentRecoveryDecision.Refuse, Decide(schema, true, EmployeeA, open: [Owner(EmployeeA)]));
    }

    [Fact]
    public void A_missing_schema_is_refused()
    {
        var decision = DocumentRecoveryGate.Decide(null, false, DocumentRecoveryGate.EmployeeOwnerKind, EmployeeA, []);
        Assert.Equal(DocumentRecoveryDecision.Refuse, decision);
    }

    [Theory]
    [InlineData(null, "id")]
    [InlineData("", "id")]
    [InlineData("   ", "id")]
    [InlineData("Employee", null)]
    [InlineData("Employee", "")]
    [InlineData("Employee", "   ")]
    [InlineData("employee", "id")]
    [InlineData("Interview", "id")]
    [InlineData("Person", "id")]
    public void Invalid_owner_never_falls_through_to_legacy(string? kind, string? id)
    {
        var decision = DocumentRecoveryGate.Decide(1, false, kind, id, []);
        Assert.Equal(DocumentRecoveryDecision.Refuse, decision);
        Assert.NotEqual(DocumentRecoveryDecision.Legacy, decision);
    }

    [Fact]
    public void A_null_flag_or_a_null_open_set_never_falls_through_to_legacy()
    {
        var missingFlag = DocumentRecoveryGate.Decide(1, null, DocumentRecoveryGate.EmployeeOwnerKind, EmployeeA, []);
        var missingOpens = DocumentRecoveryGate.Decide(1, false, DocumentRecoveryGate.EmployeeOwnerKind, EmployeeA, null);
        Assert.Equal(DocumentRecoveryDecision.Refuse, missingFlag);
        Assert.Equal(DocumentRecoveryDecision.Refuse, missingOpens);
    }

    [Fact]
    public void An_open_group_still_drains_when_the_flag_is_missing()
    {
        var decision = DocumentRecoveryGate.Decide(
            1,
            null,
            DocumentRecoveryGate.EmployeeOwnerKind,
            EmployeeA,
            [Owner(EmployeeA)]);
        Assert.Equal(DocumentRecoveryDecision.Drain, decision);
    }

    [Fact]
    public void Same_hash_reuse_is_allowed_only_when_every_condition_holds()
    {
        var allowed = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.AwaitingPromotion,
            DocumentOperationTransitions.ReferenceSwitched,
            Evidence(reuse: AllSeven(), lease: true));
        Assert.True(allowed.Accepted);
        Assert.Equal(DocumentOperationTransitions.ReferenceSwitched, allowed.State);
    }

    [Theory]
    [InlineData(false, true, true, true, true, true, true)]
    [InlineData(true, false, true, true, true, true, true)]
    [InlineData(true, true, false, true, true, true, true)]
    [InlineData(true, true, true, false, true, true, true)]
    [InlineData(true, true, true, true, false, true, true)]
    [InlineData(true, true, true, true, true, false, true)]
    [InlineData(true, true, true, true, true, true, false)]
    public void Dropping_any_one_same_hash_condition_rejects_the_jump(
        bool begun,
        bool locked,
        bool exists,
        bool hash,
        bool path,
        bool reference,
        bool noSecondDocument)
    {
        var reuse = new SameHashReuseEvidence(begun, locked, exists, hash, path, reference, noSecondDocument);
        Assert.False(reuse.Satisfied);
        var result = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.AwaitingPromotion,
            DocumentOperationTransitions.ReferenceSwitched,
            Evidence(reuse: reuse, lease: true));
        Assert.False(result.Accepted);
        Assert.Null(result.State);
    }

    [Fact]
    public void The_seven_conditions_alone_allow_the_same_hash_jump()
    {
        var result = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.AwaitingPromotion,
            DocumentOperationTransitions.ReferenceSwitched,
            Evidence(reuse: AllSeven(), lease: false));
        Assert.Equal(DocumentOperationTransitions.ReferenceSwitched, result.State);
    }

    [Fact]
    public void A_staging_reference_rejects_same_hash_reuse()
    {
        var result = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.AwaitingPromotion,
            DocumentOperationTransitions.ReferenceSwitched,
            Evidence(reuse: AllSeven(), lease: true, staging: true));
        Assert.False(result.Accepted);
    }

    [Fact]
    public void Ordinary_publication_then_reference_switch()
    {
        var promoted = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.AwaitingPromotion,
            DocumentOperationTransitions.Promoted,
            Evidence(lease: true, published: true));
        Assert.Equal(DocumentOperationTransitions.Promoted, promoted.State);

        var switched = DocumentOperationTransitions.TryApply(
            promoted.State,
            DocumentOperationTransitions.ReferenceSwitched,
            Evidence(lease: true, ordinaryReference: true));
        Assert.Equal(DocumentOperationTransitions.ReferenceSwitched, switched.State);
    }

    [Fact]
    public void Ordinary_reference_switch_requires_the_locked_hash()
    {
        var missingHash = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.Promoted,
            DocumentOperationTransitions.ReferenceSwitched,
            Evidence(lease: true, ordinaryReference: true) with { ReferenceHashMatches = false });
        Assert.False(missingHash.Accepted);
    }

    [Fact]
    public void Ordinary_reference_switch_does_not_change_the_final_path()
    {
        var changed = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.Promoted,
            DocumentOperationTransitions.ReferenceSwitched,
            Evidence(lease: true, ordinaryReference: true) with { ReferencePathChanged = true });
        Assert.False(changed.Accepted);
    }

    [Fact]
    public void A_lease_mismatch_rejects_a_processor_transition()
    {
        var result = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.AwaitingPromotion,
            DocumentOperationTransitions.Promoted,
            Evidence(lease: false, published: true));
        Assert.False(result.Accepted);
    }

    [Fact]
    public void Physical_delete_begins_at_deletion_committed()
    {
        var begun = DocumentOperationTransitions.TryBegin(
            DocumentOperationTransitions.PhysicalDelete,
            DocumentOperationTransitions.DeletionCommitted);
        Assert.Equal(DocumentOperationTransitions.DeletionCommitted, begun.State);
    }

    [Theory]
    [InlineData("Promote", "DeletionCommitted")]
    [InlineData("PhysicalDelete", "AwaitingPromotion")]
    [InlineData("PhysicalDelete", "Promoted")]
    [InlineData("Delete", "DeletionCommitted")]
    [InlineData(null, "DeletionCommitted")]
    public void A_delete_item_cannot_start_on_the_promote_path(string? kind, string? state)
    {
        Assert.False(DocumentOperationTransitions.TryBegin(kind, state).Accepted);
    }

    [Fact]
    public void Promote_begins_at_awaiting_promotion()
    {
        var begun = DocumentOperationTransitions.TryBegin(
            DocumentOperationTransitions.Promote,
            DocumentOperationTransitions.AwaitingPromotion);
        Assert.Equal(DocumentOperationTransitions.AwaitingPromotion, begun.State);
    }

    [Fact]
    public void Reference_switch_without_a_previous_path_completes()
    {
        var result = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.ReferenceSwitched,
            DocumentOperationTransitions.Completed,
            Evidence(lease: true, noPreviousPath: true));
        Assert.Equal(DocumentOperationTransitions.Completed, result.State);
    }

    [Fact]
    public void Recording_the_old_path_moves_to_deletion_committed()
    {
        var result = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.ReferenceSwitched,
            DocumentOperationTransitions.DeletionCommitted,
            Evidence(lease: true, oldPathRecorded: true));
        Assert.Equal(DocumentOperationTransitions.DeletionCommitted, result.State);
    }

    [Fact]
    public void Deletion_completes_only_when_no_committed_row_still_stores_the_path()
    {
        var blocked = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.DeletionCommitted,
            DocumentOperationTransitions.Completed,
            Evidence(lease: true, deleteClear: true, rowStillStores: true));
        var cleared = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.DeletionCommitted,
            DocumentOperationTransitions.Completed,
            Evidence(lease: true, deleteClear: true, rowStillStores: false));
        Assert.False(blocked.Accepted);
        Assert.Equal(DocumentOperationTransitions.Completed, cleared.State);
    }

    [Theory]
    [InlineData("AwaitingPromotion")]
    [InlineData("Promoted")]
    [InlineData("ReferenceSwitched")]
    [InlineData("DeletionCommitted")]
    public void Manual_attention_is_reached_from_an_unfinished_item(string current)
    {
        var result = DocumentOperationTransitions.TryApply(
            current,
            DocumentOperationTransitions.NeedsManualAttention,
            Evidence(lease: true, manual: true));
        Assert.Equal(DocumentOperationTransitions.NeedsManualAttention, result.State);
    }

    [Fact]
    public void Completed_does_not_move_again()
    {
        var result = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.Completed,
            DocumentOperationTransitions.NeedsManualAttention,
            Evidence(lease: true, manual: true));
        Assert.False(result.Accepted);
    }

    [Fact]
    public void The_three_operator_actions_are_the_only_way_out_of_manual_attention()
    {
        var retry = DocumentOperationTransitions.TryOperator(
            DocumentOperationTransitions.NeedsManualAttention,
            DocumentOperationTransitions.RetryPromotion,
            new OperatorEvidence(StagedFileExists: true));
        var confirm = DocumentOperationTransitions.TryOperator(
            DocumentOperationTransitions.NeedsManualAttention,
            DocumentOperationTransitions.ConfirmPromoted,
            new OperatorEvidence(StoredFinalExists: true, HashMatchesContent: true));
        var delete = DocumentOperationTransitions.TryOperator(
            DocumentOperationTransitions.NeedsManualAttention,
            DocumentOperationTransitions.RetryPhysicalDelete,
            new OperatorEvidence(LiveReferenceCheckExecuted: true, LiveReferenceStoresPath: false));

        Assert.Equal(DocumentOperationTransitions.AwaitingPromotion, retry.State);
        Assert.Equal(DocumentOperationTransitions.Promoted, confirm.State);
        Assert.Equal(DocumentOperationTransitions.DeletionCommitted, delete.State);
    }

    [Theory]
    [InlineData("ForceCompleted")]
    [InlineData("CloseGroup")]
    [InlineData("Retry")]
    [InlineData("")]
    [InlineData(null)]
    public void An_unapproved_operator_action_is_rejected(string? action)
    {
        var result = DocumentOperationTransitions.TryOperator(
            DocumentOperationTransitions.NeedsManualAttention,
            action,
            new OperatorEvidence(StagedFileExists: true, StoredFinalExists: true, HashMatchesContent: true));
        Assert.False(result.Accepted);
    }

    [Fact]
    public void Operator_actions_from_another_state_are_rejected()
    {
        var result = DocumentOperationTransitions.TryOperator(
            DocumentOperationTransitions.AwaitingPromotion,
            DocumentOperationTransitions.RetryPromotion,
            new OperatorEvidence(StagedFileExists: true));
        Assert.False(result.Accepted);
    }

    [Fact]
    public void Retry_promotion_without_a_staged_or_matching_final_file_is_rejected()
    {
        var result = DocumentOperationTransitions.TryOperator(
            DocumentOperationTransitions.NeedsManualAttention,
            DocumentOperationTransitions.RetryPromotion,
            new OperatorEvidence());
        Assert.False(result.Accepted);
    }

    [Fact]
    public void Confirm_promoted_without_a_matching_final_file_is_rejected()
    {
        var result = DocumentOperationTransitions.TryOperator(
            DocumentOperationTransitions.NeedsManualAttention,
            DocumentOperationTransitions.ConfirmPromoted,
            new OperatorEvidence(StoredFinalExists: true, HashMatchesContent: false));
        Assert.False(result.Accepted);
    }

    [Fact]
    public void Retry_physical_delete_rejects_the_default_evidence()
    {
        var result = DocumentOperationTransitions.TryOperator(
            DocumentOperationTransitions.NeedsManualAttention,
            DocumentOperationTransitions.RetryPhysicalDelete,
            new OperatorEvidence());
        Assert.False(result.Accepted);
        Assert.Null(result.State);
    }

    [Fact]
    public void Retry_physical_delete_accepts_when_the_check_ran_and_no_live_reference_stores_the_path()
    {
        var result = DocumentOperationTransitions.TryOperator(
            DocumentOperationTransitions.NeedsManualAttention,
            DocumentOperationTransitions.RetryPhysicalDelete,
            new OperatorEvidence(LiveReferenceCheckExecuted: true, LiveReferenceStoresPath: false));
        Assert.Equal(DocumentOperationTransitions.DeletionCommitted, result.State);
    }

    [Fact]
    public void Retry_physical_delete_is_rejected_while_a_live_reference_stores_the_path()
    {
        var result = DocumentOperationTransitions.TryOperator(
            DocumentOperationTransitions.NeedsManualAttention,
            DocumentOperationTransitions.RetryPhysicalDelete,
            new OperatorEvidence(LiveReferenceCheckExecuted: true, LiveReferenceStoresPath: true));
        Assert.False(result.Accepted);
        Assert.Null(result.State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Whitespace_around_an_open_owner_cannot_skip_drain(bool enabled)
    {
        var subject = DocumentRecoveryGate.Decide(
            1,
            enabled,
            "  Employee  ",
            "  emp-1  ",
            [new DocumentRecoveryOwner("Employee", "emp-1")]);
        var openEntry = DocumentRecoveryGate.Decide(
            1,
            enabled,
            "Employee",
            "emp-1",
            [new DocumentRecoveryOwner("  Employee  ", "  emp-1  ")]);
        Assert.Equal(DocumentRecoveryDecision.Drain, subject);
        Assert.Equal(DocumentRecoveryDecision.Drain, openEntry);
    }

    [Fact]
    public void A_malformed_open_entry_does_not_drain_and_does_not_throw()
    {
        var open = new DocumentRecoveryOwner[]
        {
            new(null!, null!),
            new("   ", "emp-1"),
            new("employee", "emp-1"),
            new("Interview", "emp-1")
        };
        var decision = DocumentRecoveryGate.Decide(
            1,
            false,
            DocumentRecoveryGate.EmployeeOwnerKind,
            "emp-1",
            open);
        Assert.Equal(DocumentRecoveryDecision.Legacy, decision);
    }

    [Fact]
    public void Employee_a_does_not_drain_employee_b_or_the_same_department_id()
    {
        var open = new[]
        {
            new DocumentRecoveryOwner("  Employee  ", "  emp-a  ")
        };
        Assert.Equal(
            DocumentRecoveryDecision.Drain,
            DocumentRecoveryGate.Decide(1, false, "Employee", "emp-a", open));
        Assert.Equal(
            DocumentRecoveryDecision.Legacy,
            DocumentRecoveryGate.Decide(1, false, "Employee", "emp-b", open));
        Assert.Equal(
            DocumentRecoveryDecision.Journal,
            DocumentRecoveryGate.Decide(1, true, DocumentRecoveryGate.DepartmentOwnerKind, "emp-a", open));
    }

    [Fact]
    public void A_raw_jump_out_of_manual_attention_is_not_an_operator_action()
    {
        var result = DocumentOperationTransitions.TryApply(
            DocumentOperationTransitions.NeedsManualAttention,
            DocumentOperationTransitions.AwaitingPromotion,
            Evidence(lease: true));
        Assert.False(result.Accepted);
    }

    [Fact]
    public void A_group_closes_only_when_every_item_is_completed()
    {
        Assert.True(DocumentOperationTransitions.CanCloseGroup(
        [
            DocumentOperationTransitions.Completed,
            DocumentOperationTransitions.Completed
        ]));
        Assert.False(DocumentOperationTransitions.CanCloseGroup(
        [
            DocumentOperationTransitions.Completed,
            DocumentOperationTransitions.NeedsManualAttention
        ]));
        Assert.False(DocumentOperationTransitions.CanCloseGroup(
        [
            DocumentOperationTransitions.Completed,
            DocumentOperationTransitions.AwaitingPromotion
        ]));
        Assert.False(DocumentOperationTransitions.CanCloseGroup([]));
        Assert.False(DocumentOperationTransitions.CanCloseGroup(null));
    }

    private static DocumentRecoveryDecision Decide(
        int schema,
        bool enabled,
        string employeeId,
        IReadOnlyCollection<DocumentRecoveryOwner> open)
        => Decide(schema, enabled, Owner(employeeId), open);

    private static DocumentRecoveryDecision Decide(
        int schema,
        bool enabled,
        DocumentRecoveryOwner owner,
        IReadOnlyCollection<DocumentRecoveryOwner> open)
        => DocumentRecoveryGate.Decide(schema, enabled, owner.Kind, owner.Id, open);

    private static DocumentRecoveryOwner Owner(string id)
        => new(DocumentRecoveryGate.EmployeeOwnerKind, id);

    private static SameHashReuseEvidence AllSeven()
        => new(true, true, true, true, true, true, true);

    private static TransitionEvidence Evidence(
        SameHashReuseEvidence reuse = default,
        bool lease = false,
        bool published = false,
        bool ordinaryReference = false,
        bool staging = false,
        bool noPreviousPath = false,
        bool oldPathRecorded = false,
        bool deleteClear = false,
        bool rowStillStores = false,
        bool manual = false)
        => new(
            LeaseVersionMatches: lease,
            PublishedWithoutReplace: published,
            PublishedFileExists: published,
            PublishedHashMatches: published,
            ReferenceTransactionBegun: ordinaryReference,
            ReferenceLockHeld: ordinaryReference,
            ReferenceFileExists: ordinaryReference,
            ReferenceHashMatches: ordinaryReference,
            ReferenceUpdated: ordinaryReference,
            ActiveReferenceIsStaging: staging,
            OldPathRecorded: oldPathRecorded,
            NoPreviousPath: noPreviousPath,
            DeleteTargetClear: deleteClear,
            CommittedRowStillStoresPath: rowStillStores,
            ManualAttentionRequired: manual,
            Reuse: reuse);
}
