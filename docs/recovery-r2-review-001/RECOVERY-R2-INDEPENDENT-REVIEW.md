# TASK-RECOVERY-R2-REVIEW-001 — Independent review

Role: independent reviewer. Read-only. This revision is Phase 2 only. Phase 3 and later are not approved.

## Decision

**REJECT**

The employee journal path keeps the primary transaction, refuses legacy promote and delete while a group is open, and publishes with a same-directory attempt file and `File.Move(..., overwrite: false)`. Those parts match the architecture. This revision is not accepted. A transient failure while writing the sidecar leaves a same-lease partial that later passes cannot replace. Those passes consume the attempt budget and stop in `NeedsManualAttention`, with no operator recovery in this phase, so the employee stays locked. Several required invariants are not what the tests exercise.

| Class | Count |
| --- | --- |
| Blocker | 1 |
| Important | 6 |
| Deferred | 6 |

## Scope and method

| Item | Value |
| --- | --- |
| Repository | https://github.com/shadowbootloader/HR |
| Implementation | `ee02e7610f7aaf8994bf4d998bf0c6f5ed6717a5` |
| Parent | `1da42bd1344c833eaa9a774fa3b05f9a078778df` |
| Official source baseline | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` (ancestor of the implementation; not the review parent) |
| Architecture | `025d3e904967aeeb8038207f64762001f26727ad` on `di-007-8-4-6/review-package`, under `docs/di-007-8-4/` |
| Implementation report | `docs/recovery-r2/RECOVERY-R2-IMPLEMENTATION-REPORT.md` (evidence, not authority) |
| Diff reviewed | `1da42bd..ee02e761` (15 files). Department, interview, hard delete, UI, W31, and startup were not in the diff |

`HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset. No build, no test run, no SQL connection, no migration, and no source change other than this report. Conclusions about tests come from reading the test source. The SQL Server lease, `sp_getapplock`, and NTFS/SMB behavior were not executed.

No unpushed DI implementation commit was present in this workspace. Nothing DI-related was moved or edited. `recovery-r2/employee-create-update` was not checked out and was not updated. At review time it still pointed at `ee02e7610f7aaf8994bf4d998bf0c6f5ed6717a5`.

## Judgment of the points called out in the implementation report

These were checked against `W30-SAFE-PUBLICATION-PROTOCOL.md`, `W30-W31-FINAL-CLOSURE-ADDENDUM.md`, `DOCUMENT-OPERATION-STATE-MACHINE.md`, `FINAL-RECOVERY-ARCHITECTURE.md`, and `IMPLEMENTATION-PHASES.md`. Documentation in Morgan's report is not acceptance.

1. **A replacement stops at `DeletionCommitted` and the next save is rejected.** The refusal to delete the previous file, and the refusal to set `Open` false while that item is not `Completed`, match the state machine and "no physical deletion in this phase." Returning success from that save does not. The group then has no completion path inside Phase 2. Finding I-3.

2. **While the flag is on, dropping a `PersonFile` keeps the row and the file.** Preserving the bytes is safe. The claim that a later phase will delete them is not true: no `PhysicalDelete` item is written, so there is nothing for a later phase to finish. The rest of the update still commits. Finding I-1.

3. **Create and update read the journal tables and fail closed when the Phase 1 migration is absent.** Accepted. `EmployeeJournalGate.DecideAsync` queries `DocumentStorageControl` and `DocumentOperationGroup` before `SyncEmployeeAsync`, and before either transaction (`EmployeeService.CreateAsync` at the gate, `UpdateAsync` at the gate). A missing table throws out of the gate. There is no catch that continues into `SyncEmployeeLegacyAsync`. Treating "invalid object name" as permission to run today's promote and delete would weaken the guard, because the same failure mode covers permission and availability errors. A present control row whose `SchemaVersion` is not 1 throws from `DocumentStorageSchema.RequireSupportedVersion` before the legacy branch. Flag off with schema version 1 and no open group still uses today's path, which is the Phase 2 rule before the W31 rename.

4. **`W30Publisher` deletes a mismatched attempt file and older unlocked `.partial` files.** Accepted as W30 cleanup, not as a violation of "no physical deletion in this phase." `DeleteOwnAttempt` opens only the current `{ItemId:N}.{LeaseVersion}.partial` with `FileOptions.DeleteOnClose`. `CleanupOlderAttempts` enumerates `{ItemId:N}.*.partial` and deletes only a name whose parsed version is strictly less than the caller's lease, and only after `FileShare.None` succeeds. `FinalRelativePath`, `StagedRelativePath`, and `PendingDeletePath` are not delete targets. `File.Copy` is not used. The close-then-delete gap on an older partial is Deferred D-1.

5. **`EfDocumentJournalStore` uses `sp_getapplock`.** The SQL Server text matches the protocol: exclusive mode, `@LockOwner = N'Transaction'`, timeout 10000 ms, accept codes 0 and 1, resource from `JournalPaths.LockResource`. It runs after `BeginTransactionAsync` and before the hash callback and the column writes (`TryCommitReferenceAsync`). That does not weaken the SQL fence. It was not executed. Providers whose name does not contain `SqlServer` skip the lock and return success. Deferred D-2.

## What holds

These were checked in the implementation, not taken from the report.

- **Flag default.** `DocumentStorageControl` is seeded with `FeatureEnabled = false`. Phase 2 does not assign `true`, does not call `Database.Migrate`, and does not call `EnsureCreated`. `App.xaml.cs` is outside the diff.
- **One employee transaction.** `CommitCreateAsync` and `CommitUpdateAsync` call `BeginTransactionAsync`, save the employee and any journal group, call `AssessmentService.RecordSelfAssessmentAsync` only when `CurrentTransaction` is set, and then `CommitAsync`. `AssessmentService` (around the `ownsTransaction` check) does not commit when `CurrentTransaction` is already set. A throw before `CommitAsync` disposes the transaction and rolls it back. The processor is started only from `EmployeeJournalSave.RunAsync` after that delegate returns.
- **Journal insert is in that commit.** `FinalRelativePath` is `employees/{employeeId:N}/{itemId:N}{extension}` after `JournalPaths.TryCanonicalize`, stored on the item before `SaveChanges`. A later pass reads that stored value. It does not call `FileStorageService.Promote` or `Guid.NewGuid` for a new destination.
- **No staged address on a new `PersonFile`.** `PlanCreate` removes staged rows from `employee.PersonFiles` before the insert. The reference transaction inserts the row with the canonical final path (`EfDocumentJournalStore.TryCommitReferenceAsync`, `InsertPersonFile` branch) after `RejectStagedAddress`.
- **Replacement keeps the old address through the primary commit.** `PlanUpdate` does not put the staged address on the existing `PersonFile`. `UpdateAsync` does not call `ReplaceChildren` for `PersonFiles` on the journal path. `FileAddress` changes in the reference transaction after the hash callback.
- **Open group blocks legacy.** `EmployeeJournalGate.Decide` returns `Blocked` when an open employee group exists, before it looks at the flag. Create and update then drain once and throw `OpenGroupMessage` without calling `SyncEmployeeAsync`. `SyncEmployeeAsync` returns before `SyncEmployeeLegacyAsync` unless the decision is `Legacy`.
- **W30 data-file publish.** The attempt name is `{directory of FinalRelativePath}/{ItemId:N}.{LeaseVersion}.partial`. Bytes are written with `FileMode.CreateNew`, `Flush(true)`, and a re-read SHA-256 before `File.Move(attempt, final, overwrite: false)`. An existing final file is hashed. A match is not rewritten. A mismatch returns `NeedsManualAttention` and does not replace the bytes. A same-lease data partial is reused or replaced only after `FileShare.None` on that exact name (`PrepareAttempt`). A cross-device `IOException` while the final name is absent returns a retryable failure and does not copy onto the final name.
- **Canonical paths.** `JournalPaths.TryCanonicalize` folds ASCII `A-Z` to `a-z`, requires `[a-z0-9/_.-]`, and rejects an empty segment, `.`, `..`, a trailing dot, a drive or UNC form, and the listed device names. `FileStorageService.CombineSafe` still rejects `..` before a rooted combine. The applock resource is `hr-file:` plus the canonical string, or `hr-file#` plus SHA-256 hex when that would exceed 255 characters.
- **Lease SQL text.** Claim increments `LeaseVersion` and matches `RowVersion` plus an empty or expired lease. Renew extends `LeaseUntil` and does not assign `LeaseVersion`. Item updates and group close match `LeaseOwner`, `LeaseVersion`, and `LeaseUntil > SYSUTCDATETIME()`. A stale in-memory update therefore matches zero rows if that SQL is what runs. The reference-column writes sit in the same transaction as that fenced item update, and a lost lease rolls the transaction back.
- **Stale publication of the data file.** A stale caller writes only its own `{ItemId}.{oldVersion}.partial`. Cleanup deletes a strictly older version. `overwrite: false` prevents replacing a final name that already exists. A lost lease then fails the SQL update. This is what the code does. The test named for this race does not run two processors (finding I-6).
- **Out of scope files were not changed.** Department logo, interview replace, hard delete, XAML, and the W31 rename are absent from the diff.

## Findings

### B-1 — Blocker. Same-lease sidecar partial is not recovered and can lock the employee

- **File and method.** `W30Publisher.WriteSidecar`. The attempt budget is applied in `DocumentJournalProcessor.FailAttemptAsync`, called from `PublishAsync` when publication returns `RetryableFailure`.
- **Location.** `HR.Core/Services/Files/Journal/W30Publisher.cs`, `WriteSidecar`, the `FileMode.CreateNew` block and the following catch. `HR.Core/Services/Files/Journal/DocumentJournalProcessor.cs`, `PublishAsync` and `FailAttemptAsync`. State `NeedsManualAttention` then takes the early return in `AdvancePromoteAsync`.
- **Scenario.** The data file is already at `FinalRelativePath` and its hash matches. The sidecar `{FinalRelativePath}.meta.json.{LeaseVersion}.partial` has been created, and `File.Move` onto `{FinalRelativePath}.meta.json` has not succeeded (crash after the flush, or an `IOException` such as a sharing violation). The sidecar itself is still absent. The same claim still holds, so `LeaseVersion` is unchanged. The next pass takes the existing-final branch and calls `WriteSidecar` again. `FileMode.CreateNew` throws because that partial name exists. The `File.Exists(sidecar)` filter does not match, and the method returns `RetryableFailure`. `PrepareAttempt` already implements exclusive-open, reuse, and delete-on-close for the data attempt. The sidecar path does not. Each pass adds one to `AttemptCount`. At 8 the item becomes `NeedsManualAttention` with an alert and an audit row. `AdvancePromoteAsync` then returns without trying the sidecar again. `Open` stays true. `RetryPromotion` is not implemented in this phase. Every later save of that employee is `Blocked`.
- **Impact.** Window W30j is mandatory and is specified as automatic recovery: a missing sidecar is written with a no-overwrite move, and readers may recompute the hash from the data file. This path does the opposite for the same lease. The previous `PersonFile` stays in place when the reference transaction never commits, which preserves the old bytes, and the new file never becomes the active reference. After the budget is spent, Phase 2 has no supported way to leave `NeedsManualAttention` or to clear `Open`. A new lease would have used a new sidecar partial name, but the budget is not per lease, and renewal at the item boundary can keep the same version alive across retries (finding I-4).
- **Minimum safe correction.** Apply the same-lease attempt rules to `{FinalRelativePath}.meta.json.{LeaseVersion}.partial`: exclusive-open that exact name, reuse it when it matches the journal sidecar, otherwise delete-on-close that handle only and write the same name with `CreateNew`, then `File.Move(..., overwrite: false)`. Do not increment `AttemptCount` for `CreateNew` failing on this lease's own sidecar partial. Do not enter `NeedsManualAttention` for that case. Do not delete any other version's file and do not replace an existing sidecar whose fields differ.

### I-1 — Important. An omitted `PersonFile` is dropped on the floor

- **File and method.** `EmployeeJournalPlanner.PlanUpdate`, then `EmployeeService.ApplyJournalPersonFiles`. The UI builds the incoming set in `PersonFileChildMapper.AddIfAny`.
- **Location.** `HR.Core/Services/Files/Journal/EmployeeJournalPlanner.cs`, `PlanUpdate`, the comment and `return Finish(...)` that passes an empty removal list. `HR.Core/Services/Data/EmployeeService.cs`, `ApplyJournalPersonFiles`. `HR/Services/Data/Mapping/PersonFileChildMapper.cs`, `AddIfAny` (blank and "—" add no row).
- **Scenario.** The flag is on. An update loads the current photo (or resume, card, or certificate file) and the incoming employee simply does not contain that `PersonFile`, which is what the mapper does when the profile path is cleared. `PlanUpdate` never creates a `PhysicalDelete` item and always passes an empty `RemovePersonFileIds`. `UpdateAsync` does not replace the `PersonFiles` collection. The employee row and the other children commit. The omitted row and its file remain. No journal row records the omission.
- **Impact.** The comment says a later phase will delete the file. A later phase has no item, no `PendingDeletePath`, and no open group for this omission, so it will not. The save returns the employee as a normal success. Today's `RetireMissing` records the dropped path; the architecture's update mapping says that records pending deletion and does not delete before commit. Keeping the bytes is the safe half of that rule. Silently committing the rest of the form is not.
- **Minimum safe correction.** On the journal path, an existing `PersonFile` that the incoming save does not keep must either fail the save before commit, or insert one `PhysicalDelete` item in `DeletionCommitted` in the same primary transaction, with `PendingDeletePath` set to the current address, without unlinking the file and without calling `TryDelete`. Do not set `Open` false while that item is short of `Completed`.

### I-2 — Important. A same-hash candidate whose bytes differ is published anyway

- **File and method.** `DocumentJournalProcessor.TryReuseAsync` and `CommitStoredPathAsync`, fall-through in `AdvancePromoteAsync`.
- **Location.** `HR.Core/Services/Files/Journal/DocumentJournalProcessor.cs`. `TryReuseAsync` returns `Continue` when the candidate file is absent. `CommitStoredPathAsync` returns `Continue` for `ReferenceCommitStatus.HashRejected` when `reusePath` is set. `AdvancePromoteAsync` then calls `PublishAsync` because the item is still `AwaitingPromotion`.
- **Scenario.** `FindReusablePathAsync` finds a live `Document` for this employee whose stored SHA-256 equals `ContentHash`. Under the reference lock, the file at that path hashes differently (or the reuse commit returns `HashRejected`). The reuse transaction rolls back, which is right. The processor then writes `{owner}/{ItemId:N}{ext}` and can switch the active reference to that new path.
- **Impact.** The protocol's miss rule is narrower. A missing candidate with staged bytes that still match is published on the item path. A candidate whose hash differs, or staged bytes that do not match, becomes `NeedsManualAttention` and is not published (`W30-SAFE-PUBLICATION-PROTOCOL.md`, same-hash reuse; `FINAL-RECOVERY-ARCHITECTURE.md` step 5). This path does not overwrite or delete the mismatched candidate. It does ignore the stop, publishes a second file, and can move the active reference without an alert.
- **Minimum safe correction.** When a canonical candidate exists and the locked hash does not match, set `NeedsManualAttention` in the following short transaction and return. Do not call `Publish`. Keep the absent-candidate plus matching-staged-bytes path on the stored item path.

### I-3 — Important. A successful replacement returns success and then blocks the employee

- **File and method.** `DocumentJournalProcessor.FinishAfterReferenceAsync` and `PassAsync`. `DocumentOperationState.ReferenceIsActive`. `EmployeeJournalSave.RunAsync`.
- **Location.** `HR.Core/Services/Files/Journal/DocumentJournalProcessor.cs`, `FinishAfterReferenceAsync` (state becomes `DeletionCommitted` when `PendingDeletePath` is set; no delete follows). `PassAsync` sets `FilesActive` from `ReferenceIsActive`. `HR.Core/Services/Files/Journal/DocumentOperationVocabulary.cs`, `ReferenceIsActive` includes `DeletionCommitted`. `HR.Core/Services/Files/Journal/EmployeeJournalSave.cs`, `RunAsync` throws only when `FilesActive` is false.
- **Scenario.** Flag on. Update replaces a resume or photo. The primary commit stores the new final path and leaves the old `FileAddress`. Publication and the reference transaction succeed. The item stops at `DeletionCommitted` because this phase never unlinks `PendingDeletePath`. `Open` stays true. `FilesActive` is true, so `UpdateAsync` returns the employee. The next create or update for that employee hits the open-group gate, drains once, and throws. The drain cannot reach `Completed`.
- **Impact.** Leaving the group open, and not deleting the old file, is the safe reading of the state machine together with "no physical deletion." The architecture also says the in-request pass throws after the primary commit when it stops short of `Completed`, and that the message says the record was saved and the new file is not active. This code reports a finished save while the new file is active and every later save is rejected until a phase that does not exist here. `FeatureEnabled` must not be turned on for real updates on this revision. The test `Replacement_leaves_the_previous_file_in_place_until_a_later_phase` locks the stuck state in as the expected result. That does not make it the approved end state.
- **Minimum safe correction.** Do not mark the item `Completed` while `PendingDeletePath` still names a file, and do not delete that file in this phase. Do not treat `DeletionCommitted` as a finished pass: after the primary commit, fail the request with an explicit statement that the record was saved, the new reference is active, and this employee stays blocked while the delete item is open. Keep `FeatureEnabled` false until a later phase can complete that item under the W30 delete protocol.

### I-4 — Important. The lease is not renewed across the publication call

- **File and method.** `DocumentJournalProcessor.EnsureLeaseAsync`, called from `PassAsync`. `W30Publisher.Publish` and `WriteAttempt` do not renew.
- **Location.** `HR.Core/Services/Files/Journal/DocumentJournalProcessor.cs`, `PassAsync` (renew only before each item and before close) and `EnsureLeaseAsync` (renew only when `Until - utcNow` is under 60 seconds). `Publish` is synchronous. `HR.Core/Services/Files/Journal/W30Publisher.cs`, `WriteAttempt` copies the staged file on that call.
- **Scenario.** A claim sets a two-minute lease. The single promote item starts with more than 60 seconds left, so no renew runs. `WriteAttempt` then copies and flushes a file for longer than the time left (a large document, or a slow UNC root, which `FileStorageService.Load` already allows). `LeaseUntil` passes. Another save observes the open group, drains, and `ClaimAsync` increments `LeaseVersion`. The first worker finishes the disk call and its fenced SQL update matches zero rows.
- **Impact.** Disk safety still comes from the attempt-file name and `overwrite: false`, not from the lease. The architecture's renewal rule is stronger: renew every 30 seconds while the group is held, and again before a filesystem call when less than 60 seconds remain, including a copy that runs longer than two minutes, without changing `LeaseVersion`. A one-file save never renews during the only filesystem call. The first caller can lose the group in the middle of a correct publish and surface "the new file is not active" even when the winner is completing that same path.
- **Minimum safe correction.** Renew on a 30-second cadence for the whole pass, including during the copy, and renew immediately before the attempt write and before `File.Move` when less than 60 seconds remain. Renewal must keep the same `LeaseVersion`. A failed renew must stop further SQL updates. Do not treat the lease check as what makes the move safe.

### I-5 — Important. The reference transaction retargets a live `Document` row

- **File and method.** `EfDocumentJournalStore.ApplyDocumentAsync`. The offline stand-in is `MemoryDocumentJournalStore.TryCommitReferenceAsync`.
- **Location.** `HR.Core/Services/Files/Journal/EfDocumentJournalStore.cs`, `ApplyDocumentAsync`, the branch that loads the live row by `PendingDeletePath` and assigns `StoredRelativePath`, `Sha256`, and `SizeBytes`. `HR.Tests/MemoryDocumentJournalStore.cs`, `TryCommitReferenceAsync`, which `Documents.Add`s a new row whenever `ReuseExistingDocument` is false and does not update or retire an existing row.
- **Scenario.** A replacement's reference transaction finds the live `Document` whose `StoredRelativePath` is the old path and changes that row to the new canonical path. It does not insert a row for the new path and does not mark the old path `IsDeleted`. If two `PersonFile` rows share that old path, the other row still stores it, and the only live catalog row no longer does.
- **Impact.** Step 5 adds a `Document` when no live row has the path being stored. Two `PersonFile` rows are allowed to share a path, and reuse must not create a second live `Document` for a path it keeps. Moving the shared row onto the new path drops the catalog entry for the person file that still names the old path. The old bytes are not deleted in this phase. The offline processor tests never see this branch: the memory store inserts a different row, and `Replacement_leaves_the_previous_file_in_place_until_a_later_phase` does not assert `Document` state.
- **Minimum safe correction.** In the reference transaction, after the applock and the matching hash: insert a `Document` at the new path when no live row already has that path; leave a shared old row in place when any other live reference still stores the old path; set `IsDeleted` on the old row only when no live reference still stores it. Do not change `StoredRelativePath` of a row that another live reference still needs. Make the test double follow that transaction, or the tests do not cover production.

### I-6 — Important. The required tests do not prove the invariants they name

- **File and method.** `RecoveryR2EmployeeJournalTests`. The SQL stand-in is `MemoryDocumentJournalStore`.
- **Location.** `HR.Tests/RecoveryR2EmployeeJournalTests.cs`.
  - `Failure_before_commit_preserves_the_previous_file_and_reference` calls `EmployeeJournalSave.RunAsync` with a lambda that throws. The file it reads was written by the test, and the "reference" it asserts is a local constant. `EmployeeService`, `PersonFile`, and `AssessmentService` are not involved.
  - `Second_save_of_the_same_employee_rolls_back_and_keeps_both_files` throws from a local `if` on `EmployeeJournalGate.Decide`. It does not call `UpdateAsync`, does not start a transaction, and does not hit `UX_DocumentOperationGroup_Owner_Open`.
  - `Employee_and_assessment_stay_inside_the_primary_transaction_and_the_processor_runs_after_commit` appends the expected order itself, then searches `EmployeeService.cs` for method names. It does not construct `AssessmentService`.
  - `Lease_sql_fences_updates_and_renewal_does_not_change_the_version` asserts substrings of `JournalLeaseSql` and of the EF source file. `SqlServer_lease_fence_is_not_executed_when_the_recovery_database_is_unset` skips when the variable is unset and throws if it is set, so it cannot pass by executing SQL.
  - `Stale_worker_cannot_publish_over_a_newer_attempt` calls `W30Publisher.Publish` twice, sequentially, with different bytes. The second call sees an existing final file and returns before a rename. There is no second processor, no lease, and no SQL fence.
  - `Stale_worker_lease_update_matches_zero_rows` and `Lease_renewal_keeps_the_current_worker_and_the_same_version` use `MemoryDocumentJournalStore` only.
- **Scenario.** The memory store hashes before its lock (`TryCommitReferenceAsync` awaits `hashMatches`, then enters the lock). Production hashes after `sp_getapplock` (`EfDocumentJournalStore.TryCommitReferenceAsync`). The memory store always inserts a new `Document` and does not retarget one (finding I-5). No test covers a same-lease sidecar partial (finding B-1), a candidate hash mismatch (finding I-2), an omitted `PersonFile` (finding I-1), two overlapping claims, renewal during `WriteAttempt`, or `sp_getapplock` blocking a second reference writer.
- **Impact.** A green offline run is compatible with every finding in this review. The pre-commit, post-commit, second-save, assessment-transaction, and stale-worker requirements are not demonstrated. The production fence can still be correct as SQL text (see "What holds") and remain unproven.
- **Minimum safe correction.** Drive `CommitCreateAsync` / `CommitUpdateAsync` through a context whose `CommitAsync` or `SaveChangesAsync` throws, and assert the previous `FileAddress` and file bytes. After a committed item, fail the publisher once and assert the retry uses the same `FinalRelativePath`. Run the second save through `UpdateAsync` (or the real gate plus the unique index) and assert the incoming business change is absent. Join a real `AssessmentService` on an open transaction and assert it does not commit early. For the fence, execute the claim, renew, and item-update statements against `HR_TEST_SQL_RECOVERY` only, including two overlapping claims and a stale version updating zero rows. Add a same-lease sidecar partial that already exists, and a reuse candidate whose bytes do not match, and assert no new final file is published in the mismatch case.

## Deferred

| Id | Item | Why it is not a Phase 2 defect |
| --- | --- | --- |
| D-1 | `CleanupOlderAttempts` closes the exclusive handle and then calls `File.Delete`. | The target is an older `{ItemId}.{version}.partial` only. A sharing violation on the open leaves the file. The gap can race with a writer that opens after the close. It is not a delete of `FinalRelativePath`. Hold delete-on-close on that same handle when this cleanup is next touched. |
| D-2 | `TryAppLockAsync` returns true when the provider name does not contain `SqlServer`. | The application provider is SQL Server, and that branch matches the protocol. The skip was not executed. Do not treat the memory store as a substitute for the lock. |
| D-3 | `EnsureLeaseAsync` uses the process clock, while the fence uses `SYSUTCDATETIME()`. | A skew can renew too late or too early. The SQL predicate still rejects an expired lease. Renewal during the copy (I-4) is the part that is in scope now. |
| D-4 | Hard delete, department logo, and interview replace still call today's promote and delete. | They are outside the diff, and Phase 2 was not allowed to change them. Turning `FeatureEnabled` on while those paths remain legacy can still delete a file a journal group names. The flag stays off until those phases exist. This review does not approve that enablement. |
| D-5 | A non-staged `FileAddress` that matches no current row is inserted in the primary commit without `TryCanonicalize` or the reference applock. | `PlanUpdate` puts that row in `InsertPersonFiles`. The mapper sends either `_staging/...` or an existing path, and an existing path matches `SamePath`. A hand-set absolute path would be stored as the committed reference. Reject any new address that is not a staged upload and not an already stored canonical path for this employee. |
| D-6 | Startup does not drain groups, and the UI does not send an idempotency key. | Phase 7 and the click key are later. A crashed group is drained only when a later save finds it open and then rejects that save. That recovery path is real and is not a startup processor. |

## Phase boundary

Not approved, and not started by this revision: department logo, the filtered unique index on `Document.StoredRelativePath`, hard delete, interview files, startup reconciliation, the administrator alert list, `RetryPromotion`, `ConfirmPromoted`, `RetryPhysicalDelete`, and the W31 rename. The audit row written when an item enters `NeedsManualAttention` is present. That does not add the three operator actions.

`FeatureEnabled` remains false in the seed. This review is not permission to set it. Setting it on this revision exposes B-1 and I-1 through I-5, and leaves hard delete on the legacy path (D-4).

## Recommendation

**REJECT** this revision as the completed Phase 2 implementation.

Keep the primary transaction, the open-group refusal of the legacy path, the precommitted `FinalRelativePath`, the data-file attempt and no-overwrite rename, and the fenced SQL text. Correct B-1 before any further phase. Correct I-1 through I-6 before `FeatureEnabled` may be set and before Phase 3 is reviewed. Do not approve Phase 3 or later from this report.
