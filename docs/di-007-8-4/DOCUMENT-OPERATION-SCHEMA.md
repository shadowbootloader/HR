# Document operation schema

Description only. No migration is written. No SQL was executed.

## `DocumentStorageControl`

One row.

| Column | Purpose |
| --- | --- |
| `Id` | `int`, primary key. The only row is `1`. |
| `SchemaVersion` | `int`. This design is version `1`. |
| `FeatureEnabled` | `bit`. Inserted as `0`. |

Startup reads this row before file saves and before journal processing. The rules are in `FINAL-RECOVERY-ARCHITECTURE.md`.

## `DocumentOperationGroup`

One save or one delete for one aggregate owner.

| Column | Purpose |
| --- | --- |
| `GroupId` | `uniqueidentifier`, primary key. |
| `IdempotencyKey` | `nvarchar(128)`, unique. The GUID the UI generated for that click. |
| `OwnerKind` | `Employee` or `Department`. Not a foreign key. Interview file work uses `Employee` and the employee id. |
| `OwnerId` | `nvarchar(32)`. Employee GUID or department id, stored as text so the row survives deletion of the owner. |
| `Open` | `bit`. True until every item is `Completed`. |
| `LeaseOwner` | `nvarchar(64)`, nullable. Identifies the process. |
| `LeaseUntil` | `datetime2`, nullable. Compared with `SYSUTCDATETIME()`. |
| `LeaseVersion` | `bigint`, not null, default `0`. Incremented on every successful claim. Renewal does not change it. |
| `RowVersion` | `rowversion`. |
| `CreatedAt` | `datetime2`. |

No foreign key to `Employee`, `Department`, `InterviewRecord`, or `Document`.

Indexes:

- Unique on `IdempotencyKey`.
- Unique filtered index on `(OwnerKind, OwnerId)` where `Open = 1`. This is the aggregate lock.
- Index on `(Open, LeaseUntil, CreatedAt)` for the processor claim.

## `DocumentOperationItem`

One file inside the group.

| Column | Purpose |
| --- | --- |
| `ItemId` | `uniqueidentifier`, primary key. Also the stable file name for a new promote destination. |
| `GroupId` | Foreign key to `DocumentOperationGroup`. Cascade from the group is acceptable. Nothing in this design deletes an open group. The group is not an employee or department row. |
| `Kind` | `Promote` or `PhysicalDelete`. |
| `State` | One of the states in the state machine. |
| `Slot` | `nvarchar(80)`. Examples: `personfile:{PersonFileId}`, `logo`, `interview-transcript:{InterviewId}`, `interview-audio:{InterviewId}`, `certificate:{EducationId}`. |
| `StagedRelativePath` | `_staging/{guid}{ext}` for a new upload. Null for a pure `PhysicalDelete`. |
| `FinalRelativePath` | `nvarchar(500)`. For `Promote`, required in the primary commit as `{owner}/{ItemId:N}{ext}`, before any copy. A later committed reuse transaction may set it to the verified existing path in the same commit as the active reference. A rollback of that reuse transaction leaves the item path. Null for a pure `PhysicalDelete`. |
| `PendingDeletePath` | Previous path, or the path a hard delete must remove. |
| `ContentHash` | SHA-256 from `FileStorageService.ComputeHash` (`FileStorageService.cs:188–192`). Null when a delete has no stored hash. |
| `PreallocatedPersonFileId` | `uniqueidentifier`, nullable. Used when step 5 inserts `PersonFile`. |
| `FileTypeId` | `tinyint`, nullable. |
| `OriginalFileName` | `nvarchar(260)`, nullable. |
| `SizeBytes` | `bigint`, nullable. |
| `AttemptCount` | Incremented when a file or SQL step fails. |
| `LastError` | `nvarchar(1000)`, nullable. |
| `CreatedAt` | `datetime2`. |

Unique on `(GroupId, Slot)`.

Index on `(GroupId, State)`.

The item has no foreign key to `Employee`, `Department`, `InterviewRecord`, or `Document`. `HardDeleteAsync` removes the employee in the same transaction that must leave the journal in place (`EmployeeService.cs:588–589`). Interview rows cascade on employee delete (`PersonnelDbContext.cs:748`), so their paths are copied onto items before that delete.

## `DocumentOperationAlert`

| Column | Purpose |
| --- | --- |
| `AlertId` | `uniqueidentifier`, primary key. |
| `GroupId` | Group that needs attention. |
| `ItemId` | Item in `NeedsManualAttention`. |
| `CreatedAt` | `datetime2`. |
| `Summary` | `nvarchar(1000)`. Owner, slot, state, and `LastError`. |
| `ResolvedAt` | `datetime2`, nullable. Set when the item leaves `NeedsManualAttention`. The row is not deleted. |

Index on `ResolvedAt`. `UsersPage` lists rows where `ResolvedAt` is null when it loads (`UsersPage.xaml.cs:25`). That page is reachable from the administrator-only button (`MainWindow.xaml.cs:32`, `:206`).

## `DocumentOperationAudit`

Append-only.

| Column | Purpose |
| --- | --- |
| `AuditId` | `uniqueidentifier`, primary key. |
| `GroupId` | Group. |
| `ItemId` | Item, nullable for a group-level refusal. |
| `Action` | `EnteredNeedsManualAttention`, `RetryPromotion`, `ConfirmPromoted`, or `RetryPhysicalDelete`. |
| `Actor` | Processor id, or `AuthSession.ActorName`. |
| `Reason` | `nvarchar(1000)`. Required for the three operator actions. |
| `PriorState` | `nvarchar(40)`. |
| `NewState` | `nvarchar(40)`. |
| `LeaseVersion` | `bigint`. |
| `At` | `datetime2`. |

No delete and no update of these rows in the first release.

## `Document`

Existing table (`PersonnelDbContext.cs:604–618`). Add one filtered unique index on `StoredRelativePath` where `IsDeleted = 0`. Do not add a unique index on `(EmployeeId, Sha256)`.

Same-hash reuse (`DocumentLinkService.cs:122–127`) returns the existing live row for that owner. It does not insert a second live `Document` for the same path, so it agrees with the index. Two `PersonFile` rows may store that same path. Two live documents with different paths may share a hash. Owners are not merged with each other.

`Document.IsDeleted` (`Document.cs:27`) stays the history flag. Hard delete still removes the row after the journal has copied the path (`DocumentLinkService.cs:175`).

`PersonFile.FileAddress` stays required (`PersonnelDbContext.cs:593`). This design does not make it nullable. A new file omits the row until step 5. `Department.LogoPath` and the interview paths stay nullable.

## How the tables relate

- `PersonFile.FileAddress` (`ChildEntities.cs:278`) is updated or inserted in step 5. It is not a foreign key to `Document`.
- `Department.LogoPath` (`Department.cs:16`, max length `PersonnelDbContext.cs:258`) is set in step 5.
- `InterviewRecord.TranscriptPath` and `AudioPath` (`PersonnelDbContext.cs:746–747`) are set in step 5. They do not become `Document` rows.
- The journal points at paths. It does not point at those tables with a foreign key.

Existing rows need no backfill. A journal row appears only for a save or delete after the feature flag is on. Completed groups are kept. Retention is deferred.
