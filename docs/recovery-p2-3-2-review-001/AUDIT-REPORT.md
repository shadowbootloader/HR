# TASK-RECOVERY-P2.3.2-REVIEW-001

Verdict: `APPROVE WITH CONDITIONS`

Findings: Blocker 0, Important 2, Deferred 3

Final status: `READY FOR CHIEF ARCHITECT DECISION`

Read at `recovery-p2-3-2/sql-test-safety-fixes`, commit `69bf62780b17c6095ca311e35f3323e0dd644620`, parent `a286b831462a824cf4e4f643990d6fad83202903`. The diff was read from the repository, not from the review-package patch. No file was edited. No build, test, migration, or SQL connection was run. The four deferred items from the previous audit are not reopened.

Do not run the SQL suite until I1 and I2 are fixed.

## A. FeatureEnabled restoration

1. Cleanup does not use the test token. `WithFeatureEnabledAsync` passes `cancellationToken` only while turning the flag on and while running the body (`RecoverySqlLab.cs:92-104`). The `finally` block starts `FeatureFlagRestore.Start(CleanupBound)` and passes `cleanup.Token` (`:109-126`). `CleanupBound` is 15 seconds (`:87`). `Start` rejects a non-positive or over-30-second bound (`:341-345`).

2. That same token is passed into both delegates. Restore opens a context, reads the control row, and calls `SaveChangesAsync` with it (`:114-119`). Read-back opens another context and calls `SingleAsync` with it (`:121-125`). `NewContextAsync` passes that token to `OpenAsync` and `VerifyConnectedIdentityAsync` (`:67-72`). The 15-second timer starts when the source is constructed, so it covers both steps together. A driver call that ignores the token can still sit until its own command timeout. That is D2.

3. Restore and read-back each call `NewContextAsync`. They are not the context that ran the test body.

4. The check is not equality with the recorded value. `FinishAsync` fails when `readEnabled` returns true (`:356-357`). The recorded value is written back (`:118`), and the read is used only as a boolean. When the original value is false, a good restore reads false and the check passes. When the original value is true, the write-back stores true and the check still fails. The message then says restoration failed even though the stored value matches the original. The database is left true. See D1.

5. A restore exception is wrapped and rethrown with `FeatureEnabled restoration failed. The isolated database requires manual inspection.` and the original exception inside (`:359-361`). The "still true" throw uses that same message and is not wrapped again, because the filter excludes that exact message (`:359`). It is not swallowed. The offline tests cover a cancelled caller token, a read that stays true, and a thrown restore (`RecoverySqlLabCleanupTests.cs:19-59`). Those tests do not open SQL Server.

6. The body exception is stored (`:100-107`) and rethrown only after `finally` returns (`:129-130`). If cleanup succeeds, the body exception is the one the test reports. If cleanup also throws, that exception leaves `finally` and the body exception is discarded. The cleanup failure stays visible.

7. If the 15-second token fires during `SaveChanges`, the write may already have committed and the read-back may not run. `FinishAsync` then throws the inspection error. The flag can be either value. The failure is not silent. See D2.

## B. C9 SQL failure

1. Number 208 is SQL Server's "Invalid object name" error. `ServerError` walks to a `SqlException` and the test requires number 208 (`RecoveryJournalSqlIntegrationTests.cs:474`, `:478`, `:505-514`). A cancellation that never reaches the server has no `SqlException`, and `Assert.Fail` runs. The test cannot pass on that path.

2. After the rename, the test calls `QueryLiveReferenceAsync` and then `AuthorizeRetryPhysicalDeleteAsync` (`:473-478`). The second call runs only if the first assertion passed. `AuthorizeRetryPhysicalDeleteAsync` reaches the same query after the lease and group reads. Both use the store on the context whose `Document` table was renamed.

3. The token is the 60-second source. The test asserts it is not cancelled immediately before the rename (`:470`). Both calls receive that same token (`:473`, `:477`). The rename itself does not take the token (`:471`). If the 60 seconds elapse during the rename, the later calls see a cancelled token and fail closed instead of passing. See D3.

4. `renamed` becomes true only after `sp_rename` returns (`:471-472`). The `finally` calls `RestoreDocumentTableAsync` only then (`:480-483`). A failed rename leaves the table under its original name and does not attempt a second rename.

5. Any exception after `renamed = true`, including a failed assertion, still enters `finally`. Restore opens a new context and runs `sp_rename` back to `Document` (`:490-495`). If that command throws, the test says the isolated database requires manual inspection (`:497-501`). A killed process is the remaining gap.

6. Restore does not use `CleanupBound`. `NewContextAsync` and `ExecuteSqlRawAsync` are called with `CancellationToken.None` (`:494-495`). See I1.

7. `sp_rename` with a two-part name changes the current database only. The context was opened through `NewContextAsync`, which checks `DB_NAME()` and `ServerName` against the recovery allowlist (`RecoverySqlLab.cs:67-72`). The guard still rejects a catalog that contains `Personnel`. The rename does not reach another database. Inside the allowed catalog, every session sees `dbo.Document` under the temporary name until the restore. Foreign keys follow the object id, so they still point at the same table after the name is put back. The rename takes a schema lock for the statement. The window after that, while the temporary name is in place, is the two queries. This class has no `[Collection]` attribute, and neither does `RecoveryJournalSqlMigrationTests`. xUnit may run those classes at the same time once `HR_TEST_SQL_RECOVERY` is set. See I2.

## C. Scope and git

1. `69bf62780b17c6095ca311e35f3323e0dd644620` is the commit. Its parent is `a286b831462a824cf4e4f643990d6fad83202903`.
2. The diff names only `HR.Tests/RecoverySqlLab.cs`, `HR.Tests/RecoveryJournalSqlIntegrationTests.cs`, and `HR.Tests/RecoverySqlLabCleanupTests.cs`.
3. No production source, project file, configuration, or migration is in that diff.
4. `recovery-p2-3-1/sql-integration-tests` is still `a286b831462a824cf4e4f643990d6fad83202903`.

## Findings

### I1 — Important

`RestoreDocumentTableAsync` (`RecoveryJournalSqlIntegrationTests.cs:490-495`)

Failure: the rename-back uses `CancellationToken.None`. A connection string with connect timeout 0 can sit in `OpenAsync` without a test-owned limit. The table stays named `Document_p232_c9` for as long as that wait lasts.

Impact: the isolated catalog's `Document` table is missing under its real name, and the test run does not move on.

Correction: open the restore context and run `sp_rename` under a `CancellationTokenSource` with `CleanupBound`. If that expires, throw the manual-inspection error.

### I2 — Important

`Sql_reference_query_failure_is_not_a_clear_path` (`RecoveryJournalSqlIntegrationTests.cs:471-483`)

Failure: the temporary name is visible to every session in the allowed catalog. This class and `RecoveryJournalSqlMigrationTests` are separate classes and are not in one collection.

Impact: a parallel migration, or any other session using that catalog, resolves `dbo.Document` to a missing object for the whole query window. A failed restore leaves that name in place for later tests.

Correction: put the recovery SQL classes in one collection so they cannot overlap, and keep the restore bound from I1.

### D1 — Deferred

`FeatureFlagRestore.FinishAsync` (`RecoverySqlLab.cs:356-357`)

The pass check is "the flag reads false", not "the flag equals the recorded original". A false original matches both. A true original is written back and then reported as a restoration failure. The flag remains the original true value. The seed is false, so the normal path is the false check.

### D2 — Deferred

`WithFeatureEnabledAsync` (`RecoverySqlLab.cs:109-130`)

A driver call that ignores the cleanup token can outlive 15 seconds, up to that command's own timeout. A cancel during `SaveChanges` can commit or not, and the read-back may not run. The inspection exception still leaves the method. When cleanup throws, the test-body exception stored at `:100-107` is not rethrown.

### D3 — Deferred

`Sql_reference_query_failure_is_not_a_clear_path` (`RecoveryJournalSqlIntegrationTests.cs:470-473`)

The active-token assertion is before `sp_rename`, and that command does not observe the token. The token can expire during the rename. The following query then fails the 208 assertion instead of passing.

## Conditions before a SQL run

1. Give the `Document` rename-back a `CleanupBound` token and the manual-inspection error if it expires.
2. Serialize the recovery SQL test classes so the rename cannot overlap the migration test.

## Confirmation

No source or test file was modified. No code branch was committed or pushed. No build, test, migration, or SQL connection was run. `SqlServerFixture` was not constructed. `recovery-p2-3-2/sql-test-safety-fixes` remains `69bf62780b17c6095ca311e35f3323e0dd644620`. `recovery-p2-3-1/sql-integration-tests` remains `a286b831462a824cf4e4f643990d6fad83202903`.

## Verdict

`APPROVE WITH CONDITIONS`

## Final status

`READY FOR CHIEF ARCHITECT DECISION`
