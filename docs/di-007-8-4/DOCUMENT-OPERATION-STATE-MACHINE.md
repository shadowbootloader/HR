# Document operation state machine

States are stored on `DocumentOperationItem`. One item is one file. `DocumentOperationGroup` is the save that owns the items. `Open` stays true while any item is not `Completed`, including when an item is `NeedsManualAttention`. `Open` becomes false only when every item is `Completed`. That is the per-owner lock. The group has no state column of its own.

File moves are not states. The processor changes an item's state only after the file check for that step has succeeded, or after the SQL transaction for that step has committed.

## States

| State | Meaning |
| --- | --- |
| `AwaitingPromotion` | Primary transaction committed. Staged path and hash are known. The active reference still names the previous file, or a new row names the staged path. |
| `Promoted` | The final file is on disk and its SHA-256 equals the item hash. The reference is not switched yet. |
| `ReferenceSwitched` | The second transaction committed. The active reference names the final path. The previous path is pending deletion. |
| `DeletionCommitted` | The transaction that removed the business reference has committed, or step 5 has committed and the old path is recorded. The file may still exist. Hard delete and the old-file delete after a switch both use this state. |
| `Completed` | No further file work for this item. |
| `NeedsManualAttention` | The attempt budget is exhausted, or the bytes do not match. No further automatic delete. |

`Promoted` and `DeletionCommitted` are durable. A crash while a lease is held returns to the state that was committed. The lease columns are not a state.

A same-hash reuse item skips promotion. It is inserted as `DeletionCommitted` for the staged path, because the primary transaction already points the business column at the existing stored path.

A hard-delete item is inserted as `DeletionCommitted`. It never passes through `AwaitingPromotion`.

## Legal transitions

```mermaid
stateDiagram-v2
    [*] --> AwaitingPromotion: primary SQL commit of a promote item
    [*] --> DeletionCommitted: primary SQL commit of a delete item
    AwaitingPromotion --> Promoted: final file exists and hash matches
    Promoted --> ReferenceSwitched: second SQL commit
    ReferenceSwitched --> DeletionCommitted: old path recorded and still not deleted
    DeletionCommitted --> Completed: file absent, or no old path
    AwaitingPromotion --> NeedsManualAttention: staged and final bytes missing, hash mismatch, or attempt budget
    Promoted --> NeedsManualAttention: second SQL commit keeps failing
    ReferenceSwitched --> NeedsManualAttention: final file missing, or delete keeps failing
    DeletionCommitted --> NeedsManualAttention: delete keeps failing
    NeedsManualAttention --> AwaitingPromotion: operator supplies the staged file again
    NeedsManualAttention --> Promoted: operator confirms the final file and the hash
    NeedsManualAttention --> DeletionCommitted: operator retries a delete
    Completed --> [*]
```

`ReferenceSwitched` to `DeletionCommitted` is the record of the pending path. If the item has no previous path, `ReferenceSwitched` goes to `Completed` directly. That is the new-file case.

Illegal:

- `AwaitingPromotion` to `ReferenceSwitched` without `Promoted`.
- `Promoted` to `Completed` while a previous path is still the only committed copy of a file the user replaced.
- `DeletionCommitted` to `Completed` while a committed row still stores that path.
- Any transition that calls `File.Delete` on a path still stored by a committed row.
- Deleting the group or the item because the employee, department, or interview row was deleted.
- A second processor moving the same item while its group lease is unexpired.

## Sample transitions

**Replace an employee file**

1. Primary commit (`EmployeeService.cs:241–246` or `:388–392`) inserts the group and an item in `AwaitingPromotion`. `PersonFile.FileAddress` stays the old path.
2. Promote succeeds and the hash matches. State `Promoted`.
3. Second commit updates `FileAddress` and `Document.StoredRelativePath`. State `ReferenceSwitched`. Old path pending.
4. Query finds no remaining reference. State `DeletionCommitted`, `TryDelete`, then `Completed`.

**New employee file**

1. Primary commit inserts `PersonFile` with `FileAddress` equal to `_staging/{guid}` and an item in `AwaitingPromotion`.
2. Promote. State `Promoted`.
3. Second commit changes `FileAddress` to `employees/{id}/{guid}`. No old path. State `ReferenceSwitched`, then `Completed`.

**Same-hash reuse**

1. Primary commit points `FileAddress` at the existing `Document.StoredRelativePath` (`DocumentLinkService.cs:122–127`) and inserts a delete item in `DeletionCommitted` for the staged path.
2. After commit, `TryDelete` the staged path if unreferenced. State `Completed`.

**Hard delete**

1. The transaction around `EmployeeService.cs:589` (or `DepartmentService.cs:294`) inserts the group and one `DeletionCommitted` item per path, removes the rows, and commits.
2. The processor deletes files. Each item becomes `Completed` when its path is absent.
3. If the file was already absent, the same step completes.

**Interview replace**

A replaced transcript or audio follows the employee-file sample. Paths are `InterviewRecord.TranscriptPath` and `AudioPath` (`PersonnelDbContext.cs:746–747`). The final folder stays `employees/{id}/interviews` (`InterviewService.cs:73`). An interview removed with no replacement follows the hard-delete sample for that path only. `ReplaceAsync` today removes every row first (`InterviewService.cs:47–48`). The new primary transaction does not clear a path that is being replaced until the second commit.

## Lease

A processor sets `LeaseOwner` and `LeaseUntil` on the group with an update that matches `RowVersion` and an expired or empty lease. The item state does not change when the lease is taken. If the process dies, startup claims the group after `LeaseUntil`. There is no separate in-memory promoting state to get stuck in.

Retry delay doubles from 1 second to 5 minutes. The item goes to `NeedsManualAttention` at 8 failed attempts. A successful step does not reset the count. The next failure continues from the stored count.
