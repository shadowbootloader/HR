# TASK-RECOVERY-P1.1.3 independent review

Reviewed read-only at `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`. No source file was edited. No defect was fixed.

## Git state

- Branch: `recovery-p1-1-2/sql-isolation-hardening`
- HEAD: `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`
- HEAD^: `f55814a47e7b69062436f22b6aa5939716eb766d`
- `git status --short`: empty, before and after the build and the offline test run
- `git diff --check f55814a47e7b69062436f22b6aa5939716eb766d..ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`: clean

```
 HR.Tests/RecoveryJournalModelTests.cs        |   3 +-
 HR.Tests/RecoveryJournalSqlMigrationTests.cs |  54 ++--
 HR.Tests/RecoverySqlGuard.cs                 | 350 ++++++++++++++++++++---
 HR.Tests/RecoverySqlGuardTests.cs            | 410 ++++++++++++++++++++++++++-
 4 files changed, 756 insertions(+), 61 deletions(-)
```

## Confirmed behavior

The only `MigrateAsync` call in the test suite is `RecoveryJournalSqlMigrationTests.Migrate_up_down_and_up_again_on_the_isolated_database`. It calls `EnsureIsolated` at `RecoveryJournalSqlMigrationTests.cs:18` before `UseSqlServer` (`:20-22`) and before `OpenAsync` (`:27`). `CREATE TABLE`, both `MigrateAsync` calls, and the down migration are inside the delegate at `:33-55`, which runs only after `ExecuteAfterVerifiedIdentityAsync` (`RecoverySqlGuard.cs:148-167`) accepts the identity. A failed read or a failed check closes and disposes the connection (`:160-164`, `:170-188`) and does not call that delegate. `RecoveryJournalModelTests.cs:72-78` calls `IMigrator.GenerateScript` only. It does not open SQL Server and does not migrate. `PersonnelDbContext.OnConfiguring` (`PersonnelDbContext.cs:17-26`) does not connect when options are already configured.

`ReadServerIdentityAsync` (`RecoverySqlGuard.cs:121-141`) selects `DB_NAME()`, `SERVERPROPERTY('ServerName')`, `SERVERPROPERTY('MachineName')`, and `SERVERPROPERTY('InstanceName')`, each property converted to `nvarchar(128)`. `ReadString` (`:191-192`) maps `DBNull` to null. `VerifyConnectedIdentity` (`:77-108`) rejects a null or blank database, server, or machine. `DB_NAME()` must equal the catalog with `StringComparison.Ordinal` (`:89`), so `hr_recovery_test` does not match `HR_Recovery_Test`. A blank instance is a default instance and `ServerName` must equal `MachineName`. A named instance must equal `MachineName\InstanceName`. Those two comparisons are `OrdinalIgnoreCase` (`:100-103`). `ServerName` must also be on `HR_TEST_SQL_RECOVERY_ALLOWED_SERVER_IDENTITIES` (`:105-108`). An allowlisted name does not override a machine or instance mismatch.

`EnsureIsolated` (`:36-62`) rejects a missing, blank, or semicolon-only server allowlist and identity allowlist (`:218-231`). Comparison is `OrdinalIgnoreCase`. Zero server keys and more than one server key are rejected (`:265-271`), including the same value twice. `Server`, `Data Source`, `Address`, `Addr`, and `Network Address` fold to one key (`:343-346`, `:374-384`). `admin:`, `np:`, and `lpc:` are rejected (`:277-278`). One leading `tcp:` is accepted only when the remainder or the whole value is allowlisted (`:280-287`). Empty `tcp:`, `tcp:tcp:`, and `tcp:` plus another letter protocol are rejected (`:283-284`). Any other letter protocol is rejected (`:290-291`). `Failover Partner`, `Failover Partner SPN`, `User Instance=true` / `yes`, `AttachDbFilename`, `Initial File Name`, and `Extended Properties` are rejected from the raw keys (`:235-248`) and again from `SqlConnectionStringBuilder` (`:251-260`). `User Instance=false` / `no` is not rejected. The catalog rule is unchanged: one `Database` or `Initial Catalog`, case-sensitive `^HR_Recovery_Test(?:_[A-Za-z0-9]+)*$`, no `Personnel`, no system database, and no quoted catalog (`:298-329`). The builder's `DataSource` must match the single parsed server (`:261-262`), so a parser and builder disagreement fails closed.

Offline tests cover the allowlist, protocol, duplicate-key, failover, attach, and identity cases in `RecoverySqlGuardTests.cs:82-429`. The existing catalog cases still pass through `Isolate` (`:11-13`, `:16-80`). `RecoveryJournalModelTests.cs:104-112` still rejects `Personnel` and a missing catalog, now with an explicit allowlist so the rejection is not an accidental empty-allowlist failure.

## Defects

No blocking defect.

Non-blocking notes, not corrected:

- `VerifyConnectedIdentityAsync` (`RecoverySqlGuard.cs:111-118`) does not close the connection. The migration path does not use it. It uses `ExecuteAfterVerifiedIdentityAsync`, which does close. No DDL path is left open.
- `OpenAsync` (`RecoveryJournalSqlMigrationTests.cs:27`) runs before the identity query. That open is what makes the identity query possible. No sentinel DDL and no `MigrateAsync` run before the check succeeds. If `OpenAsync` itself throws, the `await using` on the context disposes the connection.
- `Application Intent` and `Multi Subnet Failover` are not rejected. They do not replace `Data Source`. The server allowlist and the post-connect `ServerName` check still apply. The approved rule did not require rejecting them.

## Build and tests

Commands run with `HR_TEST_SQL`, `HR_TEST_SQL_RECOVERY`, `HR_TEST_SQL_RECOVERY_ALLOWED_SERVERS`, and `HR_TEST_SQL_RECOVERY_ALLOWED_SERVER_IDENTITIES` unset.

- `dotnet build -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true`: 0 warnings, 0 errors.
- `dotnet test -p:EnableWindowsTargeting=true`: 287 passed, 17 skipped, 0 failed, 304 total.
- `RecoveryJournalSqlMigrationTests.Migrate_up_down_and_up_again_on_the_isolated_database` skipped because `HR_TEST_SQL_RECOVERY` was unset.
- `SqlServerFixture.InitializeAsync` returns before any connection when `HR_TEST_SQL` is unset (`SqlServerFixture.cs:14-19`). It was not run against SQL Server.

## Confirmation

No SQL connection was opened. No migration was executed. No repository file was modified. No commit, stash, tag, branch, push, pull request, or merge was created. After the build and tests, `git status --short` was still empty and HEAD was still `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`.

## Verdict

READY FOR ARCHITECT APPROVAL
