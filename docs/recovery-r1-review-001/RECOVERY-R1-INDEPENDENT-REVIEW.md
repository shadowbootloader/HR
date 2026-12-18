# TASK-RECOVERY-R1-REVIEW-001 — Independent review of corrected Recovery R1

**Role:** Independent backend and SQL safety audit. Read-only.
**Decision:** APPROVE
**R2:** This review does not approve R2, does not start R2, and does not authorize feature activation.

This review checked the source and the migration. It did not treat the implementer's report as evidence. Where that report is mentioned, the claim was compared with git or with the file cited.

## Exact audited commit and parent

| Item | Value | Result |
| --- | --- | --- |
| Audited implementation | `1da42bd1344c833eaa9a774fa3b05f9a078778df` | `feat(recovery-r1): add the approved journal schema` |
| Parent | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` | Matches the required parent. Subject: `integrate(ui): combine UI-007 ancestry with UI-005 on the DI baseline` |
| Implementer report commit | `05c5d01f61ec5a54f084da8ac4afc2d3dc836707` | Child of `1da42bd`. Its diff adds only `docs/recovery-r1/RECOVERY-R1-IMPLEMENTATION-002-REPORT.md` |
| Corrected branch tip at review time | `origin/recovery-r1/journal-schema-migration-corrected` = `05c5d01f61ec5a54f084da8ac4afc2d3dc836707` | Not moved by this review |
| Earlier R1 branch tip at review time | `origin/recovery-r1/journal-schema-migration` = `477b67bd5e9280566a7fe2fb47fb3030b343dd48` | Not moved by this review |
| Naming authority | `025d3e904967aeeb8038207f64762001f26727ad` on `di-007-8-4-6/review-package` | `docs/di-007-8-4/` |
| Published P1.1.3 package | `e6d647c685c9749a888aea9959ab614dba91e800` | Not an ancestor of `1da42bd` (`git merge-base --is-ancestor` exit 1) |

`1da42bd` is also not a descendant of `477b67bd`. The corrected implementation was built on the required parent, not by rewriting the blocked branch.

No branch or commit named P1.1.2 is present. `git log --all --grep=1.1.2` returned no commits. The published P1.1.3 guard is an available file. Its presence in this commit is a file copy, not proof that missing P1.1.2 commits were recovered.

## Method and limits

- Compared `e36eeb95..1da42bd` (`git diff --name-status`). Thirteen files, 9,248 insertions.
- Read the journal entity, `PersonnelDbContext.ConfigureRecoveryJournal`, `JournalSchema.Up` and `Down`, the design-time factory, the project file, and all four R1 test files.
- Compared the migration designer model body with `PersonnelDbContextModelSnapshot` from the first `modelBuilder` call. The two texts are equal (131,504 characters).
- Read `DOCUMENT-OPERATION-SCHEMA.md`, `DOCUMENT-OPERATION-STATE-MACHINE.md`, phase 1 of `IMPLEMENTATION-PHASES.md`, and the schema-version, flag, lock, and action sections of `FINAL-RECOVERY-ARCHITECTURE.md` and `RECOVERY-ARCHITECTURE-DECISIONS.md`, all at `025d3e90`.
- Compared `HR.Tests/RecoverySqlGuard.cs` and `RecoverySqlGuardTests.cs` to the P1.1.3 package copies. Both blobs are identical (`5ca257e356208c9ca681f2d202b0959bffd3bcda` and `4257204bde21a70aaf764a547cb3ab3aabbd479b`).
- Read EF Core 10.0.15 `CreateTableBuilder.ForeignKey` and `SqlServerMigrationsSqlGenerator.Generate(InsertDataOperation)` from the published `v10.0.15` sources. The project references `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15. This review did not run `dotnet ef`.
- Did not open a SQL Server connection, did not execute a migration, did not build, and did not run tests. `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset.
- `File.Delete` and `File.Move` remain in the pre-existing `FileStorageService`. That file is outside the R1 diff.

## Files inspected

Implementation commit `1da42bd` versus parent `e36eeb95`:

| Path | Change |
| --- | --- |
| `HR.Core/Data/DocumentStorageSchema.cs` | Added |
| `HR.Core/Data/Entities/DocumentOperation.cs` | Added |
| `HR.Core/Data/Migrations/20261218122859_JournalSchema.cs` | Added |
| `HR.Core/Data/Migrations/20261218122859_JournalSchema.Designer.cs` | Added |
| `HR.Core/Data/Migrations/PersonnelDbContextModelSnapshot.cs` | Added |
| `HR.Core/Data/PersonnelDbContext.cs` | Journal DbSets and `ConfigureRecoveryJournal` only |
| `HR.Core/Data/PersonnelDesignTimeDbContextFactory.cs` | Added |
| `HR.Core/HR.Core.csproj` | `Microsoft.EntityFrameworkCore.Design` 10.0.15, `PrivateAssets` all |
| `HR.Tests/DocumentStorageSchemaTests.cs` | Added |
| `HR.Tests/RecoveryJournalModelTests.cs` | Added |
| `HR.Tests/RecoveryJournalSqlMigrationTests.cs` | Added |
| `HR.Tests/RecoverySqlGuard.cs` | Added |
| `HR.Tests/RecoverySqlGuardTests.cs` | Added |

Also read, outside the diff:

- `docs/di-007-8-4/DOCUMENT-OPERATION-SCHEMA.md`
- `docs/di-007-8-4/DOCUMENT-OPERATION-STATE-MACHINE.md`
- `docs/di-007-8-4/FINAL-RECOVERY-ARCHITECTURE.md` (version, flag, lock, actions, foreign-key rule)
- `docs/di-007-8-4/RECOVERY-ARCHITECTURE-DECISIONS.md` (D1–D6 and the decision table)
- `docs/di-007-8-4/IMPLEMENTATION-PHASES.md` (phase 1 and the phase-4 path index)
- `docs/di-007-8-4/W30-SAFE-PUBLICATION-PROTOCOL.md` and `W30-W31-FINAL-CLOSURE-ADDENDUM.md` (exclusion check)
- `HR/App.xaml.cs`, `HR/Composition/AppComposition.cs`
- `HR.Core/Services/Files/FileStorageService.cs` lines 188–192 (`ComputeHash`)
- `HR.Core/Data/PersonnelDbContext.cs` `AppUser` and `Document` mappings
- P1.1.3 copies of the guard and its tests, and the P1.1.3 review report's description of the guard
- Implementer report at `05c5d01` (claims checked, not adopted)

Rejected names `DocumentRecoveryAlert` and `DocumentRecoveryAudit` do not occur in the implementation source. They occur only in tests that assert their absence.

## Architecture compliance matrix

Authority is `DOCUMENT-OPERATION-SCHEMA.md` unless a cell names another document. Lengths the schema states are matched. Lengths the schema leaves unspecified are recorded as the implementation bound.

| Approved item | Implementation | Verdict |
| --- | --- | --- |
| Table `DocumentStorageControl` | `DocumentOperation.cs:8`, `PersonnelDbContext.cs:776`, migration lines 40–54 | Match |
| `Id` int, only row `1` | Identity column, `CK_DocumentStorageControl_Singleton` = `[Id] = 1`, seed `Id = 1` | Match |
| `SchemaVersion` int, this design is version 1 | Default `1`, check `[SchemaVersion] = 1`, seed `1`. `DocumentStorageSchema.SupportedVersion` is `1` | Match |
| `FeatureEnabled` bit, inserted as `0` | CLR `bool` default false, `HasDefaultValue(false)`, column `defaultValue: false`, seed and `InsertData` `false` | Match |
| Table `DocumentOperationGroup` | Entity, mapping, and `CreateTable` use that name | Match |
| `GroupId` uniqueidentifier PK | `Guid` key, client-generated | Match |
| `IdempotencyKey` nvarchar(128), unique | Max length 128, required, unique index `IX_DocumentOperationGroup_IdempotencyKey` | Match |
| `OwnerKind` `Employee` or `Department` | nvarchar(16), check `IN (N'Employee', N'Department')`. Interview work has no separate kind | Match |
| `OwnerId` nvarchar(32), text, no owner FK | nvarchar(32), required, no FK | Match |
| `Open` bit | bit, default true | Match |
| `LeaseOwner` nvarchar(64), nullable | Match | Match |
| `LeaseUntil` datetime2, nullable | Match | Match |
| `LeaseVersion` bigint, not null, default 0 | Match. Renewal behavior is not implemented; R1 has no processor | Match |
| `RowVersion` rowversion | `IsRowVersion()`, concurrency token, `ValueGenerated.OnAddOrUpdate` in the snapshot | Match |
| `CreatedAt` datetime2 | datetime2, required | Match |
| Unique `IdempotencyKey` | Unique index | Match |
| Unique filtered `(OwnerKind, OwnerId)` where `Open = 1` | `UX_DocumentOperationGroup_Owner_Open`, filter `[Open] = 1`. The model test also rejects a unique index on `Open` alone | Match |
| Index `(Open, LeaseUntil, CreatedAt)` | `IX_DocumentOperationGroup_Claim` | Match |
| Table `DocumentOperationItem` | Name matches | Match |
| `ItemId` uniqueidentifier PK | Match | Match |
| `GroupId` FK to the group; cascade acceptable | `OnDelete(DeleteBehavior.Cascade)` at `PersonnelDbContext.cs:852-855`. Migration states `ReferentialAction.Cascade` | Match |
| `Kind` `Promote` or `PhysicalDelete` | nvarchar(20), check of those two values | Match |
| `State` the six state-machine states | nvarchar(32), check lists `AwaitingPromotion`, `Promoted`, `ReferenceSwitched`, `DeletionCommitted`, `Completed`, `NeedsManualAttention` | Match |
| `Slot` nvarchar(80) | Match. Unique `(GroupId, Slot)` | Match |
| `StagedRelativePath`, `FinalRelativePath`, `PendingDeletePath` | nvarchar(500), nullable. `FinalRelativePath` length matches the schema | Match |
| `ContentHash` SHA-256 from `ComputeHash` | nvarchar(64), nullable. `ComputeHash` returns 64 lowercase hex characters (`FileStorageService.cs:188-192`) | Match |
| `PreallocatedPersonFileId` uniqueidentifier, nullable | Match. No FK | Match |
| `FileTypeId` tinyint, nullable | `byte?` | Match |
| `OriginalFileName` nvarchar(260), nullable | Match | Match |
| `SizeBytes` bigint, nullable | Match | Match |
| `AttemptCount` | int, required, default 0 | Match |
| `LastError` nvarchar(1000), nullable | Match | Match |
| `CreatedAt` datetime2 | Match | Match |
| Index `(GroupId, State)` | Match | Match |
| Table `DocumentOperationAlert` | Approved name. `DocumentRecoveryAlert` is absent | Match |
| `AlertId` uniqueidentifier PK | Match | Match |
| `GroupId`, `ItemId` | Both required. FKs to the group and the item use `DeleteBehavior.NoAction` (`PersonnelDbContext.cs:866-873`) | See note A |
| `CreatedAt` datetime2 | Match | Match |
| `Summary` nvarchar(1000) | Match | Match |
| `ResolvedAt` datetime2, nullable | Match. Index on `ResolvedAt` | Match |
| Table `DocumentOperationAudit` | Approved name. `DocumentRecoveryAudit` is absent | Match |
| `AuditId` uniqueidentifier PK | Match | Match |
| `GroupId` | Required. FK to the group, `NoAction` | See note A |
| `ItemId` nullable | `Guid?`. FK to the item, `NoAction` | Match |
| `Action` the four approved actions | nvarchar(40), check `EnteredNeedsManualAttention`, `RetryPromotion`, `ConfirmPromoted`, `RetryPhysicalDelete` | Match |
| `Actor` | nvarchar(100), required. `AppUser.DisplayName` is already max 100 and `Username` is max 64, so the current actor source fits | Match |
| `Reason` nvarchar(1000) | Nullable, which allows the processor action. Required-reason enforcement for the three operator actions is application behavior and is not in R1 | Match for phase 1 |
| `PriorState`, `NewState` nvarchar(40) | Match | Match |
| `LeaseVersion` bigint | Match | Match |
| `At` datetime2 | Match | Match |
| No delete or update of audit rows in the first release | No audit writer, updater, or deleter was added. `Down` can drop the unused table. That is the phase-1 rollback while no group exists | Match for phase 1 |
| No FK from the journal to `Employee`, `Department`, `InterviewRecord`, or `Document` | `ConfigureRecoveryJournal` creates FKs only among the journal entities. The model test asserts the same. The migration's only `ForeignKey` calls name `DocumentOperationGroup` and `DocumentOperationItem` | Match |
| No FK from operational tables to the journal | Journal navigations are `WithMany()` or `WithMany(g => g.Items)` on the group. The snapshot's operational relationships were not given a journal principal | Match |
| Filtered unique index on live `Document.StoredRelativePath` | Not created. `PersonnelDbContext.cs:614` still only sets max length 500. The mapping comment at line 772 assigns that index to phase 4 | Correct exclusion |
| Owner isolation | One open group per `(OwnerKind, OwnerId)`, not one global open group | Match |
| Approved states and actions | Both check constraints list the approved vocabulary and no other value | Match |
| Concurrency columns | `LeaseVersion` default 0 and `RowVersion` rowversion are present. Claim, renewal, and lease-matched updates are processor behavior and are not in this diff | Match for phase 1 |
| `SchemaVersion` exactly 1, every other value fails closed | Database check rejects any stored value other than 1. `RequireSupportedVersion` throws `InvalidOperationException` for null, 0, negative values, 2, and `int.MaxValue` | Match |
| `FeatureEnabled` remains false | Every creation point writes false. No assignment sets it true. There is no check that freezes it at false, so a later approved phase can turn it on | Match |
| Startup migration, W30, physical delete, `sp_getapplock`, service integration, UI, W31, feature activation | None of those files are in the diff. `App.xaml.cs` startup builds the existing factory and shows login. `AppComposition` registers the existing SQL Server factory and does not call `Migrate` or `EnsureCreated` | Match |

Note A. The schema text requires a foreign key, with cascade allowed, only for `DocumentOperationItem.GroupId`. Alert and audit columns are described as pointing at a group and an item. The implementation adds those foreign keys with `ReferentialAction.NoAction` (the EF Core 10.0.15 `CreateTableBuilder.ForeignKey` default when `onDelete` is omitted). Item remains the only cascade. SQL Server therefore does not get a second cascade path from the group through an alert or an audit row. This is tighter than the schema sentence and does not add a foreign key to an operational table. It is accepted as compliance, not as an architecture change.

No unapproved table, column, state, action, or operational-table change was found.

## Migration review

`JournalSchema.Up` (`20261218122859_JournalSchema.cs:17-205`) does this and nothing else:

1. `CreateTable` `DocumentOperationGroup`, with the owner-kind check.
2. `CreateTable` `DocumentStorageControl`, with identity `Id`, defaults `SchemaVersion = 1` and `FeatureEnabled = false`, and checks `[SchemaVersion] = 1` and `[Id] = 1`.
3. `CreateTable` `DocumentOperationItem`, with kind and state checks and a cascade foreign key to the group.
4. `CreateTable` `DocumentOperationAlert`, with foreign keys to the group and the item and no `onDelete` argument.
5. `CreateTable` `DocumentOperationAudit`, with the action check and foreign keys to the group and the item and no `onDelete` argument.
6. `InsertData` into `DocumentStorageControl`: `Id = 1`, `FeatureEnabled = false`, `SchemaVersion = 1`.
7. The ten indexes listed in the matrix, including the filtered owner lock.

`Down` (`:208-215`) drops, in order, `DocumentOperationAlert`, `DocumentOperationAudit`, `DocumentOperationItem`, `DocumentOperationGroup`, and `DocumentStorageControl`. Alert and audit are dropped before the item and the group, so the `NoAction` foreign keys do not block the drop. No other `DropTable` exists.

The migration class does not contain `CreateTable`, `AlterTable`, `DropTable`, `AddColumn`, or `InsertData` for `Employee`, `Department`, `InterviewRecord`, `Document`, or any other operational table. It does not mention `__EFMigrationsHistory`. History is the EF migrator's wrapper: on apply, or in `IMigrator.GenerateScript` from the initial database to `20261218122859_JournalSchema`, EF creates `[__EFMigrationsHistory]` when it is absent and inserts that migration id. `Down` to `Migration.InitialDatabase` removes that history row and runs the five drops. `Up` is not idempotent. A second apply is skipped only when the history row is already present. Repeating `Down` then `Up` through the migrator recreates the five tables and the seed row. That path is what `RecoveryJournalSqlMigrationTests` calls, and this review did not execute it.

`FeatureEnabled` is false at each creation point:

- `DocumentOperation.cs:12`, the CLR default of `bool`
- `PersonnelDbContext.cs:791`, `HasDefaultValue(false)`
- `PersonnelDbContext.cs:792-796`, `HasData` with `FeatureEnabled = false`
- migration column `defaultValue: false` at line 47
- migration `InsertData` value `false` at line 150
- snapshot seed `FeatureEnabled = false` at lines 1189–1195

The same list uses schema version `1` at each of those points. The check SQL in the migration is the literal `[SchemaVersion] = 1`, and `DocumentStorageSchema.SchemaVersionCheckSql` is that same literal.

Identity insert. `Id` is `SqlServer:Identity` `1, 1` and the seed writes `Id = 1`. EF Core 10.0.15 `SqlServerMigrationsSqlGenerator.Generate(InsertDataOperation)` calls `GenerateIdentityInsert` before and after the insert. That helper emits `IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (...inserted column names...) AND [object_id] = OBJECT_ID(N'[DocumentStorageControl]'))` followed by `SET IDENTITY_INSERT [DocumentStorageControl] ON` or `OFF`. `Id` is an identity column, so the `IF EXISTS` is true and the explicit seed insert is permitted. The singleton check accepts that row and rejects a later identity value other than 1. This review confirmed the generator source. It did not materialize the script with `dotnet ef`, because that command builds and was not required for a static review.

Snapshot. `20261218122859_JournalSchema.Designer.cs` and `PersonnelDbContextModelSnapshot.cs` carry the same model body, including the operational entities and the journal entities. The journal portion matches `ConfigureRecoveryJournal`: approved table names, check SQL, filtered index, cascade on the item, `NoAction` on alert and audit, and the control seed. `Document` in the snapshot has indexes on `DepartmentId`, `DocumentTypeId`, and `EmployeeId` only. It does not have a filtered unique index on `StoredRelativePath`. `RecoveryJournalModelTests.Snapshot_matches_the_runtime_model` compares this snapshot with the runtime relational model through `IMigrationsModelDiffer`. This review did not execute that test. The static journal comparison and the identical designer and snapshot texts are the evidence used here.

The design-time factory (`PersonnelDesignTimeDbContextFactory.cs:12-20`) ignores its arguments and uses `Server=127.0.0.1,1;Database=HR_Recovery_DesignTime`. The application does not construct it. `OnStartup` does not migrate.

## SQL safety review

`RecoverySqlGuard` is test-only. It is byte-identical to `docs/recovery-p1-1-3-review-package/HR.Tests/RecoverySqlGuard.cs` at `e6d647c`. The tests file is byte-identical as well. `e6d647c` is not an ancestor of the audited commit, and no P1.1.2 object was found. The identical hash shows the published artifact was copied. It does not show that unpublished P1.1.2 commits exist in this repository.

The guard does not read or write `HR_TEST_SQL`. Callers pass the connection string and both allowlists. There is no default server and no default identity.

Connection-string allowlist, from the source:

- Empty, blank, or semicolon-only server or identity allowlists throw before a connection (`ParseAllowlist`, lines 218–232).
- Catalog rule is one `Database` or `Initial Catalog` key. A repeated key is rejected even when both values are equal (`RequireSingleCatalog`, lines 298–306).
- The accepted catalog is case-sensitive `^HR_Recovery_Test(?:_[A-Za-z0-9]+)*$` (lines 332–335). `Personnel` as a substring, system databases, and a quoted or bracketed catalog are rejected.
- The parsed catalog must equal `SqlConnectionStringBuilder.InitialCatalog` with ordinal comparison (line 326). A parser and builder disagreement throws.
- Server keys `Server`, `Data Source`, `Address`, `Addr`, and `Network Address` fold to one key. Zero keys or more than one key throw (lines 265–271).
- `admin:`, `np:`, `lpc:`, and any other letter protocol throw. One leading `tcp:` is accepted only when the remainder or the whole value is on the server allowlist. `tcp:tcp:` and an empty `tcp:` throw (lines 277–291).
- `AttachDbFilename`, `Initial File Name`, `Extended Properties`, `Failover Partner`, `Failover Partner SPN`, and an enabled `User Instance` (`true` or `yes` at the raw-key check) throw. `RejectForbiddenBuilder` repeats the failover, user-instance, and attach checks on the builder (lines 235–262).
- `builder.DataSource` must equal the single parsed server (lines 261–262), so a prefix the builder strips fails closed.

Post-connect identity (`VerifyConnectedIdentity`, lines 77–109):

- `DB_NAME()` must equal the expected catalog with `StringComparison.Ordinal` after trim.
- `ServerName`, `MachineName`, and a non-blank `InstanceName` must be present. A blank instance is the default instance.
- A default instance is consistent only when `ServerName` equals `MachineName`. A named instance is consistent only when `ServerName` equals `MachineName\InstanceName`. Those two comparisons are ordinal-ignore-case.
- `ServerName` must also be on the identity allowlist. An allowlisted name does not excuse a machine or instance mismatch.
- An empty identity allowlist throws.

Order in `RecoveryJournalSqlMigrationTests.Migrate_up_down_and_up_again_on_the_isolated_database`:

1. Line 15: if `HR_TEST_SQL_RECOVERY` is unset or whitespace, `Skip.If` returns before `UseSqlServer`, before `OpenAsync`, and before any DDL.
2. Line 18: `EnsureIsolated` validates the string and both allowlists. A missing allowlist throws here. That throw is before `OpenAsync`.
3. Line 27: `OpenAsync`.
4. Lines 28–33: `ExecuteAfterVerifiedIdentityAsync` reads `DB_NAME()` and `SERVERPROPERTY` for `ServerName`, `MachineName`, and `InstanceName`, then calls `VerifyConnectedIdentity`.
5. Lines 34–54: the sentinel `CREATE TABLE` and both `MigrateAsync` calls are inside the delegate that runs only after step 4 succeeds.

On identity failure, lines 160–164 close and dispose the connection and do not call the delegate. The identity-read failure path does the same (lines 156–164).

`Application Intent` and `Multi Subnet Failover` are not rejected. They do not replace `Data Source` or `Initial Catalog`. The server allowlist and the post-connect `ServerName` check still apply. That is not a catalog bypass.

`VerifyConnectedIdentityAsync` (lines 111–118) verifies and leaves the connection open. The R1 migration test does not use it as the DDL gate. It uses `ExecuteAfterVerifiedIdentityAsync`.

No real SQL connection is required for this conclusion, and none was opened.

## Test-quality review

| Test | What it actually checks | SQL connection |
| --- | --- | --- |
| `DocumentStorageSchemaTests` | Accepts only version 1. Rejects null, 0, -1, `int.MinValue`, 2, and `int.MaxValue`. Pins the check SQL to `[SchemaVersion] = 1` | None |
| `RecoveryJournalModelTests.Model_describes_the_five_approved_journal_tables` | Five approved names, rejected names absent, control defaults and seed, owner lock columns and filter, no unique index on `Open` alone, six states, item cascade, alert `NoAction`, no FK to or from `Employee`, `Department`, `InterviewRecord`, or `Document` | Context uses `127.0.0.1,1` and `RejectConnectionInterceptor`, which throws if a connection starts to open |
| `Snapshot_matches_the_runtime_model` | `IMigrationsModelDiffer` between the snapshot and the design-time model must be empty | Same interceptor. Not executed in this review |
| `Migration_script_creates_and_drops_only_the_journal_tables` | `IMigrator.GenerateScript` output contains `CREATE TABLE` and `DROP TABLE` for the five journal tables, the singleton and version checks, the owner filter, `FeatureEnabled` default `CAST(0 AS bit)`, and the seed `VALUES (1, CAST(0 AS bit), 1)`. It rejects the two recovery names, create/alter/drop of the four operational tables, and `REFERENCES` to those four | Script generation does not open a connection. Not executed in this review |
| `Startup_does_not_apply_migrations` | `HR/App.xaml.cs` and `HR/Composition/AppComposition.cs` do not contain `Migrate` or `EnsureCreated` | None. This review also searched the application projects for those calls and found them only in the R1 tests |
| `Guard_rejects_the_personnel_database` | `EnsureIsolated` throws for `Personnel`, `personnel`, and a missing catalog | None |
| `RecoverySqlGuardTests` | Catalog, duplicate keys, server allowlist, one `tcp:` prefix, rejected protocols, failover, user instance `true`/`yes`, attach synonyms, and identity composition. DDL delegate tests use an in-memory `DbConnection` | None |
| `RecoveryJournalSqlMigrationTests` | When authorized: sentinel survives, up/down/up recreates the five tables, control row is `(1, schema 1, flag false)`, checks and indexes exist, `RowVersion` is `rowversion` | Skips at line 15 when the variable is unset, before `OpenAsync` |

The offline model and script tests validate the EF model, the generated migration operations, and schema version 1. They do not validate a live SQL Server. The live test is present and is gated.

Coverage that is absent, and why it is not treated as a product defect, is listed under Deferred findings. The current `Up` and `Down` were read in full, so those gaps do not hide a defect in this commit.

## Findings

### Blocker

None.

### Important

None.

### Deferred

1. **Offline script denylist covers four operational tables.**
   - File: `HR.Tests/RecoveryJournalModelTests.cs:188-199`.
   - Evidence: the script test rejects `CREATE TABLE`, `ALTER TABLE`, and `DROP TABLE` for `Employee`, `Department`, `InterviewRecord`, and `Document`. `Up` and `Down` contain no operational table operation at all.
   - Failure scenario: a later edit adds `CREATE TABLE [PersonFile]` or another operational table. This assertion still passes.
   - Impact: regression detection only. This commit does not create or alter those tables.
   - Minimal correction: assert that every `CREATE TABLE`, `ALTER TABLE`, and `DROP TABLE` name in the script is one of the five journal tables.

2. **Offline script test does not assert `IDENTITY_INSERT`.**
   - File: `HR.Tests/RecoveryJournalModelTests.cs:181-183`.
   - Evidence: the test asserts the control `INSERT` and `VALUES (1, CAST(0 AS bit), 1)`. EF Core 10.0.15 emits `SET IDENTITY_INSERT [DocumentStorageControl]` around `InsertData` when `sys.identity_columns` contains one of the inserted names. `Id` is that identity column.
   - Failure scenario: a future generator or a hand-edited insert writes `Id` without enabling identity insert. The offline test still passes. The skipped SQL test would fail on apply.
   - Impact: none for this migration as generated by EF Core 10.0.15.
   - Minimal correction: assert `SET IDENTITY_INSERT [DocumentStorageControl] ON` before the seed insert and `OFF` after it.

3. **`VerifyConnectedIdentityAsync` does not close the connection.**
   - File: `HR.Tests/RecoverySqlGuard.cs:111-118`.
   - Evidence: the method reads identity and calls `VerifyConnectedIdentity`. `ExecuteAfterVerifiedIdentityAsync` at lines 148–168 is the method that closes and disposes on failure and then runs DDL. The SQL test uses the latter (`RecoveryJournalSqlMigrationTests.cs:28`).
   - Failure scenario: a later caller uses `VerifyConnectedIdentityAsync`, ignores a failure, and then runs DDL on the still-open connection.
   - Impact: no DDL path in this commit does that.
   - Minimal correction: none for R1. Later SQL tests should keep DDL inside `ExecuteAfterVerifiedIdentityAsync`.

## Scope integrity

- Parent of `1da42bd` is `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`.
- The implementation diff is the thirteen files in the table above.
- `App.xaml.cs` and `AppComposition.cs` are unchanged. Startup does not migrate and does not set `FeatureEnabled`.
- No recovery gate, journal store, W30 publication, physical-delete path, `sp_getapplock`, employee/department/interview service change, UI, or W31 cutover is in the diff.
- `PersonnelConnection` is unchanged.
- The design package reference is private to `HR.Core` and is used by the design-time factory. The factory is not on the startup path.

## Final recommendation

**APPROVE**

R1 at `1da42bd1344c833eaa9a774fa3b05f9a078778df` implements the five approved journal tables, the version-1 control row with `FeatureEnabled` false, owner isolation, the approved state and action checks, and the journal-only migration. Foreign keys from the journal reach only journal tables. The SQL guard matches the published P1.1.3 artifact and the migration test skips before opening a connection when `HR_TEST_SQL_RECOVERY` is unset.

Blockers: 0. Important: 0. Deferred: 3, all coverage or caller-discipline notes. None require a change before an architect accepts R1.

This review does not approve R2.
