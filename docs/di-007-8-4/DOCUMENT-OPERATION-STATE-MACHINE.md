# Document operation state machine

States are stored on `DocumentOperationItem`. One item is one file. `DocumentOperationGroup.Open` stays true while any item is not `Completed`, including `NeedsManualAttention`. `Open` becomes false only when every item is `Completed`. The group has no state column of its own.

`FinalRelativePath` is not a state. The primary insert commits it as `{owner}/{ItemId:N}{ext}` before any attempt file is written. The only later change is a committed reuse transaction that also stores that same verified path in the active reference. A rolled-back reuse transaction does not change it.

Every state-changing update matches `LeaseVersion`, `LeaseOwner`, and an unexpired `LeaseUntil`. A processor whose lease has expired updates zero rows. That fences SQL. It does not, by itself, fence a filesystem call the process has already entered. Those calls are specified in `W30-SAFE-PUBLICATION-PROTOCOL.md`.

## States

| State | Meaning |
| --- | --- |
| `AwaitingPromotion` | Primary transaction committed. `FinalRelativePath` and the content hash are stored. The active reference is the previous file, or is absent for a new file. It is not a `_staging/` path. |
| `Promoted` | `FinalRelativePath` exists and its SHA-256 equals the item hash. The bytes were published by a no-overwrite rename of a verified attempt file, or they were already present and matched. The reference is not switched yet. |
| `ReferenceSwitched` | The second transaction committed. The active reference names `FinalRelativePath`. The previous path is pending deletion. |
| `DeletionCommitted` | The business reference is already gone, or step 5 has committed and the old path is recorded for deletion. The file may still exist. |
| `Completed` | No further file work for this item. |
| `NeedsManualAttention` | The attempt budget is exhausted, or the bytes at the stored destination do not match. No further automatic delete. An alert row exists. |

A same-hash reuse is not a separate insert. The primary commit is a normal `AwaitingPromotion` item. Promotion is skipped only after a later transaction has verified the existing file and committed the active reference to it.

A hard-delete item is inserted as `DeletionCommitted`. It never passes through `AwaitingPromotion`.

## Legal transitions

```mermaid
stateDiagram-v2
    [*] --> AwaitingPromotion: primary SQL commit, final path already stored
    [*] --> DeletionCommitted: primary SQL commit of a delete item
    AwaitingPromotion --> Promoted: final path exists and hash matches after no-overwrite publish
    Promoted --> ReferenceSwitched: second SQL commit
    AwaitingPromotion --> ReferenceSwitched: same-hash reuse commit after lock and matching hash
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

- `AwaitingPromotion` to `ReferenceSwitched` for any reason other than the one successful same-hash reuse transaction. That transaction begins, takes the exclusive applock on the candidate path, verifies the file exists and its SHA-256 equals `ContentHash`, sets `FinalRelativePath` to that path, updates the active reference, inserts no second live `Document`, and commits the state with those writes. A failed check does not commit `ReferenceSwitched`. The ordinary publish path still enters `ReferenceSwitched` only from `Promoted`.
- Any change to `FinalRelativePath` outside the one reuse transaction that commits the active reference to the same verified existing path. A failed reuse check does not change the path and does not delete the journal row.
- A reference commit that did not hash the target file under the transaction applock, or that committed when the hash differed or the file was absent.
- `File.Copy` or `File.Move` onto `FinalRelativePath` with replace enabled, or a copy that can leave a short file at that name.
- Deleting a `.partial` whose `LeaseVersion` is not the caller's captured version, except the current lease holder deleting a strictly older version that is not locked.
- `File.Delete` of `PendingDeletePath` or `StagedRelativePath` without the path applock and the exclusive handle.
- Any transition that writes a `_staging/` path into `FileAddress`, `LogoPath`, `TranscriptPath`, `AudioPath`, or `Document.StoredRelativePath`.
- `DeletionCommitted` to `Completed` while a committed row still stores that path.
- `File.Delete` on a path still stored by a committed row.
- A state update whose `LeaseVersion` does not match the current group.
- Treating a lease check as the reason a filesystem call is safe. A call that passed the check and then stalled still has to use the attempt file, the no-overwrite rename, and the applock delete.
- Deleting the group or the item because the employee, department, or interview row was deleted.
- Setting `Open` false while any item is not `Completed`.

## Sample transitions

**Replace an employee file**

1. Primary commit (`EmployeeService.cs:241–246` or `:388–392`) inserts the group and an item in `AwaitingPromotion` with `FinalRelativePath` already set. `PersonFile.FileAddress` stays the old path.
2. The attempt file is flushed and hashed, then renamed onto `FinalRelativePath` without replace. State `Promoted`.
3. Second commit updates `FileAddress` and `Document.StoredRelativePath`. State `ReferenceSwitched`.
4. The unreferenced check passes. State `DeletionCommitted`, then `TryDelete`, then `Completed`.

**New employee file**

1. Primary commit inserts the employee and the item. No `PersonFile` row yet. `FinalRelativePath` is `employees/{id}/{ItemId}{ext}`.
2. Write `{ItemId}.{LeaseVersion}.partial` beside the final name, hash it, and rename without replace. State `Promoted`.
3. Second commit inserts `PersonFile` and `Document` at that path and sets any waiting `CertificateFileId`. State `ReferenceSwitched`, then `Completed`. There is no old path.

**New department logo**

1. Primary commit inserts the department with `LogoPath` null (`Department.cs:16`) and the item. Destination is `departments/{id}/{ItemId}{ext}`.
2. Copy, then step 5 sets `LogoPath`. `DepartmentDetailPage.xaml.cs:195` shows no logo until that commit.

**Same-hash reuse**

`LinkAsync` (`DocumentLinkService.cs:122–127`) is reached from `SyncEmployeeAsync` (`:45`) and `SyncDepartmentLogoAsync` (`:72`).

1. Primary commit (`EmployeeService.cs:241–246` or `:388–392`, or the department save) inserts `AwaitingPromotion` with `FinalRelativePath` already `{owner}/{ItemId:N}{ext}`. The active column stays the previous value. This commit is durable before any reuse check.
2. The processor opens a new transaction, locks the candidate path, and hashes it.
3. Hash match: that one transaction is the transition `AwaitingPromotion` to `ReferenceSwitched`. It sets `FinalRelativePath` to the existing path, points the active column at it, adds no second `Document`, and commits. `Promoted` is not written. The staged path is pending deletion.
4. Hash miss or missing file: that transaction rolls back. The journal item from step 1 is still `AwaitingPromotion` with `{owner}/{ItemId:N}{ext}`. `ReferenceSwitched` is not committed. The active column is unchanged. Nothing is written at the candidate path.
5. Staged bytes still match: the same processor publishes the item path from step 1. The user does not retry the save.
6. Staged bytes missing, or the candidate hash differs: a short transaction sets `NeedsManualAttention`. No publication.

**Hard delete**

1. The transaction around `EmployeeService.cs:589` inserts one `DeletionCommitted` item per path, including interview paths copied before the cascade at `PersonnelDbContext.cs:748`, removes the rows, and commits. The group owner is the employee, so this insert fails if an interview group is still open.
2. The processor deletes files. Each item becomes `Completed` when its path is absent.

**Interview replace**

The group owner is the employee id, not the interview id. A replaced path follows the employee-file sample. A new path stays null (`InterviewRecord.cs:12–13`) until step 5. The final folder is `employees/{id}/interviews` (`InterviewService.cs:73`). An interview removed with no replacement follows the hard-delete sample for that path.

## Lease and publication

Claim increments `LeaseVersion` and sets a two-minute `LeaseUntil`. Renewal by the same owner and the same version extends `LeaseUntil` and does not increment the version. The processor renews every 30 seconds while it holds the group.

A second WPF process can claim the group only after `LeaseUntil`. That claim uses the next `LeaseVersion`. The first process can no longer commit an item update. Filesystem safety does not depend on it losing the race before the disk call. Its attempt file name contains the old version. Rename onto `FinalRelativePath` uses `overwrite: false`. Delete of a stored path uses `sp_getapplock` and an exclusive handle, as specified in `W30-SAFE-PUBLICATION-PROTOCOL.md`.
