# TASK-RECOVERY-R2-001 — Employee Create/Update Journal Integration

Phase 2 only. The feature flag stays off. No pull request was opened and no branch was merged.

## Source

| Item | Value |
| --- | --- |
| Repository | https://github.com/shadowbootloader/HR |
| Branch | `recovery-r2/employee-create-update` |
| Required parent | `1da42bd1344c833eaa9a774fa3b05f9a078778df` |
| Official architecture | `docs/di-007-8-4/` at `025d3e904967aeeb8038207f64762001f26727ad` on `di-007-8-4-6/review-package` |
| Not used as parent | `e555785870f868bd2813c6bfed9967c63f32b41a`, `05c5d01f61ec5a54f084da8ac4afc2d3dc836707` |

The implementation commit's parent is the R1 schema commit above. R1 branches were not modified:

- `recovery-r1/journal-schema-migration-corrected`
- `recovery-r1/journal-schema-migration`
- `docs/recovery-r1-review-001`

Approved table names only: `DocumentStorageControl`, `DocumentOperationGroup`, `DocumentOperationItem`, `DocumentOperationAlert`, `DocumentOperationAudit`. No `DocumentRecoveryAlert` or `DocumentRecoveryAudit`. No schema or migration change.

## What Phase 2 does

`DocumentStorageControl.FeatureEnabled` remains `false` in the Phase 1 seed. This phase does not write `true`, does not add startup migration, and does not call `EnsureCreated` or `Database.Migrate`.

`EmployeeService.CreateAsync` and `UpdateAsync` read the control row and any open employee group:

| Schema version | Flag | Open group for this employee | Result |
| --- | --- | --- | --- |
| 1 or row absent | off | no | Today's `SyncEmployeeAsync` path, including its promote and delete calls |
| any supported read | off or on | yes | Legacy promote and delete are not called. One processor pass drains the open group. The new save throws and is not committed |
| not 1 | any | any | `DocumentStorageSchema.RequireSupportedVersion` throws. Legacy delete is not used |
| 1 | on | no | Journal path below |

Department logo, interview files, hard delete, the UI, and W31 are unchanged.

### Transaction

Journal create and update keep the existing `PersonnelDbContext` transaction and call `AssessmentService.RecordSelfAssessmentAsync` only while `Database.CurrentTransaction` is set. The journal group and items are inserted in that same transaction, before `CommitAsync`. `FinalRelativePath` is `employees/{employeeId:N}/{itemId:N}{extension}` on the promote item in that commit.

`DocumentLinkService.SyncEmployeeAsync` returns without `Promote` or `TryDelete` when the decision is journal or blocked. A new `PersonFile` is not inserted with a `_staging/` address. The row is inserted in the reference transaction, with `FileAddress` equal to the stored final path. A replacement leaves the existing `FileAddress` unchanged until that same reference transaction.

One `DocumentJournalProcessor` pass runs only after the primary commit. If a promote item has not reached `ReferenceSwitched`, `DeletionCommitted`, or `Completed`, the method throws `InvalidOperationException` with the text that the record was saved and the new file is not active.

### State transitions used

| Situation | Transition | File work |
| --- | --- | --- |
| Primary commit of a new or replacement upload | insert `AwaitingPromotion`, final path already stored | none |
| No live same-hash document, staged bytes match | `AwaitingPromotion` to `Promoted` after W30 | attempt file, no-overwrite rename |
| Reference transaction, hash matches under the path lock | `Promoted` to `ReferenceSwitched` | no byte change |
| Same-hash reuse, candidate hash matches under the lock | `AwaitingPromotion` to `ReferenceSwitched` in that transaction | no second `Document`, final path becomes the verified existing path |
| New file, no previous path | `ReferenceSwitched` to `Completed`, then `Open = false` when every item is `Completed` | staged file is left on disk |
| Replacement | `ReferenceSwitched` to `DeletionCommitted` | previous file is not deleted. Group stays `Open` |
| Hash mismatch, missing bytes, or 8 failed attempts | `NeedsManualAttention`, plus `DocumentOperationAlert` and `DocumentOperationAudit` (`EnteredNeedsManualAttention`) | existing final bytes are not replaced |

`LeaseVersion` increments only on claim. Renewal by the same owner and version extends `LeaseUntil` by two minutes and does not change the version. Item updates are fenced with `LeaseOwner`, `LeaseVersion`, and `LeaseUntil > SYSUTCDATETIME()`. A stale version updates zero rows. The processor renews when less than 60 seconds remain before a filesystem step.

### W30 publication

For item `ItemId` and the lease version captured at claim, the attempt file is `{directory of FinalRelativePath}/{ItemId:N}.{LeaseVersion}.partial`. The publisher:

- hashes an existing final file and does not write when the hash matches
- stops at `NeedsManualAttention` when the hash differs, and does not replace those bytes
- writes the attempt with `FileMode.CreateNew`, `Flush(flushToDisk: true)`, and a re-read hash
- publishes with `File.Move(attempt, final, overwrite: false)`
- writes the sidecar the same way and does not call `MoveMeta`
- does not call `File.Copy` onto `FinalRelativePath`
- deletes only this lease's mismatched attempt file, or an unlocked `.partial` whose version is strictly older

`PendingDeletePath`, the staged source, and the final file are not deleted in this phase.

## Changed files

- `HR.Core/Services/Data/EmployeeService.cs`
- `HR.Core/Services/Files/DocumentLinkService.cs`
- `HR.Core/Services/Files/Journal/DocumentJournalProcessor.cs`
- `HR.Core/Services/Files/Journal/DocumentOperationVocabulary.cs`
- `HR.Core/Services/Files/Journal/EfDocumentJournalStore.cs`
- `HR.Core/Services/Files/Journal/EmployeeJournalGate.cs`
- `HR.Core/Services/Files/Journal/EmployeeJournalPlanner.cs`
- `HR.Core/Services/Files/Journal/EmployeeJournalSave.cs`
- `HR.Core/Services/Files/Journal/IDocumentJournalStore.cs`
- `HR.Core/Services/Files/Journal/JournalLeaseSql.cs`
- `HR.Core/Services/Files/Journal/JournalPaths.cs`
- `HR.Core/Services/Files/Journal/W30Publisher.cs`
- `HR.Tests/MemoryDocumentJournalStore.cs`
- `HR.Tests/RecoveryR2EmployeeJournalTests.cs`
- `docs/recovery-r2/RECOVERY-R2-IMPLEMENTATION-REPORT.md`

## Build

`dotnet build HR.slnx -p:EnableWindowsTargeting=true`

Result: succeeded. 0 warnings, 0 errors. Projects: `HR.Core`, `HR.Tests`, `HR` (`net10.0-windows`).

## Tests

`dotnet test HR.Tests/HR.Tests.csproj -p:EnableWindowsTargeting=true`

| Result | Count |
| --- | --- |
| Passed | 311 |
| Failed | 0 |
| Skipped | 18 |
| Total | 329 |

`HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset. No SQL Server test passed. All 18 skips are SQL tests that did not run.

Skipped because `HR_TEST_SQL` is unset (16):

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

Skipped because `HR_TEST_SQL_RECOVERY` is unset (2):

- `RecoveryJournalSqlMigrationTests.Migrate_up_down_and_up_again_on_the_isolated_database`
- `RecoveryR2EmployeeJournalTests.SqlServer_lease_fence_is_not_executed_when_the_recovery_database_is_unset`

The new offline tests cover the required failure paths: pre-commit preservation, retry of the stored final path, a second save rejected while a group is open, a committed address that does not start with `_staging/`, lease fencing, renewal, a stale attempt that cannot replace a newer final file, same-directory no-overwrite publication, the employee/assessment ordering around commit, and the journal guard on `SyncEmployeeAsync`. Filesystem tests use directories under the temp path whose names start with `hr-r2-`, and they delete only those directories.

## Limitations

- SQL Server claim, renewal, fenced item updates, and `sp_getapplock` were not executed. The in-memory store applies the same lease predicate, and `EfDocumentJournalStore` contains the fenced SQL. That is not a passing SQL Server run.
- W30 was exercised on a Linux temp directory. NTFS atomicity, SMB, and Windows sharing violations were not executed.
- Physical deletion of `PendingDeletePath` and of the staged file is not in this phase. A replacement therefore stops at `DeletionCommitted` with the group left `Open`. The new reference is active, so the save returns. The next save of that employee is rejected until a later phase completes the delete. A new file with no previous path can reach `Completed`.
- While the flag is on, an update that simply omits a `PersonFile` keeps that row and its file. Removal is not journaled as a physical delete here.
- Same-hash reuse is implemented for an employee promote item. The Phase 4 filtered unique index on `Document.StoredRelativePath` was not added.
- The UI does not send an idempotency key. The service generates one per call unless `EmployeeService.JournalIdempotencyKey` is set.
- Create and update now query the journal tables. If the Phase 1 migration has not been applied, those saves fail closed instead of using the legacy file path. This phase does not apply the migration.
- `sp_getapplock` runs only when the EF provider is SQL Server. The hash is still checked before the reference columns are written.

## Out of scope

Phase 3 and later: department logo, the live-path unique index, hard delete, interview files, startup reconciliation, the administrator alert list, operator actions other than the audit row written when an item enters `NeedsManualAttention`, and the W31 rename. No production database was opened. No live SQL was run. No pull request was created.
