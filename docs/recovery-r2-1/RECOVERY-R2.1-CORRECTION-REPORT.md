# TASK-RECOVERY-R2.1-CORRECTION-001

Role: Morgan, Recovery Implementation Engineer.

This revision corrects the rejected Phase 2 employee journal. It does not start Phase 3. It does not rename W31 tables, drain groups at startup, implement operator actions, change the UI, or set `FeatureEnabled`.

## Decision inputs

| Item | Value |
| --- | --- |
| Repository | https://github.com/shadowbootloader/HR |
| Branch | `recovery-r2-1/correction` |
| Source parent | `ee02e7610f7aaf8994bf4d998bf0c6f5ed6717a5` |
| Parent of that commit | `1da42bd1344c833eaa9a774fa3b05f9a078778df` |
| Implementation commit | `f594ad1334f33a884acd6b88ce92f63776f7a8a6` |
| Implementation parent | `ee02e7610f7aaf8994bf4d998bf0c6f5ed6717a5` |
| Review read, not used as parent | `abafb9a8a631eff520490a6725db38156caca35d` on `docs/recovery-r2-review-001` |
| Architecture read, not used as parent | `025d3e904967aeeb8038207f64762001f26727ad` on `di-007-8-4-6/review-package` |

The first implementation commit's parent is exactly `ee02e7610f7aaf8994bf4d998bf0c6f5ed6717a5`. This report is a later commit on the same branch. `recovery-r2/employee-create-update` and `docs/recovery-r2-review-001` were not checked out and were not updated. No pull request was opened. Nothing was merged.

## Finding counts

| Class | Count | What it means |
| --- | --- | --- |
| Blocker | 0 | B-1 is corrected in code and covered by an executed test |
| Important | 0 | I-1 through I-6 are corrected in code and covered by executed offline tests. The SQL Server execution inside I-6 was not run |
| Deferred | 6 | D-1 through D-6 from the independent review remain open. This revision does not close them |

## Build and tests

Command:

`dotnet test HR.slnx -p:EnableWindowsTargeting=true`

`HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset. No SQL Server connection was opened. No migration was applied. The build that the test run compiles succeeded. Result:

| Result | Count |
| --- | --- |
| Passed | 330 |
| Failed | 0 |
| Skipped | 18 |
| Total | 348 |

The run is Linux. NTFS and SMB behavior was not executed. Do not read a green offline run as a Windows or share test.

### SQL tests not executed

These were skipped because the isolated recovery database was not configured:

- `RecoveryR21CorrectionTests.SqlServer_claim_renew_and_fence_execute_on_the_isolated_recovery_database` — **NOT EXECUTED**. `HR_TEST_SQL_RECOVERY` is unset. The test is the authorized path: it calls `RecoverySqlGuard.EnsureIsolated` and then `EfDocumentJournalStore` claim, overlapping claim, renew, stale update, and a later claim. It does not run in this environment.
- `RecoveryJournalSqlMigrationTests.Migrate_up_down_and_up_again_on_the_isolated_database` — **NOT EXECUTED**. Same unset variable. This revision does not execute that migration.

These were skipped because `HR_TEST_SQL` is unset. They use the shared Personnel fixture and were not executed:

- `PhotoSelfAssessmentUpdateTests.Update_WithExistingSelfAssessment_AndANewPhoto_Saves`
- `LookupSeedTests.ClosedLookups_AreSeededWithStableIds`
- `LeaveFlowTests.RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister`
- `InterviewTests.SaveInterview_StoresTranscriptAndAudio_AndReadsThemBack`
- `EmployeeFormFieldFlowTests.CreateAndEdit_RoundTripPostalCodeAndPosition`
- `EmployeeFileFlowTests.Create_StoresResumeAndIdCard_ReplaceAndRemove_DoNotDuplicate`
- `EmployeeDepartmentFlowTests.ListAddSaveEditDeleteRestoreHardDelete_AndDepartmentDelete`
- `EmployeeDeleteTests.SoftDelete_HidesFromRoster_AndHardDelete_ClearsRelatedRows`
- `DirectManagerTests.DepartmentIsOptional_AndDirectManagerComesFromThatDepartment`
- `DepartmentRulesTests.Edit_SavesRolesAndSecurity_AndDelete_BlocksChildrenAndEmployees`
- `DashboardFlowTests.MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed`
- `DashboardFlowTests.DatabaseSnapshot_CountsARealHire_AndIsEmptyWithoutPeople`
- `AuthFlowTests.InitialAdmin_Login_Lockout_AndViewerCannotMutate`
- `AssignmentTests.AssignedTest_StaysPending_UntilItIsSubmitted`
- `AssignmentTests.SecondPendingAssignment_OfTheSameTest_IsRejected`
- `AssignmentTests.DeletedEmployee_DropsOutOfAssessmentLists`

`sp_getapplock`, `SYSUTCDATETIME()`, and the SQL Server lease statements were not executed. The SQL text in `EfDocumentJournalStore` and `JournalLeaseSql` is unchanged: claim still increments `LeaseVersion`, renew still does not, and item updates still match owner, version, and an unexpired lease.

## What changed

- `HR.Core/Services/Files/Journal/W30Publisher.cs`
- `HR.Core/Services/Files/Journal/DocumentJournalProcessor.cs`
- `HR.Core/Services/Files/Journal/DocumentCatalog.cs`
- `HR.Core/Services/Files/Journal/DocumentOperationVocabulary.cs`
- `HR.Core/Services/Files/Journal/EfDocumentJournalStore.cs`
- `HR.Core/Services/Files/Journal/EmployeeJournalPlanner.cs`
- `HR.Core/Services/Files/Journal/EmployeeJournalSave.cs`
- `HR.Core/Services/Data/EmployeeService.cs`
- `HR.Tests/MemoryDocumentJournalStore.cs`
- `HR.Tests/RecoveryR2EmployeeJournalTests.cs`
- `HR.Tests/RecoveryR21CorrectionTests.cs`
- `HR.Tests/HR.Tests.csproj`

`FeatureEnabled` stays false in the `DocumentStorageControl` seed. Phase 2 code does not assign true. The SQLite service tests turn the flag on only inside that test database so the journal branch can be exercised.

## Corrections

### B-1 — Same-lease sidecar partial

`W30Publisher.WriteSidecarAsync` exclusive-opens `{FinalRelativePath}.meta.json.{LeaseVersion}.partial`. A partial whose fields match the journal sidecar is reused and moved with `overwrite: false`. A partial whose fields do not match is deleted with delete-on-close on that exact path and written again at the same name. A sharing violation, or `CreateNew` failing because that same partial is still present, returns `OwnSidecarPending`. The processor does not increment `AttemptCount` and does not enter `NeedsManualAttention` for that result. Another lease's sidecar partial is not opened and is not deleted. An existing sidecar whose fields differ is still `NeedsManualAttention` and is not replaced. The data file is not deleted.

Tests:

- `Same_lease_sidecar_partial_is_reused_without_spending_the_attempt_budget`
- `Mismatched_sidecar_partial_is_replaced_and_another_lease_file_stays`
- `Locked_same_lease_sidecar_partial_does_not_enter_manual_attention`

### I-1 — Omitted PersonFile

`EmployeeJournalPlanner.PlanUpdate` journals each omitted existing `PersonFile` as one `PhysicalDelete` item in `DeletionCommitted`, with `PendingDeletePath` set to the current address. The row is not removed. The file is not unlinked and `TryDelete` is not called. `Open` stays true because the item is not `Completed`. A blank address is not a deletion. A staged address on an omitted row fails the save before commit.

Tests:

- `Omitted_person_file_is_journaled_and_not_deleted`

### I-2 — Hash mismatch during reuse

When a canonical reuse candidate exists and the hash under the reference lock does not match, `DocumentJournalProcessor` sets `NeedsManualAttention` and returns. It does not call `Publish`. A missing candidate still falls through, and matching staged bytes are published on the stored item path.

Tests:

- `Reuse_hash_mismatch_stops_without_publishing_a_second_file`
- `Missing_reuse_candidate_with_matching_staged_bytes_publishes_the_stored_path`

### I-3 — Replacement completion

A promote item with `PendingDeletePath` still stops at `DeletionCommitted`. This phase does not delete that file and does not mark the item `Completed`. `DeletionCommitted` is not a finished pass. After the primary commit, `EmployeeJournalSave` throws `SavedButDeletionPending`: the record was saved, the new reference is active, and the employee stays blocked while the delete item is open. An omission with no new reference throws `SavedButDeletePending` instead. `FeatureEnabled` stays false. The next decision for that employee is `Blocked`.

Tests:

- `Replacement_leaves_the_previous_file_in_place_until_a_later_phase` in `RecoveryR2EmployeeJournalTests`
- `Omitted_person_file_is_journaled_and_not_deleted`
- `Committed_primary_transaction_retries_the_same_final_path_and_a_later_save_does_not_apply`

### I-4 — Lease renewal

`DocumentJournalProcessor.MaintainLeaseAsync` renews when 30 seconds have elapsed, and again before a filesystem call when less than 60 seconds remain. `W30Publisher` calls that callback before the attempt write, between copy chunks, during the hash read, and before `File.Move`. Renew keeps the same `LeaseVersion`. A failed renew returns `LostLease` and the processor does not call a later item update, reference commit, attention write, or group close. The move stays `overwrite: false`. Renewal is not treated as what makes the filesystem call safe.

Tests:

- `Lease_renews_during_the_copy_without_changing_the_version`
- `Lease_renews_before_the_filesystem_call_when_less_than_a_minute_remains`
- `Failed_lease_renewal_prevents_later_state_updates`

### I-5 — Document catalog

`DocumentCatalog.Build` is used by both `EfDocumentJournalStore.ApplyDocumentAsync` and `MemoryDocumentJournalStore.TryCommitReferenceAsync`. A live `Document` row's `StoredRelativePath` is not changed. A new path gets a new row when no live row already has that path. The old row is marked `IsDeleted` only when no live `PersonFile`, department logo, or interview path still stores it. The reference hash runs after the store lock. On SQLite and SQL Server the person-file update is saved inside the open transaction before that reference query. The memory store applies the same order under its lock.

Tests:

- `Shared_document_row_is_not_retargeted_while_another_reference_remains`
- `Unshared_old_document_is_marked_deleted_without_changing_its_path`
- `Department_logo_reference_keeps_the_catalog_row_through_the_processor`
- `Reference_hash_runs_after_the_lock_and_does_not_change_rows_on_mismatch`
- `Catalog_plan_inserts_a_new_row_and_retires_an_unreferenced_old_row_in_place`
- `Department_logo_keeps_the_shared_catalog_row`

The EF SQL path, including `sp_getapplock`, was not executed.

### I-6 — Tests on the real paths

Offline tests now drive the service and the processor, not only source text:

- `Save_that_throws_before_commit_keeps_the_previous_file_and_address` calls `EmployeeService.UpdateAsync` on SQLite. `SaveChanges` throws inside the employee transaction. The previous last name, `FileAddress`, and file bytes remain, and no journal group is stored.
- `Committed_primary_transaction_retries_the_same_final_path_and_a_later_save_does_not_apply` commits through `UpdateAsync`, keeps the stored `FinalRelativePath`, republishes that path with `W30Publisher`, and shows a later `UpdateAsync` does not apply the next name while the group is open.
- `Assessment_joins_the_open_employee_transaction_and_does_not_commit_early` calls `AssessmentService.RecordSelfAssessmentAsync` on an open transaction and rolls it back with the employee. A following `EmployeeService.CreateAsync` commits the employee and the attempt together.
- `Failure_after_commit_retries_the_stored_final_path` still retries the stored path through `DocumentJournalProcessor`.
- `SqlServer_claim_renew_and_fence_execute_on_the_isolated_recovery_database` is the SQL claim, renew, and fence test. It was **NOT EXECUTED**.

The service tests use SQLite because the EF in-memory provider does not run transactions. The test context rewrites SQL Server check text to `1=1`, clears computed-column SQL, and gives `RowVersion` a default so SQLite can create the schema. That database is not SQL Server. Production SQL is unchanged.

## Deferred findings still open

| Id | Status |
| --- | --- |
| D-1 | Open. `CleanupOlderAttempts` still closes the exclusive handle and then calls `File.Delete` for an older data partial |
| D-2 | Open. `TryAppLockAsync` still returns true when the provider name does not contain `SqlServer`. That skip was not executed |
| D-3 | Open. Renewal still uses the process clock while the fence uses `SYSUTCDATETIME()` |
| D-4 | Open. Hard delete, department logo, and interview replace still use the legacy promote and delete path. They were not modified |
| D-5 | Open. A non-staged new address that matches no current row is still inserted without the reference applock |
| D-6 | Open. Startup still does not drain groups, and the UI still does not send an idempotency key |

## Unresolved limitations

- Phase 2 still cannot complete a `DeletionCommitted` item. The old file stays. The group stays open. Later saves of that employee are blocked until a later phase can finish the delete under the W30 delete protocol. `FeatureEnabled` remains false so this path is not the production save.
- SQL Server claim, renew, fencing, `sp_getapplock`, and the journal migration were not executed.
- NTFS and SMB were not executed.
- The SQLite service database is a stand-in for the transaction boundary. It does not prove SQL Server behavior.
- D-1 through D-6 remain open.
- No operator action, startup reconciliation, W31 rename, or Phase 3 work was added.
