# SQL integration validation readiness

Final status: `READY FOR CHIEF ARCHITECT DECISION`

This document is a plan. It does not report a SQL Server run. No source file was edited. No build, test, migration, or SQL connection was performed for this task.

Baseline inspected: `recovery-p2-2-2/idempotency-isolation` at `32d4fe0554e4ed1d13d1c0bef02c0f9ef9316e7a`, parent `f5d514e62de3ca150b553e0dea7fa8475c4deff6`.

`FeatureEnabled` stays false in the seed. Physical deletion stays unavailable. W30 is not implemented here.

## 1. Verification matrix

Every row below is unexecuted. "Fake evidence" names an existing offline test. It is not SQL evidence. "Proposed test" does not exist yet.

| ID | Scenario | Setup | Expected result | Code under test | Fake evidence (not SQL) | Proposed SQL test | Isolation |
|---|---|---|---|---|---|---|---|
| A1 | Same idempotency key, two sessions | Two `PersonnelDbContext` instances. Both call `InsertGroupAsync` for one key and one owner. | One `Ok`. The other `DbUpdateException` whose inner `SqlException.Number` is 2601 and whose message names `IX_DocumentOperationGroup_IdempotencyKey`. Store returns `IdempotencyExists` and the winner. One committed group. | `EfDocumentJournalStore.cs:84-97`, `JournalUniqueConflict.cs:21-34`, index `20261216222427_JournalSchema.cs:180-184` | `IdempotencyRaceStore` forces the status (`DocumentJournalProcessorTests.cs:484-493`). `Unique_index_errors_classify_by_number_and_index_name` builds a `SqlException` in process (`:383-392`). | `Sql_same_idempotency_key_two_sessions_returns_the_winner` | `HR_TEST_SQL_RECOVERY` only. New context per session. |
| A2 | Same key, same owner, through the processor | Isolated control row set true for the test, restored false. Two `BeginAsync` calls, same key, `Employee` / `emp-a`. | One `Applied`. One `Idempotent` with the winner `GroupId`. No second group. | `DocumentJournalProcessor.cs:43-45`, `:72-76`, `:322-335` | `IdempotencyExists_with_the_same_owner_returns_that_group` (`:331-341`) | `Sql_begin_same_key_same_owner_is_idempotent` | Same. Flag restored in `finally`. |
| A3 | Same key, other owner | As A2, second call uses `emp-b` or `Department`. | `IdempotencyConflict`. `GroupId`, `LeaseVersion`, and `RowVersion` are null. One group, owned by the winner. | `DocumentJournalProcessor.cs:328-329`, `JournalCommandResult.Of` `:435-436` | `IdempotencyExists_for_another_owner_kind_does_not_return_that_group` (`:344-354`), `IdempotencyExists_for_another_owner_id_does_not_return_that_group` (`:357-367`) | `Sql_begin_same_key_other_owner_conflicts_without_leaking_the_group` | Same. |
| A4 | Two open groups, one owner | Two keys, same `OwnerKind` and `OwnerId`, `Open = 1`. | 2601 naming `UX_DocumentOperationGroup_Owner_Open`. Store returns `DuplicateOpenOwner`. Processor returns `Drain`. | `EfDocumentJournalStore.cs:100-107`, index `:186-191`, processor `:73-74` | `Fake_serialized_same_owner_begins_leave_one_open_group` (`:268-278`) serializes on a mutex. | `Sql_second_open_group_for_the_same_owner_is_drain` | Same. |
| A5 | Failed insert does not stay tracked | After A1's loser, inspect that context's `ChangeTracker`. Save a harmless change. | No `Added` `DocumentOperationGroup`, item, alert, or audit from the failed insert. The second save does not retry the insert. | `DetachPendingJournalAdds` `EfDocumentJournalStore.cs:91`, `:247-255` | None. The fake store has no change tracker. | `Sql_unique_conflict_detaches_the_failed_graph` | Same context that lost A1. |
| B1 | Database `rowversion` | Insert through the store. Read the column back with a new context. | Token length is 8. It is not empty and not the processor's empty array. A second update changes it. | Processor passes `[]` (`DocumentJournalProcessor.cs:69`). Store does not assign `RowVersion` (`EfDocumentJournalStore.cs:60-83`). Model `PersonnelDbContext.cs:810`. | Fake `MemoryDocumentJournalStore` allocates its own token. | `Sql_insert_returns_a_database_rowversion` | Same. |
| B2 | Stale token | Context A updates. Context B updates with A's old token. | B gets `DbUpdateConcurrencyException`, returns `Conflict`, and detaches the group and its items. A later read on B sees A's token and can update. | `UpdateGroupAsync` `:119-147`, `:238-245` | `A_second_claim_with_the_same_rowversion_conflicts` (`:75-84`) | `Sql_stale_rowversion_conflicts_and_a_reload_can_update` | Two contexts. |
| B3 | Two claims | Two contexts, one group, the same original token, different lease owners. | One `Applied` with `LeaseVersion` 1. The other `RowVersionConflict`. One `LeaseOwner`. | `UpdateLeaseAsync` `:277-285`, `:292-293` | `Parallel_claims_allow_only_one_winner` (`:87-95`) | `Sql_two_claims_one_winner` | Two contexts. `GetUtcNowAsync` is `SYSUTCDATETIME()` (`EfDocumentJournalStore.cs:213-216`). |
| B4 | Renew | Claim, then renew with that version before `LeaseUntil`. Then renew with version 0. | First renew `Applied`, same `LeaseVersion`, new `RowVersion`, `LeaseUntil` about two minutes ahead of `SYSUTCDATETIME()`. Second renew `LeaseHeld`. | `LeaseDuration` `:9`. Renew branch `:268-274`. | `Renewal_keeps_the_lease_version` (`:122-130`) | `Sql_renew_keeps_lease_version_until_the_server_clock` | One context, server clock. |
| B5 | Expiry boundary | Set `LeaseUntil` to `SYSUTCDATETIME()`. Claim as the other owner. Renew as the current owner. | `LeaseUntil <= now` is expired (`:272-273`, `:300-301`). Other owner can claim and increment the version. Renew returns `LeaseExpired`. | `GetUtcNowAsync` `:213-216` | Tests move an injected `DateTime` (`:107-119`, `:133-144`). | `Sql_lease_expires_on_sysutcdatetime_boundary` | Do not use the machine clock. |
| B6 | Apply and unrecoverable lease | Claim. `ApplyAsync` and `RecordUnrecoverableAsync` with lease version 0 and with `LeaseVersionMatches: true` on the evidence object. | Both return `LeaseHeld`. Item state unchanged. No alert. No audit. | `ApplyAsync` `:129-134`. `RecordUnrecoverableAsync` `:161-168`. | `A_stale_lease_version_does_not_apply_a_transition` (`:237-253`). `A_stale_lease_version_does_not_write_an_unrecoverable_audit` (`:256-265`). | `Sql_stale_lease_version_does_not_write` | One context. |
| B7 | Operator action | Claim, move the item to `NeedsManualAttention`, call `AuthorizeRetryPhysicalDeleteAsync` with a bad lease version and again with the real one after inserting no reference. | Bad lease: `LeaseHeld`, flag false. Good lease and a clear query: `FilesystemNotImplemented`, state unchanged, no `RetryPhysicalDelete` audit. | `AuthorizeRetryPhysicalDeleteAsync` `:217-255`. Boundary `RecoveryFileBoundary.cs:12-16`. | `No_live_reference_authorizes_the_state_and_does_not_delete_a_file` (`:221-234`) | `Sql_retry_physical_delete_does_not_change_state` | No file API. |
| C1 | Active `Document` | Insert a `Document` with `IsDeleted = 0` and the path. Query. | `StoresPath` true. | `QueryLiveReferenceAsync` `:184-210`. No `IsDeleted` predicate. | `A_stored_reference_blocks_the_same_path_including_a_soft_deleted_document` (`:300-312`) uses a list, not tables. | `Sql_active_document_path_is_a_reference` | Rows deleted in `finally`. |
| C2 | Soft-deleted `Document` | Same path, `IsDeleted = 1`. | `StoresPath` true. | `:194` selects every `Document` row. | Same fake theory with `isDeleted: true`. | `Sql_soft_deleted_document_path_is_a_reference` | Same. |
| C3 | `PersonFile` | Insert `FileAddress` only. | `StoresPath` true. | `:196` | Fake source string is not read. | `Sql_personfile_path_is_a_reference` | Same. |
| C4 | Logo | Insert `Department.LogoPath` only. | `StoresPath` true. | `:198` | Fake. | `Sql_department_logo_is_a_reference` | Same. |
| C5 | Transcript | Insert `InterviewRecord.TranscriptPath` only. | `StoresPath` true. | `:200` | Fake. | `Sql_interview_transcript_is_a_reference` | Same. |
| C6 | Audio | Insert `AudioPath` only. | `StoresPath` true. | `:202` | Fake. | `Sql_interview_audio_is_a_reference` | Same. |
| C7 | Slash, case, spaces | Store `Employees\A\File.pdf` with surrounding spaces. Query `employees/a/file.pdf`. | `StoresPath` true. `LOWER`, `REPLACE`, `LTRIM`/`RTRIM`, and `TRIM '/'` run on the server (`:204-205`). | `:204-208` | `JournalPath.Same` in the fake. | `Sql_path_slash_case_and_spaces_match` | SQL Server 2017 or newer. `TRIM (characters FROM string)` is that version. |
| C8 | Invalid stored path | Store `—`, blank, `C:\temp\a`, and `employees/a/../file.pdf` beside a real request `employees/a/file.pdf`. | `StoresPath` false. The query does not throw. | `:206-208`, `JournalPath.Canon` `JournalPath.cs:12-19` | `An_invalid_stored_path_does_not_count_as_a_reference` (`:315-328`) | `Sql_invalid_stored_paths_are_not_references` | Same. |
| C9 | Query failure | Call the query against a closed connection, or cancel the token before the read. | Exception. The processor does not return `Completed: false` or `StoresPath: false`. Item state unchanged. | `:186-187` throws before SQL for an empty path. A SQL error escapes `:191-209`. Processor `:233-240` only handles `Completed: false`. | `A_failed_live_reference_query_does_not_authorize_deletion` (`:180-189`) | `Sql_reference_query_failure_is_not_a_clear_path` | Same. |
| C10 | Caller-owned transaction | `BeginTransaction` on the context. `RecordUnrecoverableAsync` sees `CurrentTransaction` and does not commit (`:221-222`). Roll the caller transaction back. | Group state, alert, and audit are absent after rollback. | `InTransactionAsync` `:219-235`. Writes `:185-197`. | Fake list restore. | `Sql_caller_rollback_removes_state_alert_and_audit` | One context. |
| C11 | Store-owned rollback | Store starts the transaction. A test trigger on `DocumentOperationAudit` throws after the group update and alert insert. | Exception. Group state is the pre-call state. No alert. No audit. | `:224-234` | None on SQL. | `Sql_audit_failure_rolls_back_the_group_and_alert` | Trigger dropped in `finally`. |

Twenty-two scenarios. Nineteen proposed SQL tests. A2 and A3 share the processor race. C1–C6 can be one theory with six rows, counted above as six tests so each table is named.

`BeginAsync` returns `Legacy` while `FeatureEnabled` is false (`DocumentRecoveryGate.cs:33-36`, processor `:47-48`). A2 and A3 cannot reach the unique index unless that isolated row is true for the test and restored to false. A1 and A4 call the store directly and do not need the flag. The seed stays false (`PersonnelDbContextModelSnapshot.cs:1191`). This plan does not change that seed.

These indexes are unique indexes, not unique constraints. SQL Server reports 2601 for them. 2627 is accepted by the classifier (`JournalUniqueConflict.cs:28`) but is not the expected number for `IX_DocumentOperationGroup_IdempotencyKey` or `UX_DocumentOperationGroup_Owner_Open`. The SQL test must record the number it actually receives.

## 2. Existing test infrastructure

Offline tests that must not be described as SQL proof:

- `DocumentJournalProcessorTests` and `MemoryDocumentJournalStore` serialize callers with a mutex. They never open a connection.
- `IdempotencyRaceStore` (`DocumentJournalProcessorTests.cs:469-493`) returns a prepared `IdempotencyExists`. It does not collide two sessions.
- `SqlExceptionFactory` builds a `SqlException` by reflection. It does not contact SQL Server.
- `RecoveryJournalModelTests` reads the EF model. It does not migrate.

The one recovery SQL test is `RecoveryJournalSqlMigrationTests.Migrate_up_down_and_up_again_on_the_isolated_database` (`RecoveryJournalSqlMigrationTests.cs:11-56`).

- It skips when `HR_TEST_SQL_RECOVERY` is unset (`:14-15`).
- It calls `RecoverySqlGuard.EnsureIsolated` before any connection (`:16-18`).
- It opens a connection and runs `ExecuteAfterVerifiedIdentityAsync` before `MigrateAsync` (`:28-40`).
- It migrates up, down to `Migration.InitialDatabase` (`:43-44`), and up again.
- Down migration removes the five journal tables. The sentinel table must remain (`:50`, `:54`).
- It asserts `FeatureEnabled` is false (`:76`).
- It does not call `SqlServerFixture`. It does not drop a database.

`SqlServerFixture.InitializeAsync` (`SqlServerFixture.cs:12-36`) is a separate opt-in:

- It reads `HR_TEST_SQL` (`:14`).
- Unset: it returns before any connection (`:15-19`).
- Set: it connects to `master` and executes `DROP DATABASE Personnel` (`:22-36`), then creates `Personnel` from `HR/DB/LastPersonnel.sql` (`:37-46`).
- `DisposeAsync` does nothing (`:62`). The recreated `Personnel` database is left behind.
- There is no server allowlist, no catalog allowlist, and no `DB_NAME()` check.

Recovery validation must not construct `SqlServerFixture`, must not join the collection that owns it, and must not set `HR_TEST_SQL`.

## 3. Environment prerequisites

Set only these, and only on an isolated lab instance:

- `HR_TEST_SQL_RECOVERY`: one connection string. One server key (`Server`, `Data Source`, `Address`, `Addr`, or `Network Address`). One catalog key. No `AttachDbFilename`, no `Failover Partner`, no `User Instance` (`RecoverySqlGuard.cs:241-260`).
- `HR_TEST_SQL_RECOVERY_ALLOWED_SERVERS`: at least one entry. No default (`:15-17`, `:44`). A single `tcp:` prefix is the only accepted protocol (`:280-287`).
- `HR_TEST_SQL_RECOVERY_ALLOWED_SERVER_IDENTITIES`: at least one `SERVERPROPERTY('ServerName')` value (`:107-108`). After connect, `ServerName` must equal `MachineName` or `MachineName\InstanceName` (`:100-103`).

Catalog rule (`:332-335`): `^HR_Recovery_Test(?:_[A-Za-z0-9]+)*$`. Case-sensitive. `Personnel`, any name containing `Personnel`, `master`, `model`, `msdb`, `tempdb`, quoted names, and bracketed names are rejected (`:316-324`). `DB_NAME()` must equal that catalog with ordinal comparison (`:89-90`).

Leave `HR_TEST_SQL` unset.

The lab login needs rights on that one catalog to migrate, insert, update, delete, and to create and drop one test trigger. It must not be able to drop `Personnel` or read a production catalog. The empty `HR_Recovery_Test` database is created by the lab operator, not by these tests.

SQL Server 2017 or newer is required for the live-reference `TRIM` syntax (`EfDocumentJournalStore.cs:204`).

Each session is a new `PersonnelDbContext` over the guarded connection string. No `App.Services`, no shared long-lived context, and no second connection string.

## 4. Missing tests

The nineteen names in the matrix are absent. Also absent, and worth one extra case if the architect wants the reread edge:

- `Sql_open_owner_conflict_reread_after_the_winner_closes` — if the winning open group is closed before the reread, `DuplicateOpenOwner` may carry a null snapshot (`EfDocumentJournalStore.cs:100-107`). The processor still returns `Drain` (`DocumentJournalProcessor.cs:73-74`). No second group is inserted.

No existing test deletes only its own journal rows. Behavior tests need a `finally` that deletes audit, alert, item, and group rows for the keys they inserted, then the reference rows, and drops the C11 trigger. They must not call `Migrate(InitialDatabase)` and must not `DROP DATABASE`.

## 5. Risks that stay unprovable before W30

These can be stated after the SQL tests. They cannot be closed by them.

- A committed reference read does not stop another transaction from inserting a reference before a later delete. The query takes no `HOLDLOCK`, `UPDLOCK`, or applock (`EfDocumentJournalStore.cs:13-14`, `:189-190`).
- `RecoveryFileBoundary.Delete` and `Publish` throw (`RecoveryFileBoundary.cs:12-16`). No exclusive file handle exists. No test may treat a clear query as permission to delete a file.
- `AuthorizeRetryPhysicalDeleteAsync` does not move the item to `DeletionCommitted` (`DocumentJournalProcessor.cs:244-255`).
- The filtered unique index on live `Document.StoredRelativePath` is not in the model. Two live rows can store one path. Activation stays blocked while that index is absent and while `FeatureEnabled` is false.

`LTRIM`/`RTRIM` strip only U+0020. A tab-prefixed stored path can miss. That is a SQL behavior to record during C7, not a W30 proof.

## 6. Recommended execution order

Do not start this order until the architect accepts the lab and the test-scoped flag restore.

1. Confirm `HR_TEST_SQL` is unset and the three recovery variables pass `EnsureIsolated` without opening a connection. The guard's offline tests already cover rejection. This step only checks the lab values.
2. Run the existing migration test once on `HR_Recovery_Test`. It is the only current proof of schema. It drops and recreates the journal tables inside that database.
3. A1, A4, A5, B1. Store only. Flag stays false.
4. B2, B3, B4, B5, B6. Leases and `rowversion`. Flag stays false. Clock is `SYSUTCDATETIME()`.
5. C1 through C9. Reference query. No processor delete.
6. C10 and C11. Transactions.
7. A2 and A3 only with the control row flipped true and restored false in `finally`. Assert the row is false before the process exits.
8. B7. Assert no file method is called and the item state is unchanged.
9. Delete leftover rows. Do not drop the database.

## 7. Fake evidence and SQL evidence

| Claim | What exists now | What would count as SQL evidence |
|---|---|---|
| Same owner is idempotent | Fake store returns `IdempotencyExists` (`DocumentJournalProcessorTests.cs:490-493`) | Two sessions, one committed row, `Idempotent` |
| Other owner does not receive the group | Same fake (`:344-367`) | Two sessions, `IdempotencyConflict`, null `GroupId` and `RowVersion` |
| Unique index numbers | Reflected `SqlException` (`:383-392`) | `SqlException.Number` 2601 from `SaveChanges` |
| Change-tracker detach | No test | `ChangeTracker` empty of the failed `Added` graph, then a second save |
| `rowversion` and lease | Fake tokens and an injected `DateTime` | Database `rowversion` and `SYSUTCDATETIME()` |
| Live references | In-memory paths | Rows in `Document`, `PersonFile`, `Department`, and `InterviewRecord` |
| Rollback | In-memory list copy | Caller rollback and a thrown audit insert, then a new context reads the old state |
| Deletion is safe | Boundary throws in a unit test | Still not SQL evidence. W30 is absent. |

## 8. Safety findings

- `SqlServerFixture` drops `Personnel` whenever `HR_TEST_SQL` is set (`SqlServerFixture.cs:31-35`). Recovery work must leave that variable unset.
- `RecoverySqlGuard` refuses a catalog that contains `Personnel` (`RecoverySqlGuard.cs:316-317`) and checks `DB_NAME()` plus `ServerName` before the migration callback (`:148-167`). It does not inspect later SQL text. A test can still drop objects inside the allowed catalog. New tests must not send `DROP DATABASE` or `USE`.
- The migration test's down migration deletes the journal tables inside `HR_Recovery_Test` (`RecoveryJournalSqlMigrationTests.cs:43-49`). That is destructive to that database's journal schema. It is not a `Personnel` drop. Behavior tests should run after the final migrate-up and must not repeat the down migration.
- The guard is not re-run on every command. Tests must keep one catalog for the life of the connection.
- `DisposeAsync` on `SqlServerFixture` does not remove the database it created (`SqlServerFixture.cs:62`).

## Confirmation

No source or test file was modified. No code branch was committed, pushed, or merged. No `dotnet build`, `dotnet test`, migration, or SQL connection was run. `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were not set. `SqlServerFixture` was not constructed. `recovery-p2-2-2/idempotency-isolation` remains `32d4fe0554e4ed1d13d1c0bef02c0f9ef9316e7a`.

## Final status

`READY FOR CHIEF ARCHITECT DECISION`
