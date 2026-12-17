# TASK-RECOVERY-P2.2-REVIEW-001

Verdict: `REJECT`

Counts: Blocker 1, Important 6, Deferred 3.

Final status: `READY FOR ARCHITECT DECISION`

This is an independent read of `recovery-p2-2/sql-journal-processor` at `a7b55f7aee28ddd27f53ca70b31c07cd81728937`, parent `c053827c7a0ffa7b550874ded2c2fe1db4f10a9d`. The review package `a15b2804a5ccd4cb03b84164e38052a77a8bf3ec` was not used as evidence of correctness. No source file was edited. No SQL Server was contacted.

## A. BeginAsync concurrency

`DocumentJournalProcessor.BeginAsync` (`DocumentJournalProcessor.cs:21-86`) is four separate store calls and is not wrapped in `InTransactionAsync`:

1. `ReadControlAsync` (`:33`)
2. `ListOpenOwnersAsync` (`:34`)
3. `FindGroupByIdempotencyAsync` (`:45`)
4. `InsertGroupAsync` (`:78`)

`EfDocumentJournalStore.InsertGroupAsync` (`EfDocumentJournalStore.cs:51-89`) repeats the check with two more statements, `AnyAsync` (`:53-55`) and `FindGroupByIdempotencyAsync` (`:59`), then `Add` and `SaveChangesAsync` (`:87-88`). There is no `BeginTransaction`, no `UPDLOCK`, no `HOLDLOCK`, no `sp_getapplock`, and no isolation-level change. EF Core's default for SQL Server is READ COMMITTED. `AnyAsync` is a plain `SELECT`. It does not lock the key range. It is not proof of uniqueness.

The database does have two unique indexes, created in `20261216222427_JournalSchema.cs`:

- `IX_DocumentOperationGroup_IdempotencyKey` unique on `IdempotencyKey` (`:180-184`)
- `UX_DocumentOperationGroup_Owner_Open` unique on `(OwnerKind, OwnerId)` where `[Open] = 1` (`:186-191`)

The same indexes are in `PersonnelDbContext.cs:812-816`. Those indexes are what stop a second committed row. The C# checks do not.

Same owner, two keys, READ COMMITTED:

- T1 and T2 both read schema 1, both see no open owner, both see no idempotency row.
- T1 `INSERT` commits.
- T2's `AnyAsync` may already have returned false. T2 `INSERT` then hits `UX_DocumentOperationGroup_Owner_Open`.
- `SaveChangesAsync` throws `DbUpdateException`. Nothing in `InsertGroupAsync` catches it. The processor does not convert it to `Drain`.
- The losing call crashes. The `DocumentOperationGroup` and its items stay tracked as `Added` (`:87`). The next `SaveChanges` on that same context tries the insert again.

Same idempotency key:

- The same interleaving hits `IX_DocumentOperationGroup_IdempotencyKey` instead.
- The loser crashes. It is not reloaded and returned as `Idempotent`.

A duplicate open group or a duplicate idempotency row does not commit while those indexes are present. The required idempotent and drain results are still not what the loser gets. There is no application handling of error 2601 or 2627.

Under READ COMMITTED SNAPSHOT the reads still do not take key-range locks. The unique index still rejects the second writer at statement execution. The crash is the same.

## B. SQL RowVersion

`RowVersion` is a real SQL Server `rowversion`. The migration declares `rowVersion: true` (`20261216222427_JournalSchema.cs:30`). The model calls `IsRowVersion()` (`PersonnelDbContext.cs:810`). That makes it an EF concurrency token. A normal tracked `UPDATE` includes `AND [RowVersion] = @original` in the `WHERE` clause.

`UpdateGroupAsync` (`EfDocumentJournalStore.cs:92-127`) also compares the tracked `RowVersion` in memory (`:103`) and then assigns `OriginalValue` (`:115`). It marks `Open` modified (`:116`) so EF emits an `UPDATE` even when `Open` did not change. A concurrent update produces `DbUpdateConcurrencyException`, which is caught and returned as `Conflict` (`:121-124`).

That catch detaches only the group (`:123`). Included `DocumentOperationItem` rows are not detached. A later query on the same context can reuse those tracked items. The in-memory compare at `:103` also uses the tracked value. If this context already tracked the group, `SingleOrDefaultAsync` does not refresh `RowVersion` from SQL. A caller who holds the database's current token can be told `Conflict` without a new read.

`InsertGroupAsync` does not set `RowVersion`. SQL generates it. The `[1]` passed by `BeginAsync` (`DocumentJournalProcessor.cs:74`) is not the value SQL stores. Tests never see that, because they use the fake.

Alert and audit inserts do not touch the group row, so they do not advance its `rowversion`. That is normal. Item state changes go through `Copy` (`EfDocumentJournalStore.cs:201-214`) and the forced group `UPDATE`, so those do advance it.

## C. Lease

`ClaimAsync` and `RenewAsync` (`DocumentJournalProcessor.cs:296-337`) run inside `UpdateGroupAsync`, so the losing writer hits the rowversion check.

- Claim: another owner whose `LeaseUntil > now` returns `LeaseHeld` (`:318-321`). Otherwise `LeaseVersion` increments and `LeaseUntil` becomes `now + 2 minutes` (`:322-327`).
- Renew: a different owner or a different `LeaseVersion` returns `LeaseHeld` (`:311-312`). `LeaseUntil <= now` returns `LeaseExpired` (`:313-314`). A successful renew does not increment `LeaseVersion` (`:315`).
- `ApplyAsync` and `RecordUnrecoverableAsync` call `LeaseMatches` (`:340-341`): same `LeaseOwner` and `LeaseUntil > now`. They do not compare `evidence.LeaseVersionMatches` to `StoredGroup.LeaseVersion`. The bit is whatever the caller passed. `RecordUnrecoverableAsync` hard-codes it to true (`:167`).
- `AuthorizeRetryPhysicalDeleteAsync` checks the lease on the snapshot (`:220-221`) and again inside the update (`:262-263`).

The clock is `DateTime.UtcNow` (`:18`), not `SYSUTCDATETIME()`. Two machines can disagree about expiry. The rowversion still lets only one of two claims that share a token commit. A fast clock can steal a lease the other process still treats as valid. The boundary is consistent: `>` means held, `<=` means expired.

`TryApply` still accepts `AwaitingPromotion -> ReferenceSwitched` without `LeaseVersionMatches` (`DocumentOperationTransitions.cs:41-42`). `ApplyAsync` does require `LeaseMatches` before that call (`DocumentJournalProcessor.cs:130-131`). The processor path is fenced by owner, expiry, and rowversion. The transition function itself is not.

## D. Transactions and audit

`InTransactionAsync` (`EfDocumentJournalStore.cs:182-198`) starts a transaction only when `CurrentTransaction` is null. Inner `SaveChangesAsync` calls enlist in that transaction. `CommitAsync` runs only if `action` does not throw. A thrown query or a thrown `SaveChanges` rolls back.

If the context already has a transaction, the method runs the action and does not commit (`:184-185`). The caller must commit. That is easy to get wrong, and it is not stated on the processor.

`BeginAsync` never starts a transaction. Its reads and its insert are separate auto-commit statements. See section A.

`RecordUnrecoverableAsync` (`:155-198`) and `AuthorizeRetryPhysicalDeleteAsync` (`:213-293`) do use `InTransactionAsync`. The state update, alert, and audit commit together when the method returns success, because a later throw rolls the transaction back.

A non-throwing failure still commits. `InTransactionAsync` commits whenever `action` returns (`:190-191`). `AuthorizeRetryPhysicalDeleteAsync` returns `InvalidTransition` or `QueryFailed` without throwing (`:232-256`). Those paths do not save, so the commit is empty. The dangerous branch is `:265-267`: if the item state no longer matches, the mutation is `Apply(current)`, which still saves and advances `rowversion`, and the method then writes an audit for `transition.State` and returns `Applied` (`:272-291`). The item was not moved. Today's other writers also change `rowversion`, so this branch is usually pre-empted by the conflict check at `EfDocumentJournalStore.cs:103`. The branch is still a false success if it runs.

Rejected mutations (`GroupMutationKind.Rejected`) do not save (`EfDocumentJournalStore.cs:111-112`). An illegal `ApplyAsync` does not change the row. That part is sound.

## E. Live-reference query

`QueryLiveReferenceAsync` (`EfDocumentJournalStore.cs:161-179`) reads:

- `Document.StoredRelativePath` where `IsDeleted` is false
- `PersonFile.FileAddress`
- `Department.LogoPath`
- `InterviewRecord.TranscriptPath` and `AudioPath`

There is no global query filter in `HR.Core` (`HasQueryFilter` is absent), so the `!IsDeleted` predicate is the only soft-delete rule. `PersonFile`, `Department`, and `InterviewRecord` have no soft-delete flag. `EmployeeSupplement.ResumeFileId` is a foreign key to `PersonFile`, not a second path. Portrait bytes are `PersonFile.FileAddress`. No other persisted path column was found.

`JournalPath.Normalize` (`JournalPath.cs:6-12`) trims, turns `\` into `/`, and strips leading and trailing slashes in memory. The LINQ predicates compare that string, and one backslash variant, to the column with `==`. EF translates `==` to SQL `=`. It does not normalize the column. A stored value with a leading slash, a trailing space, or mixed separators matches neither side. SQL Server's usual case-insensitive collation means `Employees/A` matches `employees/a` in SQL. The fake store uses `OrdinalIgnoreCase` (`MemoryDocumentJournalStore.cs:15`). Those are not the same rule, and neither test runs the LINQ.

`Document.IsDeleted == true` is treated as no reference (`:167`). The approved rule is that a committed row which still stores the path blocks deletion. A soft-deleted `Document` still stores `StoredRelativePath`. This query will say the path is free.

The query and the later group update share a transaction only when `AuthorizeRetryPhysicalDeleteAsync` called `InTransactionAsync`. The four `SELECT`s take no shared or update locks that last until the journal update. Under READ COMMITTED another transaction can insert a `PersonFile` or `Document` after the selects and before commit. There is no `sp_getapplock` and no exclusive file handle. This build does not delete the file. The state can still move to `DeletionCommitted` on a stale "no reference" answer. That is not a safe authorization for a later W30 delete.

If `QueryLiveReferenceAsync` throws, `Completed` is never returned (`:179` is after all four queries). `AuthorizeRetryPhysicalDeleteAsync` does not catch it (`:230`). `LiveReferenceCheckExecuted` is not set. If the query returns `Completed: false`, the result keeps the flag false (`:232-237`) and does not change the item. The flag is set true only at `:241-243` and `:289`, after `query.Completed` is true. That part matches the P2.1.1 rule. The query itself is not a complete live-reference check.

## F. Approved architecture

What holds:

- `DocumentRecoveryGate.Decide` still requires schema exactly `1`. `BeginAsync` passes `control?.SchemaVersion`, so a missing row is `Refuse` (`DocumentJournalProcessor.cs:35-42`). `0` and `2` are `Refuse`. Two rows with `Id = 1` cannot exist: `Id` is the primary key and `CK_DocumentStorageControl_Singleton` requires `Id = 1`.
- The processor never writes `FeatureEnabled`. The migration seed remains false.
- Open groups are loaded per owner and passed to the gate (`:34-40`). One owner's group does not drain another when the check sees committed rows. Canonical comparison is still inside the gate, on both the subject and each open entry.
- This commit adds no foreign key from the journal tables.
- Nothing deletes completed journal rows.
- `App.xaml.cs` and startup are unchanged. Reconciliation was not given a delete path.
- `RetryPhysicalDelete` is still rejected unless `LiveReferenceCheckExecuted` is true (`DocumentOperationTransitions.cs:87-89`). The processor sets that flag only after a completed query.

What does not hold yet:

- The filtered unique index on live `Document.StoredRelativePath` is not in the model. `PersonnelDbContext.cs:771` says it is phase 4 and is not created. Do not activate the feature until that index exists.
- Owner values are trimmed in `BeginAsync` (`:69-70`) before insert. The SQL duplicate check (`EfDocumentJournalStore.cs:54`) is exact, not canonical. Two stored spellings that differ only by spaces would both be open, and the unique index would not see them as one key. This processor trims before insert, so its own rows match. A row written by anything else would not.

## G. Tests

`DocumentJournalProcessorTests.cs` and `MemoryDocumentJournalStore.cs` never construct `EfDocumentJournalStore` and never open a connection. Every passing processor test is a test of the fake.

What the fake proves:

- Schema `2`, a null control, and flag off (`DocumentJournalProcessorTests.cs:8-42`).
- A second owner can begin, and a padded repeat of the first owner drains (`:44-54`). That is one call after the first has already finished. It is not a race.
- Same-key retry and a cross-owner key conflict (`:56-74`), again sequential.
- A second claim with the old token conflicts, two parallel claims produce one winner, an unexpired lease blocks, expiry allows a new claim, renew keeps `LeaseVersion` (`:76-147`). The parallel test serializes on `SemaphoreSlim` (`MemoryDocumentJournalStore.cs:10`). It does not generate `WHERE [RowVersion] = @p`.
- An illegal promote does not change the fake row (`:149-164`).
- `PromoteAsync` returns `FilesystemNotImplemented` and `RecoveryFileBoundary` throws (`:166-176`).
- A thrown query, a query with `Completed: false`, a live path, and no live path (`:178-215`). The live path is a `HashSet` (`MemoryDocumentJournalStore.cs:15`), not `Document`, `PersonFile`, `Department`, or `InterviewRecord`.

What no test proves:

- Two overlapping `BeginAsync` calls.
- A unique-index violation turned into `Idempotent` or `Drain`.
- EF's `UPDATE ... WHERE RowVersion`.
- Rollback of a saved state together with an alert. The throw test fails before the update (`DocumentJournalProcessorTests.cs:178-188`).
- LINQ translation, `IsDeleted`, slash forms, or a reference inserted after the read.

`MemoryDocumentJournalStore.InTransactionAsync` (`:107-128`) restores a list copy. That is not SQL rollback.

## Required correction

Catch the idempotency and open-owner unique violations in `InsertGroupAsync`. Detach the failed `Added` graph. Reread the winning row. Return `IdempotencyExists` or `DuplicateOpenOwner`. Do not leave `BeginAsync` as check-then-insert without a transaction and without a handler for the indexes that actually enforce it.

Before any delete is authorized for real:

- Treat a `Document` row that still stores the path as a reference, including `IsDeleted = 1`, or record a new approved exception.
- Hold a lock or a restrictive isolation level across the reference read and the journal update, and still require the W30 applock and exclusive handle before `File.Delete`.
- Compare a normalized form that the query cannot miss on the stored column.

## Confirmation

No source file, migration, or code branch was modified. `recovery-p2-2/sql-journal-processor` was not pushed. No SQL Server was accessed. `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` stayed unset. `SqlServerFixture` was not run.

## Verdict

`REJECT`

## Final status

`READY FOR ARCHITECT DECISION`
