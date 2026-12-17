# TASK-RECOVERY-P2.2 review

Final status: `READY FOR ARCHITECT REVIEW`

This package does not claim architect approval.

## Git

- Code branch: `recovery-p2-2/sql-journal-processor` (local only, not pushed)
- Code commit: `a7b55f7aee28ddd27f53ca70b31c07cd81728937`
- Code parent: `c053827c7a0ffa7b550874ded2c2fe1db4f10a9d`
- `recovery-p2-1/journal-gate` remains `2be762a8f0626c5a5afd0f41e307b7aba4c270b6`
- `recovery-p2-1-1/audit-corrections` remains `c053827c7a0ffa7b550874ded2c2fe1db4f10a9d`
- `git diff --check c053827c7a0ffa7b550874ded2c2fe1db4f10a9d..a7b55f7aee28ddd27f53ca70b31c07cd81728937` is clean

## Inspection

Phase 1 already has `DocumentStorageControl`, `DocumentOperationGroup`, `DocumentOperationItem`, `DocumentOperationAlert`, and `DocumentOperationAudit` in `HR.Core/Data/Entities/DocumentRecovery.cs`, mapped by `PersonnelDbContext.ConfigureRecoveryJournal`. There is no foreign key from those tables to `Employee`, `Department`, `InterviewRecord`, or `Document`. `FeatureEnabled` is seeded false. The filtered unique index on live `Document.StoredRelativePath` is explicitly not in this schema (`PersonnelDbContext.cs` says it is phase 4). This task does not add a migration.

P2.1.1 supplies `DocumentRecoveryGate` and `DocumentOperationTransitions`, including canonical owner comparison and `LiveReferenceCheckExecuted`. No service called them. `FileStorageService.Promote` and `TryDelete` still move and delete files outside the journal. They were not reused.

## Changed files

- `HR.Core/Services/Files/DocumentJournalStore.cs`
- `HR.Core/Services/Files/EfDocumentJournalStore.cs`
- `HR.Core/Services/Files/DocumentJournalProcessor.cs`
- `HR.Core/Services/Files/JournalPath.cs`
- `HR.Core/Services/Files/RecoveryFileBoundary.cs`
- `HR.Tests/MemoryDocumentJournalStore.cs`
- `HR.Tests/DocumentJournalProcessorTests.cs`

No UI, DI registration, entity, context, migration, or `.csproj` change.

## Processor

`DocumentJournalProcessor` takes an `IDocumentJournalStore` and a clock. It does not create a `DbContext` and it is not registered in `AppComposition`.

`EfDocumentJournalStore` uses a caller-owned `PersonnelDbContext`. Construction does not connect. `InTransactionAsync` begins a transaction only when the context does not already have one, and rolls it back on any exception.

`BeginAsync` reads the control row and the open owners, then calls `DocumentRecoveryGate.Decide`.

- Schema other than `1`, or a missing control row, returns `Refused` and inserts nothing.
- The same idempotency key and the same canonical owner returns the existing group and does not insert a second one.
- The same key for a different owner conflicts.
- Flag off and no open group for this owner returns `Legacy` and inserts nothing.
- An open group for this owner returns `Drain`. Another owner can still begin.
- `Journal` inserts one open group. Item state comes only from `DocumentOperationTransitions.TryBegin`. A second open group for the same owner is rejected by the store as well.

`ClaimAsync` increments `LeaseVersion`, sets a two-minute `LeaseUntil`, and writes only when the presented `RowVersion` matches. A second worker with the same token gets `RowVersionConflict`. An unexpired lease held by someone else returns `LeaseHeld`. After expiry the next claim increments the version again.

`RenewAsync` extends `LeaseUntil` for the same owner and the same `LeaseVersion`. It does not increment `LeaseVersion`. The rowversion still changes because the row was updated. Renewal after expiry returns `LeaseExpired`.

`ApplyAsync` calls `TryApply` under the lease and the rowversion. A rejected transition does not write. `RecordUnrecoverableAsync` moves an item to `NeedsManualAttention` only when `TryApply` accepts that edge, then writes an alert and an `EnteredNeedsManualAttention` audit row in the same store transaction.

`PromoteAsync` returns `FilesystemNotImplemented` and does not change state.

## Live reference and deletion

`AuthorizeRetryPhysicalDeleteAsync` runs inside `InTransactionAsync`. It checks the rowversion and the lease, then calls `QueryLiveReferenceAsync`. `LiveReferenceCheckExecuted` is set on the result only when that query returns `Completed`. A thrown query is not caught and is not reported as a completed check. A query that returns `Completed: false` returns `QueryFailed` and leaves the item state unchanged.

The SQL implementation queries `Document` where `IsDeleted` is false, plus `PersonFile.FileAddress`, `Department.LogoPath`, and `InterviewRecord.TranscriptPath` / `AudioPath`. It returns `Completed: true` only after all four lookups return.

`OperatorEvidence` is built only after that successful query: `LiveReferenceCheckExecuted: true` and `LiveReferenceStoresPath` from the query. `TryOperator` still requires `NeedsManualAttention` and rejects the action when a live reference exists. When it accepts, the item moves to `DeletionCommitted` and an audit row is written. `RecoveryFileBoundary.Delete` is not called.

## W30 boundary

`RecoveryFileBoundary.Publish` and `Delete` throw `NotSupportedException` with the text that W30 filesystem publication and deletion are not implemented in this build. The processor does not call them. There is no attempt file, no hash of a physical file, no applock, and no exclusive delete handle. A missing file or a hash mismatch is not treated as promotion.

## Not implemented

- W30 publication and physical delete.
- Wiring `EmployeeService`, `DepartmentService`, `DocumentLinkService`, or `InterviewService`.
- Startup reconciliation and the administrator list.
- The filtered unique index on live `StoredRelativePath`. Adding it would be a new migration, which this task does not authorize.
- `LeaseVersion` on the same-hash jump inside `TryApply`. That remains the deferred P2.1 finding. The processor's claim and renew enforce lease ownership and expiry on the rows it writes.
- No automatic purge. The flag seed is unchanged.

## Build and tests

`HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset. No SQL connection, no migration, and `SqlServerFixture` was not run. The new tests use `MemoryDocumentJournalStore` only. No SQL integration test was executed, and none is claimed.

- `dotnet build -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true`: 0 warnings, 0 errors.
- `dotnet test -p:EnableWindowsTargeting=true`: 374 passed, 17 skipped, 0 failed, 391 total.

The 18 new processor tests passed. They cover schema fail-closed, a missing control row, flag off, owner isolation, idempotency, rowversion conflict, parallel claims, lease held, lease expiry, renewal, an illegal transition, the filesystem boundary, a thrown live-reference query, an incomplete query, a live reference, and authorization with no live reference.

Skipped tests, all because the SQL variables are unset:

- `RecoveryJournalSqlMigrationTests.Migrate_up_down_and_up_again_on_the_isolated_database` skips when `HR_TEST_SQL_RECOVERY` is unset.
- The other 16 skips are the `HR_TEST_SQL` fixture tests (`SqlServerFixture` returns before connecting): photo, lookup seed, leave, interview, employee form, employee file, employee department, employee delete, direct manager, department rules, two dashboard flows, auth, and three assignment tests.

## Final status

`READY FOR ARCHITECT REVIEW`
