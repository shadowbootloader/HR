# TASK-RECOVERY-P2.3.1-REVIEW-001

Verdict: `APPROVE WITH CONDITIONS`

Findings: Blocker 0, Important 2, Deferred 4

Final status: `READY FOR CHIEF ARCHITECT DECISION`

This is an independent read of `recovery-p2-3-1/sql-integration-tests` at `a286b831462a824cf4e4f643990d6fad83202903`, parent `32d4fe0554e4ed1d13d1c0bef02c0f9ef9316e7a`. The two files are `HR.Tests/RecoveryJournalSqlIntegrationTests.cs` and `HR.Tests/RecoverySqlLab.cs`. No source file was edited. No build, test, migration, or SQL connection was run. A skipped test is not SQL evidence.

Do not run these tests against SQL Server until the two corrections below are in the code.

## SQL safety

What holds:

- `OpenAsync` throws if `HR_TEST_SQL` is set, before any connection (`RecoverySqlLab.cs:43-44`).
- The only connection string is `HR_TEST_SQL_RECOVERY` (`:46-52`). `EnsureIsolated` runs before `NewContextAsync` (`:50-55`).
- Every `NewContextAsync` opens the connection and calls `VerifyConnectedIdentityAsync` before returning the context (`:61-72`). `DisposeAsync` uses that same method (`:268`).
- The test class has no `[Collection]` attribute and does not construct `SqlServerFixture`. The name appears only in comments and in the refusal message (`RecoveryJournalSqlIntegrationTests.cs:9-12`, `RecoverySqlLab.cs:10-11`, `:44`).
- There is no `Migrate`, `CREATE DATABASE`, `DROP DATABASE`, or `USE`.

A skipped run happens at `Skip.If` (`RecoverySqlLab.cs:47`) before `NewContextAsync`. That skip is not a SQL result.

## FeatureEnabled

`WithFeatureEnabledAsync` (`RecoverySqlLab.cs:86-131`) records the row, sets it true, runs the body, writes the recorded value back, then reads it with a new context. If that read is still true, it throws and says the database needs manual inspection (`:122-127`). If the original value was already true, a successful restore leaves it true and the check fails the test. That part is fail-closed.

The restore and the check both use the test `CancellationToken` (`:110`, `:120`). The check at `:120` is outside the `try` that records `restoreError`. If the 60-second token is already cancelled, `NewContextAsync` throws `OperationCanceledException` and never reaches `:122`. The `true` value from `:94` stays in the isolated database. `DisposeAsync` still deletes owned rows because it uses `CancellationToken.None` (`:268`), so the flag and the rows are not tied together.

A2 (`RecoveryJournalSqlIntegrationTests.cs:56`), A3 (`:80`), and the processor half of A4 (`:121`) are the callers.

Smallest correction: perform the write-back and the new-context read with `CancellationToken.None`. If either fails, throw the manual-inspection exception. Do not let the test token skip that write.

## Cleanup and partial failure

`DisposeAsync` (`:266-307`) drops owned triggers, then deletes owned journal audits, alerts, items, and groups, then interviews, person files, documents, employees, departments, and only lookup ids this lab inserted. Filters are exact keys and ids, not a broad delete.

Journal keys are registered before the insert (`RecoveryJournalSqlIntegrationTests.cs:25`, `:55`, `:79`, `:107-109`, `:137`). A failed insert still has a key to clean. Reference ids are registered after `SaveChanges` (`:385`, `:402`, `:607-608`, `:631`). A failed save does not leave a row. The gap is a crash between a successful save and `Own*`. That window is one statement.

Trigger `TR_RecoveryP231_` plus the group id is registered before `CREATE` (`:538-539`). `Bracket` rejects anything that is not a letter, digit, or underscore (`:666-670` and `RecoverySqlLab.cs:328-332`). The group id in the trigger body is a `Guid` text with hyphens and no quotes (`:542-544`). Dispose drops the trigger even when the test assertions fail, because the lab is `await using`.

xUnit runs tests in one class one at a time unless the assembly changes that. This class has no collection attribute, so it does not share the `AuthSession` fixture collection and its own tests do not overlap. Lookup id 241 is inserted only when that lookup table is empty (`RecoverySqlLab.cs:316-324`). These tests do not race each other for 241. A second class that inserted 241 at the same time would. None does today.

## Concurrency

`PairAsync` (`RecoveryJournalSqlIntegrationTests.cs:640-654`) opens a new context per side, then `SignalAndWait` on the test token, then calls the body. A side that fails before the barrier leaves the other side waiting until the 60-second token cancels. That wait is bounded.

A1 (`:18-45`) races one open group and one closed group with the same key, so the conflict is the idempotency index rather than the open-owner index. The 2601 check and the index name are on the later `InsertDuplicateKeyAsync` (`:41-42`, `RecoverySqlLab.cs:218-226`). A4 (`:98-127`) asserts 2601 and `UX_DocumentOperationGroup_Owner_Open`. A5 (`:130-163`) asserts the loser has no `Added` journal entity and that a following `SaveChanges` does not insert a second group.

A2 and A3 start both `BeginAsync` calls together. One call can still finish its insert before the other reaches `InsertGroupAsync`, so the loser can take the pre-insert path. The assertions match the matrix outcomes. They do not, by themselves, prove the unique-index branch. A1 and A4 do that.

B2 (`:188-217`) is sequential on purpose: one claim commits, the stale token conflicts, and the same context then updates with the reloaded token. B3 (`:220-242`) is the concurrent claim. B4 reads `GetUtcNowAsync` after renew (`:263-266`). B5 sets `LeaseUntil` with `SYSUTCDATETIME()` (`:288`) and re-reads the new `rowversion` before renew.

## The 23 tests

| ID | Test | Assessment |
|---|---|---|
| A1 | `Sql_same_idempotency_key_two_sessions_returns_the_winner` `:18` | Two contexts. One `Ok`, one `IdempotencyExists`, same group, one row. 2601 and the idempotency index are asserted on a following duplicate insert. |
| A2 | `Sql_begin_same_key_same_owner_is_idempotent` `:48` | Flag wrapper. One `Applied`, one `Idempotent`, same `GroupId`, one row. May be the pre-insert path. |
| A3 | `Sql_begin_same_key_other_owner_conflicts_without_leaking_the_group` `:71` | Conflict has null `GroupId`, `LeaseVersion`, and `RowVersion`. Stored owner is the applied call's owner. |
| A4 | `Sql_second_open_group_for_the_same_owner_is_drain` `:98` | Store returns `DuplicateOpenOwner`. Raw insert asserts 2601 and the open-owner index. A later `BeginAsync` returns `Drain`. |
| A5 | `Sql_unique_conflict_detaches_the_failed_graph` `:130` | Loser context has no `Added` journal entity. A second save leaves one group. |
| B1 | `Sql_insert_returns_a_database_rowversion` `:166` | Token length 8, matches a new context, and changes after claim. |
| B2 | `Sql_stale_rowversion_conflicts_and_a_reload_can_update` `:188` | Stale claim is `RowVersionConflict`. A reload on that context then updates. |
| B3 | `Sql_two_claims_one_winner` `:220` | Barrier. One `Applied` at lease version 1, one `RowVersionConflict`, one stored owner. |
| B4 | `Sql_renew_keeps_lease_version_until_the_server_clock` `:245` | Version unchanged, token changed, remaining time is between one and two minutes by the store clock. Version 0 renew is `LeaseHeld`. |
| B5 | `Sql_lease_expires_on_sysutcdatetime_boundary` `:272` | `LeaseUntil` set from `SYSUTCDATETIME()`. Renew is `LeaseExpired`. The other worker claims and the version increments. |
| B6 | `Sql_stale_lease_version_does_not_write` `:304` | Apply and `RecordUnrecoverable` with version 0 and a true evidence bit return `LeaseHeld`. State stays `AwaitingPromotion`. No alert or audit. |
| B7 | `Sql_retry_physical_delete_does_not_change_state` `:332` | Bad lease is `LeaseHeld` with the check flag false. A clear query is `FilesystemNotImplemented`. State stays `NeedsManualAttention`. No `RetryPhysicalDelete` audit. |
| C1 | `Sql_active_document_path_is_a_reference` `:366` | `Document` with `IsDeleted` false. `StoresPath` true. |
| C2 | `Sql_soft_deleted_document_path_is_a_reference` `:370` | Same helper with `IsDeleted` true (`:628`). |
| C3 | `Sql_personfile_path_is_a_reference` `:374` | `PersonFile.FileAddress`. |
| C4 | `Sql_department_logo_is_a_reference` `:392` | `Department.LogoPath`. |
| C5 | `Sql_interview_transcript_is_a_reference` `:409` | Transcript set, audio null. |
| C6 | `Sql_interview_audio_is_a_reference` `:413` | Audio set, transcript null. |
| C7 | `Sql_path_slash_case_and_spaces_match` `:417` | Stored value has spaces, backslashes, and different case. Query uses the canonical form. |
| C8 | `Sql_invalid_stored_paths_are_not_references` `:433` | Em dash, spaces, a drive path, and `..` do not match a normal request. `Completed` is true and `StoresPath` is false. |
| C9 | `Sql_reference_query_failure_is_not_a_clear_path` `:450` | See finding I2. Cancellation is not a SQL statement failure. |
| C10 | `Sql_caller_rollback_removes_state_alert_and_audit` `:477` | Caller `BeginTransaction`, method returns `Applied`, caller rolls back. A new context sees `AwaitingPromotion` and no alert or audit. |
| C11 | `Sql_audit_failure_rolls_back_the_group_and_alert` `:516` | Trigger throws only for that group id. Any exception is accepted. A new context sees the pre-call state and no alert or audit. The trigger is owned for cleanup. |

## Findings

### I1 — Important

`RecoverySqlLab.WithFeatureEnabledAsync` (`:110-121`)

A cancelled or expired test token skips the restore verification and leaves `FeatureEnabled` true on the isolated control row. The thrown exception is cancellation, not the manual-inspection error.

Correction before any SQL run: restore and re-read with `CancellationToken.None`. If that work fails, throw the manual-inspection exception.

### I2 — Important

`Sql_reference_query_failure_is_not_a_clear_path` (`RecoveryJournalSqlIntegrationTests.cs:466-471`)

The token is cancelled before `QueryLiveReferenceAsync` and before `AuthorizeRetryPhysicalDeleteAsync`. That proves a cancelled call does not return `StoresPath` false, and the item state stays `NeedsManualAttention`. It does not send the live-reference statement to SQL Server. `GetUtcNowAsync` can throw on the processor call before the query runs.

Correction before treating C9 as SQL evidence: keep a live token, make the statement fail after the connection is open (close that connection, or fail the command on the server), and assert the exception. Do not add a schema change to do it.

### D1 — Deferred

A2 and A3 can satisfy their assertions through the pre-insert read. A1 and A4 are the unique-index proofs.

### D2 — Deferred

Lookup id 241 is not locked. This class does not run its own tests in parallel, and no other class inserts that id. A second class doing the same against an empty lookup table could collide.

### D3 — Deferred

Identity is checked when a context opens, not before every later command on that connection. The tests do not change database or catalog after the check.

### D4 — Deferred

`Sql_open_owner_conflict_reread_after_the_winner_closes` is not implemented. Closing the winner between the unique violation and the reread needs a hook in `InsertGroupAsync`.

## Corrections required before SQL execution

1. I1. Restore `FeatureEnabled` without the test token, and fail with the manual-inspection error if the new read is not false.
2. I2. Make C9 fail the SQL statement with a live token before calling that test evidence of a query failure.

No production journal change is required for those two edits.

## Still deferred until W30

These tests do not make deletion safe. B7 expects `FilesystemNotImplemented` and does not call `RecoveryFileBoundary`. A clear `StoresPath` false result is not exclusive coordination. There is no applock and no exclusive file handle. The filtered unique index on a live `Document.StoredRelativePath` is still absent.

## Confirmation

No source or test file was modified. No code branch was committed or pushed. No build, test, migration, or SQL connection was run. `SqlServerFixture` was not constructed. `recovery-p2-3-1/sql-integration-tests` remains `a286b831462a824cf4e4f643990d6fad83202903`.

## Verdict

`APPROVE WITH CONDITIONS`

## Final status

`READY FOR CHIEF ARCHITECT DECISION`
