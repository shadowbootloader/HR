# Document operation schema

Description only. No migration is written. No SQL was executed.

## `DocumentOperationGroup`

One save or one delete for one owner.

| Column | Purpose |
| --- | --- |
| `GroupId` | `uniqueidentifier`, primary key. |
| `IdempotencyKey` | `nvarchar(128)`, unique. The GUID the UI generated for that click. |
| `OwnerKind` | `Employee`, `Department`, or `Interview`. Not a foreign key. |
| `OwnerId` | `nvarchar(32)`. Employee GUID, department id, or interview GUID, stored as text so the row survives deletion of the owner. |
| `Open` | `bit`. True until every item is `Completed`. |
| `LeaseOwner` | `nvarchar(64)`, nullable. |
| `LeaseUntil` | `datetime2`, nullable. |
| `RowVersion` | `rowversion`. |
| `CreatedAt` | `datetime2`. |

No foreign key to `Employee`, `Department`, `InterviewRecord`, or `Document`.

Indexes:

- Unique on `IdempotencyKey`.
- Unique filtered index on `(OwnerKind, OwnerId)` where `Open = 1`. This is the per-owner lock.
- Index on `(Open, LeaseUntil, CreatedAt)` for the processor claim.

## `DocumentOperationItem`

One file inside the group.

| Column | Purpose |
| --- | --- |
| `ItemId` | `uniqueidentifier`, primary key. |
| `GroupId` | Foreign key to `DocumentOperationGroup`. `ON DELETE CASCADE` is acceptable here because the group is not an employee or department row. Deleting a completed group, if a later retention job does that, removes its items. Nothing in this design deletes a group while `Open = 1`. |
| `Kind` | `Promote` or `PhysicalDelete`. |
| `State` | One of the states in the state machine. |
| `Slot` | `nvarchar(80)`. Examples: `personfile:{PersonFileId}`, `logo`, `interview-transcript:{InterviewId}`, `interview-audio:{InterviewId}`. Used so a retry updates the same item. |
| `StagedRelativePath` | `_staging/{guid}{ext}` for `Promote`. Null for a pure `PhysicalDelete`. |
| `FinalRelativePath` | Set when promotion has chosen the destination. Null until then. |
| `PendingDeletePath` | Previous path, or the path a hard delete must remove. Null when there is nothing to delete. |
| `ContentHash` | SHA-256 from `FileStorageService.ComputeHash` (`FileStorageService.cs:188–192`). Null for a delete of a path whose hash was never stored. |
| `AttemptCount` | Incremented when a file or SQL step fails. |
| `LastError` | `nvarchar(1000)`, nullable. |
| `CreatedAt` | `datetime2`. |

Unique on `(GroupId, Slot)`.

Index on `(GroupId, State)`.

The item has no foreign key to `Employee`, `Department`, `InterviewRecord`, or `Document`. Cascade from those tables must not delete the journal. Owner ids live on the group. `HardDeleteAsync` removes the employee in the same transaction that must leave the journal in place (`EmployeeService.cs:588–589`). Interview rows cascade on employee delete (`PersonnelDbContext.cs:748`), so their paths are copied onto items before that delete.

## `Document`

Existing table (`PersonnelDbContext.cs:604–618`). Add one filtered unique index on `StoredRelativePath` where `IsDeleted = 0`. Do not add a unique index on `(EmployeeId, Sha256)`. Two live documents may contain the same bytes. Do not add a rowversion to `Employee` or `Department`.

`Document.IsDeleted` (`Document.cs:27`) stays the history flag for a retired document. Hard delete still removes the row after the journal has copied the path (`DocumentLinkService.cs:175`).

## How the tables relate

- `PersonFile.FileAddress` (`ChildEntities.cs:278`) is the active employee file path. Step 5 updates it. It is not a foreign key to `Document`.
- `Department.LogoPath` (`Department.cs:16`, max length `PersonnelDbContext.cs:258`) is the active logo path. Step 5 updates it.
- `InterviewRecord.TranscriptPath` and `AudioPath` (`PersonnelDbContext.cs:746–747`) are the active interview paths. Step 5 updates them. They are not `Document` rows and do not become `Document` rows in this design.
- The journal points at paths. It does not point at those tables with a foreign key.

Existing rows need no backfill to stay readable. They have no journal row. A journal row appears only for a new save or delete after the feature is on.
