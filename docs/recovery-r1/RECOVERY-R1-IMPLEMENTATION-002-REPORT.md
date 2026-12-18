# TASK-RECOVERY-R1-IMPLEMENTATION-002 — Corrected journal schema

**Final status:** READY FOR CHIEF ARCHITECT REVIEW

This report does not approve the work. R2 was not started.

## Baseline

| Check | Result |
| --- | --- |
| Source baseline | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Baseline parents | `44f48dd7fbce96a3ca49103231f1f0858f84767b` and `49283b34f4f8c7d60c43c768eddd8b33b303d89f` |
| Baseline tree | `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085`, matching the expected tree |
| Working tree before implementation | Clean |
| Implementation branch | `recovery-r1/journal-schema-migration-corrected` |
| Implementation parent | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Implementation commit | `1da42bd1344c833eaa9a774fa3b05f9a078778df` |
| Implementation tree | `2e8f2055d40ced5af7b5e5db567b21988dac6b42` |

The previous BLOCKED report remains on `recovery-r1/journal-schema-migration` at `477b67bd5e9280566a7fe2fb47fb3030b343dd48`. That commit was not rewritten, amended, or deleted. This branch does not contain it.

## Naming authority

Approved names, and the only journal tables added:

- `DocumentOperationGroup`
- `DocumentOperationItem`
- `DocumentStorageControl`
- `DocumentOperationAlert`
- `DocumentOperationAudit`

`DocumentRecoveryAlert` and `DocumentRecoveryAudit` are not present. No alias, duplicate, or compatibility table was added.

Authority used:

- `docs/di-007-8-4/` at `025d3e904967aeeb8038207f64762001f26727ad` on `di-007-8-4-6/review-package`, in particular `DOCUMENT-OPERATION-SCHEMA.md`, `IMPLEMENTATION-PHASES.md` phase 1, `FINAL-RECOVERY-ARCHITECTURE.md`, and `RECOVERY-ARCHITECTURE-DECISIONS.md`.
- Historical P1 files under `review-package/recovery-p1/` on `recovery-p1/review-package` (`6d3f3fc0643ddcd5350f6a2650b3425a24adede5`). Those files are review artifacts. They were not treated as source already applied to this baseline.
- P1.1.3 SQL-guard files under `docs/recovery-p1-1-3-review-package/` on `recovery-p1-1-3/review-package` (`e6d647c685c9749a888aea9959ab614dba91e800`).

## Changed files

Implementation commit `1da42bd1344c833eaa9a774fa3b05f9a078778df`:

| File | Change |
| --- | --- |
| `HR.Core/Data/Entities/DocumentOperation.cs` | Five journal entities |
| `HR.Core/Data/DocumentStorageSchema.cs` | Exact schema-version check. Version 1 only |
| `HR.Core/Data/PersonnelDbContext.cs` | DbSets and journal mappings |
| `HR.Core/Data/Migrations/20261218122859_JournalSchema.cs` | Journal-only Up and Down |
| `HR.Core/Data/Migrations/20261218122859_JournalSchema.Designer.cs` | EF model at this migration |
| `HR.Core/Data/Migrations/PersonnelDbContextModelSnapshot.cs` | Full model snapshot, including existing operational entities |
| `HR.Core/Data/PersonnelDesignTimeDbContextFactory.cs` | Design-time model factory. The application does not call it |
| `HR.Core/HR.Core.csproj` | `Microsoft.EntityFrameworkCore.Design` 10.0.15, private assets |
| `HR.Tests/DocumentStorageSchemaTests.cs` | Fail-closed version tests |
| `HR.Tests/RecoveryJournalModelTests.cs` | Offline model, snapshot, and migration-script tests |
| `HR.Tests/RecoveryJournalSqlMigrationTests.cs` | Skipped SQL migration test |
| `HR.Tests/RecoverySqlGuard.cs` | Published P1.1.3 isolation guard, copied without behavior changes |
| `HR.Tests/RecoverySqlGuardTests.cs` | Published P1.1.3 guard tests, copied without behavior changes |

No service, UI, startup, DI, or operational-entity mapping was changed. `PersonnelConnection` was not changed.

## Schema and migration

Phase 1 from `IMPLEMENTATION-PHASES.md`: the five journal tables and the version row. No journal writer, processor, gate, or feature activation.

`DocumentStorageControl` is one row.

- `Id` int, primary key, identity, check `[Id] = 1`.
- `SchemaVersion` int, not null, default 1, check `[SchemaVersion] = 1` (`CK_DocumentStorageControl_SchemaVersion`).
- `FeatureEnabled` bit, not null, default 0.
- Seed and migration insert: `Id = 1`, `SchemaVersion = 1`, `FeatureEnabled = false` (`CAST(0 AS bit)`).

`DocumentStorageSchema.RequireSupportedVersion` accepts only 1. Null, 0, negative values, and every other value, including future versions, throw `InvalidOperationException`. The column is not null, so SQL cannot store null. The C# check still rejects a null argument. This type does not open a connection, run a migration, or set the flag.

`DocumentOperationGroup`

- Primary key `GroupId`.
- `IdempotencyKey` nvarchar(128), required, unique.
- `OwnerKind` nvarchar(16), check `Employee` or `Department`. Not a foreign key.
- `OwnerId` nvarchar(32). Not a foreign key.
- `Open` bit, default 1.
- `LeaseOwner` nvarchar(64), null.
- `LeaseUntil` datetime2, null.
- `LeaseVersion` bigint, not null, default 0. The column is present for the later claim rule. Renewal behavior is not implemented.
- `RowVersion` rowversion, concurrency token, generated on add or update.
- `CreatedAt` datetime2, required.
- Unique filtered index `UX_DocumentOperationGroup_Owner_Open` on `(OwnerKind, OwnerId)` where `[Open] = 1`. One open group per owner. There is no unique index on `Open` alone, so this is not a global open-group lock.
- Index `IX_DocumentOperationGroup_Claim` on `(Open, LeaseUntil, CreatedAt)`.

`DocumentOperationItem`

- Primary key `ItemId`.
- Foreign key to `DocumentOperationGroup`, cascade. The group is not an employee, department, interview, or document row.
- `Kind` check: `Promote`, `PhysicalDelete`.
- `State` check: `AwaitingPromotion`, `Promoted`, `ReferenceSwitched`, `DeletionCommitted`, `Completed`, `NeedsManualAttention`.
- `Slot` nvarchar(80). Unique with `GroupId`.
- Index on `(GroupId, State)`.
- Paths nvarchar(500), null. `ContentHash` nvarchar(64), null. `OriginalFileName` nvarchar(260), null. `LastError` nvarchar(1000), null.
- `FileTypeId` tinyint, null. `PreallocatedPersonFileId` uniqueidentifier, null. `SizeBytes` bigint, null.
- `AttemptCount` int, default 0.

`DocumentOperationAlert`

- Primary key `AlertId`.
- `GroupId` and `ItemId`, both required. Foreign keys use no action, so they do not add a second cascade path from the group.
- `Summary` nvarchar(1000). `ResolvedAt` datetime2, null. Index on `ResolvedAt`.

`DocumentOperationAudit`

- Primary key `AuditId`. Append-only in this phase: no application delete or update API was added. Migration Down can still drop the unused table, which is the phase 1 rollback while no group exists.
- `ItemId` null. `Action` nvarchar(40), check: `EnteredNeedsManualAttention`, `RetryPromotion`, `ConfirmPromoted`, `RetryPhysicalDelete`.
- `Actor` nvarchar(100). `Reason` nvarchar(1000), null. `PriorState` and `NewState` nvarchar(40). `LeaseVersion` bigint. `At` datetime2.
- Foreign keys to the group and item use no action.

No foreign key from any journal table references `Employee`, `Department`, `InterviewRecord`, or `Document`. No operational table references a journal table.

The filtered unique index on `Document.StoredRelativePath` is phase 4 and was not added.

This baseline had no EF migrations. The database is created outside EF. `dotnet ef migrations add` first produced a migration that created every mapped table. Up and Down were then reduced to the five journal tables, using the generated journal operations. The designer and snapshot still describe the full context, including the existing operational model. `dotnet ef migrations has-pending-model-changes` reported no model drift after that edit.

The generated Up script creates `[__EFMigrationsHistory]` if it is absent, then the five journal tables, the checks, the indexes, and the control insert. It does not create or alter `Employee`, `Department`, `InterviewRecord`, or `Document`. Down drops only the five journal tables. That script was inspected in memory. It was not executed.

Startup does not call `Migrate` or `EnsureCreated`. `App.xaml.cs` and `AppComposition.cs` were not changed. An offline test reads both files and rejects those calls.

## SQL safety

### P1.1.1 and P1.1.2 evidence

No separate published review-package branch for P1.1.1 or P1.1.2 was found.

`git ls-remote` for recovery, isolation, and SQL branch names returned `recovery-p1/review-package`, `recovery-p1-1-3/review-package`, and later P2 branches. It did not return `recovery-p1-1-1/*` or `recovery-p1-1-2/*`.

The P1.1.3 review report names branch `recovery-p1-1-2/sql-isolation-hardening` and commits `f55814a47e7b69062436f22b6aa5939716eb766d` and `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`. Those two commits are not objects in this repository. They were not fetched by fetching the published review branches. They are historical citations inside a review document, not proof that those commits exist here.

### What was reused

The allowlist and server-identity guard in the P1.1.3 review package is a complete test-only type. It was copied into `HR.Tests/RecoverySqlGuard.cs` with its published tests. Behavior was not rewritten.

That guard, as published:

- Reads `HR_TEST_SQL_RECOVERY`, `HR_TEST_SQL_RECOVERY_ALLOWED_SERVERS`, and `HR_TEST_SQL_RECOVERY_ALLOWED_SERVER_IDENTITIES`.
- Does not read or write `HR_TEST_SQL`.
- Rejects a missing, blank, or semicolon-only server allowlist or identity allowlist. There is no default server and no default identity.
- Allows one plain catalog matching `^HR_Recovery_Test(?:_[A-Za-z0-9]+)*$`, case-sensitive. `HR_Recovery_Test` and `HR_Recovery_Test_01` pass. A different case, `Personnel`, any name containing `Personnel`, a system database, a quoted or bracketed catalog, and a repeated catalog key fail.
- Requires one server key. `Server`, `Data Source`, `Address`, `Addr`, and `Network Address` fold to one key, so any pair is ambiguous.
- Rejects `admin:`, `np:`, `lpc:`, any other letter protocol, empty `tcp:`, and `tcp:tcp:`. One leading `tcp:` is accepted only when the remainder or the whole value is allowlisted.
- Rejects `AttachDbFilename`, `Initial File Name`, `Extended Properties`, `Failover Partner`, `Failover Partner SPN`, and `User Instance=true` / `yes`.
- `VerifyConnectedIdentity` requires `DB_NAME()` to equal the catalog with ordinal comparison, `ServerName` to match `MachineName` or `MachineName\InstanceName`, and `ServerName` to be on the identity allowlist.
- `ExecuteAfterVerifiedIdentityAsync` runs the caller-supplied DDL delegate only after that check. On failure it closes and disposes the connection and does not call the delegate.

The skipped migration test calls `EnsureIsolated` before `UseSqlServer`, opens a connection only after that, and places the sentinel DDL and both `MigrateAsync` calls inside `ExecuteAfterVerifiedIdentityAsync`. With `HR_TEST_SQL_RECOVERY` unset, the test returns before any of that.

### What cannot be claimed

The guard can be reused as test-only code on this baseline because it does not depend on the journal model and it does not change `PersonnelConnection` or startup. Offline guard tests passed on .NET 10, `Microsoft.Data.SqlClient` 7.1.2, and EF Core 10.0.15.

That is not evidence that the unpublished P1.1.2 commits match these files, and it is not evidence that a live SQL Server accepts the identity query. `ReadServerIdentityAsync`, `DB_NAME()`, and `SERVERPROPERTY` were not executed. No compatibility with a production or operational database is claimed.

`PersonnelConnection.Fallback` still names `Database=Personnel`. That existing application fallback was not weakened and was not given a new recovery path. The recovery guard does not fall back to it.

## Build

Command:

`dotnet build HR.slnx -p:EnableWindowsTargeting=true`

Result: succeeded. 0 warnings. 0 errors. Elapsed 00:00:06.85.

Projects built: `HR.Core`, `HR.Tests`, and `HR`.

`dotnet ef migrations has-pending-model-changes` for `PersonnelDbContext` reported: `No changes have been made to the model since the last migration.` Exit code 0. That command builds the model. It does not apply SQL.

## Tests

`HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset. `HR_TEST_SQL_RECOVERY_ALLOWED_SERVERS` and `HR_TEST_SQL_RECOVERY_ALLOWED_SERVER_IDENTITIES` were also unset. `PERSONNEL_CONNECTION` was unset.

Command:

`dotnet test HR.Tests/HR.Tests.csproj -p:EnableWindowsTargeting=true --no-build`

| Result | Count |
| --- | --- |
| Passed | 296 |
| Failed | 0 |
| Skipped | 17 |
| Total | 313 |

The same run's focused journal and guard filter (`RecoveryJournal`, `DocumentStorageSchema`, `RecoverySqlGuard`) was 150 passed, 0 failed, 1 skipped, 151 total. Those 151 are included in the 313, not additional.

Skipped because `HR_TEST_SQL_RECOVERY` was unset:

- `RecoveryJournalSqlMigrationTests.Migrate_up_down_and_up_again_on_the_isolated_database`

Skipped because `HR_TEST_SQL` was unset, by the existing `SqlServerFixture` before it opens a connection:

- `PhotoSelfAssessmentUpdateTests.Update_WithExistingSelfAssessment_AndANewPhoto_Saves`
- `LookupSeedTests.ClosedLookups_AreSeededWithStableIds`
- `LeaveFlowTests.RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister`
- `InterviewTests.SaveInterview_StoresTranscriptAndAudio_AndReadsThemBack`
- `EmployeeFormFieldFlowTests.CreateAndEdit_RoundTripPostalCodeAndPosition`
- `EmployeeFileFlowTests.Create_StoresResumeAndIdCard_ReplaceAndRemove_DoNotDuplicate`
- `EmployeeDepartmentFlowTests.ListAddSaveEditDeleteRestoreHardDelete_AndDepartmentDelete`
- `EmployeeDeleteTests.SoftDelete_HidesFromRoster_AndHardDelete_ClearsRelatedRows`
- `DirectManagerTests.DepartmentIsOptional_AndDirectManagerComesFromThatDepartment`
- `DepartmentRulesTests.Edit_SavesRolesAndSecurity_AndDelete_BlocksChildrenAndEmployees`
- `DashboardFlowTests.MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed`
- `DashboardFlowTests.DatabaseSnapshot_CountsARealHire_AndIsEmptyWithoutPeople`
- `AuthFlowTests.InitialAdmin_Login_Lockout_AndViewerCannotMutate`
- `AssignmentTests.AssignedTest_StaysPending_UntilItIsSubmitted`
- `AssignmentTests.SecondPendingAssignment_OfTheSameTest_IsRejected`
- `AssignmentTests.DeletedEmployee_DropsOutOfAssessmentLists`

Journal model tests build a SQL Server provider with an interceptor that throws if a connection starts. They did not throw. No migration was executed.

## FeatureEnabled

`FeatureEnabled` remains false.

- CLR default on `DocumentStorageControl` is false.
- EF default is false.
- Column default in the migration script is `CAST(0 AS bit)`.
- Seed data is false.
- The migration insert is `VALUES (1, CAST(0 AS bit), 1)`.
- No startup, service, or test sets it to true.

## NOT TESTED

- Any SQL Server connection.
- `DB_NAME()`, `SERVERPROPERTY('ServerName')`, `SERVERPROPERTY('MachineName')`, and `SERVERPROPERTY('InstanceName')` against a live instance.
- Migration execution, including up, down, and up again.
- `IDENTITY_INSERT` on a real server.
- SQL Server rejecting a `SchemaVersion` other than 1. The check text and the C# validator were tested. The engine was not.
- Creation of `__EFMigrationsHistory` on a real database.
- `SqlServerFixture`.
- Physical file operations.
- Windows or WPF startup.
- Setting `FeatureEnabled` to true.
- Behavior of a database created from `LastPersonnel.sql` after this migration. The script does not alter those tables. That statement is from static SQL inspection, not from execution.

## Deviations and deferred work

- `CK_DocumentStorageControl_SchemaVersion` is new relative to the historical P1 migration, which defaulted `SchemaVersion` to 1 and did not constrain it. This task requires every value other than 1 to fail closed, including a future version. A later approved version needs a new migration that replaces this check. No second control table was added.
- `DocumentStorageSchema` is not called from startup or from a service. Connecting it to file saves is the recovery gate, which this task excludes.
- The design-time factory uses `Server=127.0.0.1,1;Database=HR_Recovery_DesignTime;Connect Timeout=1`. The historical P1 factory used `Server=.;Database=PersonnelDesignTime`. The application does not call this factory. `dotnet ef database update` was not run.
- EF Core 10 omitted `FeatureEnabled` from the scaffolded `InsertData` because the seed equals the column default. The committed migration sets it explicitly to false, and the column default is also false.
- The phase 4 filtered unique index on `Document.StoredRelativePath` was not added.
- Recovery gate, processor, `DocumentJournalStore`, W30 publication, physical deletion, `sp_getapplock`, employee, department, and interview integration, UI, W31 cutover, and feature activation were not implemented.

## Blocker and important findings

No blocker remains from the table-name contradiction. The approved names are the names that were implemented.

Important:

- P1.1.2 implementation commits are not in this repository. The SQL guard was taken from the published P1.1.3 review files and checked offline only. Live server identity and migration execution remain untested.
- The SQL migration test skipped. This report does not claim that the migration has been applied or that SQL integration has been validated.
- The snapshot contains the full existing EF model so a later migration does not try to recreate operational tables. Only the journal Up and Down run.

## Confirmation

- Parent of the implementation commit is the exact baseline `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`.
- `FeatureEnabled` remains false.
- `recovery-r1/journal-schema-migration` and its BLOCKED report were not changed.
- This commit does not merge the branch. Pull request status is reported with the push, not in this file, because this file is committed before the push.

READY FOR CHIEF ARCHITECT REVIEW
