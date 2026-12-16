# Document operation state machine

States are stored on `DocumentOperationItem`. One item is one file. `DocumentOperationGroup.Open` stays true while any item is not `Completed`, including `NeedsManualAttention`. `Open` becomes false only when every item is `Completed`. The group has no state column of its own.

`FinalRelativePath` is not a state. For a promote item it is committed in the insert, before any copy or move. Later transitions do not change it.

Every state-changing update matches `LeaseVersion`, `LeaseOwner`, and an unexpired `LeaseUntil`. A processor whose lease has expired updates zero rows and stops. The lease columns are not a state.

## States

| State | Meaning |
| --- | --- |
| `AwaitingPromotion` | Primary transaction committed. `FinalRelativePath` and the content hash are stored. The active reference is the previous file, or is absent for a new file. It is not a `_staging/` path. |
| `Promoted` | The file at `FinalRelativePath` exists and its SHA-256 equals the item hash. The reference is not switched yet. |
| `ReferenceSwitched` | The second transaction committed. The active reference names `FinalRelativePath`. The previous path is pending deletion. |
| `DeletionCommitted` | The business reference is already gone, or step 5 has committed and the old path is recorded for deletion. The file may still exist. |
| `Completed` | No further file work for this item. |
| `NeedsManualAttention` | The attempt budget is exhausted, or the bytes at the stored destination do not match. No further automatic delete. An alert row exists. |

A same-hash reuse item skips promotion. It is inserted as `DeletionCommitted` for the staged path. The primary transaction points the business column at the existing live path, which is already a final path.

A hard-delete item is inserted as `DeletionCommitted`. It never passes through `AwaitingPromotion`.

## Legal transitions

```mermaid
stateDiagram-v2
    [*] --> AwaitingPromotion: primary SQL commit, final path already stored
    [*] --> DeletionCommitted: primary SQL commit of a delete item
    AwaitingPromotion --> Promoted: stored path exists and hash matches
    Promoted --> ReferenceSwitched: second SQL commit
    ReferenceSwitched --> DeletionCommitted: old path recorded
    ReferenceSwitched --> Completed: no previous path
    DeletionCommitted --> Completed: file absent, or no path to delete
    AwaitingPromotion --> NeedsManualAttention: bytes missing, hash mismatch, or attempt budget
    Promoted --> NeedsManualAttention: second SQL commit keeps failing
    ReferenceSwitched --> NeedsManualAttention: final file missing, or delete keeps failing
    DeletionCommitted --> NeedsManualAttention: delete keeps failing
    NeedsManualAttention --> AwaitingPromotion: RetryPromotion
    NeedsManualAttention --> Promoted: ConfirmPromoted
    NeedsManualAttention --> DeletionCommitted: RetryPhysicalDelete
    Completed --> [*]
```

`RetryPromotion`, `ConfirmPromoted`, and `RetryPhysicalDelete` are the only operator transitions. Each one writes an audit row. They do not set `Open` false and they do not change `FinalRelativePath`.

Illegal:

- `AwaitingPromotion` to `ReferenceSwitched` without `Promoted`.
- Any transition that changes `FinalRelativePath`.
- Any transition that writes a `_staging/` path into `FileAddress`, `LogoPath`, `TranscriptPath`, `AudioPath`, or `Document.StoredRelativePath`.
- `DeletionCommitted` to `Completed` while a committed row still stores that path.
- `File.Delete` on a path still stored by a committed row.
- A state update whose `LeaseVersion` does not match the current group.
- `File.Move`, `File.Copy`, or `File.Delete` after a failed lease check.
- Deleting the group or the item because the employee, department, or interview row was deleted.
- Setting `Open` false while any item is not `Completed`.

## Sample transitions

**Replace an employee file**

1. Primary commit (`EmployeeService.cs:241–246` or `:388–392`) inserts the group and an item in `AwaitingPromotion` with `FinalRelativePath` already set. `PersonFile.FileAddress` stays the old path.
2. The copy to that path succeeds and the hash matches. State `Promoted`.
3. Second commit updates `FileAddress` and `Document.StoredRelativePath`. State `ReferenceSwitched`.
4. The unreferenced check passes. State `DeletionCommitted`, then `TryDelete`, then `Completed`.

**New employee file**

1. Primary commit inserts the employee and the item. No `PersonFile` row yet. `FinalRelativePath` is `employees/{id}/{ItemId}{ext}`.
2. Copy. State `Promoted`.
3. Second commit inserts `PersonFile` and `Document` at that path and sets any waiting `CertificateFileId`. State `ReferenceSwitched`, then `Completed`. There is no old path.

**New department logo**

1. Primary commit inserts the department with `LogoPath` null (`Department.cs:16`) and the item. Destination is `departments/{id}/{ItemId}{ext}`.
2. Copy, then step 5 sets `LogoPath`. `DepartmentDetailPage.xaml.cs:195` shows no logo until that commit.

**Same-hash reuse**

1. Primary commit points the reference at the existing `Document.StoredRelativePath` (`DocumentLinkService.cs:122–127`) and inserts a delete item in `DeletionCommitted` for the staged path.
2. After commit, `TryDelete` the staged path if unreferenced. State `Completed`.

**Hard delete**

1. The transaction around `EmployeeService.cs:589` inserts one `DeletionCommitted` item per path, including interview paths copied before the cascade at `PersonnelDbContext.cs:748`, removes the rows, and commits. The group owner is the employee, so this insert fails if an interview group is still open.
2. The processor deletes files. Each item becomes `Completed` when its path is absent.

**Interview replace**

The group owner is the employee id, not the interview id. A replaced path follows the employee-file sample. A new path stays null (`InterviewRecord.cs:12–13`) until step 5. The final folder is `employees/{id}/interviews` (`InterviewService.cs:73`). An interview removed with no replacement follows the hard-delete sample for that path.

## Lease

Claim increments `LeaseVersion` and sets a two-minute `LeaseUntil`. Renewal by the same owner and the same version extends `LeaseUntil` and does not increment the version. The processor renews every 30 seconds, and again before a filesystem call when less than 60 seconds remain.

A second WPF process can claim the group only after `LeaseUntil`. That claim uses the next `LeaseVersion`. The first process can no longer update the item or delete a file.
