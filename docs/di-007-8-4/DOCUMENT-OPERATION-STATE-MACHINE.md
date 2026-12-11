# Document operation state machine

One `DocumentOperation` row is one file action: promote a staged file, or delete a path after its references are gone. States are stored in SQL. File moves are not states by themselves. The processor moves the row only after the file check or the SQL transaction for that step has finished.

## States

| State | Meaning |
| --- | --- |
| `AwaitingPromotion` | Primary transaction committed. Staged path and hash are known. Active reference still names the previous file, or a new row names the staged path. |
| `Promoted` | Final file is on disk and its SHA-256 equals the journal hash. Reference not switched yet. |
| `ReferenceSwitched` | Second transaction committed. Active reference names the final path. Previous path is pending deletion. |
| `DeletionCommitted` | Transaction that removed business references has committed. Paths are copied on the journal. Files may still exist. Used for hard delete and for the old-file delete after a switch. |
| `Completed` | No further file work. |
| `NeedsManualAttention` | Attempts exhausted, or bytes do not match. No further automatic delete. |

`Promoted` and `DeletionCommitted` are both durable. A crash while a lease is held returns to the state that was committed, not to an in-memory "promoting" flag. The lease columns are not a state.

## Legal transitions

```mermaid
stateDiagram-v2
    [*] --> AwaitingPromotion: primary SQL commit
    AwaitingPromotion --> Promoted: final file exists and hash matches
    Promoted --> ReferenceSwitched: second SQL commit
    ReferenceSwitched --> DeletionCommitted: old path recorded and unreferenced
    DeletionCommitted --> Completed: file absent or TryDelete finished
    AwaitingPromotion --> NeedsManualAttention: staged and final bytes missing, or hash mismatch
    Promoted --> NeedsManualAttention: second SQL commit cannot be applied
    ReferenceSwitched --> NeedsManualAttention: final file missing
    DeletionCommitted --> NeedsManualAttention: delete keeps failing
    NeedsManualAttention --> AwaitingPromotion: operator supplies the staged file again
    NeedsManualAttention --> DeletionCommitted: operator retries a delete
    Completed --> [*]
```

Illegal:

- `AwaitingPromotion` to `ReferenceSwitched` without `Promoted`.
- `Promoted` to `Completed` without `ReferenceSwitched` when a previous path exists.
- `DeletionCommitted` to `Completed` while a committed row still stores that path.
- Any transition that calls `File.Delete` on a path still stored by a committed row.
- Deleting the journal row because the employee or department row was deleted.

## Sample transitions

**Replace an employee file**

1. Primary commit (`EmployeeService.cs:241–246` or `:388–392`) inserts `AwaitingPromotion`. `PersonFile.FileAddress` stays the old path.
2. Promote succeeds, hash matches. State `Promoted`.
3. Second commit updates `FileAddress` and `Document.StoredRelativePath`. State `ReferenceSwitched`. Old path pending.
4. Query finds no remaining reference. `TryDelete`. State `DeletionCommitted` then `Completed`.

**New employee file**

1. Primary commit inserts `PersonFile` with `FileAddress` equal to `_staging/{guid}` and journal `AwaitingPromotion`.
2. Promote. State `Promoted`.
3. Second commit changes `FileAddress` to `employees/{id}/{guid}`. No old path. State `ReferenceSwitched` then `Completed` with no delete.

**Hard delete**

1. Same transaction as `EmployeeService.cs:589` (or `DepartmentService.cs:294`) inserts `DeletionCommitted` with the paths, removes the rows, commits.
2. Processor deletes files. State `Completed` when each path is absent.
3. If the file was already absent, the same step completes. That is the idempotent retry.

**Interview**

Same as replace. Paths are `InterviewRecord.TranscriptPath` and `AudioPath` (`PersonnelDbContext.cs:746–747`). Final folder stays `employees/{id}/interviews` (`InterviewService.cs:73`).

## Lease

A processor sets `LeaseOwner` and `LeaseUntil` with an update that matches `RowVersion` and an expired or empty lease. The state does not change when the lease is taken. If the process dies, startup claims the row after `LeaseUntil`. There is no separate `Promoting` state to get stuck in.
