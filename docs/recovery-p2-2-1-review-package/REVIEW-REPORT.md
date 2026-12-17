# TASK-RECOVERY-P2.2.1 review

Final status: `READY FOR INDEPENDENT RE-REVIEW`

This package does not claim architect approval.

## Git

- Code branch: `recovery-p2-2-1/processor-hardening` (local only, not pushed)
- Code commit: `f5d514e62de3ca150b553e0dea7fa8475c4deff6`
- Code parent: `a7b55f7aee28ddd27f53ca70b31c07cd81728937`
- `recovery-p2-2/sql-journal-processor` remains `a7b55f7aee28ddd27f53ca70b31c07cd81728937`
- `recovery-p2-1-1/audit-corrections` remains `c053827c7a0ffa7b550874ded2c2fe1db4f10a9d`
- `recovery-p2-1/journal-gate` remains `2be762a8f0626c5a5afd0f41e307b7aba4c270b6`
- `git diff --check a7b55f7aee28ddd27f53ca70b31c07cd81728937..f5d514e62de3ca150b553e0dea7fa8475c4deff6` is clean

## Changed files

- `HR.Core/Services/Files/DocumentJournalProcessor.cs`
- `HR.Core/Services/Files/DocumentJournalStore.cs`
- `HR.Core/Services/Files/EfDocumentJournalStore.cs`
- `HR.Core/Services/Files/JournalPath.cs`
- `HR.Core/Services/Files/JournalUniqueConflict.cs`
- `HR.Tests/DocumentJournalProcessorTests.cs`
- `HR.Tests/MemoryDocumentJournalStore.cs`
- `HR.Tests/SqlExceptionFactory.cs`

No migration, entity, context, DI, or UI change. `FeatureEnabled` is still seeded false and this commit does not write it.

## Corrections

### Blocker — live-reference query

`QueryLiveReferenceAsync` no longer ignores `Document.IsDeleted`. The SQL reads `StoredRelativePath` from every `Document` row, plus `PersonFile.FileAddress`, `Department.LogoPath`, and both interview paths. Normalization of whitespace, slash direction, and case is done in SQL with `LTRIM`/`RTRIM`, `REPLACE`, `TRIM`, and `LOWER` on the column and on the parameter. A blank, em dash, absolute, or `..` path is not a match. An empty or invalid requested path throws, so it is not reported as "no references".

`JournalPath.Canon` and `JournalPath.Same` are the offline equivalent used by the fake store. The SQL text is not executed by these tests. Equivalence of that SQL to `JournalPath.Same` still needs an isolated SQL Server test.

A completed query is not deletion authority. `AuthorizeRetryPhysicalDeleteAsync` does not change the item, does not write an audit row, and does not call `RecoveryFileBoundary`. It returns `FilesystemNotImplemented` with `LiveReferenceCheckExecuted` true only after the query returns `Completed`. A thrown query propagates. A query that returns `Completed: false` returns `QueryFailed` and leaves the flag false.

### Important — unique-index race

`InsertGroupAsync` no longer pretends `AnyAsync` is the uniqueness proof. On `DbUpdateException` it detaches every Added journal group, item, alert, and audit. `JournalUniqueConflict` accepts only SQL Server numbers 2601 and 2627, and only when the message names `IX_DocumentOperationGroup_IdempotencyKey` or `UX_DocumentOperationGroup_Owner_Open`. It then rereads the winning row and returns `IdempotencyExists` or `DuplicateOpenOwner`. Any other database error is rethrown after the detach.

The offline concurrency tests serialize on the fake store's mutex. They show one open group and one idempotent retry. They do not insert two SQL sessions and they do not prove the unique-index handler. The classifier test builds a real `SqlException` and checks the number and the index name. The detach-and-reread path is not executed against SQL Server.

### Important — rowversion tracking

Before a tracked read or update, `EfDocumentJournalStore` detaches any local group with that id and its items. After `DbUpdateConcurrencyException` it detaches that graph again and any journal rows still marked Added. The caller's original token is compared with the value loaded after that detach. This code does not assign a `rowversion`. The processor passes an empty array on insert. The fake store allocates its own token. SQL Server generates the real one. A fresh token after reload is not verified on SQL Server.

### Important — lease

`ApplyAsync`, `RecordUnrecoverableAsync`, and `AuthorizeRetryPhysicalDeleteAsync` compare `LeaseOwner`, `LeaseUntil`, and `LeaseVersion` with the stored row. `LeaseVersionMatches` passed by a caller is overwritten or ignored. `RecordUnrecoverableAsync` sets that bit only after the stored version matches. Lease time comes from `IDocumentJournalStore.GetUtcNowAsync`. The SQL implementation reads `SYSUTCDATETIME()`. The fake store returns an injected clock. Expiry is still `LeaseUntil <= now`. Tests cover a stale version, expiry, a different owner, parallel claims on the fake, and renewal.

### Important — false success

The branch that saved an unchanged group and then wrote an audit for a transition that did not happen is gone. `AuthorizeRetryPhysicalDeleteAsync` does not update the group and does not write an audit. Tests assert the item state is unchanged and that no `RetryPhysicalDelete` audit exists. A stale lease version does not write an unrecoverable audit either.

If the context already has a transaction, `InTransactionAsync` does not start or commit one. The caller owns that commit. If it does not, this type starts a transaction and commits it only when the delegate returns without throwing. A thrown query or `SaveChanges` rolls back.

### Important — reference race and W30

The report above states the locking limit in the store interface and on the SQL method. A normal transaction around those selects does not stop another transaction from inserting a reference. Physical deletion stays unavailable. `RecoveryFileBoundary.Publish` and `Delete` still throw. No applock and no exclusive file handle were added.

### Schema

The filtered unique index on live `Document.StoredRelativePath` is still absent. It remains a deployment blocker. `FeatureEnabled` stays off. No foreign key, purge, or startup deletion was added.

## Build and tests

`HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset. No SQL connection, no migration, and `SqlServerFixture` was not run.

- `dotnet build -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true`: 0 warnings, 0 errors.
- `dotnet test -p:EnableWindowsTargeting=true`: 387 passed, 17 skipped, 0 failed, 404 total.

Skipped tests, all because the SQL variables are unset:

- `RecoveryJournalSqlMigrationTests.Migrate_up_down_and_up_again_on_the_isolated_database` skips when `HR_TEST_SQL_RECOVERY` is unset.
- The other 16 skips are the `HR_TEST_SQL` fixture tests. `SqlServerFixture` returns before connecting.

## Not verified on SQL Server

- Two sessions racing `BeginAsync` and the unique-index handler detaching the failed graph.
- The generated `UPDATE ... WHERE RowVersion` and a reload after that conflict.
- `SYSUTCDATETIME()` versus the injected clock.
- Translation and results of the live-reference SQL, including a soft-deleted `Document`, slash forms, and a reference inserted after the read.
- Rollback of a journal update together with an alert under a real transaction.
- Caller-owned transaction commit behavior.

## Deferred

- W30 publication, applock, and exclusive delete handle.
- The filtered unique index on live `StoredRelativePath`.
- Wiring employee, department, and interview saves.
- Startup reconciliation and purge.

## Final status

`READY FOR INDEPENDENT RE-REVIEW`
