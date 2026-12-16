# Architect review handoff — recovery phase 1

This package is a read-only audit of one commit. The code branch was not changed to produce it. Live SQL Server migration apply and rollback have **not** been executed.

## a. Commit metadata

| Item | Value |
| --- | --- |
| Repository | shadowbootloader/HR |
| Code branch | `recovery-p1/journal-schema-migration` |
| Commit | `c52f762d92001acab8b5b13c70ef4dc79c32ef9a` |
| Parent | `b1f83b36cd8ac456728066505955cfd3c11d612d` |
| Approved design | `7ebade3108a28ff94fc15e000ac083eb034f5d72` |
| Design files read | `docs/di-007-8-4/DOCUMENT-OPERATION-SCHEMA.md`, `FINAL-RECOVERY-ARCHITECTURE.md`, `DOCUMENT-OPERATION-STATE-MACHINE.md`, `RECOVERY-ARCHITECTURE-DECISIONS.md` |

`git show --stat` for that commit is `GIT-SHOW-STAT.txt`. The full diff against the parent is `GIT-DIFF.patch`. The offline EF script is `MIGRATION-UP-DOWN.sql`. It was produced by `IMigrator.GenerateScript` against a connection string that was never opened (`Connect Timeout=1`, database `HR_Recovery_ScriptOnly`).

## b. Cross-check against the schema document

Phase 1 in `IMPLEMENTATION-PHASES.md` at the design commit adds the five journal tables and the control row, and defers the filtered unique index on `Document.StoredRelativePath` to phase 4. That index is not in this commit. That matches the phase boundary.

| Design item | Commit | Match |
| --- | --- | --- |
| Five tables: `DocumentStorageControl`, `DocumentOperationGroup`, `DocumentOperationItem`, `DocumentOperationAlert`, `DocumentOperationAudit` | Entities in `DocumentRecovery.cs`, Fluent API in `PersonnelDbContext.ConfigureRecoveryJournal`, migration `Up` | Yes |
| No foreign key from the journal to `Employee`, `Department`, `InterviewRecord`, or `Document` | Group has none. Item, alert, and audit reference only group and item | Yes |
| Item `GroupId` foreign key, cascade from the group allowed | `FK_DocumentOperationItem_DocumentOperationGroup_GroupId` `ON DELETE CASCADE` | Yes |
| `IdempotencyKey` `nvarchar(128)` unique | Yes | Yes |
| `OwnerId` `nvarchar(32)` | Yes | Yes |
| `Slot` `nvarchar(80)` | Yes | Yes |
| `FinalRelativePath` `nvarchar(500)`, nullable | Yes | Yes |
| `LastError` and alert `Summary` and audit `Reason` `nvarchar(1000)` | Yes. `Reason` is nullable | See note |
| `PriorState` and `NewState` `nvarchar(40)` | Yes | Yes |
| `LeaseOwner` `nvarchar(64)` nullable, `LeaseUntil` `datetime2` nullable | Yes | Yes |
| `LeaseVersion` `bigint` not null, default `0` | Yes | Yes |
| Group `RowVersion` `rowversion` | `IsRowVersion()` and SQL `rowversion NOT NULL` | Yes |
| Unique filtered index `(OwnerKind, OwnerId)` where `Open = 1` | `UX_DocumentOperationGroup_Owner_Open` filter `[Open] = 1` | Yes |
| Index `(Open, LeaseUntil, CreatedAt)` | `IX_DocumentOperationGroup_Claim` | Yes |
| Unique `(GroupId, Slot)` | `IX_DocumentOperationItem_GroupId_Slot` | Yes |
| Index `(GroupId, State)` | `IX_DocumentOperationItem_GroupId_State` | Yes |
| Alert index on `ResolvedAt` | `IX_DocumentOperationAlert_ResolvedAt` | Yes |
| Control row `Id = 1`, `SchemaVersion = 1`, `FeatureEnabled = 0` | Column defaults plus `InsertData` of `(1, false, 1)`. Generated SQL inserts `CAST(0 AS bit)` and `1` | Yes |
| `FeatureEnabled` default off | Fluent `HasDefaultValue(false)` and SQL `DEFAULT CAST(0 AS bit)` | Yes |
| `SchemaVersion` version 1 | Fluent `HasDefaultValue(1)` and SQL `DEFAULT 1` | Yes |

Notes that are not contradictions of the phase-1 table list, and were not edited in the code commit:

- The schema text names allowed values for `OwnerKind`, `Kind`, `State`, and `Action`. It does not use the word CHECK. The commit adds `CK_DocumentOperationGroup_OwnerKind`, `CK_DocumentOperationItem_Kind`, `CK_DocumentOperationItem_State`, and `CK_DocumentOperationAudit_Action` for those lists, plus `CK_DocumentStorageControl_Singleton` (`[Id] = 1`) for "the only row is 1".
- `OwnerKind` is `nvarchar(16)`, `Kind` is `nvarchar(20)`, `State` is `nvarchar(32)`, `Action` is `nvarchar(40)`, and `Actor` is `nvarchar(100)`. The schema text gives `nvarchar(40)` for the audit state columns and does not give a length for `OwnerKind`, `Kind`, `State`, or `Actor`. The chosen lengths hold the documented values (`NeedsManualAttention` is 21 characters, `EnteredNeedsManualAttention` is 27, `PhysicalDelete` is 14).
- `StagedRelativePath`, `PendingDeletePath`, and `ContentHash` lengths are `nvarchar(500)`, `nvarchar(500)`, and `nvarchar(64)`. The schema states `nvarchar(500)` for `FinalRelativePath` and says `ContentHash` is the SHA-256 from `FileStorageService.ComputeHash`. It does not restate 500 and 64 for the other two path columns. `Document.Sha256` at `PersonnelDbContext.cs:611` on the baseline is `nvarchar(64)`.
- `OriginalFileName` is `nvarchar(260)`, the same length as `Document.OriginalFileName` on the baseline (`PersonnelDbContext.cs:608`). The schema names the column and does not restate 260.
- `Open` defaults to true (`bit DEFAULT 1`). The schema says the flag stays true until every item is completed. It does not print a SQL default. New groups therefore start open.
- `AttemptCount` defaults to 0. The schema says it is incremented on failure and does not print a SQL default.
- `DocumentStorageControl.Id` is an `IDENTITY(1, 1)` column and the check allows only `1`. The seed inserts `1` with `IDENTITY_INSERT`. A second row cannot satisfy the check. The schema did not say IDENTITY.
- Alert and audit rows have foreign keys to the group and the item with the default no-action delete. The schema requires the item-to-group foreign key and says cascade from the group is acceptable. It does not require alert or audit foreign keys. Those extra keys do not reference `Employee`, `Department`, `InterviewRecord`, or `Document`. `Down` drops the alert and audit tables before the item and the group, so the no-action keys do not block that rollback.
- `Reason` is nullable. The schema says a reason is required for the three operator actions. `EnteredNeedsManualAttention` is the fourth action. The database does not enforce the operator-only rule. That rule is not a phase-1 writer.
- The model snapshot and the migration designer describe the whole `PersonnelDbContext`, including tables this migration does not create. `Up` and `Down` were reduced to the five journal tables after `dotnet ef migrations add`, so a later migration will not emit `CREATE TABLE` for `Employee` and this migration will not drop `Employee`. The snapshot is not evidence that `20261216222427_JournalSchema` created the older tables.
- `PersonnelDesignTimeDbContextFactory` exists only for `dotnet ef`. Its connection string uses database `PersonnelDesignTime`, not `Personnel`. The WPF startup path does not call it, and this commit does not call `Database.Migrate`.

## c. Inventory

### `DocumentStorageControl`

| Kind | Name | Detail |
| --- | --- | --- |
| Primary key | `PK_DocumentStorageControl` | `Id` `int` `IDENTITY(1, 1)` not null |
| Check | `CK_DocumentStorageControl_Singleton` | `[Id] = 1` |
| Default | `SchemaVersion` | `1` |
| Default | `FeatureEnabled` | `0` (`false`) |
| Seed | one row | `Id = 1`, `SchemaVersion = 1`, `FeatureEnabled = 0` |
| Foreign keys | none | |
| Row version / lease | none | |

### `DocumentOperationGroup`

| Kind | Name | Detail |
| --- | --- | --- |
| Primary key | `PK_DocumentOperationGroup` | `GroupId` `uniqueidentifier` not null |
| Unique | `IX_DocumentOperationGroup_IdempotencyKey` | `IdempotencyKey` `nvarchar(128)` not null |
| Unique filtered | `UX_DocumentOperationGroup_Owner_Open` | `(OwnerKind, OwnerId)` where `[Open] = 1` |
| Non-unique | `IX_DocumentOperationGroup_Claim` | `(Open, LeaseUntil, CreatedAt)` |
| Check | `CK_DocumentOperationGroup_OwnerKind` | `Employee` or `Department` |
| Default | `Open` | `1` |
| Default | `LeaseVersion` | `0` |
| Nullable | `LeaseOwner` | `nvarchar(64)` |
| Nullable | `LeaseUntil` | `datetime2` |
| Row version | `RowVersion` | `rowversion` not null, concurrency token |
| Foreign keys | none | Not to `Employee` or `Department` |

### `DocumentOperationItem`

| Kind | Name | Detail |
| --- | --- | --- |
| Primary key | `PK_DocumentOperationItem` | `ItemId` `uniqueidentifier` not null |
| Unique | `IX_DocumentOperationItem_GroupId_Slot` | `(GroupId, Slot)`, `Slot` `nvarchar(80)` not null |
| Non-unique | `IX_DocumentOperationItem_GroupId_State` | `(GroupId, State)`, `State` `nvarchar(32)` not null |
| Check | `CK_DocumentOperationItem_Kind` | `Promote` or `PhysicalDelete` |
| Check | `CK_DocumentOperationItem_State` | `AwaitingPromotion`, `Promoted`, `ReferenceSwitched`, `DeletionCommitted`, `Completed`, `NeedsManualAttention` |
| Foreign key | `FK_DocumentOperationItem_DocumentOperationGroup_GroupId` | `ON DELETE CASCADE` |
| Default | `AttemptCount` | `0` |
| Nullable | `StagedRelativePath`, `FinalRelativePath`, `PendingDeletePath` | `nvarchar(500)` |
| Nullable | `ContentHash` | `nvarchar(64)` |
| Nullable | `PreallocatedPersonFileId` | `uniqueidentifier` |
| Nullable | `FileTypeId` | `tinyint` |
| Nullable | `OriginalFileName` | `nvarchar(260)` |
| Nullable | `SizeBytes` | `bigint` |
| Nullable | `LastError` | `nvarchar(1000)` |

### `DocumentOperationAlert`

| Kind | Name | Detail |
| --- | --- | --- |
| Primary key | `PK_DocumentOperationAlert` | `AlertId` `uniqueidentifier` not null |
| Non-unique | `IX_DocumentOperationAlert_ResolvedAt` | `ResolvedAt` `datetime2` nullable |
| Non-unique | `IX_DocumentOperationAlert_GroupId` | EF index for the group foreign key |
| Non-unique | `IX_DocumentOperationAlert_ItemId` | EF index for the item foreign key |
| Foreign key | `FK_DocumentOperationAlert_DocumentOperationGroup_GroupId` | no `ON DELETE CASCADE` (no action) |
| Foreign key | `FK_DocumentOperationAlert_DocumentOperationItem_ItemId` | no action |
| Required | `Summary` | `nvarchar(1000)` |
| Required | `CreatedAt` | `datetime2` |

The schema document asks for the `ResolvedAt` index. The two foreign-key indexes are extra.

### `DocumentOperationAudit`

| Kind | Name | Detail |
| --- | --- | --- |
| Primary key | `PK_DocumentOperationAudit` | `AuditId` `uniqueidentifier` not null |
| Non-unique | `IX_DocumentOperationAudit_GroupId` | EF index for the group foreign key |
| Non-unique | `IX_DocumentOperationAudit_ItemId` | EF index for the item foreign key |
| Check | `CK_DocumentOperationAudit_Action` | `EnteredNeedsManualAttention`, `RetryPromotion`, `ConfirmPromoted`, `RetryPhysicalDelete` |
| Foreign key | `FK_DocumentOperationAudit_DocumentOperationGroup_GroupId` | no action. Not required by the schema text |
| Foreign key | `FK_DocumentOperationAudit_DocumentOperationItem_ItemId` | no action. `ItemId` nullable |
| Required | `Action` `nvarchar(40)`, `Actor` `nvarchar(100)`, `PriorState` `nvarchar(40)`, `NewState` `nvarchar(40)`, `LeaseVersion` `bigint`, `At` `datetime2` | |
| Nullable | `Reason` | `nvarchar(1000)` |

`FeatureEnabled` on the seeded row is `0`. `SchemaVersion` on that row is `1`. Both also have those SQL defaults.

## d. `Down()` isolation

`20261216222427_JournalSchema.Down` (`20261216222427_JournalSchema.cs:206–213`) contains exactly five statements:

1. `DropTable("DocumentOperationAlert")` at line 208
2. `DropTable("DocumentOperationAudit")` at line 209
3. `DropTable("DocumentOperationItem")` at line 210
4. `DropTable("DocumentOperationGroup")` at line 211
5. `DropTable("DocumentStorageControl")` at line 212

No other `migrationBuilder` call is in `Down`. Dropping a table drops its indexes, checks, and foreign keys. The generated down script adds only the EF history delete for migration id `20261216222427_JournalSchema`. It does not contain `DROP TABLE [Employee]`, `[Document]`, `[Department]`, or any other pre-existing HR table. The generated up script creates the same five tables and does not contain `CREATE TABLE [Employee]` or `CREATE TABLE [Document]`.

## e. `RecoverySqlGuard` and the SQL test

`RecoverySqlGuard.EnsureIsolated` (`RecoverySqlGuard.cs:12–25`) parses the string with `SqlConnectionStringBuilder` and reads `InitialCatalog`. `Database` and `Initial Catalog` are the same property on that builder. The guard throws when the catalog is null, empty, or equal to `Personnel` under `OrdinalIgnoreCase`.

Checked with `Microsoft.Data.SqlClient` 7.1.2, without opening a connection:

| Connection string catalog | Builder catalog | Guard |
| --- | --- | --- |
| `Database=Personnel` | `Personnel` | Rejects |
| `Initial Catalog=personnel` | `personnel` | Rejects |
| `Database=Personnel ` (trailing space) | `Personnel` | Rejects. The builder trims |
| No catalog | empty | Rejects |
| `Database=[Personnel]` | `[Personnel]` including the brackets | Does **not** reject. The comparison is against the text `Personnel`, not a bracket-stripped name. This is an untested edge: the guard does not treat the bracketed form as `Personnel` |
| `Database=Personnel;Initial Catalog=SafeDb` | `SafeDb` (the later key wins) | Does not reject. The effective database is `SafeDb`, not `Personnel` |
| `Initial Catalog=SafeDb;Database=Personnel` | `Personnel` | Rejects |
| `Database=HR_Personnel` | `HR_Personnel` | Does not reject. The test is equality, not a substring |
| `Database=master` | `master` | Does not reject. `master`, `model`, `msdb`, and `tempdb` are outside this guard |

`RecoveryJournalSqlMigrationTests` reads only `HR_TEST_SQL_RECOVERY`. If that variable is unset or blank, the test skips before `EnsureIsolated`. If it is set, `EnsureIsolated` runs before `MigrateAsync`. The three unit cases in `RecoveryJournalModelTests.Guard_rejects_the_personnel_database` cover `Database=Personnel`, `Initial Catalog=personnel`, and a string with no catalog. They do not cover the bracketed name.

None of `RecoverySqlGuard.cs`, `RecoveryJournalSqlMigrationTests.cs`, or `RecoveryJournalModelTests.cs` reads or writes the environment variable `HR_TEST_SQL`. The letters `HR_TEST_SQL` occur only as the prefix of `HR_TEST_SQL_RECOVERY`.

## f. Build and test record for `c52f762d92001acab8b5b13c70ef4dc79c32ef9a`

Recorded on this environment when that commit was produced:

- `dotnet build -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true`: 0 warnings, 0 errors. `EnableWindowsTargeting` was required to compile the WPF project on Linux. It was not written into a project file.
- `dotnet test` with `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` unset: 151 passed, 17 skipped, 0 failed, 168 total. The five model, script, and guard tests passed. `Migrate_up_down_and_up_again_on_the_isolated_database` skipped.

Live SQL Server migration apply, rollback, and re-apply have **not** been executed. This machine has no SQL Server listener on port 1433, no `sqlcmd`, and no Docker. No claim is made that `MigrateAsync` succeeded against a server.

## g. What this handoff did not do

`recovery-p1/journal-schema-migration` was not given another commit. It was not pushed. No pull request and no merge were created. `HR_TEST_SQL` was not set. `SqlServerFixture` was not run. No migration was applied to `Personnel` or to any other live database.
