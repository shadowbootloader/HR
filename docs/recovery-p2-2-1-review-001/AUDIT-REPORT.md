# TASK-RECOVERY-P2.2.1-REVIEW-001

Verdict: `APPROVE WITH CONDITIONS`

Original Blocker: `RESOLVED`

Original Important findings: 5 `RESOLVED`, 1 `PARTIALLY RESOLVED`

New findings: Blocker 0, Important 1, Deferred 3

Final status: `READY FOR CHIEF ARCHITECT DECISION`

This is an independent read of `recovery-p2-2-1/processor-hardening` at `f5d514e62de3ca150b553e0dea7fa8475c4deff6`, parent `a7b55f7aee28ddd27f53ca70b31c07cd81728937`. The previous audit is `e4776b87ae224dfd0814579e0fa911fbd8fdcb3f`. The implementation report and its test totals were not treated as evidence. No source file was edited. No SQL Server was contacted.

The condition on this verdict: before `FeatureEnabled` may be set true, `BeginAsync` must apply the same owner check to an `IdempotencyExists` result that it already applies to a pre-insert read. See new finding N1.

## A. Original Blocker — live-reference query

Status: `RESOLVED`

`EfDocumentJournalStore.QueryLiveReferenceAsync` (`EfDocumentJournalStore.cs:184-211`) no longer uses LINQ and no longer filters `IsDeleted`. The statement is raw SQL through `Database.SqlQuery<int>`. EF Core sends that text to SQL Server. It does not client-evaluate `Trim`, `Replace`, or `ToLower`. There is no `HasQueryFilter` anywhere in `HR.Core`, so the raw read is the whole `Document` table, including `IsDeleted = 1`.

The union (`:194-202`) matches the mapped tables and columns:

- `[Document].[StoredRelativePath]`, `nvarchar(500)` NOT NULL (`PersonnelDbContextModelSnapshot.cs:912-915`, table `:925`)
- `[PersonFile].[FileAddress]`, `nvarchar(500)` NOT NULL (`:2249-2252`, table `:2271`)
- `[Department].[LogoPath]`, `nvarchar(500)` NULL (`:798-800`, table `:834`)
- `[InterviewRecord].[TranscriptPath]` and `[AudioPath]`, both `nvarchar(500)` NULL (`:2068-2088`, table `:2095`)

Those types are union-compatible. `COUNT(*) > 0` (`:210`) is a match. A soft-deleted `Document` that still stores the path is a match. An active `Document`, a `PersonFile`, a logo, a transcript, and an audio path are the same kind of match.

Both sides are normalized in SQL (`:204-208`): `REPLACE` of `\` (`NCHAR(92)`) with `/`, then `LTRIM`/`RTRIM`, then `TRIM(N'/' FROM ...)`, then `LOWER`. The request parameter is `{relativePath}`, so EF parameterizes it. A null stored path becomes `''` and fails the `NOT IN (N'', N'—')` predicate. `..` and `:` on the stored value also fail the predicate (`:207-208`). An empty, blank, em-dash, absolute, or `..` request never reaches SQL: `JournalPath.Canon` returns null (`JournalPath.cs:12-19`) and the method throws (`EfDocumentJournalStore.cs:186-187`). A throw does not return `Completed: false` or `StoresPath: false`.

`JournalPath.Canon` (`:10-20`) and `JournalPath.Same` (`:23-29`) are the in-memory rules. `Same` uses `OrdinalIgnoreCase`. The SQL uses `LOWER`, which follows the database collation, and `LTRIM`/`RTRIM`, which strip only U+0020. That gap is deferred finding D1. It does not re-open the blocker: ordinary spaces, slash direction, and ASCII case are expressed on the stored column, and the result is not deletion authority.

`AuthorizeRetryPhysicalDeleteAsync` (`DocumentJournalProcessor.cs:215-256`) still runs under `InTransactionAsync`. That transaction is READ COMMITTED unless the caller changed the isolation level (`EfDocumentJournalStore.cs:13-14`). The selects take no `HOLDLOCK`, `UPDLOCK`, or key-range lock. The method then returns `FilesystemNotImplemented` (`:247-255`). It does not call `TryOperator`, does not write the group, and does not write an audit. `LiveReferenceCheckExecuted` is set only after `query.Completed` is true (`:233-240` versus `:247-254`). `RecoveryFileBoundary.Delete` still throws (`RecoveryFileBoundary.cs:15-16`) and is not called.

This SQL was not executed. Resolution is from the statement text and the processor control flow.

## B. Original Important — BeginAsync concurrency

Status: `PARTIALLY RESOLVED`

`InsertGroupAsync` (`EfDocumentJournalStore.cs:58-111`) no longer calls `AnyAsync`. On `DbUpdateException` it detaches every Added `DocumentOperationGroup`, `DocumentOperationItem`, `DocumentOperationAlert`, and `DocumentOperationAudit` (`:91`, `:247-255`). `JournalUniqueConflict.TryClassify` (`JournalUniqueConflict.cs:21-41`) accepts only `SqlException.Number` 2601 or 2627, then requires the message to contain `IX_DocumentOperationGroup_IdempotencyKey` or `UX_DocumentOperationGroup_Owner_Open`. Those are the names in `20261216222427_JournalSchema.cs:180-191`. A 2601/2627 whose message names neither index is rethrown (`EfDocumentJournalStore.cs:92-93`). Any other `DbUpdateException` is rethrown after the detach.

The idempotency winner is reread with `AsNoTracking` (`:96`). The open-owner winner is reread with `AsNoTracking` on `Open && OwnerKind && OwnerId` (`:100-104`). A different owner does not match that predicate. The failed insert is not left `Added`.

Edge cases that remain:

- If the winning open group is closed before the reread, `SingleOrDefaultAsync` returns null and the status is still `DuplicateOpenOwner` with a null value (`:105-107`). `BeginAsync` maps every `DuplicateOpenOwner` to `Drain` (`DocumentJournalProcessor.cs:77-78`), including that null. No second row is inserted. The next begin can proceed once it no longer sees an open group. Deferred as D2.
- If the idempotency reread returns null, `BeginAsync` does not return `Idempotent`. `written.Value == null` falls through to `Refused` (`:79-82`).
- A unique violation is severity 14. With `XACT_ABORT` off, which is the EF default, it does not doom a caller-owned transaction. The reread can run. `InsertGroupAsync` does not commit that transaction. If the reread throws because the transaction was doomed, the exception leaves the catch after the detach. This was not executed on SQL Server.
- `BeginAsync` is still four separate calls (`:31-76`) and is not one transaction. The unique indexes are the backstop. That part of the original finding is addressed.

What is not addressed is owner isolation on the new path. The pre-insert read rejects the same key for another owner (`:44-48`, `SameOwner` at `:321-323`). The unique-index path does not:

```79:80:HR.Core/Services/Files/DocumentJournalProcessor.cs
        if (written.Status == StoredWriteStatus.IdempotencyExists && written.Value != null)
            return JournalCommandResult.FromGroup(JournalCommandStatus.Idempotent, decision, written.Value);
```

Two concurrent begins can both observe no row, then one insert commits and the other hits `IX_DocumentOperationGroup_IdempotencyKey`. The loser is told `Idempotent` and is given the winner's group id even when the owner or kind differs. That is new finding N1. The fake never reaches this line for a cross-owner key: its mutex makes the second call see the first row at `:43-48`.

## C. Original Important — RowVersion and EF tracking

Status: `RESOLVED`

`RowVersion` is still a SQL Server `rowversion`, `IsRowVersion()`, required, and an EF concurrency token (`PersonnelDbContext.cs:810`; snapshot `:1057-1061`). `BeginAsync` now passes an empty array (`DocumentJournalProcessor.cs:73`). `InsertGroupAsync` does not assign `RowVersion` (`EfDocumentJournalStore.cs:60-83`). SQL Server generates it. The fake store allocates its own token when the array is empty (`MemoryDocumentJournalStore.cs` insert path). That token is not a SQL `rowversion`.

`FindGroupAsync` and `UpdateGroupAsync` call `DetachTrackedGroup` before the read (`EfDocumentJournalStore.cs:51`, `:119`, `:238-245`). The detach covers the local group and every local item with that `GroupId`. A tracking read therefore cannot answer from a stale tracked token. The in-memory compare (`:125-126`) uses the value loaded after that detach. `OriginalValue` is set to the caller's token (`:137`), which is the concurrency predicate, not a manufactured database value.

On `DbUpdateConcurrencyException` the store detaches that group and its items, then detaches Added journal alerts and audits (`:143-147`). The result is `Conflict` with a null snapshot. A fresh token is available only from a later `FindGroupAsync`, which detaches again and queries. The conflict result itself does not carry the new token.

Not executed on SQL Server: the generated `UPDATE ... WHERE [RowVersion] = @original`, refresh of the store-generated value after insert, and a reload after the concurrency exception.

## D. Original Important — lease enforcement

Status: `RESOLVED`

| Operation | Owner | Until | Version | RowVersion |
|---|---|---|---|---|
| Claim (`:86-91`, `:280-290`) | blocks a different owner while `LeaseUntil > now` | sets `now + 2 minutes` | increments | store compare, then `UPDATE` |
| Renew (`:93-99`, `:272-278`) | must match | `<= now` is `LeaseExpired` | must match; success does not increment | store compare |
| Apply (`:116-140`, `:303-309`) | must match | `<= now` is expired | must match the argument | store compare |
| RecordUnrecoverable (`:161-164`, `:168`) | must match | same | must match before the evidence bit is set | store compare |
| AuthorizeRetryPhysicalDelete (`:217-224`, `:312-318`) | must match | same | must match | compared to the detached reload; no write |

`ApplyAsync` overwrites `LeaseVersionMatches` to true only after `LeaseProblem` returns null (`:129-134`). A caller bit is not proof. `RecordUnrecoverableAsync` builds `LeaseVersionMatches: true` only on that same path (`:163-168`). It no longer hard-codes the bit before the check.

The clock is `IDocumentJournalStore.GetUtcNowAsync`. The SQL implementation is `SELECT SYSUTCDATETIME() AS [Value]` (`EfDocumentJournalStore.cs:213-216`), then `DateTime.SpecifyKind(..., Utc)`. `SpecifyKind` does not move the instant. When the call sits inside `InTransactionAsync`, the command enlists in the open transaction. `SYSUTCDATETIME()` is not a table read and is not frozen by READ COMMITTED. This statement was not executed. A mapping failure from `datetime2` to `DateTime` would throw and would not expire or grant a lease.

Two claims that share a token cannot both commit if the `rowversion` predicate works. The loser gets `DbUpdateConcurrencyException` and `RowVersionConflict` (`:143-147`, processor `:296-297`). The fake serializes those claims. It does not prove the SQL predicate.

`TryApply` can still accept the same-hash jump without the lease bit (`DocumentOperationTransitions.cs`, unchanged). `ApplyAsync` checks the stored lease before calling it (`DocumentJournalProcessor.cs:129-135`).

## E. Original Important — transaction and audit consistency

Status: `RESOLVED`

`FinishItemWrite` returns `Applied` only when the write status is `Ok` and the reloaded item state equals the requested state (`DocumentJournalProcessor.cs:349-358`). `RecordUnrecoverableAsync` writes the alert and the audit only after the update is `Ok` and the item state is `NeedsManualAttention` (`:178-198`). A lease miss returns `LeaseHeld` with no alert and no audit (`:163-164`, `:179`).

The old `GroupMutation.Apply(current)` branch in `AuthorizeRetryPhysicalDeleteAsync` is gone. That method does not save and does not audit (`:244-255`). `InTransactionAsync` commits only when it started the transaction and the delegate returns (`EfDocumentJournalStore.cs:219-234`). A throw rolls that transaction back. A non-throwing failure that saved nothing commits an empty transaction.

If `CurrentTransaction` is already set, the store does not commit or roll back (`:221-222`). The caller owns that transaction. A unique violation or a concurrency conflict inside it does not commit the caller's work. A returned `Applied` from `RecordUnrecoverableAsync` means the store's `SaveChanges` calls succeeded inside the caller's transaction. It does not mean the caller has committed. The store states that (`:11-12`).

A rollback of a store-owned transaction does not reload the change tracker. After a throw past a successful `SaveChanges`, the tracked group can still show the rolled-back values. The exception leaves the processor, so the caller does not receive `Applied`. Reusing that context is deferred finding D3. No path found returns `Applied` for a transition that was not accepted.

## F. Original Important — path query and deletion boundary

Status: `RESOLVED`

The store comment (`EfDocumentJournalStore.cs:13-14`) and the processor comment (`DocumentJournalProcessor.cs:244-245`) say a transaction around the selects does not stop another transaction from inserting a reference. The code does not take a restrictive lock. It does not describe the race as solved.

`RecoveryFileBoundary.Publish` and `Delete` still throw `NotSupportedException` (`RecoveryFileBoundary.cs:12-16`). `PromoteAsync` still returns `FilesystemNotImplemented` without a write (`DocumentJournalProcessor.cs:101-114`). No `File.Delete`, `sp_getapplock`, or exclusive handle was added. Physical deletion is unavailable. A clear query is not turned into a successful delete.

## G. Regression and architecture

What still holds, unchanged by this commit's file list:

- Schema other than 1, and a missing control row, still refuse. `BeginAsync` passes `control?.SchemaVersion` (`DocumentJournalProcessor.cs:31-40`). The gate file was not in the diff.
- `FeatureEnabled` is not written. The seed is still false (`PersonnelDbContextModelSnapshot.cs:1170-1192`).
- Open-group decisions still go through `DocumentRecoveryGate`. One owner's committed group does not drain another. P2.1.1 canonical comparison was not edited.
- `TryOperator` still accepts `RetryPhysicalDelete` only when `LiveReferenceCheckExecuted` is true and `LiveReferenceStoresPath` is false (`DocumentOperationTransitions.cs:87-90`). The processor no longer calls `TryOperator` for that action, so the evidence rule is not a path to `DeletionCommitted` in this build.
- No foreign key was added. No purge was added. Startup reconciliation was not given a delete path. No migration was added.
- The filtered unique index on live `Document.StoredRelativePath` is still absent. It remains a prerequisite before activation.
- W30 was not implemented.

## H. Test quality

Every test in `DocumentJournalProcessorTests.cs` uses `MemoryDocumentJournalStore`. None construct `EfDocumentJournalStore`. None open a connection. `SqlExceptionFactory` builds a `SqlException` by reflection. That is a real exception object. It is not a SQL Server round trip.

| Test | Behavior | Deterministic | Store | Proves | Does not prove |
|---|---|---|---|---|---|
| `Schema_other_than_1_refuses_and_does_not_insert` `:10` | schema 2 refuses | yes | fake | gate still refuses | SQL control row |
| `A_missing_control_row_refuses` `:21` | null control refuses | yes | fake | missing row is refuse | SQL |
| `Flag_off_stays_on_the_legacy_path` `:30` | flag off is legacy and inserts nothing | yes | fake | `FeatureEnabled` false stays off the journal path | SQL seed |
| `An_open_group_for_one_employee_does_not_block_another` `:39` | other owner proceeds; padded same owner drains | yes | fake | owner isolation after a commit | a race |
| `The_same_idempotency_key_returns_the_original_group` `:53` | sequential retry | yes | fake | pre-read idempotency | unique-index handler |
| `A_reused_idempotency_key_for_another_owner_conflicts` `:65` | sequential cross-owner key | yes | fake | pre-read `IdempotencyConflict` | N1; the second call never reaches `InsertGroupAsync` |
| `A_second_claim_with_the_same_rowversion_conflicts` `:75` | stale token | yes | fake | fake token compare | `WHERE [RowVersion]` |
| `Parallel_claims_allow_only_one_winner` `:87` | two claims, one applied | yes | fake mutex | one winner under serialization | two SQL sessions |
| `An_unexpired_lease_blocks_the_other_worker` `:98` | other owner blocked | yes | fake | owner check | `SYSUTCDATETIME` |
| `An_expired_lease_can_be_claimed_and_increments_the_version` `:107` | injected clock past 2 minutes | yes | fake clock | expiry and version increment | server clock |
| `Renewal_keeps_the_lease_version` `:122` | renew | yes | fake | version stable, token changes | SQL |
| `Renewal_after_expiry_is_rejected` `:133` | expired renew | yes | fake clock | `LeaseExpired` | SQL |
| `An_illegal_transition_does_not_change_the_item` `:147` | promote evidence missing; caller lease bit false | yes | fake | processor sets the bit itself and still rejects a bad transition | SQL |
| `Promotion_is_not_implemented_and_does_not_change_state` `:167` | promote and boundary | yes | fake | both boundary methods throw | a file call from the processor |
| `A_failed_live_reference_query_does_not_authorize_deletion` `:180` | query throws | yes | fake | state unchanged, exception escapes | SQL failure |
| `An_incomplete_live_reference_query_does_not_set_the_evidence` `:192` | `Completed: false` | yes | fake | `QueryFailed`, flag false, state unchanged | the EF method, which never returns `Completed: false` |
| `A_live_reference_rejects_physical_delete_after_the_query` `:205` | path present | yes | fake | `FilesystemNotImplemented`, flag true, no new audit | a table read |
| `No_live_reference_authorizes_the_state_and_does_not_delete_a_file` `:221` | no path | yes | fake | state stays `NeedsManualAttention`; the name says "authorizes" and the assertion does the opposite | SQL or a file delete |
| `A_stale_lease_version_does_not_apply_a_transition` `:237` | version 0 with a true caller bit | yes | fake | `LeaseHeld`, no audit | SQL |
| `A_stale_lease_version_does_not_write_an_unrecoverable_audit` `:256` | version 0 | yes | fake | no alert, no audit | SQL rollback |
| `Fake_serialized_same_owner_begins_leave_one_open_group` `:268` | two begins, one owner | yes | fake mutex | one open group | error 2601/2627 |
| `Fake_serialized_same_key_begins_return_the_same_group` `:281` | two begins, one key | yes | fake mutex | one applied, one idempotent, same id | N1 and the unique index |
| `A_stored_reference_blocks_the_same_path_including_a_soft_deleted_document` `:300` | six sources, slash, case, spaces, `IsDeleted` | yes | fake | `JournalPath.Same` matches; `IsDeleted` is not a filter | which SQL table is read; the `source` argument is stored and never consulted |
| `An_invalid_stored_path_does_not_count_as_a_reference` `:315` | em dash, blank, drive letter, `..` | yes | fake | `Canon` rejects those | the SQL `CHARINDEX` predicates |
| `Unique_index_errors_classify_by_number_and_index_name` `:333` | 2601 plus idempotency name; 2627 plus owner name | yes | reflected `SqlException` | number and name classification | `DbUpdateException` wrapping, detach, or a reread |

`MemoryDocumentJournalStore.InTransactionAsync` copies lists and restores them on throw. That is not a SQL transaction.

## New findings

### N1 — IMPORTANT

`DocumentJournalProcessor.BeginAsync` (`DocumentJournalProcessor.cs:79-80`)

An `IdempotencyExists` result is returned as `Idempotent` with the winner's group and no `SameOwner` check. The sequential path at `:46-47` has that check. A concurrent same-key begin for another owner or kind is reported as a replay of the caller's own group. The unique index still prevents a second row. `FeatureEnabled` is false, so this path does not run until the feature is turned on. It has to be fixed before that.

### D1 — DEFERRED

`EfDocumentJournalStore.cs:204-208` and `JournalPath.cs:15-29`

`LTRIM`/`RTRIM` do not strip tab, newline, or other non-U+0020 whitespace. `LOWER` is not `OrdinalIgnoreCase`. The tests exercise `JournalPath.Same`, not this SQL. A stored path that differs only by a tab can be missed. That miss cannot authorize deletion in this build.

### D2 — DEFERRED

`EfDocumentJournalStore.cs:100-107` and `DocumentJournalProcessor.cs:77-78`

A null open-owner reread is still `DuplicateOpenOwner`, and the processor still returns `Drain`. No duplicate group is created.

### D3 — DEFERRED

`EfDocumentJournalStore.cs:219-235`

Rolling back a store-owned transaction does not detach or reload the change tracker. The caller receives the exception rather than `Applied`. The next use of the same context can save state the database no longer has.

## Original deferred items

These remain deferred and were not regressed:

- W30 applock and exclusive file handle.
- Filtered unique index on live `Document.StoredRelativePath` before activation.
- Isolated SQL proof of the unique-index race, the `rowversion` update, `SYSUTCDATETIME()`, the live-reference statement, and rollback of a group plus an alert.

## SQL Server behaviors not verified

- Execution of the live-reference `UNION` and `TRIM`/`LOWER` predicates, including a soft-deleted `Document` and a reference inserted after the read.
- `TRIM (characters FROM string)` on the target engine. The syntax is SQL Server 2017 (compatibility level 140) or newer.
- Two sessions racing `BeginAsync`, including the cross-owner key in N1.
- Detach of the failed `Added` graph and the reread inside a caller-owned transaction.
- `UPDATE ... WHERE [RowVersion] = @original` and the token returned after insert.
- `SYSUTCDATETIME()` through `SqlQuery<DateTime>`.

## Confirmation

No source file was modified. `recovery-p2-2-1/processor-hardening` was not committed to, not pushed, and remains `f5d514e62de3ca150b553e0dea7fa8475c4deff6`. `recovery-p2-2/sql-journal-processor` remains `a7b55f7aee28ddd27f53ca70b31c07cd81728937`. `recovery-p2-1-1/audit-corrections` remains `c053827c7a0ffa7b550874ded2c2fe1db4f10a9d`. `recovery-p2-1/journal-gate` remains `2be762a8f0626c5a5afd0f41e307b7aba4c270b6`. No SQL Server was accessed. `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` stayed unset. `SqlServerFixture` was not run.

## Verdict

`APPROVE WITH CONDITIONS`

## Final status

`READY FOR CHIEF ARCHITECT DECISION`
