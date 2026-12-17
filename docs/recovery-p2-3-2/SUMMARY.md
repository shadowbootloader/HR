# TASK-RECOVERY-P2.3.2 review

Final status: **READY FOR CHIEF ARCHITECT REVIEW**

This package does not claim architect approval. The SQL tests were not executed against a server.

## Git

- Local code branch: `recovery-p2-3-2/sql-test-safety-fixes` (not pushed)
- Code commit: `69bf62780b17c6095ca311e35f3323e0dd644620`
- Code parent: `a286b831462a824cf4e4f643990d6fad83202903`
- `recovery-p2-3-1/sql-integration-tests` remains `a286b831462a824cf4e4f643990d6fad83202903`

## Changed files

- `HR.Tests/RecoverySqlLab.cs`
- `HR.Tests/RecoveryJournalSqlIntegrationTests.cs`
- `HR.Tests/RecoverySqlLabCleanupTests.cs`

No production source file changed.

## FeatureEnabled cleanup

`WithFeatureEnabledAsync` (`RecoverySqlLab.cs:89-131`) still records the control row and writes that same value back. The body uses the test token. The `finally` block does not. It starts `FeatureFlagRestore` with `CleanupBound` of 15 seconds (`:87`, `:111`, `:336-365`). That source rejects an infinite bound. Restore writes the original value on a new context. A second new context reads the row. If the read is still true, or if restore throws, the exception message is `FeatureEnabled restoration failed. The isolated database requires manual inspection.` A restore exception is the inner exception. It is not swallowed. If restore succeeds and the body failed, the body exception is rethrown after `finally`.

Offline tests in `RecoverySqlLabCleanupTests.cs`, which do not open SQL Server:

- `Cleanup_timeout_is_bounded`
- `Restore_runs_when_the_test_token_is_already_cancelled`
- `A_flag_that_stays_enabled_is_reported_for_manual_inspection`
- `A_restore_exception_is_not_swallowed`

These tests do not prove a live-reference query failure.

## C9

`Sql_reference_query_failure_is_not_a_clear_path` (`RecoveryJournalSqlIntegrationTests.cs:451-515`) no longer cancels the token first. It asserts the 60-second token is still active, then runs `sp_rename` on `dbo.Document` to `Document_p232_c9`. The live-reference statement and `AuthorizeRetryPhysicalDeleteAsync` then run with that active token. Both must surface `SqlException` number 208, which SQL Server returns for an invalid object name. A cancellation that never reaches the server fails the assertion. `finally` renames the table back on a new context with `CancellationToken.None`. If that rename fails, the test says the isolated database requires manual inspection. No production hook was added.

## Offline build and tests

`HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset.

- `dotnet build -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true`: 0 warnings, 0 errors.
- `dotnet test -p:EnableWindowsTargeting=true`: 395 passed, 40 skipped, 0 failed, 435 total.

All 23 `Sql_*` tests in `RecoveryJournalSqlIntegrationTests` skipped before opening a connection. The other 17 skips are the existing SQL fixture tests and the recovery migration test. No SQL connection, migration, or `SqlServerFixture` ran.

## Deferred findings left unchanged

From TASK-RECOVERY-P2.3.1-REVIEW-001:

1. A2 and A3 can satisfy their assertions through the pre-insert read. A1 and A4 remain the unique-index proofs.
2. Lookup id 241 is not locked. This class does not run its own tests in parallel.
3. Identity is checked when a context opens, not before every later command.
4. `Sql_open_owner_conflict_reread_after_the_winner_closes` is not implemented.

## Final status

**READY FOR CHIEF ARCHITECT REVIEW**
