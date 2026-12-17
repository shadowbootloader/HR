# TASK-RECOVERY-P2.3.1 review

Final status: **READY FOR CHIEF ARCHITECT REVIEW**

This package does not claim architect approval. The SQL tests were not executed against a server.

## Git

- Local code branch: `recovery-p2-3-1/sql-integration-tests` (not pushed)
- Code commit: `a286b831462a824cf4e4f643990d6fad83202903`
- Code parent: `32d4fe0554e4ed1d13d1c0bef02c0f9ef9316e7a`
- `recovery-p2-2-2/idempotency-isolation` remains `32d4fe0554e4ed1d13d1c0bef02c0f9ef9316e7a`

## Changed files

- `HR.Tests/RecoveryJournalSqlIntegrationTests.cs`
- `HR.Tests/RecoverySqlLab.cs`

No production source file changed. No migration. No schema change.

## Matrix mapping

The readiness document names 23 SQL tests in the matrix and also says "nineteen". Every named row is implemented. The optional reread test is not.

| ID | Test |
|---|---|
| A1 | `Sql_same_idempotency_key_two_sessions_returns_the_winner` |
| A2 | `Sql_begin_same_key_same_owner_is_idempotent` |
| A3 | `Sql_begin_same_key_other_owner_conflicts_without_leaking_the_group` |
| A4 | `Sql_second_open_group_for_the_same_owner_is_drain` |
| A5 | `Sql_unique_conflict_detaches_the_failed_graph` |
| B1 | `Sql_insert_returns_a_database_rowversion` |
| B2 | `Sql_stale_rowversion_conflicts_and_a_reload_can_update` |
| B3 | `Sql_two_claims_one_winner` |
| B4 | `Sql_renew_keeps_lease_version_until_the_server_clock` |
| B5 | `Sql_lease_expires_on_sysutcdatetime_boundary` |
| B6 | `Sql_stale_lease_version_does_not_write` |
| B7 | `Sql_retry_physical_delete_does_not_change_state` |
| C1 | `Sql_active_document_path_is_a_reference` |
| C2 | `Sql_soft_deleted_document_path_is_a_reference` |
| C3 | `Sql_personfile_path_is_a_reference` |
| C4 | `Sql_department_logo_is_a_reference` |
| C5 | `Sql_interview_transcript_is_a_reference` |
| C6 | `Sql_interview_audio_is_a_reference` |
| C7 | `Sql_path_slash_case_and_spaces_match` |
| C8 | `Sql_invalid_stored_paths_are_not_references` |
| C9 | `Sql_reference_query_failure_is_not_a_clear_path` |
| C10 | `Sql_caller_rollback_removes_state_alert_and_audit` |
| C11 | `Sql_audit_failure_rolls_back_the_group_and_alert` |

Optional `Sql_open_owner_conflict_reread_after_the_winner_closes` was not added. Closing the winner between the unique violation and the reread needs a hook inside `InsertGroupAsync`. That would change production code, so it stays out of this patch.

A1 uses one open insert and one closed insert with the same key so the failure is `IX_DocumentOperationGroup_IdempotencyKey` rather than a race between that index and `UX_DocumentOperationGroup_Owner_Open`. A4 covers the open-owner index. Each test uses its own idempotency key and owner id.

## FeatureEnabled

A2, A3, and the processor half of A4 call `WithFeatureEnabledAsync`. It records the control row, sets `FeatureEnabled` true for the body, writes the recorded value back in `finally`, then reads the row with a new `PersonnelDbContext`. If the restore throws or the new read is not false, the test throws and says the isolated database requires manual inspection. The seed in the model is unchanged.

## C11 trigger

The trigger name is `TR_RecoveryP231_` plus the test group id, letters and digits only. The body throws only when `inserted.GroupId` is that id. `RecoverySqlLab.DisposeAsync` runs `DROP TRIGGER` for names it created, then deletes only journal rows whose idempotency key this lab owns, then only the reference rows it inserted. It does not use `USE` or `DROP DATABASE`.

## Offline build and tests

`HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset.

- `dotnet build -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true`: 0 warnings, 0 errors.
- `dotnet test -p:EnableWindowsTargeting=true`: 391 passed, 40 skipped, 0 failed, 431 total.

The 23 new tests skip with `HR_TEST_SQL_RECOVERY is unset` before a connection. The other 17 skips are the existing SQL fixture tests and the recovery migration test. No SQL connection, migration, or `SqlServerFixture` ran.

## Production defects

None found that required a production change.

## Final status

**READY FOR CHIEF ARCHITECT REVIEW**
