# Document operation schema

Description only. No migration is written. No SQL was executed.

## `DocumentOperation`

| Column | Purpose |
| --- | --- |
| `OperationId` | `uniqueidentifier`, primary key. |
| `IdempotencyKey` | `nvarchar(128)`, unique. Caller-supplied save id, or owner kind, owner id, target field, and content hash when the caller has no id. |
| `Kind` | `Promote` or `PhysicalDelete`. |
| `State` | One of the states in the state machine. |
| `OwnerKind` | `Employee`, `Department`, or `Interview`. Not a foreign key. |
| `OwnerId` | `nvarchar(32)`. Employee GUID, department id, or interview GUID, stored as text so the row survives deletion of the owner. |
| `StagedRelativePath` | `_staging/{guid}{ext}` for `Promote`. Null for `PhysicalDelete`. |
| `FinalRelativePath` | Set when promotion has chosen the destination. Null until then. |
| `PendingDeletePath` | Previous path. Null when there is nothing to delete. |
| `ContentHash` | SHA-256 from `FileStorageService.ComputeHash` (`FileStorageService.cs:188–192`). |
| `AttemptCount` | Incremented when a file or SQL step fails. |
| `LastError` | `nvarchar(1000)`, nullable. |
| `LeaseOwner` | `nvarchar(64)`, nullable. |
| `LeaseUntil` | `datetime2`, nullable. |
| `RowVersion` | `rowversion`. |
| `CreatedAt` | `datetime2`. |
| `UpdatedAt` | `datetime2`. |

No foreign key to `Employee`, `Department`, `InterviewRecord`, or `Document`. Cascade from those tables must not delete the journal. Owner ids are denormalized on purpose: `HardDeleteAsync` removes the employee in the same transaction that must leave the journal in place (`EmployeeService.cs:588–589`), and interview rows cascade on employee delete (`PersonnelDbContext.cs:748`).

Indexes:

- Unique on `IdempotencyKey`.
- Index on `(State, LeaseUntil)` for the processor claim.
- At most one incomplete row per owner: a unique filtered index on `(OwnerKind, OwnerId)` where `State` is not `Completed` and not `NeedsManualAttention`.

## `Document`

Existing table (`PersonnelDbContext.cs:604–618`). Add one filtered unique index on `StoredRelativePath` where `IsDeleted = 0`. Do not add a unique index on `(EmployeeId, Sha256)`. Two live documents may contain the same bytes.

`Document.IsDeleted` (`Document.cs:27`) stays the history flag for a retired document. Hard delete still removes the row after the journal has copied the path, which is today's end state (`DocumentLinkService.cs:175`).

## How the tables relate

- `PersonFile.FileAddress` (`ChildEntities.cs:278`) is the active employee file path. Step 5 updates it. It is not a foreign key to `Document`.
- `Department.LogoPath` (`Department.cs:16`, max length `PersonnelDbContext.cs:258`) is the active logo path. Step 5 updates it.
- `InterviewRecord.TranscriptPath` and `AudioPath` (`PersonnelDbContext.cs:746–747`) are the active interview paths. Step 5 updates them. They are not `Document` rows today and do not become `Document` rows in this design.
- `DocumentOperation` points at paths. It does not point at those tables with a foreign key.

Existing rows need no backfill to stay readable. They have no journal row. A journal row appears only for a new save or delete after the feature is on.
